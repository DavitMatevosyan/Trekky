//! The agent provider interface (ADR-0031): what the assistant needs from an agent, in words that do not depend on the
//! agent. Claude Code is the only provider; another one needs its own ADR and implements this trait.

use serde::Serialize;
use serde_json::Value;

/// Whether the agent can run a turn on this computer.
#[derive(Debug, Clone, PartialEq, Eq, Serialize)]
#[serde(
    tag = "state",
    rename_all = "camelCase",
    rename_all_fields = "camelCase"
)]
pub enum AgentStatus {
    /// Installed and, as far as the agent itself says, signed in.
    Ready { version: String },
    /// Not found on `PATH`, or it does not answer.
    NotInstalled,
    /// Installed, and the agent says no one is signed in.
    NotSignedIn,
}

/// One event of a running turn, in the order the agent produced it. A turn ends with exactly one `done` or `error`.
#[derive(Debug, Clone, PartialEq, Serialize)]
#[serde(
    tag = "kind",
    rename_all = "camelCase",
    rename_all_fields = "camelCase"
)]
pub enum AgentEvent {
    /// The agent's conversation id: pass it back to continue the conversation.
    Started { session_id: String },
    /// A piece of the reply text.
    Text { delta: String },
    /// The agent calls a tool.
    ToolCall {
        id: String,
        name: String,
        input: Value,
    },
    /// A tool's answer; long answers are cut.
    ToolResult {
        id: String,
        is_error: bool,
        text: String,
    },
    /// The agent wanted a tool it is not allowed to use without asking; the turn went on without it.
    PermissionRequest { tool_name: String },
    /// Tokens and cost of the turn so far, as the agent reports them.
    Usage { usage: TurnUsage },
    /// The turn finished.
    Done {
        session_id: String,
        metrics: TurnMetrics,
    },
    /// The turn ended without an answer.
    Error {
        code: ErrorCode,
        message: String,
        metrics: TurnMetrics,
    },
}

/// Why a turn ended without an answer; the web app turns the code into words.
#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum ErrorCode {
    /// The agent says no one is signed in.
    NotSignedIn,
    /// The agent stopped with an error, or without a result.
    AgentFailed,
    /// The user stopped the turn.
    Stopped,
}

/// Tokens and cost as the agent reports them; cost is the API-price equivalent (ADR-0042), not a bill.
#[derive(Debug, Clone, Default, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct TurnUsage {
    pub input_tokens: u64,
    pub output_tokens: u64,
    pub cache_read_tokens: u64,
    pub cache_creation_tokens: u64,
    pub cost_usd: Option<f64>,
}

/// What a turn took, for the chat and for the evals (TREK-67).
#[derive(Debug, Clone, Default, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct TurnMetrics {
    /// From start to the first piece of reply text; none if no text came.
    pub time_to_first_token_ms: Option<u64>,
    pub total_ms: u64,
    pub tool_calls: u32,
    pub usage: TurnUsage,
}

/// What the user asked, the conversation to continue (if any), and the Trekky token the turn's tools act with.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct TurnRequest {
    pub prompt: String,
    pub session_id: Option<SessionId>,
    pub trekky_token: TrekkyToken,
}

/// A conversation id the agent gave out earlier: a UUID, checked before it goes on the agent's command line.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct SessionId(String);

impl SessionId {
    /// Accepts only the 8-4-4-4-12 hexadecimal form, so nothing else from the page reaches a command line.
    pub fn parse(value: &str) -> Option<SessionId> {
        let groups: Vec<&str> = value.split('-').collect();
        let lengths = [8, 4, 4, 4, 12];
        let valid = groups.len() == lengths.len()
            && groups.iter().zip(lengths).all(|(group, length)| {
                group.len() == length && group.bytes().all(|b| b.is_ascii_hexdigit())
            });
        valid.then(|| SessionId(value.to_ascii_lowercase()))
    }

    pub fn as_str(&self) -> &str {
        &self.0
    }
}

/// The signed-in user's assistant token for one turn (TREK-64, ADR-0045): a JWT the web app got by token exchange,
/// short-lived and limited to reading and editing work. It goes only into the MCP config file for the turn, never on
/// a command line, into the environment or into a log; `Debug` hides it.
#[derive(Clone, PartialEq, Eq)]
pub struct TrekkyToken(String);

impl TrekkyToken {
    /// The longest token accepted, in bytes; Trekky's access tokens are about 1 KB.
    pub const MAX_LEN: usize = 8 * 1024;

    /// Accepts only a JWT's shape: three non-empty base64url parts joined by dots, so nothing else from the page
    /// reaches the config file.
    pub fn parse(value: &str) -> Option<TrekkyToken> {
        let parts: Vec<&str> = value.split('.').collect();
        let valid = value.len() <= Self::MAX_LEN
            && parts.len() == 3
            && parts.iter().all(|part| {
                !part.is_empty()
                    && part
                        .bytes()
                        .all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_')
            });
        valid.then(|| TrekkyToken(value.to_owned()))
    }

