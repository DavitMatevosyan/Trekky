//! The Claude Code provider (ADR-0031): the user's own, unmodified `claude` from `PATH`, headless, with flags fixed
//! here. The prompt goes over standard input; the only value from the page that reaches the command line is a session
//! id that passed [`SessionId::parse`]. Trekky learns "installed" and "signed in" from the CLI's own answers, never
//! from Claude's credential files.

use std::ffi::OsString;
use std::io::{BufRead, BufReader};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::Arc;
use std::thread;
use std::time::{Duration, Instant};

use super::process::{self, ProcessGroup};
use super::provider::{
    AgentProvider, AgentStatus, RunningTurn, SessionId, StartError, TrekkyToken, TurnRequest,
    TurnSink,
};
use super::stream_json::{Exit, StreamParser};

/// The program's name on `PATH`.
const PROGRAM: &str = "claude";

/// The Trekky MCP server's name in the agent's config; its tools are `mcp__trekky__<tool>`.
const MCP_SERVER: &str = "trekky";

/// Trekky Assistant's instructions, written to the assistant folder before each turn.
const SYSTEM_PROMPT: &str = include_str!("system_prompt.md");

/// The longest prompt accepted, in characters.
pub const MAX_PROMPT_CHARS: usize = 32_000;

/// How long `--version` and `auth status` may take.
const DETECT_TIMEOUT: Duration = Duration::from_secs(20);

/// The end of the agent's error output kept for an error message, in bytes.
const STDERR_TAIL: usize = 4 * 1024;

/// Where the program comes from.
#[derive(Debug, Clone)]
pub enum Program {
    /// `claude` from Trekky's `PATH`, looked up on every use. That `PATH` is the one Trekky started with (ADR-0031:
    /// the environment is passed on unchanged), so a fresh install shows up after Trekky restarts.
    FromPath,
    /// A fixed file: tests, and the desktop e2e's fake agent in debug builds.
    Fixed(PathBuf),
}

/// The current server's origin, if one is chosen; read before each turn.
pub type ServerOrigin = Arc<dyn Fn() -> Option<String> + Send + Sync>;

pub struct ClaudeCode {
    program: Program,
    /// The assistant's own folder in app data: `workspace/` (the agent's working folder), `mcp.json` (only while a
    /// turn runs: it holds the turn's Trekky token), `system-prompt.md` and the turn log.
    folder: PathBuf,
    server: ServerOrigin,
}

impl ClaudeCode {
    pub fn new(program: Program, folder: PathBuf, server: ServerOrigin) -> ClaudeCode {
        // A config left by a turn that never finished (the app was killed) still holds that turn's token.
        remove_mcp_config(&folder.join(MCP_CONFIG));
        ClaudeCode {
            program,
            folder,
            server,
        }
    }

    fn program(&self) -> Option<PathBuf> {
        match &self.program {
            Program::FromPath => process::find_on_path(
                PROGRAM,
                std::env::var_os("PATH").as_deref(),
                std::env::var_os("PATHEXT").as_deref(),
            ),
            Program::Fixed(path) => path.is_file().then(|| path.clone()),
        }
    }

    /// A neutral, empty working folder: no project's `CLAUDE.md`, settings or hooks are near it.
    fn workspace(&self) -> Result<PathBuf, StartError> {
        let workspace = self.folder.join("workspace");
        std::fs::create_dir_all(&workspace).map_err(|error| StartError::Io(error.to_string()))?;
        Ok(workspace)
    }

    /// Writes the files the fixed flags point at: the Trekky MCP server of the chosen server with the turn's token,
    /// and the instructions.
    fn prepare(&self, server: &str, token: &TrekkyToken) -> Result<TurnFiles, StartError> {
        let workspace = self.workspace()?;
        let files = TurnFiles {
            workspace,
            mcp_config: self.folder.join(MCP_CONFIG),
            system_prompt: self.folder.join("system-prompt.md"),
        };
        let write = |path: &Path, contents: &str| {
            std::fs::write(path, contents).map_err(|error| StartError::Io(error.to_string()))
        };
        write(&files.system_prompt, SYSTEM_PROMPT)?;
        // Last, so a failed write above never leaves the token on disk.
        if let Err(error) = write(&files.mcp_config, &mcp_config(server, token)) {
            remove_mcp_config(&files.mcp_config);
            return Err(error);
        }
        Ok(files)
    }
}

