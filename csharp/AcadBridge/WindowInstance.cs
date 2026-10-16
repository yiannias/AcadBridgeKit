namespace AcadBridge;

public enum LaunchDecision { Launch, FocusExisting }

// NotReady: AutoCAD was not ready for the window (for example its main window
// was not found); not an install problem, so the advice is to try again.
public enum LaunchOutcome { Launched, AlreadyOpen, ExecutableNotFound, StartFailed, NotReady }

// One window per AutoCAD session: two windows would send conflicting pending
// reports, so a product's close guard could not protect either one's connections.
// Deliberately free of AutoCAD and Win32 types.
public static class WindowInstance
{
    public static LaunchDecision Decide(bool processAlive) =>
        processAlive ? LaunchDecision.FocusExisting : LaunchDecision.Launch;
}

// Turns a failed launch of the window into the plain message the command line
// shows. Deliberately free of AutoCAD and process types.
public static class LaunchGuard
{
    // windowName is the product name as users see it, for example "Layer Herder".
    // programFile is the window's program file, for example "acad_layer_ui.exe".
    public static string? DescribeFailure(LaunchOutcome outcome, string? detail, string windowName, string programFile)
    {
        var shown = detail ?? "unknown";
        var reinstall = $"Please reinstall the {windowName}.";
        return outcome switch
        {
            LaunchOutcome.Launched => null,
            LaunchOutcome.AlreadyOpen => null,
            LaunchOutcome.ExecutableNotFound =>
                $"The {windowName} window could not start: its program file ({programFile}) was not found " +
                $"(looked in: {shown}). {reinstall}",
            LaunchOutcome.StartFailed =>
                $"The {windowName} window could not start ({shown}). {reinstall}",
            LaunchOutcome.NotReady =>
                $"The {windowName} window could not start ({shown}). Try the command again.",
            _ => $"The {windowName} window could not start ({shown}).",
        };
    }
}
