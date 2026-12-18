//! Claude Code's headless output (`--output-format stream-json --verbose --include-partial-messages`) turned into the
//! provider-neutral events. One JSON object per line; lines this parser does not know are skipped, so a new Claude
//! Code release changes at most this file (ADR-0031). Pure: the caller passes the time since the turn started.

use std::time::Duration;

use serde_json::Value;

use super::provider::{AgentEvent, ErrorCode, TurnMetrics, TurnRecord, TurnUsage};

/// The longest tool answer or error message passed on, in characters.
const MAX_TEXT_CHARS: usize = 2_000;

/// How the agent process ended, as the runner saw it.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum Exit {
    /// The process ended by itself; `success` is its exit status, `stderr` the end of what it wrote there.
    Exited { success: bool, stderr: String },
    /// The user stopped the turn.
    Stopped,
}

/// The state of one turn's output.
#[derive(Debug, Default)]
pub struct StreamParser {
    session_id: Option<String>,
    first_text: Option<Duration>,
    tool_calls: u32,
    usage: TurnUsage,
    result: Option<TurnResult>,
    auth_failed: bool,
    /// Some reply text went out already.
    text_sent: bool,
    /// A new text block started after earlier text: its first piece starts a new paragraph.
    paragraph_pending: bool,
}

#[derive(Debug)]
enum TurnResult {
    Success,
    Error(String),
}

impl StreamParser {
    pub fn new() -> StreamParser {
        StreamParser::default()
    }

    /// The events one output line stands for (often none).
    pub fn line(&mut self, line: &str, elapsed: Duration) -> Vec<AgentEvent> {
        let Ok(json) = serde_json::from_str::<Value>(line.trim()) else {
            return Vec::new();
        };
        match json["type"].as_str() {
            Some("system") if json["subtype"] == "init" => self.init(&json),
            Some("stream_event") => self.stream_event(&json["event"], elapsed),
            Some("assistant") => self.assistant(&json),
            Some("user") => tool_results(&json["message"]["content"]),
            Some("result") => self.result(&json, elapsed),
            _ => Vec::new(),
        }
    }

    /// The turn's last event and its record, once the process has ended.
    pub fn finish(self, exit: Exit, elapsed: Duration) -> (AgentEvent, TurnRecord) {
        let metrics = TurnMetrics {
            time_to_first_token_ms: self.first_text.map(millis),
            total_ms: millis(elapsed),
            tool_calls: self.tool_calls,
            usage: self.usage,
        };
        let session_id = self.session_id;
        let failure = match (exit, self.result) {
            // Stop came after the agent had finished: the answer is complete.
            (_, Some(TurnResult::Success)) => None,
            (Exit::Stopped, _) => Some((ErrorCode::Stopped, "Stopped.".to_owned())),
            (_, Some(TurnResult::Error(message)))
                if self.auth_failed || asks_to_log_in(&message) =>
            {
                Some((ErrorCode::NotSignedIn, message))
            }
            (_, Some(TurnResult::Error(message))) => Some((ErrorCode::AgentFailed, message)),
            (Exit::Exited { stderr, .. }, None) if asks_to_log_in(&stderr) => {
                Some((ErrorCode::NotSignedIn, cut(stderr.trim())))
            }
            (Exit::Exited { success, stderr }, None) => {
                let message = match stderr.trim() {
                    "" if success => "The agent ended without an answer.".to_owned(),
                    "" => "The agent stopped with an error.".to_owned(),
                    text => cut(text),
                };
                Some((ErrorCode::AgentFailed, message))
            }
        };
        match failure {
            None => {
                let id = session_id.clone().unwrap_or_default();
                let record = record(session_id, "done", &metrics);
                (
                    AgentEvent::Done {
                        session_id: id,
                        metrics,
                    },
                    record,
                )
            }
            Some((code, message)) => {
                let outcome = serde_json::to_value(code)
                    .ok()
                    .and_then(|value| value.as_str().map(str::to_owned))
                    .unwrap_or_default();
                let record = record(session_id, &outcome, &metrics);
                (
                    AgentEvent::Error {
                        code,
                        message,
                        metrics,
                    },
                    record,
                )
            }
        }
    }

