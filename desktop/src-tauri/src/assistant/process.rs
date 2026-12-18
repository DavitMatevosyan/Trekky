//! Finding and starting the agent's program (ADR-0031): only a program found on `PATH` under a fixed name, with the
//! caller's environment unchanged, and inside a Windows job object so that stopping a turn ends everything it started
//! (an npm install runs `claude.cmd`, which runs `cmd.exe` and then `node`).

use std::ffi::{OsStr, OsString};
use std::io::{Read, Write};
use std::path::{Path, PathBuf};
use std::process::{Child, ChildStderr, ChildStdout, Command, Stdio};
use std::thread;
use std::time::{Duration, Instant};

/// Finds `name` the way a Windows shell would: in each `PATH` folder, as `name.exe`, then with each `PATHEXT` extension
/// that names a program Windows can start (`.exe`, `.cmd`, `.bat`). Only absolute folders count, so a relative entry
/// such as `.` cannot pick up a file planted in the working folder.
pub fn find_on_path(name: &str, path: Option<&OsStr>, pathext: Option<&OsStr>) -> Option<PathBuf> {
    let pathext = pathext
        .and_then(OsStr::to_str)
        .unwrap_or(".COM;.EXE;.BAT;.CMD");
    let mut extensions = vec![".exe".to_owned()];
    for extension in pathext.split(';') {
        let extension = extension.trim().to_ascii_lowercase();
        if matches!(extension.as_str(), ".exe" | ".cmd" | ".bat")
            && !extensions.contains(&extension)
        {
            extensions.push(extension);
        }
    }
    let path = path?;
    std::env::split_paths(path)
        .filter(|dir| dir.is_absolute())
        .find_map(|dir| {
            extensions
                .iter()
                .map(|extension| dir.join(format!("{name}{extension}")))
                .find(|candidate| candidate.is_file())
        })
}

/// A Windows job object: every process assigned to it, and every process those start, ends when the job is
/// terminated or the last handle to it closes (also when Trekky itself exits).
pub struct ProcessGroup {
    #[cfg(windows)]
    job: windows_sys::Win32::Foundation::HANDLE,
}

// The handle is only used through the Win32 calls below, which may be made from any thread.
#[cfg(windows)]
unsafe impl Send for ProcessGroup {}
#[cfg(windows)]
unsafe impl Sync for ProcessGroup {}

#[cfg(windows)]
impl ProcessGroup {
    pub fn new() -> std::io::Result<ProcessGroup> {
        use windows_sys::Win32::System::JobObjects::{
            CreateJobObjectW, JobObjectExtendedLimitInformation, SetInformationJobObject,
            JOBOBJECT_EXTENDED_LIMIT_INFORMATION, JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE,
        };
        // SAFETY: plain Win32 calls with valid arguments; the handle is checked and owned by the returned value.
        unsafe {
            let job = CreateJobObjectW(std::ptr::null(), std::ptr::null());
            if job.is_null() {
                return Err(std::io::Error::last_os_error());
            }
            let group = ProcessGroup { job };
            let mut limits: JOBOBJECT_EXTENDED_LIMIT_INFORMATION = std::mem::zeroed();
            limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            let ok = SetInformationJobObject(
                group.job,
                JobObjectExtendedLimitInformation,
                (&limits as *const JOBOBJECT_EXTENDED_LIMIT_INFORMATION).cast(),
                std::mem::size_of::<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>() as u32,
            );
            if ok == 0 {
                return Err(std::io::Error::last_os_error());
            }
            Ok(group)
        }
    }

    /// Puts a just-started process in the group. Processes it starts afterwards join the group too; the program
    /// needs far longer to start anything than this call takes.
    pub fn add(&self, child: &Child) -> std::io::Result<()> {
        use std::os::windows::io::AsRawHandle;
        use windows_sys::Win32::System::JobObjects::AssignProcessToJobObject;
        // SAFETY: both handles are valid for the duration of the call.
        let ok = unsafe { AssignProcessToJobObject(self.job, child.as_raw_handle()) };
        if ok == 0 {
            return Err(std::io::Error::last_os_error());
        }
        Ok(())
    }

    /// Ends every process in the group.
    pub fn terminate(&self) {
        use windows_sys::Win32::System::JobObjects::TerminateJobObject;
        // SAFETY: the handle is valid until drop.
        unsafe {
            TerminateJobObject(self.job, 1);
        }
    }
}

#[cfg(windows)]
impl Drop for ProcessGroup {
    fn drop(&mut self) {
        // SAFETY: the handle was created by this value and is closed once.
        unsafe {
            windows_sys::Win32::Foundation::CloseHandle(self.job);
        }
    }
}

// The desktop app is Windows only; elsewhere (an editor's cargo check) stopping ends only the started process.
#[cfg(not(windows))]
impl ProcessGroup {
    pub fn new() -> std::io::Result<ProcessGroup> {
        Ok(ProcessGroup {})
    }
    pub fn add(&self, _child: &Child) -> std::io::Result<()> {
        Ok(())
    }
    pub fn terminate(&self) {}
}

