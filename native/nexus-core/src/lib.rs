use serde::Serialize;
use std::time::{SystemTime, UNIX_EPOCH};

#[derive(Default, Serialize)]
#[serde(rename_all = "PascalCase")]
struct Snapshot {
    observed_at: u64,
    cpu_percent: Option<f64>,
    total_bytes: Option<u64>,
    used_bytes: Option<u64>,
    uptime_seconds: Option<u64>,
    gpus: Vec<()>,
    processes: Vec<()>,
    networks: Vec<()>,
    drives: Vec<()>,
    power: Option<()>,
    errors: Vec<&'static str>,
}

#[derive(Default)]
pub struct Engine {
    output: Vec<u8>,
}

impl Engine {
    pub fn sample(&mut self) -> Option<&[u8]> {
        let data = Snapshot {
            observed_at: SystemTime::now()
                .duration_since(UNIX_EPOCH)
                .ok()?
                .as_millis() as u64,
            ..Snapshot::default()
        };
        self.output.clear();
        serde_json::to_writer(&mut self.output, &data).ok()?;
        Some(&self.output)
    }
}