/// The files a turn uses.
pub struct TurnFiles {
    pub workspace: PathBuf,
    pub mcp_config: PathBuf,
    pub system_prompt: PathBuf,
}

/// The MCP config's file name in the assistant folder.
const MCP_CONFIG: &str = "mcp.json";

/// The MCP config: only the Trekky MCP server of the server the app is connected to (ADR-0039: `/mcp` on its origin),
/// called with the turn's Trekky token as a bearer header (ADR-0045). The token is in this file, in the user's local
/// app data, for the turn only: never on a command line (other processes can read those) or in the environment
/// (ADR-0031 passes it on unchanged).
pub fn mcp_config(server_origin: &str, token: &TrekkyToken) -> String {
    serde_json::json!({
        "mcpServers": {
            MCP_SERVER: {
                "type": "http",
                "url": format!("{server_origin}/mcp"),
                "headers": { "Authorization": format!("Bearer {}", token.as_str()) }
            }
        }
    })
    .to_string()
}

/// Removes the MCP config and the token in it, once the turn that needed it is over.
fn remove_mcp_config(path: &Path) {
    let _ = std::fs::remove_file(path);
}

/// Every flag of a turn, fixed here (ADR-0031):
/// - headless, prompt on standard input, streaming JSON events with partial text;
/// - only the Trekky MCP server (`--strict-mcp-config`), no built-in tools (`--tools ""`), and the Trekky tools
///   allowed without a prompt (writes wait for a confirm card in the chat, TREK-65);
/// - only the user's own settings, not a project's or local ones;
/// - Trekky Assistant's instructions in place of the default system prompt;
/// - the conversation to continue, if any.
pub fn turn_args(files: &TurnFiles, session: Option<&SessionId>) -> Vec<OsString> {
    let mut args: Vec<OsString> = [
        "-p",
        "--input-format",
        "text",
        "--output-format",
        "stream-json",
        "--verbose",
        "--include-partial-messages",
        "--strict-mcp-config",
        "--mcp-config",
    ]
    .iter()
    .map(OsString::from)
    .collect();
    args.push(files.mcp_config.clone().into_os_string());
    for arg in [
        "--tools",
        "",
        "--allowedTools",
        &format!("mcp__{MCP_SERVER}"),
        "--setting-sources",
        "user",
        "--system-prompt-file",
    ] {
        args.push(OsString::from(arg));
    }
    args.push(files.system_prompt.clone().into_os_string());
    if let Some(session) = session {
        args.push(OsString::from("--resume"));
        args.push(OsString::from(session.as_str()));
    }
    args
}

/// Reads only `loggedIn` from `claude auth status --json`; everything else in it (account, organization) is dropped.
pub fn logged_in(auth_status: &str) -> Option<bool> {
    serde_json::from_str::<serde_json::Value>(auth_status.trim())
        .ok()?
        .get("loggedIn")?
        .as_bool()
}

impl AgentProvider for ClaudeCode {
    /// A turn's reader thread removes its config when the agent exits, but closing the app ends that thread first.
    fn shut_down(&self) {
        remove_mcp_config(&self.folder.join(MCP_CONFIG));
    }

    fn detect(&self) -> AgentStatus {
        let Some(program) = self.program() else {
            return AgentStatus::NotInstalled;
        };
        let Ok(workspace) = self.workspace() else {
            return AgentStatus::NotInstalled;
        };
        let version = match process::output(&program, &["--version"], &workspace, DETECT_TIMEOUT) {
            Some((true, text)) => text.lines().next().unwrap_or_default().trim().to_owned(),
            _ => return AgentStatus::NotInstalled,
        };
        // Anything but a clear "no" counts as ready: API-key and cloud-provider users may not be "logged in" in the
        // CLI's sense. A turn that then fails to sign in ends with `not_signed_in`.
        match process::output(
            &program,
            &["auth", "status", "--json"],
            &workspace,
            DETECT_TIMEOUT,
        )
        .and_then(|(_, text)| logged_in(&text))
        {
            Some(false) => AgentStatus::NotSignedIn,
            _ => AgentStatus::Ready { version },
        }
    }

