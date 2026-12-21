//! Trekky Assistant's runner (TREK-63, ADR-0031): the user's own Claude Code, started headless by this shell, with its
//! events streamed to the window. The narrow exception to ADR-0018's "no shell access": the webview can ask for a
//! status, a sign-in terminal, a turn and a stop, never for a program or a flag.

mod claude_code;
mod metrics;
mod process;
mod provider;
mod stream_json;

use std::collections::HashMap;
use std::path::PathBuf;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Arc, Mutex};
use std::time::SystemTime;

use tauri::ipc::Channel;
use tauri::{AppHandle, Manager, State};

use claude_code::{ClaudeCode, Program};
use provider::{
    AgentEvent, AgentProvider, AgentStatus, RunningTurn, SessionId, TurnRecord, TurnRequest,
    TurnSink,
};

type Turns = Arc<Mutex<HashMap<u64, Box<dyn RunningTurn>>>>;

/// Passes one event to whoever started the turn; false when nobody listens any more.
type Deliver = Box<dyn Fn(AgentEvent) -> bool + Send + Sync>;

/// The turns of one window, without Tauri: one turn at a time, each logged when it ends, and stopped when nobody
/// listens to it any more (the page went away), so no agent keeps working unseen.
pub struct Runner {
    provider: Arc<dyn AgentProvider>,
    turns: Turns,
    next_turn: AtomicU64,
    turn_log: PathBuf,
}

impl Runner {
    fn new(provider: Arc<dyn AgentProvider>, turn_log: PathBuf) -> Runner {
        Runner {
            provider,
            turns: Arc::default(),
            next_turn: AtomicU64::new(1),
            turn_log,
        }
    }

    /// Starts a turn; returns its id, or an error code for the page.
    fn start_turn(
        &self,
        prompt: String,
        session_id: Option<String>,
        deliver: Deliver,
    ) -> Result<u64, String> {
        let session_id = match session_id {
            Some(id) => Some(SessionId::parse(&id).ok_or_else(|| "invalid_session".to_owned())?),
            None => None,
        };
        // Held while starting, so a turn that ends at once is removed only after it was added.
        let mut turns = self.turns.lock().map_err(|_| "busy".to_owned())?;
        // One at a time: turns share the files in the assistant folder, and the page shows one.
        if !turns.is_empty() {
            return Err("busy".to_owned());
        }
        let turn_id = self.next_turn.fetch_add(1, Ordering::SeqCst);
        let sink = Arc::new(RunnerSink {
            deliver,
            turn_id,
            turns: Arc::clone(&self.turns),
            turn_log: self.turn_log.clone(),
        });
        let turn = self
            .provider
            .start(TurnRequest { prompt, session_id }, sink)
            .map_err(|error| error.code().to_owned())?;
        turns.insert(turn_id, turn);
        Ok(turn_id)
    }

    fn stop_turn(&self, turn_id: u64) {
        if let Ok(turns) = self.turns.lock() {
            if let Some(turn) = turns.get(&turn_id) {
                turn.stop();
            }
        }
    }

    /// Stops every running turn: the page that started them is gone (reloaded).
    pub fn stop_all(&self) {
        if let Ok(turns) = self.turns.lock() {
            turns.values().for_each(|turn| turn.stop());
        }
    }
}

/// Sends a turn's events on, logs the turn when it ends and forgets it.
struct RunnerSink {
    deliver: Deliver,
    turn_id: u64,
    turns: Turns,
    turn_log: PathBuf,
}

impl TurnSink for RunnerSink {
    fn event(&self, event: AgentEvent) {
        if !(self.deliver)(event) {
            if let Ok(turns) = self.turns.lock() {
                if let Some(turn) = turns.get(&self.turn_id) {
                    turn.stop();
                }
            }
        }
    }

    fn finished(&self, record: TurnRecord) {
        let _ = metrics::append(&self.turn_log, &record, SystemTime::now());
        if let Ok(mut turns) = self.turns.lock() {
            turns.remove(&self.turn_id);
        }
    }
}

/// The runner as Tauri state.
pub type Assistant = Arc<Runner>;

/// The Claude Code provider, with its files in `%LOCALAPPDATA%\app.trekky.desktop\assistant`, connected to the server
/// the user chose. Never fails: the rest of the app must start even if the assistant cannot.
pub fn assistant(app: &AppHandle) -> Assistant {
    let folder = app
        .path()
        .app_local_data_dir()
        .unwrap_or_else(|_| std::env::temp_dir().join("app.trekky.desktop"))
        .join("assistant");
    let handle = app.clone();
    let server = Arc::new(move || {
        crate::settings_path(&handle)
            .ok()
            .and_then(|path| crate::server::load(&path))
    });
    let provider = Arc::new(ClaudeCode::new(program(), folder.clone(), server));
    Arc::new(Runner::new(provider, folder.join(metrics::TURN_LOG)))
}

/// `claude` from `PATH`. Debug builds only: `TREKKY_AGENT_PATH` names a fake agent for desktop e2e runs and manual
/// checks (same pattern as `TREKKY_OPEN_URL_LOG`); release builds ignore it.
fn program() -> Program {
    #[cfg(debug_assertions)]
    if let Some(path) = std::env::var_os("TREKKY_AGENT_PATH") {
        return Program::Fixed(path.into());
    }
    Program::FromPath
}

/// Whether Claude Code is installed and signed in. Runs the CLI twice, so off the main thread.
#[tauri::command]
pub async fn assistant_status(assistant: State<'_, Assistant>) -> Result<AgentStatus, String> {
    let runner = Arc::clone(&assistant);
    tauri::async_runtime::spawn_blocking(move || runner.provider.detect())
        .await
        .map_err(|error| error.to_string())
}

