//! Makes a window owned by AutoCAD's main window, so it stays above AutoCAD and
//! minimizes with it. Windows only; elsewhere it reports an error.

/// Sets `window`'s owner to `owner`. Both are raw Win32 `HWND` values.
#[cfg(windows)]
pub fn attach_to_owner(window: isize, owner: isize) -> Result<(), String> {
    use windows_sys::Win32::Foundation::{GetLastError, SetLastError, HWND};
    use windows_sys::Win32::UI::WindowsAndMessaging::{
        IsWindow, SetWindowLongPtrW, GWLP_HWNDPARENT,
    };

    if owner == 0 {
        return Err("the owner HWND was zero".to_string());
    }

    if unsafe { IsWindow(owner as HWND) } == 0 {
        return Err("the supplied AutoCAD HWND is not a valid window".to_string());
    }

    // Win32 returns the previous owner value, which may be zero on success;
    // clear/read last-error to distinguish that from an API failure.
    unsafe {
        SetLastError(0);
        let previous = SetWindowLongPtrW(window as HWND, GWLP_HWNDPARENT, owner);
        let error = GetLastError();
        if previous == 0 && error != 0 {
            return Err(format!("SetWindowLongPtrW failed with Win32 error {error}"));
        }
    }

    Ok(())
}

#[cfg(not(windows))]
pub fn attach_to_owner(_window: isize, _owner: isize) -> Result<(), String> {
    Err("AutoCAD window ownership is supported only on Windows".to_string())
}