    fn start(
        &self,
        request: TurnRequest,
        sink: Arc<dyn TurnSink>,
    ) -> Result<Box<dyn RunningTurn>, StartError> {
        let prompt = request.prompt.trim();
        if prompt.is_empty() || prompt.chars().count() > MAX_PROMPT_CHARS {
            return Err(StartError::InvalidPrompt);
        }
        let program = self.program().ok_or(StartError::NotInstalled)?;
        let server = (self.server)().ok_or(StartError::NoServer)?;
        let files = self.prepare(&server, &request.trekky_token)?;
        let args = turn_args(&files, request.session_id.as_ref());
        let mcp_config = files.mcp_config.clone();
        let started = match process::start(&program, &args, &files.workspace, prompt.to_owned()) {
            Ok(started) => started,
            Err(error) => {
                remove_mcp_config(&mcp_config);
                return Err(StartError::Io(error.to_string()));
            }
        };
        let turn = ClaudeTurn {
            group: Arc::new(started.group),
            stopped: Arc::new(AtomicBool::new(false)),
        };
        let group = Arc::clone(&turn.group);
        let stopped = Arc::clone(&turn.stopped);
        let mut child = started.child;
        // When the program ends, whatever it left running ends too: a leftover process (a hook's, a helper) holding
        // the output pipes would otherwise keep the turn open. What is already in the pipes stays readable.
        let waiter = thread::spawn(move || {
            let status = child.wait();
            group.terminate();
            status.map(|status| status.success()).unwrap_or(false)
        });
        let stderr = process::read_tail(started.stderr, STDERR_TAIL);
        let stdout = started.stdout;
        let began = Instant::now();
        thread::spawn(move || {
            let mut parser = StreamParser::new();
            let mut reader = BufReader::new(stdout);
            let mut line = Vec::new();
            // Byte lines, read lossily: a stray invalid byte must not stop the reading (the agent would block on a
            // full pipe).
            while matches!(reader.read_until(b'\n', &mut line), Ok(read) if read > 0) {
                for event in parser.line(&String::from_utf8_lossy(&line), began.elapsed()) {
                    sink.event(event);
                }
                line.clear();
            }
            let success = waiter.join().unwrap_or(false);
            // Before the turn is finished, so the next turn's config is never the one removed.
            remove_mcp_config(&mcp_config);
            let stderr = stderr.join().unwrap_or_default();
            let exit = if stopped.load(Ordering::SeqCst) {
                Exit::Stopped
            } else {
                Exit::Exited { success, stderr }
            };
            let (last, record) = parser.finish(exit, began.elapsed());
            // Finished first: the turn is over before the page hears so and starts the next one.
            sink.finished(record);
            sink.event(last);
        });
        Ok(Box::new(turn))
    }

    fn open_sign_in(&self) -> Result<(), StartError> {
        let program = self.program().ok_or(StartError::NotInstalled)?;
        let workspace = self.workspace()?;
        process::open_console(&program, &workspace)
            .map_err(|error| StartError::Io(error.to_string()))
    }
}

struct ClaudeTurn {
    group: Arc<ProcessGroup>,
    stopped: Arc<AtomicBool>,
}