/// Opens a terminal running `claude`, where the user signs in through Anthropic's own flow (ADR-0031).
#[tauri::command]
pub async fn assistant_open_sign_in(assistant: State<'_, Assistant>) -> Result<(), String> {
    let runner = Arc::clone(&assistant);
    tauri::async_runtime::spawn_blocking(move || {
        runner
            .provider
            .open_sign_in()
            .map_err(|error| error.code().to_owned())
    })
    .await
    .map_err(|error| error.to_string())?
}

/// Starts a turn: `prompt` goes to the agent's standard input, `session_id` (a UUID from an earlier `started` event)
/// continues that conversation. Events arrive on `on_event`; returns the turn's id for `assistant_stop_turn`. Starting
/// a process can take a moment, so off the main thread.
#[tauri::command]
pub async fn assistant_start_turn(
    assistant: State<'_, Assistant>,
    prompt: String,
    session_id: Option<String>,
    on_event: Channel<AgentEvent>,
) -> Result<u64, String> {
    let runner = Arc::clone(&assistant);
    let deliver: Deliver = Box::new(move |event| on_event.send(event).is_ok());
    tauri::async_runtime::spawn_blocking(move || runner.start_turn(prompt, session_id, deliver))
        .await
        .map_err(|error| error.to_string())?
}

/// Stops a running turn and everything it started; its last event is an `error` with code `stopped`. Off the main
/// thread: it may wait for a turn that is starting.
#[tauri::command]
pub async fn assistant_stop_turn(
    assistant: State<'_, Assistant>,
    turn_id: u64,
) -> Result<(), String> {
    let runner = Arc::clone(&assistant);
    tauri::async_runtime::spawn_blocking(move || runner.stop_turn(turn_id))
        .await
        .map_err(|error| error.to_string())
}

#[cfg(test)]
mod tests {
    use super::*;
    use provider::{StartError, TurnMetrics};
    use std::sync::atomic::AtomicBool;

    /// A provider whose turns end only when the test says so.
    #[derive(Default)]
    struct FakeProvider {
        sinks: Mutex<Vec<Arc<dyn TurnSink>>>,
        stopped: Arc<AtomicBool>,
    }

    struct FakeTurn(Arc<AtomicBool>);

    impl RunningTurn for FakeTurn {
        fn stop(&self) {
            self.0.store(true, Ordering::SeqCst);
        }
    }

    impl AgentProvider for FakeProvider {
        fn detect(&self) -> AgentStatus {
            AgentStatus::NotInstalled
        }
        fn start(
            &self,
            _request: TurnRequest,
            sink: Arc<dyn TurnSink>,
        ) -> Result<Box<dyn RunningTurn>, StartError> {
            self.sinks.lock().unwrap().push(sink);
            Ok(Box::new(FakeTurn(Arc::clone(&self.stopped))))
        }
        fn open_sign_in(&self) -> Result<(), StartError> {
            Ok(())
        }
    }

    fn runner(name: &str) -> (Arc<FakeProvider>, Runner, PathBuf) {
        let provider = Arc::new(FakeProvider::default());
        let log =
            std::env::temp_dir().join(format!("trekky-runner-{name}-{}.jsonl", std::process::id()));
        let _ = std::fs::remove_file(&log);
        let runner = Runner::new(provider.clone(), log.clone());
        (provider, runner, log)
    }

    fn listening() -> Deliver {
        Box::new(|_| true)
    }

    fn end(provider: &FakeProvider, index: usize) {
        let sink = Arc::clone(&provider.sinks.lock().unwrap()[index]);
        sink.finished(TurnRecord {
            session_id: None,
            outcome: "done".into(),
            metrics: TurnMetrics::default(),
        });
    }

    #[test]
    fn one_turn_runs_at_a_time_and_a_finished_turn_is_logged_and_forgotten() {
        let (provider, runner, log) = runner("one");
        let first = runner.start_turn("Hi".into(), None, listening()).unwrap();
        assert_eq!(
            runner.start_turn("Again".into(), None, listening()),
            Err("busy".to_owned())
        );

        end(&provider, 0);
        let second = runner
            .start_turn("Again".into(), None, listening())
            .unwrap();
        assert_ne!(first, second);
        assert_eq!(std::fs::read_to_string(&log).unwrap().lines().count(), 1);
        let _ = std::fs::remove_file(log);
    }

    #[test]
    fn a_session_id_must_be_a_uuid() {
        let (provider, runner, _) = runner("session");
        assert_eq!(
            runner.start_turn("Hi".into(), Some("--tools default".into()), listening()),
            Err("invalid_session".to_owned())
        );
        assert!(provider.sinks.lock().unwrap().is_empty());
    }

    #[test]
    fn stop_and_stop_all_reach_the_running_turn() {
        let (provider, runner, _) = runner("stop");
        let id = runner.start_turn("Hi".into(), None, listening()).unwrap();
        runner.stop_turn(id + 1);
        assert!(!provider.stopped.load(Ordering::SeqCst));
        runner.stop_turn(id);
        assert!(provider.stopped.swap(false, Ordering::SeqCst));
        runner.stop_all();
        assert!(provider.stopped.load(Ordering::SeqCst));
    }

    #[test]
    fn a_turn_nobody_listens_to_is_stopped() {
        let (provider, runner, _) = runner("gone");
        runner
            .start_turn("Hi".into(), None, Box::new(|_| false))
            .unwrap();
        let sink = Arc::clone(&provider.sinks.lock().unwrap()[0]);
        sink.event(AgentEvent::Text { delta: "a".into() });
        assert!(provider.stopped.load(Ordering::SeqCst));
    }
}