/// No console window for the agent: the app shows its output.
fn hide_window(command: &mut Command) {
    #[cfg(windows)]
    {
        use std::os::windows::process::CommandExt;
        const CREATE_NO_WINDOW: u32 = 0x0800_0000;
        command.creation_flags(CREATE_NO_WINDOW);
    }
    #[cfg(not(windows))]
    let _ = command;
}

/// A started agent: its process, its group, and its output streams.
pub struct Started {
    pub child: Child,
    pub group: ProcessGroup,
    pub stdout: ChildStdout,
    pub stderr: ChildStderr,
}

/// Starts `program` with fixed `args` in `cwd`, writes `input` to its standard input and closes it. The environment is
/// inherited unchanged (ADR-0031: every sign-in method the program supports keeps working).
pub fn start(
    program: &Path,
    args: &[OsString],
    cwd: &Path,
    input: String,
) -> std::io::Result<Started> {
    let mut command = Command::new(program);
    command
        .args(args)
        .current_dir(cwd)
        .stdin(Stdio::piped())
        .stdout(Stdio::piped())
        .stderr(Stdio::piped());
    hide_window(&mut command);
    let group = ProcessGroup::new()?;
    let mut child = command.spawn()?;
    if let Err(error) = group.add(&child) {
        let _ = child.kill();
        let _ = child.wait();
        return Err(error);
    }
    let mut stdin = child.stdin.take().expect("stdin is piped");
    // On its own thread: a large prompt must not block if the program reads its input late.
    thread::spawn(move || {
        let _ = stdin.write_all(input.as_bytes());
    });
    let stdout = child.stdout.take().expect("stdout is piped");
    let stderr = child.stderr.take().expect("stderr is piped");
    Ok(Started {
        child,
        group,
        stdout,
        stderr,
    })
}

/// Reads all of a stream on its own thread and keeps the last `keep` bytes (as text).
pub fn read_tail<R: Read + Send + 'static>(
    mut stream: R,
    keep: usize,
) -> thread::JoinHandle<String> {
    thread::spawn(move || {
        let mut tail: Vec<u8> = Vec::new();
        let mut buffer = [0u8; 4096];
        while let Ok(read) = stream.read(&mut buffer) {
            if read == 0 {
                break;
            }
            tail.extend_from_slice(&buffer[..read]);
            if tail.len() > keep {
                tail.drain(..tail.len() - keep);
            }
        }
        String::from_utf8_lossy(&tail).into_owned()
    })
}

/// Whether a short command succeeded and what it printed, if it finished in time.
pub fn output(
    program: &Path,
    args: &[&str],
    cwd: &Path,
    timeout: Duration,
) -> Option<(bool, String)> {
    let args: Vec<OsString> = args.iter().map(OsString::from).collect();
    let mut started = start(program, &args, cwd, String::new()).ok()?;
    let stdout = read_tail(started.stdout, 64 * 1024);
    let _stderr = read_tail(started.stderr, 1024);
    let deadline = Instant::now() + timeout;
    let status = loop {
        match started.child.try_wait() {
            Ok(Some(status)) => break Some(status),
            Ok(None) if Instant::now() < deadline => thread::sleep(Duration::from_millis(25)),
            _ => break None,
        }
    };
    let Some(status) = status else {
        started.group.terminate();
        let _ = started.child.wait();
        return None;
    };
    // Anything it left running would keep the output open.
    started.group.terminate();
    let text = stdout.join().ok()?;
    Some((status.success(), text))
}