impl RunningTurn for ClaudeTurn {
    fn stop(&self) {
        self.stopped.store(true, Ordering::SeqCst);
        self.group.terminate();
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::assistant::provider::{AgentEvent, ErrorCode, TurnRecord};
    use std::sync::{Condvar, Mutex};

    const SESSION: &str = "0d5a2c3e-1b2c-4d5e-8f90-123456789abc";

    /// A token's shape; the agent never checks it.
    const TOKEN: &str = "eyJhbGciOiJSUzI1NiJ9.eyJ2aWEiOiJhc3Npc3RhbnQifQ.c2lnbmF0dXJl";

    fn token() -> TrekkyToken {
        TrekkyToken::parse(TOKEN).unwrap()
    }

    fn files() -> TurnFiles {
        TurnFiles {
            workspace: PathBuf::from(r"C:\data\assistant\workspace"),
            mcp_config: PathBuf::from(r"C:\data\assistant\mcp.json"),
            system_prompt: PathBuf::from(r"C:\data\assistant\system-prompt.md"),
        }
    }

    fn strings(args: &[OsString]) -> Vec<String> {
        args.iter()
            .map(|arg| arg.to_string_lossy().into_owned())
            .collect()
    }

    #[test]
    fn a_turn_runs_headless_with_only_the_trekky_tools_and_the_user_settings() {
        let args = strings(&turn_args(&files(), None));
        assert_eq!(
            args,
            [
                "-p",
                "--input-format",
                "text",
                "--output-format",
                "stream-json",
                "--verbose",
                "--include-partial-messages",
                "--strict-mcp-config",
                "--mcp-config",
                r"C:\data\assistant\mcp.json",
                "--tools",
                "",
                "--allowedTools",
                "mcp__trekky",
                "--setting-sources",
                "user",
                "--system-prompt-file",
                r"C:\data\assistant\system-prompt.md",
            ]
        );
    }

    #[test]
    fn resuming_adds_only_the_checked_session_id() {
        let session = SessionId::parse(SESSION).unwrap();
        let args = strings(&turn_args(&files(), Some(&session)));
        assert_eq!(args[args.len() - 2..], ["--resume", SESSION]);
    }

    #[test]
    fn the_mcp_config_names_only_the_servers_mcp_endpoint_with_the_turns_token() {
        let config: serde_json::Value =
            serde_json::from_str(&mcp_config("https://trekky.example.com", &token())).unwrap();
        assert_eq!(
            config,
            serde_json::json!({ "mcpServers": { "trekky": {
                "type": "http",
                "url": "https://trekky.example.com/mcp",
                "headers": { "Authorization": format!("Bearer {TOKEN}") }
            } } })
        );
    }

    #[test]
    fn auth_status_is_read_for_logged_in_only() {
        assert_eq!(
            logged_in(r#"{"loggedIn":false,"email":"someone@example.com"}"#),
            Some(false)
        );
        assert_eq!(logged_in(r#"{"loggedIn":true}"#), Some(true));
        assert_eq!(logged_in("Logged in as someone"), None);
        assert_eq!(logged_in(r#"{"loggedIn":"yes"}"#), None);
    }

    /// Collects a turn's events and waits for its end.
    #[derive(Default)]
    struct Collect {
        events: Mutex<Vec<AgentEvent>>,
        record: Mutex<Option<TurnRecord>>,
        ended: Condvar,
    }

    impl TurnSink for Collect {
        fn event(&self, event: AgentEvent) {
            let last = matches!(event, AgentEvent::Done { .. } | AgentEvent::Error { .. });
            self.events.lock().unwrap().push(event);
            if last {
                // Taken so a waiter cannot miss the notification between its check and its wait.
                let _record = self.record.lock().unwrap();
                self.ended.notify_all();
            }
        }
        fn finished(&self, record: TurnRecord) {
            *self.record.lock().unwrap() = Some(record);
        }
    }

    impl Collect {
        /// Waits for the turn's record and its last event.
        fn wait(&self, timeout: Duration) -> Option<TurnRecord> {
            let record = self.record.lock().unwrap();
            let (record, _) = self
                .ended
                .wait_timeout_while(record, timeout, |record| {
                    let ended = matches!(
                        self.events.lock().unwrap().last(),
                        Some(AgentEvent::Done { .. } | AgentEvent::Error { .. })
                    );
                    record.is_none() || !ended
                })
                .unwrap();
            record.clone()
        }
    }

    /// A folder with a fake agent (`claude.cmd`) for one test, removed when dropped.
    struct Fake {
        dir: PathBuf,
    }

    impl Fake {
        fn new(name: &str, script: &[&str]) -> Fake {
            let dir = std::env::temp_dir()
                .join(format!("trekky-fake-agent-{name}-{}", std::process::id()));
            let _ = std::fs::remove_dir_all(&dir);
            std::fs::create_dir_all(&dir).unwrap();
            std::fs::write(dir.join("claude.cmd"), script.join("\r\n") + "\r\n").unwrap();
            Fake { dir }
        }

        fn provider(&self, server: Option<&str>) -> ClaudeCode {
            let server = server.map(str::to_owned);
            ClaudeCode::new(
                Program::Fixed(self.dir.join("claude.cmd")),
                self.dir.join("assistant"),
                Arc::new(move || server.clone()),
            )
        }

        fn read(&self, file: &str) -> String {
            std::fs::read_to_string(self.dir.join(file)).unwrap_or_default()
        }
    }

    impl Drop for Fake {
        fn drop(&mut self) {
            let _ = std::fs::remove_dir_all(&self.dir);
        }
    }

    fn request(prompt: &str, session: Option<&str>) -> TurnRequest {
        TurnRequest {
            prompt: prompt.to_owned(),
            session_id: session.and_then(SessionId::parse),
            trekky_token: token(),
        }
    }

    #[test]
    fn a_fake_agent_gets_the_prompt_on_stdin_and_its_output_streams_as_events() {
        let fake = Fake::new(
            "reply",
            &[
                "@echo off",
                r#"echo %*> "%~dp0args.txt""#,
                r#"copy /y "%~dp0assistant\mcp.json" "%~dp0seen-mcp.json" >nul"#,
                r#"findstr "^" > "%~dp0stdin.txt""#,
                r#"type "%~dp0reply.jsonl""#,
            ],
        );
        std::fs::write(
            fake.dir.join("reply.jsonl"),
            include_str!("fixtures/reply.jsonl"),
        )
        .unwrap();
        let sink = Arc::new(Collect::default());

        fake.provider(Some("https://trekky.example.com"))
            .start(
                request("Create a bug & say \"hi\"", Some(SESSION)),
                sink.clone(),
            )
            .expect("starts");
        let record = sink.wait(Duration::from_secs(20)).expect("the turn ends");

        assert_eq!(record.outcome, "done");
        assert_eq!(record.session_id.as_deref(), Some(SESSION));
        let events = sink.events.lock().unwrap();
        assert!(matches!(events.first(), Some(AgentEvent::Started { .. })));
        assert!(matches!(events.last(), Some(AgentEvent::Done { .. })));
        assert!(fake.read("stdin.txt").contains("Create a bug & say \"hi\""));
        let args = fake.read("args.txt");
        assert!(args.contains(&format!("--resume {SESSION}")), "{args}");
        // The empty tool list survives a .cmd shim (an npm install) as an empty argument.
        assert!(
            args.contains(r#"--tools "" --allowedTools mcp__trekky"#),
            "{args}"
        );
        assert!(!args.contains("Create a bug"), "{args}");
        // The token reaches the agent only through the config file, which is gone once the turn ends.
        assert!(!args.contains(TOKEN), "{args}");
        let seen = fake.read("seen-mcp.json");
        assert!(seen.contains("https://trekky.example.com/mcp"), "{seen}");
        assert!(seen.contains(&format!("Bearer {TOKEN}")), "{seen}");
        assert!(!fake.dir.join("assistant").join("mcp.json").exists());
        assert!(fake.dir.join("assistant").join("workspace").is_dir());
    }

    #[test]
    fn stop_ends_the_agent_and_everything_it_started() {
        // cmd.exe starts ping, which keeps the output open for 30 s unless the whole tree is ended.
        let fake = Fake::new("hang", &["@ping -n 30 127.0.0.1"]);
        let sink = Arc::new(Collect::default());
        let turn = fake
            .provider(Some("https://trekky.example.com"))
            .start(request("Wait", None), sink.clone())
            .expect("starts");
        thread::sleep(Duration::from_millis(500));
        let stopping = Instant::now();
        turn.stop();
        let record = sink.wait(Duration::from_secs(10)).expect("the turn ends");
        assert!(
            stopping.elapsed() < Duration::from_secs(5),
            "took {:?}",
            stopping.elapsed()
        );
        assert_eq!(record.outcome, "stopped");
        assert!(!fake.dir.join("assistant").join("mcp.json").exists());
    }

    #[test]
    fn a_config_left_by_a_killed_app_is_removed_on_start() {
        let fake = Fake::new("leftover", &["@exit /b 0"]);
        let config = fake.dir.join("assistant").join("mcp.json");
        std::fs::create_dir_all(config.parent().unwrap()).unwrap();
        std::fs::write(&config, mcp_config("https://trekky.example.com", &token())).unwrap();

        fake.provider(Some("https://trekky.example.com"));

        assert!(!config.exists());
    }

    #[test]
    fn closing_the_app_removes_the_config_of_a_turn_still_running() {
        let fake = Fake::new("closing", &["@exit /b 0"]);
        let provider = fake.provider(Some("https://trekky.example.com"));
        let config = fake.dir.join("assistant").join("mcp.json");
        std::fs::create_dir_all(config.parent().unwrap()).unwrap();
        std::fs::write(&config, mcp_config("https://trekky.example.com", &token())).unwrap();

        provider.shut_down();

        assert!(!config.exists());
    }

    #[test]
    fn an_agent_that_fails_without_a_result_ends_with_its_error_output() {
        let fake = Fake::new("fail", &["@echo boom 1>&2", "@exit /b 3"]);
        let sink = Arc::new(Collect::default());
        fake.provider(Some("https://trekky.example.com"))
            .start(request("Hi", None), sink.clone())
            .expect("starts");
        sink.wait(Duration::from_secs(20)).expect("the turn ends");
        let events = sink.events.lock().unwrap();
        let Some(AgentEvent::Error { code, message, .. }) = events.last() else {
            panic!("an error, got {events:?}");
        };
        assert_eq!(*code, ErrorCode::AgentFailed);
        assert_eq!(message, "boom");
    }

    #[test]
    fn a_turn_needs_a_prompt_a_program_and_a_server() {
        let fake = Fake::new("refuse", &["@exit /b 0"]);
        let sink: Arc<dyn TurnSink> = Arc::new(Collect::default());
        let provider = fake.provider(Some("https://trekky.example.com"));
        assert_eq!(
            provider.start(request("   ", None), sink.clone()).err(),
            Some(StartError::InvalidPrompt)
        );
        let long = "x".repeat(MAX_PROMPT_CHARS + 1);
        assert_eq!(
            provider.start(request(&long, None), sink.clone()).err(),
            Some(StartError::InvalidPrompt)
        );
        assert_eq!(
            fake.provider(None)
                .start(request("Hi", None), sink.clone())
                .err(),
            Some(StartError::NoServer)
        );
        let missing = ClaudeCode::new(
            Program::Fixed(fake.dir.join("missing.cmd")),
            fake.dir.join("assistant"),
            Arc::new(|| Some("https://trekky.example.com".to_owned())),
        );
        assert_eq!(
            missing.start(request("Hi", None), sink).err(),
            Some(StartError::NotInstalled)
        );
        assert_eq!(missing.detect(), AgentStatus::NotInstalled);
    }

    fn detecting(name: &str, auth_output: &str) -> AgentStatus {
        let auth = format!("echo {auth_output}");
        let fake = Fake::new(
            name,
            &[
                "@echo off",
                r#"if "%1"=="--version" goto version"#,
                r#"if "%1"=="auth" goto auth"#,
                "exit /b 2",
                ":version",
                "echo 2.1.352 (Claude Code)",
                "exit /b 0",
                ":auth",
                &auth,
                "exit /b 1",
            ],
        );
        fake.provider(None).detect()
    }

    #[test]
    fn detect_reads_the_version_and_whether_the_cli_says_it_is_signed_in() {
        assert_eq!(
            detecting(
                "signed-out",
                r#"{"loggedIn":false,"email":"someone@example.com"}"#
            ),
            AgentStatus::NotSignedIn
        );
        assert_eq!(
            detecting("signed-in", r#"{"loggedIn":true}"#),
            AgentStatus::Ready {
                version: "2.1.352 (Claude Code)".into()
            }
        );
        // An answer it cannot read (an older CLI, an API-key setup) does not block the user.
        assert_eq!(
            detecting("unknown", "Unknown command"),
            AgentStatus::Ready {
                version: "2.1.352 (Claude Code)".into()
            }
        );
    }
}
