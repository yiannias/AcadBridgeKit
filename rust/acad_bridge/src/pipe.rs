//! Named-pipe JSON client. One request goes out as one JSON line; one JSON line comes back.
//! Generic over the product's request and response types.

use serde::{de::DeserializeOwned, Serialize};

/// Error text on platforms without named pipes.
pub const NOT_AVAILABLE: &str = "AutoCAD named-pipe IPC is available only on Windows";

/// Where a product's pipe lives, and where its trace log goes.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct PipeClient {
    pipe_name: String,
    trace_file_name: String,
}

impl PipeClient {
    /// `pipe_name` is the name after `\\.\pipe\`. `trace_file_name` is created in the
    /// temp folder when tracing is on.
    pub fn new(pipe_name: impl Into<String>, trace_file_name: impl Into<String>) -> Self {
        Self {
            pipe_name: pipe_name.into(),
            trace_file_name: trace_file_name.into(),
        }
    }

    pub fn pipe_name(&self) -> &str {
        &self.pipe_name
    }

    /// Sends `request` and parses the response line.
    ///
    /// Tries to open the pipe up to `attempts` times, 100 ms apart, so a fast-failing
    /// request stays fast when AutoCAD is gone. `trace` appends progress lines to the
    /// trace log; products usually turn it off for high-frequency polls.
    #[cfg(windows)]
    pub fn send<Req, Res>(&self, request: &Req, attempts: u32, trace: bool) -> Result<Res, String>
    where
        Req: Serialize,
        Res: DeserializeOwned,
    {
        use std::{
            fs::OpenOptions,
            io::{BufRead, BufReader, Write},
            thread,
            time::Duration,
        };

        let trace_line = |message: &str| {
            if trace {
                trace_to_file(&self.trace_file_name, message);
            }
        };

        let pipe_path = format!(r"\\.\pipe\{}", self.pipe_name);
        let mut last_error = String::from("AutoCAD IPC pipe is not available");
        trace_line("Snapshot request started.");

        for attempt in 0..attempts {
            if attempt == 0 {
                trace_line("Opening named pipe.");
            }
            match OpenOptions::new()
                .read(true)
                .write(true)
                .open(pipe_path.as_str())
            {
                Ok(stream) => {
                    trace_line("Named pipe opened.");
                    let mut connection = BufReader::new(stream);
                    let body = encode_request(request)?;
                    trace_line(&format!("Writing {} request bytes.", body.len()));
                    connection
                        .get_mut()
                        .write_all(&body)
                        .map_err(|error| error.to_string())?;
                    connection
                        .get_mut()
                        .write_all(b"\n")
                        .map_err(|error| error.to_string())?;
                    connection
                        .get_mut()
                        .flush()
                        .map_err(|error| error.to_string())?;
                    trace_line("Request flushed; waiting for response line.");

                    let mut response = String::new();
                    connection
                        .read_line(&mut response)
                        .map_err(|error| error.to_string())?;
                    trace_line(&format!("Read {} response bytes.", response.len()));
                    return decode_response(&response);
                }
                Err(error) => {
                    last_error = error.to_string();
                    if attempt == 0 || attempt + 1 == attempts {
                        trace_line(&format!(
                            "Pipe open attempt {} failed: {last_error}",
                            attempt + 1
                        ));
                    }
                    thread::sleep(Duration::from_millis(100));
                }
            }
        }

        Err(format!("Could not connect to AutoCAD: {last_error}"))
    }

    #[cfg(not(windows))]
    pub fn send<Req, Res>(&self, _request: &Req, _attempts: u32, _trace: bool) -> Result<Res, String>
    where
        Req: Serialize,
        Res: DeserializeOwned,
    {
        Err(NOT_AVAILABLE.to_string())
    }
}

/// The request's JSON bytes, without the line terminator.
pub fn encode_request<Req: Serialize>(request: &Req) -> Result<Vec<u8>, String> {
    serde_json::to_vec(request).map_err(|error| error.to_string())
}

/// Parses one response line.
pub fn decode_response<Res: DeserializeOwned>(line: &str) -> Result<Res, String> {
    serde_json::from_str(line).map_err(|error| error.to_string())
}