/// What starts `program` with no arguments: the program itself, or for a `.cmd` or `.bat` file (an npm install) the
/// system's `cmd.exe` running only that file. Returns the application and its command line. A path with `"` or `%`
/// is refused, because `cmd.exe` would read those characters itself.
pub fn console_command(program: &Path, system_folder: &Path) -> std::io::Result<(PathBuf, String)> {
    let refused = || std::io::Error::new(std::io::ErrorKind::InvalidInput, "unusual program path");
    let path = program.to_str().ok_or_else(refused)?;
    if path.contains('"') || path.contains('%') {
        return Err(refused());
    }
    let extension = program
        .extension()
        .and_then(OsStr::to_str)
        .map(str::to_ascii_lowercase);
    match extension.as_deref() {
        // `/s /c ""<file>""`: cmd.exe drops the outer pair of quotes and runs the quoted file name, nothing else.
        Some("cmd") | Some("bat") => Ok((
            system_folder.join("cmd.exe"),
            format!(r#"cmd.exe /d /s /c ""{path}"""#),
        )),
        _ => Ok((program.to_path_buf(), format!(r#""{path}""#))),
    }
}

/// Starts `program` with no arguments in a console window of its own, for the user to use (the agent's own sign-in).
/// Through `CreateProcessW` without handle inheritance: Trekky's own standard handles (none in a release build, the
/// test runner's pipes in a test) must not replace the new console's, or the program could not read the keyboard.
#[cfg(windows)]
pub fn open_console(program: &Path, cwd: &Path) -> std::io::Result<()> {
    use std::os::windows::ffi::OsStrExt;
    use windows_sys::Win32::Foundation::CloseHandle;
    use windows_sys::Win32::System::Threading::{
        CreateProcessW, CREATE_NEW_CONSOLE, PROCESS_INFORMATION, STARTUPINFOW,
    };

    let system_folder = std::env::var_os("SystemRoot")
        .map(PathBuf::from)
        .unwrap_or_else(|| PathBuf::from(r"C:\Windows"))
        .join("System32");
    let (application, command_line) = console_command(program, &system_folder)?;
    let wide = |text: &OsStr| text.encode_wide().chain(Some(0)).collect::<Vec<u16>>();
    let application = wide(application.as_os_str());
    let mut command_line = wide(OsStr::new(&command_line));
    let cwd = wide(cwd.as_os_str());
    // SAFETY: all-zero is a valid STARTUPINFOW / PROCESS_INFORMATION; every pointer passed lives through the call,
    // the strings are NUL-terminated, and the returned handles are closed once.
    unsafe {
        let mut startup: STARTUPINFOW = std::mem::zeroed();
        startup.cb = std::mem::size_of::<STARTUPINFOW>() as u32;
        let mut info: PROCESS_INFORMATION = std::mem::zeroed();
        let ok = CreateProcessW(
            application.as_ptr(),
            command_line.as_mut_ptr(),
            std::ptr::null(),
            std::ptr::null(),
            0,
            CREATE_NEW_CONSOLE,
            std::ptr::null(),
            cwd.as_ptr(),
            &startup,
            &mut info,
        );
        if ok == 0 {
            return Err(std::io::Error::last_os_error());
        }
        CloseHandle(info.hProcess);
        CloseHandle(info.hThread);
    }
    Ok(())
}

#[cfg(not(windows))]
pub fn open_console(program: &Path, cwd: &Path) -> std::io::Result<()> {
    Command::new(program).current_dir(cwd).spawn().map(|_| ())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn temp_dir(name: &str) -> PathBuf {
        let dir =
            std::env::temp_dir().join(format!("trekky-process-{name}-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&dir).unwrap();
        dir
    }

    #[test]
    fn finds_the_program_in_the_first_absolute_path_folder_preferring_exe() {
        let first = temp_dir("first");
        let second = temp_dir("second");
        std::fs::write(first.join("claude.cmd"), "").unwrap();
        std::fs::write(second.join("claude.exe"), "").unwrap();
        let path = std::env::join_paths([first.clone(), second.clone()]).unwrap();

        let found = find_on_path(
            "claude",
            Some(&path),
            Some(OsStr::new(".COM;.EXE;.BAT;.CMD")),
        );
        assert_eq!(found, Some(first.join("claude.cmd")));

        std::fs::write(first.join("claude.exe"), "").unwrap();
        let found = find_on_path(
            "claude",
            Some(&path),
            Some(OsStr::new(".COM;.EXE;.BAT;.CMD")),
        );
        assert_eq!(found, Some(first.join("claude.exe")));

        let _ = std::fs::remove_dir_all(first);
        let _ = std::fs::remove_dir_all(second);
    }

    #[test]
    fn the_sign_in_console_runs_only_the_program() {
        let system = Path::new(r"C:\Windows\System32");
        assert_eq!(
            console_command(Path::new(r"C:\Users\A B\.local\bin\claude.exe"), system).unwrap(),
            (
                PathBuf::from(r"C:\Users\A B\.local\bin\claude.exe"),
                r#""C:\Users\A B\.local\bin\claude.exe""#.to_owned()
            )
        );
        assert_eq!(
            console_command(Path::new(r"C:\Users\A&B\npm\claude.CMD"), system).unwrap(),
            (
                PathBuf::from(r"C:\Windows\System32\cmd.exe"),
                r#"cmd.exe /d /s /c ""C:\Users\A&B\npm\claude.CMD"""#.to_owned()
            )
        );
        assert!(console_command(Path::new(r"C:\Users\%X%\claude.cmd"), system).is_err());
    }

    #[test]
    fn ignores_relative_folders_other_extensions_and_a_missing_path() {
        let dir = temp_dir("relative");
        std::fs::write(dir.join("claude.ps1"), "").unwrap();
        std::fs::write(dir.join("claude"), "").unwrap();
        let path = std::env::join_paths([PathBuf::from("."), dir.clone()]).unwrap();
        assert_eq!(
            find_on_path("claude", Some(&path), Some(OsStr::new(".PS1;.EXE"))),
            None
        );
        assert_eq!(find_on_path("claude", None, None), None);
        let _ = std::fs::remove_dir_all(dir);
    }
}