    pub fn as_str(&self) -> &str {
        &self.0
    }
}

impl std::fmt::Debug for TrekkyToken {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str("TrekkyToken(..)")
    }
}

/// Where a turn's events go: to the window, and once at the end to the turn log.
pub trait TurnSink: Send + Sync {
    fn event(&self, event: AgentEvent);
    /// Called once, right before the last event (`done` or `error`): whoever hears that event may start the next
    /// turn at once.
    fn finished(&self, record: TurnRecord);
}

/// How a turn ended, kept per turn (no prompt or reply text).
#[derive(Debug, Clone, PartialEq, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct TurnRecord {
    pub session_id: Option<String>,
    /// `done`, or the error code.
    pub outcome: String,
    pub metrics: TurnMetrics,
}

/// A turn that is running; `stop` ends it and everything it started.
pub trait RunningTurn: Send + Sync {
    fn stop(&self);
}

/// An agent that runs turns.
pub trait AgentProvider: Send + Sync {
    fn detect(&self) -> AgentStatus;
    /// Starts a turn; events go to `sink` from another thread. Fails only if the agent could not start at all.
    fn start(
        &self,
        request: TurnRequest,
        sink: std::sync::Arc<dyn TurnSink>,
    ) -> Result<Box<dyn RunningTurn>, StartError>;
    /// Lets the user sign in to the agent through the agent's own flow.
    fn open_sign_in(&self) -> Result<(), StartError>;
    /// The app is closing and its turns are stopped: remove whatever a turn left behind, such as its token.
    fn shut_down(&self) {}
}

/// Why a turn or the sign-in could not start.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum StartError {
    NotInstalled,
    /// No server chosen yet, so there is no Trekky to connect the tools to.
    NoServer,
    /// The prompt is empty or too long.
    InvalidPrompt,
    Io(String),
}

impl StartError {
    pub fn code(&self) -> &'static str {
        match self {
            StartError::NotInstalled => "not_installed",
            StartError::NoServer => "no_server",
            StartError::InvalidPrompt => "invalid_prompt",
            StartError::Io(_) => "start_failed",
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn session_id_accepts_only_a_uuid() {
        let id = SessionId::parse("0D5A2C3E-1b2c-4d5e-8f90-123456789abc").expect("a UUID");
        assert_eq!(id.as_str(), "0d5a2c3e-1b2c-4d5e-8f90-123456789abc");
        for bad in [
            "",
            "--model opus",
            "0d5a2c3e-1b2c-4d5e-8f90-123456789abc --tools default",
            "0d5a2c3e1b2c4d5e8f90123456789abc",
            "0d5a2c3e-1b2c-4d5e-8f90-123456789ab",
            "0d5a2c3g-1b2c-4d5e-8f90-123456789abc",
        ] {
            assert_eq!(SessionId::parse(bad), None, "{bad:?}");
        }
    }

    #[test]
    fn trekky_token_accepts_only_a_jwt_and_never_shows_it() {
        let token =
            TrekkyToken::parse("eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiIxIn0.c2ln-_x").expect("a JWT");
        assert_eq!(
            token.as_str(),
            "eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiIxIn0.c2ln-_x"
        );
        assert_eq!(format!("{token:?}"), "TrekkyToken(..)");
        let long = format!("a.b.{}", "c".repeat(TrekkyToken::MAX_LEN));
        for bad in [
            "",
            "a.b",
            "a..c",
            "a.b.c.d",
            "a.b.c\"\r\n",
            "a.b.c d",
            "a.b.c=",
            long.as_str(),
        ] {
            assert_eq!(TrekkyToken::parse(bad), None, "{bad:?}");
        }
    }

    #[test]
    fn events_serialize_with_a_kind_and_camel_case_fields() {
        let event = AgentEvent::ToolResult {
            id: "toolu_1".into(),
            is_error: false,
            text: "ok".into(),
        };
        assert_eq!(
            serde_json::to_value(event).unwrap(),
            serde_json::json!({ "kind": "toolResult", "id": "toolu_1", "isError": false, "text": "ok" })
        );
        let error = AgentEvent::Error {
            code: ErrorCode::NotSignedIn,
            message: "m".into(),
            metrics: TurnMetrics::default(),
        };
        assert_eq!(
            serde_json::to_value(error).unwrap()["code"],
            "not_signed_in"
        );
        assert_eq!(
            serde_json::to_value(AgentStatus::NotSignedIn).unwrap(),
            serde_json::json!({ "state": "notSignedIn" })
        );
    }
}
