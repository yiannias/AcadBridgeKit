using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace AcadBridge;

// Named-pipe server for one product. Each client sends one JSON request line
// and gets one JSON response line back. The product registers a handler per
// request "type" and sets its own pipe name, name and logger.
//
// Compiled into each plug-in as internal source (see AcadBridgeKit.projitems),
// never shipped as a shared DLL.
internal static class BridgeServer
{
    private static readonly ConcurrentDictionary<string, Func<JsonElement, Task<string>>> Handlers = new(StringComparer.Ordinal);
    private static readonly object StartLock = new();
    private static CancellationTokenSource? _cts;
    private static Task? _serverTask;

    // The product sets this before Start. Each product uses its own name, so two
    // plug-ins never answer on the same pipe.
    public static string PipeName { get; set; } = "";

    // Used in log and debug text, for example "Layer Herder IPC pipe error".
    public static string ProductName { get; set; } = "AutoCAD plug-in";

    // Where log lines go. Defaults to nothing so tests and tools stay quiet.
    public static Action<string> Logger { get; set; } = _ => { };

    // On (the default) every pipe instance gets an ACL granting the AutoCAD
    // process's own user and no one else. Agent-facing products must keep it on:
    // a caller on this pipe edits drawings. Off restores the pre-existing
    // process-default ACL for a product that genuinely needs cross-user access.
    public static bool RestrictToCurrentUser { get; set; } = true;

    // Request types that are answered but not logged (for example a 1-second poll
    // that would otherwise drown the log).
    public static HashSet<string> QuietRequestTypes { get; } = new(StringComparer.Ordinal);

    public static bool IsRunning => _serverTask is not null && !_serverTask.IsCompleted;

    // Registers the handler for one request type. Call before Start. A later
    // registration for the same type replaces the earlier one.
    public static void RegisterAsync(string requestType, Func<JsonElement, Task<string>> handler) =>
        Handlers[requestType] = handler;

    public static void Register(string requestType, Func<JsonElement, string> handler) =>
        Handlers[requestType] = root => Task.FromResult(handler(root));

    public static void Start()
    {
        lock (StartLock)
        {
            if (IsRunning)
            {
                Log("Start requested while server task is active.");
                return;
            }

            Log("Starting named-pipe server.");
            Log($"Server assembly loaded from: {typeof(BridgeServer).Assembly.Location}");
            Log("Named-pipe buffers configured: input=4096, output=4096; UTF-8 response has no BOM.");
            _cts = new CancellationTokenSource();
            _serverTask = Task.Run(() => ServerLoop(_cts.Token));
        }
    }

    public static void Stop()
    {
        lock (StartLock)
        {
            _cts?.Cancel();
            _cts = null;
            _serverTask = null;
        }
    }

    // The one place a server pipe instance is created, so a test can create one
    // and inspect its ACL. Buffer sizes live here, not at the call site.
    internal static NamedPipeServerStream CreateServerPipe(string name) =>
        CreateServerPipe(name, 4096, 4096);

    private static NamedPipeServerStream CreateServerPipe(string name, int inBufferSize, int outBufferSize)
    {
        if (!RestrictToCurrentUser)
        {
#pragma warning disable CA1416 // Windows only plug-in
            return new NamedPipeServerStream(
                name,
                PipeDirection.InOut,
                NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,
                inBufferSize,
                outBufferSize);
#pragma warning restore CA1416
        }

        var security = CurrentUserOnlySecurity();
#if NET48
        return new NamedPipeServerStream(
            name,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize,
            outBufferSize,
            security);
#else
        return NamedPipeServerStreamAcl.Create(
            name,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize,
            outBufferSize,
            security);
#endif
    }

