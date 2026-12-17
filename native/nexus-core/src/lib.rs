mod graphics;
mod machine;
mod processes;
mod resources;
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
    gpus: Vec<graphics::Gpu>,
    processes: Vec<processes::Process>,
    networks: Vec<resources::Network>,
    drives: Vec<resources::Drive>,
    power: Option<resources::Power>,
    errors: Vec<&'static str>,
}

#[derive(Default)]
pub struct Engine {
    output: Vec<u8>,
    gpu_query: Option<graphics::Query>,
    system: Option<sysinfo::System>,
    interfaces: resources::Interfaces,
    previous: Option<machine::Times>,
}

impl Engine {
    pub fn sample(&mut self) -> Option<&[u8]> {
        let mut data = Snapshot {
            observed_at: SystemTime::now()
                .duration_since(UNIX_EPOCH)
                .ok()?
                .as_millis() as u64,
            ..Snapshot::default()
        };
        machine::collect(&mut data, &mut self.previous);
        resources::collect(&mut data, &mut self.interfaces);
        match processes::collect(&mut self.system) {
            Some(rows) => data.processes = rows,
            None => data.errors.push("Process list unavailable"),
        }
        graphics::collect(&mut data, &mut self.gpu_query);
        self.output.clear();
        serde_json::to_writer(&mut self.output, &data).ok()?;
        Some(&self.output)
    }
}