#[cfg(windows)]
fn trace_to_file(file_name: &str, message: &str) {
    use std::{
        fs::OpenOptions,
        io::Write,
        time::{SystemTime, UNIX_EPOCH},
    };
    let Ok(mut file) = OpenOptions::new()
        .create(true)
        .append(true)
        .open(std::env::temp_dir().join(file_name))
    else {
        return;
    };
    let millis = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|duration| duration.as_millis())
        .unwrap_or_default();
    let _ = writeln!(file, "{millis} pid={} {message}", std::process::id());
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde::Deserialize;

    #[derive(Debug, PartialEq, Serialize, Deserialize)]
    #[serde(tag = "type", content = "payload")]
    enum Req {
        Ping,
        Echo { protocol_version: u32, text: String },
    }

    #[derive(Debug, PartialEq, Serialize, Deserialize)]
    #[serde(tag = "type", content = "payload")]
    enum Res {
        Pong,
        Echoed(String),
        Error(String),
    }

    #[test]
    fn a_request_encodes_as_one_json_object_without_a_newline() {
        let bytes = encode_request(&Req::Echo {
            protocol_version: 4,
            text: "hi".into(),
        })
        .unwrap();
        let text = String::from_utf8(bytes).unwrap();
        assert_eq!(
            text,
            r#"{"type":"Echo","payload":{"protocol_version":4,"text":"hi"}}"#
        );
        assert!(!text.contains('\n'));
    }

    #[test]
    fn a_response_line_decodes_into_the_product_type() {
        let res: Res = decode_response(r#"{"type":"Echoed","payload":"hi"}"#).unwrap();
        assert_eq!(res, Res::Echoed("hi".into()));
        let unit: Res = decode_response(r#"{"type":"Pong"}"#).unwrap();
        assert_eq!(unit, Res::Pong);
    }

    #[test]
    fn a_malformed_response_is_an_error_not_a_panic() {
        let err = decode_response::<Res>("not json").unwrap_err();
        assert!(!err.is_empty());
    }

    #[test]
    fn the_pipe_name_is_kept_for_the_product() {
        let client = PipeClient::new("example_pipe", "example-ipc.log");
        assert_eq!(client.pipe_name(), "example_pipe");
    }

    #[cfg(not(windows))]
    #[test]
    fn sending_is_refused_off_windows() {
        let client = PipeClient::new("example_pipe", "example-ipc.log");
        let result: Result<Res, String> = client.send(&Req::Ping, 1, false);
        assert_eq!(result.unwrap_err(), NOT_AVAILABLE);
    }

    // A real round trip over a named pipe: a server thread answers one line.
    #[cfg(windows)]
    mod live {
        use super::*;
        use std::{ptr, thread, time::Duration};
        use windows_sys::Win32::{
            Foundation::{CloseHandle, HANDLE, INVALID_HANDLE_VALUE},
            Storage::FileSystem::{FlushFileBuffers, ReadFile, WriteFile, PIPE_ACCESS_DUPLEX},
            System::Pipes::{
                ConnectNamedPipe, CreateNamedPipeW, DisconnectNamedPipe, PIPE_READMODE_BYTE,
                PIPE_TYPE_BYTE, PIPE_WAIT,
            },
        };

        fn wide(text: &str) -> Vec<u16> {
            text.encode_utf16().chain(std::iter::once(0)).collect()
        }

        /// Serves one connection: reads until '\n', answers with `reply` + '\n'.
        /// Returns the request line it received.
        fn serve_once(name: String, reply: String) -> thread::JoinHandle<String> {
            thread::spawn(move || unsafe {
                let path = wide(&format!(r"\\.\pipe\{name}"));
                let pipe: HANDLE = CreateNamedPipeW(
                    path.as_ptr(),
                    PIPE_ACCESS_DUPLEX,
                    PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT,
                    1,
                    4096,
                    4096,
                    0,
                    ptr::null(),
                );
                assert_ne!(pipe, INVALID_HANDLE_VALUE, "CreateNamedPipeW failed");
                // The client may already be waiting; a "connected" error still means connected.
                ConnectNamedPipe(pipe, ptr::null_mut());

                let mut received = Vec::new();
                let mut byte = [0u8; 1];
                loop {
                    let mut read = 0u32;
                    let ok = ReadFile(pipe, byte.as_mut_ptr(), 1, &mut read, ptr::null_mut());
                    if ok == 0 || read == 0 || byte[0] == b'\n' {
                        break;
                    }
                    received.push(byte[0]);
                }

                let mut out = reply.into_bytes();
                out.push(b'\n');
                let mut written = 0u32;
                WriteFile(pipe, out.as_ptr(), out.len() as u32, &mut written, ptr::null_mut());
                FlushFileBuffers(pipe);
                DisconnectNamedPipe(pipe);
                CloseHandle(pipe);
                String::from_utf8(received).unwrap()
            })
        }

        #[test]
        fn a_request_round_trips_over_a_real_named_pipe() {
            let name = format!("acad_bridge_test_{}_{}", std::process::id(), line!());
            let server = serve_once(name.clone(), r#"{"type":"Echoed","payload":"pong"}"#.into());
            // Give the server a moment to create the pipe before the first attempt.
            thread::sleep(Duration::from_millis(50));

            let client = PipeClient::new(name, "acad_bridge-test-ipc.log");
            let res: Res = client
                .send(
                    &Req::Echo {
                        protocol_version: 4,
                        text: "ping".into(),
                    },
                    50,
                    false,
                )
                .unwrap();

            assert_eq!(res, Res::Echoed("pong".into()));
            let received = server.join().unwrap();
            assert_eq!(
                received,
                r#"{"type":"Echo","payload":{"protocol_version":4,"text":"ping"}}"#
            );
        }

        #[test]
        fn a_missing_pipe_fails_after_the_attempts_run_out() {
            let client = PipeClient::new(
                format!("acad_bridge_missing_{}_{}", std::process::id(), line!()),
                "acad_bridge-test-ipc.log",
            );
            let result: Result<Res, String> = client.send(&Req::Ping, 2, false);
            let err = result.unwrap_err();
            assert!(err.starts_with("Could not connect to AutoCAD: "), "{err}");
        }
    }
}