    // One allow rule for the current user's SID. Read/write is all a client needs.
    // CreateNewInstance is needed by this same user too: the accept loop opens the
    // next instance while a client is still connected, and without it the pipe
    // refuses new clients (LayerHerder's idle-connection test shows the timeout).
    private static PipeSecurity CurrentUserOnlySecurity()
    {
        var user = WindowsIdentity.GetCurrent().User
            ?? throw new InvalidOperationException("Current Windows identity has no user SID.");
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(
            user,
            PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance,
            AccessControlType.Allow));
        return security;
    }

    // Accepts connections and hands each one to its own task, then immediately
    // listens again: a slow request must not make a once-a-second poll fail with
    // "pipe busy". Only the pipe handling is concurrent; AutoCAD work still runs
    // in the command context.
    private static async Task ServerLoop(CancellationToken ct)
    {
        var logListening = true;
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                pipe = CreateServerPipe(PipeName);

                if (logListening) { Log("Pipe listening."); logListening = false; }
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                var connected = pipe;
                pipe = null; // owned by the connection task from here on
                _ = Task.Run(() => ServeConnectionAsync(connected, ct));
            }
            catch (OperationCanceledException)
            {
                pipe?.Dispose();
                break;
            }
            catch (Exception ex)
            {
                pipe?.Dispose();
                Log($"Server error: {ex.GetType().Name}: {ex.Message}");
                System.Diagnostics.Debug.WriteLine($"{ProductName} IPC pipe error: {ex}");
                logListening = true;
                // Delay slightly before retrying loop on pipe error
                try { await Task.Delay(500, ct).ConfigureAwait(false); } catch { break; }
            }
        }
    }

    // Serves one client until it disconnects. Never throws: one connection's
    // failure must not affect the others or the accept loop.
    private static async Task ServeConnectionAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        // Stop() cancels the token; disposing the pipe ends a pending read.
        using var stopRegistration = ct.Register(() => { try { pipe.Dispose(); } catch { } });
        try
        {
            var clientLogged = false;
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, leaveOpen: true);
            // Do not emit a UTF-8 BOM on the pipe. The client expects each response
            // line to begin directly with JSON, and the preamble can block before the
            // server starts reading.
            // The writer is not disposed. AutoFlush has already sent each response, and leaveOpen
            // is true. Disposing it would flush into a pipe the client has closed, which throws
            // "Pipe is broken" and gets logged as a connection error.
            var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };

            while (pipe.IsConnected && !ct.IsCancellationRequested)
            {
                string? line = await reader.ReadLineAsync().ConfigureAwait(false);
                if (string.IsNullOrEmpty(line)) break;

                var requestType = GetMessageType(line);
                var isQuiet = QuietRequestTypes.Contains(requestType);
                if (!isQuiet)
                {
                    if (!clientLogged) { Log("Client connected."); clientLogged = true; }
                    Log($"Request received: {requestType}.");
                }
                string responseJson = await HandleMessageAsync(line).ConfigureAwait(false);
                await writer.WriteLineAsync(responseJson).ConfigureAwait(false);
                if (!isQuiet) Log($"Response sent: {GetMessageType(responseJson)}.");
            }
        }
        catch (Exception ex) when (ct.IsCancellationRequested && ex is ObjectDisposedException or OperationCanceledException or IOException)
        {
            // Stopped while this client was connected.
        }
        catch (Exception ex)
        {
            Log($"Connection error: {ex.GetType().Name}: {ex.Message}");
            System.Diagnostics.Debug.WriteLine($"{ProductName} IPC connection error: {ex}");
        }
        finally
        {
            try { pipe.Dispose(); } catch { }
        }
    }

    // Public for tests: turns one request line into one response line.
    internal static async Task<string> HandleMessageAsync(string requestJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(requestJson);
            var root = doc.RootElement;
            string msgType = root.GetProperty("type").GetString() ?? "";

            if (!Handlers.TryGetValue(msgType, out var handler))
                return Error($"Unknown request type: {msgType}");
            return await handler(root).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return Error(ex.Message);
        }
    }

    // The standard error response every product uses.
    public static string Error(string message) =>
        JsonSerializer.Serialize(new { type = "Error", payload = message });

    public static string Response(string type) =>
        JsonSerializer.Serialize(new { type });

    private static string GetMessageType(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.GetProperty("type").GetString() ?? "<empty>";
        }
        catch { return "<invalid-json>"; }
    }

    // Also used by the product's own code, so its failures land in the same log.
    public static void Log(string message)
    {
        try { Logger(message); }
        catch { }
    }
}
