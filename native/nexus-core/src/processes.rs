use serde::Serialize;
use sysinfo::{ProcessRefreshKind, ProcessesToUpdate, System};

#[derive(Serialize)]
#[serde(rename_all = "PascalCase")]
pub(super) struct Process {
    pid: u32,
    name: String,
    cpu_percent: Option<f64>,
    memory_bytes: Option<u64>,
}

pub(super) fn collect(system: &mut Option<System>) -> Option<Vec<Process>> {
    let first = system.is_none();
    if first {
        *system = System::new().ok();
    }
    let system = system.as_mut()?;
    let count = system.refresh_processes_specifics(
        ProcessesToUpdate::All,
        true,
        ProcessRefreshKind::nothing().with_memory().with_cpu(),
    );
    if count == 0 {
        return None;
    }
    let cores = std::thread::available_parallelism()
        .ok()
        .map(|n| n.get() as f64);
    let mut rows = system
        .processes()
        .iter()
        .filter(|(pid, _)| pid.as_u32() != 0)
        .map(|(pid, p)| {
            // A zero accumulator can also mean no Windows handle. Never present it as measured idle.
            let cpu_percent = cores
                .filter(|_| !first && p.accumulated_cpu_time() > 0)
                .map(|cores| f64::from(p.cpu_usage()) / cores)
                .filter(|v| (0.0..=100.0).contains(v));
            Process {
                pid: pid.as_u32(),
                name: p.name().to_string_lossy().into_owned(),
                cpu_percent,
                memory_bytes: (p.memory() > 0).then_some(p.memory()),
            }
        })
        .collect::<Vec<_>>();
    rows.sort_by_key(|p| (std::cmp::Reverse(p.memory_bytes), p.pid));
    rows.truncate(4096);
    Some(rows)
}
