//! Command-line arguments for the window. Unknown or malformed arguments are ignored:
//! a bad launch argument must never stop the window from opening.

/// Prefix of the argument that carries AutoCAD's main-window handle.
const OWNER_PREFIX: &str = "--owner-hwnd=";

#[derive(Debug, Default, PartialEq, Eq)]
pub struct LaunchArgs {
    /// `--owner-hwnd=<decimal>`: AutoCAD's main window, which owns this one.
    /// The first valid value wins.
    pub owner_hwnd: Option<isize>,
    /// Every other argument, in order. The product decides which of them it recognises.
    pub flags: Vec<String>,
}

impl LaunchArgs {
    /// Whether the exact argument `flag` was passed, e.g. `--first-run-notice`.
    pub fn has_flag(&self, flag: &str) -> bool {
        self.flags.iter().any(|arg| arg == flag)
    }
}

pub fn parse_launch_args(args: impl Iterator<Item = String>) -> LaunchArgs {
    let mut parsed = LaunchArgs::default();
    for arg in args {
        if let Some(value) = arg.strip_prefix(OWNER_PREFIX) {
            if parsed.owner_hwnd.is_none() {
                parsed.owner_hwnd = value.parse::<isize>().ok();
            }
        } else {
            parsed.flags.push(arg);
        }
    }
    parsed
}

#[cfg(test)]
mod tests {
    use super::*;

    fn parse(args: &[&str]) -> LaunchArgs {
        parse_launch_args(args.iter().map(|a| a.to_string()))
    }

    #[test]
    fn parses_owner_and_flags() {
        let args = parse(&["--owner-hwnd=12345", "--first-run-notice"]);
        assert_eq!(args.owner_hwnd, Some(12345));
        assert!(args.has_flag("--first-run-notice"));
        let none = parse(&[]);
        assert_eq!(none.owner_hwnd, None);
        assert!(!none.has_flag("--first-run-notice"));
    }

    #[test]
    fn unknown_arguments_are_kept_as_flags_and_never_stop_parsing() {
        let args = parse(&["--bogus", "--owner-hwnd=7", "positional", "--x=1"]);
        assert_eq!(args.owner_hwnd, Some(7));
        assert_eq!(args.flags, vec!["--bogus", "positional", "--x=1"]);
        assert!(!args.has_flag("--first-run-notice"));
    }

    #[test]
    fn the_first_valid_owner_wins() {
        let args = parse(&["--owner-hwnd=abc", "--owner-hwnd=5", "--owner-hwnd=9"]);
        assert_eq!(args.owner_hwnd, Some(5));
    }

    #[test]
    fn an_invalid_owner_is_ignored_and_not_kept_as_a_flag() {
        assert_eq!(parse(&["--owner-hwnd=abc"]).owner_hwnd, None);
        assert_eq!(parse(&["--owner-hwnd="]).owner_hwnd, None);
        let args = parse(&["--owner-hwnd=abc", "--first-run-notice"]);
        assert_eq!(args.owner_hwnd, None);
        assert!(args.has_flag("--first-run-notice"));
        assert_eq!(args.flags, vec!["--first-run-notice"]);
    }
}
