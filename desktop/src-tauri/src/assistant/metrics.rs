//! The turn log: one JSON line per finished turn with how it ended, its timings, tool calls, tokens and cost, for the
//! evals (TREK-67) and spend per story (ADR-0042). No prompt or reply text is kept here.

use std::fs::OpenOptions;
use std::io::Write;
use std::path::Path;
use std::time::{SystemTime, UNIX_EPOCH};

use serde::Serialize;

use super::provider::TurnRecord;

/// The log's file name in the assistant folder.
pub const TURN_LOG: &str = "turns.jsonl";

#[derive(Serialize)]
#[serde(rename_all = "camelCase")]
struct Line<'a> {
    /// When the turn ended, in milliseconds since 1970 (UTC).
    ended_at_ms: u128,
    #[serde(flatten)]
    record: &'a TurnRecord,
}

/// Appends one turn to the log. A failed write loses only that line.
pub fn append(log: &Path, record: &TurnRecord, ended_at: SystemTime) -> std::io::Result<()> {
    let line = Line {
        ended_at_ms: ended_at
            .duration_since(UNIX_EPOCH)
            .map(|time| time.as_millis())
            .unwrap_or(0),
        record,
    };
    let mut text = serde_json::to_string(&line).map_err(std::io::Error::other)?;
    text.push('\n');
    if let Some(folder) = log.parent() {
        std::fs::create_dir_all(folder)?;
    }
    OpenOptions::new()
        .create(true)
        .append(true)
        .open(log)?
        .write_all(text.as_bytes())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::assistant::provider::{TurnMetrics, TurnUsage};
    use std::time::Duration;

    #[test]
    fn each_turn_is_one_json_line_with_its_metrics() {
        let dir = std::env::temp_dir().join(format!("trekky-turn-log-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        let log = dir.join(TURN_LOG);
        let record = TurnRecord {
            session_id: Some("0d5a2c3e-1b2c-4d5e-8f90-123456789abc".into()),
            outcome: "done".into(),
            metrics: TurnMetrics {
                time_to_first_token_ms: Some(800),
                total_ms: 1549,
                tool_calls: 2,
                usage: TurnUsage {
                    input_tokens: 2,
                    output_tokens: 15,
                    cache_read_tokens: 0,
                    cache_creation_tokens: 1215,
                    cost_usd: Some(0.0002507),
                },
            },
        };
        let at = UNIX_EPOCH + Duration::from_millis(1_766_000_000_000);
        append(&log, &record, at).unwrap();
        append(&log, &record, at).unwrap();

        let text = std::fs::read_to_string(&log).unwrap();
        let lines: Vec<serde_json::Value> = text
            .lines()
            .map(|line| serde_json::from_str(line).unwrap())
            .collect();
        assert_eq!(lines.len(), 2);
        assert_eq!(
            lines[0],
            serde_json::json!({
                "endedAtMs": 1_766_000_000_000u64,
                "sessionId": "0d5a2c3e-1b2c-4d5e-8f90-123456789abc",
                "outcome": "done",
                "metrics": {
                    "timeToFirstTokenMs": 800,
                    "totalMs": 1549,
                    "toolCalls": 2,
                    "usage": {
                        "inputTokens": 2,
                        "outputTokens": 15,
                        "cacheReadTokens": 0,
                        "cacheCreationTokens": 1215,
                        "costUsd": 0.0002507
                    }
                }
            })
        );
        let _ = std::fs::remove_dir_all(dir);
    }
}