    fn init(&mut self, json: &Value) -> Vec<AgentEvent> {
        match json["session_id"].as_str() {
            Some(id) if self.session_id.is_none() => {
                self.session_id = Some(id.to_owned());
                vec![AgentEvent::Started {
                    session_id: id.to_owned(),
                }]
            }
            _ => Vec::new(),
        }
    }

    fn stream_event(&mut self, event: &Value, elapsed: Duration) -> Vec<AgentEvent> {
        // Text before a tool call and the answer after it are separate blocks; keep them apart.
        if event["type"] == "content_block_start"
            && event["content_block"]["type"] == "text"
            && self.text_sent
        {
            self.paragraph_pending = true;
        }
        if event["type"] != "content_block_delta" || event["delta"]["type"] != "text_delta" {
            return Vec::new();
        }
        match event["delta"]["text"].as_str() {
            Some(text) if !text.is_empty() => vec![self.text(text, elapsed)],
            _ => Vec::new(),
        }
    }

    fn text(&mut self, text: &str, elapsed: Duration) -> AgentEvent {
        self.first_text.get_or_insert(elapsed);
        self.text_sent = true;
        let delta = if std::mem::take(&mut self.paragraph_pending) {
            format!("\n\n{text}")
        } else {
            text.to_owned()
        };
        AgentEvent::Text { delta }
    }

    /// Whole assistant messages: the text already came as deltas, so only tool calls (and a sign-in failure) count.
    fn assistant(&mut self, json: &Value) -> Vec<AgentEvent> {
        if json["error"] == "authentication_failed" {
            self.auth_failed = true;
        }
        let Some(blocks) = json["message"]["content"].as_array() else {
            return Vec::new();
        };
        let calls: Vec<AgentEvent> = blocks
            .iter()
            .filter(|block| block["type"] == "tool_use")
            .map(|block| AgentEvent::ToolCall {
                id: string(&block["id"]),
                name: string(&block["name"]),
                input: block["input"].clone(),
            })
            .collect();
        self.tool_calls += calls.len() as u32;
        calls
    }

    fn result(&mut self, json: &Value, elapsed: Duration) -> Vec<AgentEvent> {
        let usage = &json["usage"];
        self.usage = TurnUsage {
            input_tokens: usage["input_tokens"].as_u64().unwrap_or(0),
            output_tokens: usage["output_tokens"].as_u64().unwrap_or(0),
            cache_read_tokens: usage["cache_read_input_tokens"].as_u64().unwrap_or(0),
            cache_creation_tokens: usage["cache_creation_input_tokens"].as_u64().unwrap_or(0),
            cost_usd: json["total_cost_usd"].as_f64(),
        };
        self.result = Some(if json["is_error"] == true {
            let message = json["result"]
                .as_str()
                .filter(|text| !text.trim().is_empty())
                .map(|text| cut(text.trim()))
                .unwrap_or_else(|| format!("The agent stopped: {}.", string(&json["subtype"])));
            TurnResult::Error(message)
        } else {
            TurnResult::Success
        });
        let mut events = Vec::new();
        // No text came as pieces (partial messages off, or a format change): the answer is in the result.
        if let (Some(TurnResult::Success), false, Some(answer)) =
            (&self.result, self.text_sent, json["result"].as_str())
        {
            if !answer.trim().is_empty() {
                events.push(self.text(answer, elapsed));
            }
        }
        events.extend(
            json["permission_denials"]
                .as_array()
                .into_iter()
                .flatten()
                .filter_map(|denial| denial["tool_name"].as_str())
                .map(|tool_name| AgentEvent::PermissionRequest {
                    tool_name: tool_name.to_owned(),
                }),
        );
        events.push(AgentEvent::Usage {
            usage: self.usage.clone(),
        });
        events
    }
}

fn tool_results(content: &Value) -> Vec<AgentEvent> {
    content
        .as_array()
        .into_iter()
        .flatten()
        .filter(|block| block["type"] == "tool_result")
        .map(|block| AgentEvent::ToolResult {
            id: string(&block["tool_use_id"]),
            is_error: block["is_error"] == true,
            text: cut(&result_text(&block["content"])),
        })
        .collect()
}

/// A tool result's content is a string or a list of blocks; only the text blocks are kept.
fn result_text(content: &Value) -> String {
    match content {
        Value::String(text) => text.clone(),
        Value::Array(blocks) => blocks
            .iter()
            .filter_map(|block| block["text"].as_str())
            .collect::<Vec<_>>()
            .join("\n"),
        _ => String::new(),
    }
}

/// Claude Code tells a signed-out user to run `/login` (or says it is not logged in).
fn asks_to_log_in(text: &str) -> bool {
    let lower = text.to_ascii_lowercase();
    lower.contains("/login") || lower.contains("not logged in")
}

fn record(session_id: Option<String>, outcome: &str, metrics: &TurnMetrics) -> TurnRecord {
    TurnRecord {
        session_id,
        outcome: outcome.to_owned(),
        metrics: metrics.clone(),
    }
}

fn string(value: &Value) -> String {
    value.as_str().unwrap_or_default().to_owned()
}

fn millis(time: Duration) -> u64 {
    u64::try_from(time.as_millis()).unwrap_or(u64::MAX)
}

/// At most [`MAX_TEXT_CHARS`] characters, with an ellipsis when cut.
pub fn cut(text: &str) -> String {
    match text.char_indices().nth(MAX_TEXT_CHARS) {
        Some((end, _)) => format!("{}…", &text[..end]),
        None => text.to_owned(),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    const REPLY: &str = include_str!("fixtures/reply.jsonl");
    const TOOLS: &str = include_str!("fixtures/tool_call.jsonl");
    const SIGNED_OUT: &str = include_str!("fixtures/signed_out.jsonl");

    fn parse(lines: &str) -> (StreamParser, Vec<AgentEvent>) {
        let mut parser = StreamParser::new();
        let events = lines
            .lines()
            .enumerate()
            .flat_map(|(index, line)| parser.line(line, Duration::from_millis(100 * index as u64)))
            .collect();
        (parser, events)
    }

    fn exited() -> Exit {
        Exit::Exited {
            success: true,
            stderr: String::new(),
        }
    }

    #[test]
    fn a_reply_streams_text_then_usage_then_done() {
        let (parser, events) = parse(REPLY);
        assert_eq!(
            events[0],
            AgentEvent::Started {
                session_id: "0d5a2c3e-1b2c-4d5e-8f90-123456789abc".into()
            }
        );
        let text: String = events
            .iter()
            .filter_map(|event| match event {
                AgentEvent::Text { delta } => Some(delta.as_str()),
                _ => None,
            })
            .collect();
        assert_eq!(text, "Hello there, friendly neighbor!");
        let AgentEvent::Usage { usage } = events.last().unwrap() else {
            panic!("usage last, got {events:?}");
        };
        assert_eq!(usage.output_tokens, 15);
        assert_eq!(usage.cache_creation_tokens, 1215);
        assert_eq!(usage.cost_usd, Some(0.0002507));

        let (last, record) = parser.finish(exited(), Duration::from_millis(1549));
        let AgentEvent::Done {
            session_id,
            metrics,
        } = last
        else {
            panic!("done, got {last:?}");
        };
        assert_eq!(session_id, "0d5a2c3e-1b2c-4d5e-8f90-123456789abc");
        // The first text delta is on the fourth line (index 3).
        assert_eq!(metrics.time_to_first_token_ms, Some(300));
        assert_eq!(metrics.total_ms, 1549);
        assert_eq!(metrics.tool_calls, 0);
        assert_eq!(record.outcome, "done");
    }

    #[test]
    fn tool_calls_results_and_denials_become_events() {
        let (parser, events) = parse(TOOLS);
        assert!(events.contains(&AgentEvent::ToolCall {
            id: "toolu_01".into(),
            name: "mcp__trekky__get_work_item".into(),
            input: serde_json::json!({ "key": "TREK-41" }),
        }));
        assert!(events.contains(&AgentEvent::ToolResult {
            id: "toolu_01".into(),
            is_error: false,
            text: "TREK-41 Login fails on Safari (bug, in progress)".into(),
        }));
        assert!(events.contains(&AgentEvent::PermissionRequest {
            tool_name: "Bash".into()
        }));
        let (_, record) = parser.finish(exited(), Duration::from_secs(4));
        assert_eq!(record.metrics.tool_calls, 1);
    }

    #[test]
    fn text_before_and_after_a_tool_call_stays_in_separate_paragraphs() {
        let (_, events) = parse(TOOLS);
        assert_eq!(
            text_of(&events),
            "Let me look that up.\n\nTREK-41 is in progress."
        );
    }

    #[test]
    fn without_text_pieces_the_answer_comes_from_the_result() {
        let mut parser = StreamParser::new();
        let events = parser.line(
            r#"{"type":"result","subtype":"success","is_error":false,"result":"Hi there.","usage":{}}"#,
            Duration::from_millis(900),
        );
        assert_eq!(text_of(&events), "Hi there.");
        let (_, record) = parser.finish(exited(), Duration::from_secs(1));
        assert_eq!(record.metrics.time_to_first_token_ms, Some(900));
    }

    fn text_of(events: &[AgentEvent]) -> String {
        events
            .iter()
            .filter_map(|event| match event {
                AgentEvent::Text { delta } => Some(delta.as_str()),
                _ => None,
            })
            .collect()
    }

    #[test]
    fn a_signed_out_cli_ends_the_turn_with_not_signed_in() {
        let (parser, _) = parse(SIGNED_OUT);
        let (last, record) = parser.finish(
            Exit::Exited {
                success: false,
                stderr: String::new(),
            },
            Duration::from_secs(1),
        );
        assert!(matches!(
            last,
            AgentEvent::Error {
                code: ErrorCode::NotSignedIn,
                ..
            }
        ));
        assert_eq!(record.outcome, "not_signed_in");
    }

    #[test]
    fn a_process_that_ends_without_a_result_is_an_agent_failure_with_its_stderr() {
        let (last, _) = StreamParser::new().finish(
            Exit::Exited {
                success: false,
                stderr: "  boom\n".into(),
            },
            Duration::ZERO,
        );
        assert_eq!(
            last,
            AgentEvent::Error {
                code: ErrorCode::AgentFailed,
                message: "boom".into(),
                metrics: TurnMetrics::default(),
            }
        );
        let (last, _) = StreamParser::new().finish(
            Exit::Exited {
                success: false,
                stderr: "Not logged in · Please run /login".into(),
            },
            Duration::ZERO,
        );
        assert!(matches!(
            last,
            AgentEvent::Error {
                code: ErrorCode::NotSignedIn,
                ..
            }
        ));
    }

    #[test]
    fn a_stopped_turn_ends_with_stopped_unless_the_answer_was_already_complete() {
        let (parser, _) = parse(REPLY);
        let (last, _) = parser.finish(Exit::Stopped, Duration::ZERO);
        assert!(matches!(last, AgentEvent::Done { .. }), "{last:?}");

        let mut parser = StreamParser::new();
        parser.line(REPLY.lines().nth(3).unwrap(), Duration::ZERO);
        let (last, record) = parser.finish(Exit::Stopped, Duration::ZERO);
        assert!(matches!(
            last,
            AgentEvent::Error {
                code: ErrorCode::Stopped,
                ..
            }
        ));
        assert_eq!(record.outcome, "stopped");
    }

    #[test]
    fn unknown_and_broken_lines_are_skipped() {
        let mut parser = StreamParser::new();
        for line in [
            "",
            "not json",
            r#"{"type":"rate_limit_event"}"#,
            r#"{"type":"system","subtype":"hook_started"}"#,
            r#"{"type":"stream_event","event":{"type":"content_block_delta","delta":{"type":"input_json_delta","partial_json":"{"}}}"#,
        ] {
            assert!(parser.line(line, Duration::ZERO).is_empty(), "{line:?}");
        }
    }

    #[test]
    fn long_text_is_cut() {
        let long = "é".repeat(MAX_TEXT_CHARS + 10);
        let short = cut(&long);
        assert_eq!(short.chars().count(), MAX_TEXT_CHARS + 1);
        assert!(short.ends_with('…'));
        assert_eq!(cut("short"), "short");
    }
}
