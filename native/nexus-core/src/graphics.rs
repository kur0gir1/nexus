use super::Snapshot;
use serde::Serialize;
use std::collections::HashMap;
use windows::{
    Win32::{Graphics::Dxgi::*, System::Performance::*},
    core::{PCWSTR, w},
};

#[derive(Serialize)]
#[serde(rename_all = "PascalCase")]
pub(super) struct Gpu {
    name: String,
    usage_percent: Option<f64>,
    used_bytes: Option<u64>,
    total_bytes: Option<u64>,
    shared_bytes: Option<u64>,
    temperature_c: Option<f64>,
    provider: &'static str,
}

pub(super) struct Query {
    handle: PDH_HQUERY,
    load: PDH_HCOUNTER,
    dedicated: PDH_HCOUNTER,
    shared: PDH_HCOUNTER,
}

// SAFETY: these opaque PDH handles are not thread-affine. The owning Engine serializes
// collection and destruction with the ABI slot lock. Handles are never shared concurrently.
unsafe impl Send for Query {}

impl Drop for Query {
    fn drop(&mut self) {
        // SAFETY: this guard owns the query and all associated counters until close.
        unsafe {
            PdhCloseQuery(self.handle);
        }
    }
}

impl Query {
    fn open() -> Option<Self> {
        let mut handle = PDH_HQUERY::default();
        // SAFETY: null selects local monitoring; handle is writable storage.
        if unsafe { PdhOpenQueryW(PCWSTR::null(), 0, &mut handle) } != 0 {
            return None;
        }
        let counter = |path: PCWSTR| {
            let mut result = PDH_HCOUNTER::default();
            // SAFETY: live query, static null-terminated English path and valid output.
            if unsafe { PdhAddEnglishCounterW(handle, path, 0, &mut result) } == 0 {
                result
            } else {
                PDH_HCOUNTER::default()
            }
        };
        Some(Self {
            handle,
            load: counter(w!(r"\GPU Engine(*)\Utilization Percentage")),
            dedicated: counter(w!(r"\GPU Adapter Memory(*)\Dedicated Usage")),
            shared: counter(w!(r"\GPU Adapter Memory(*)\Shared Usage")),
        })
    }

    fn read(&self, counter: PDH_HCOUNTER, mut visit: impl FnMut(&str, f64)) {
        if counter.is_invalid() {
            return;
        }
        let mut size = 0;
        let mut count = 0;
        // SAFETY: null output requests only the necessary byte capacity and item count.
        let status = unsafe {
            PdhGetFormattedCounterArrayW(counter, PDH_FMT_DOUBLE, &mut size, &mut count, None)
        };
        if status != PDH_MORE_DATA || size == 0 || size > 16 * 1024 * 1024 {
            return;
        }
        type Item = PDH_FMT_COUNTERVALUE_ITEM_W;
        let mut buffer = vec![Item::default(); (size as usize).div_ceil(size_of::<Item>())];
        // SAFETY: aligned storage holds at least size bytes, including the reported strings.
        // If the instance list grows mid-call, PDH reports MORE_DATA. Skip that sample.
        let status = unsafe {
            PdhGetFormattedCounterArrayW(
                counter,
                PDH_FMT_DOUBLE,
                &mut size,
                &mut count,
                Some(buffer.as_mut_ptr()),
            )
        };
        if status != 0 || count as usize > buffer.len() {
            return;
        }
        for item in &buffer[..count as usize] {
            if item.szName.is_null()
                || !matches!(
                    item.FmtValue.CStatus,
                    PDH_CSTATUS_NEW_DATA | PDH_CSTATUS_VALID_DATA
                )
            {
                continue;
            }
            // SAFETY: successful PDH output stores NUL-terminated names in the live buffer
            // and the requested PDH_FMT_DOUBLE tag determines the union member.
            let (name, value) =
                unsafe { (item.szName.to_string(), item.FmtValue.Anonymous.doubleValue) };
            if let Ok(name) = name
                && value.is_finite()
                && value >= 0.0
            {
                visit(&name, value);
            }
        }
    }
}

fn memory(query: &Query, counter: PDH_HCOUNTER) -> HashMap<String, u64> {
    let mut values = HashMap::new();
    query.read(counter, |name, value| {
        values.insert(name.to_ascii_lowercase(), value as u64);
    });
    values
}

fn engine_name(instance: &str) -> Option<&str> {
    let (_, tail) = instance.split_once("_luid_")?;
    let (engine, _) = tail.split_once("_engtype_")?;
    Some(engine)
}

fn busiest(loads: &HashMap<String, f64>, id: &str) -> Option<f64> {
    let suffix = format!("{}_eng_", id.trim_start_matches("luid_"));
    loads
        .iter()
        .filter(|(name, _)| name.starts_with(&suffix))
        .map(|(_, load)| *load)
        .filter(|load| (0.0..=100.0).contains(load))
        .reduce(f64::max)
}

pub(super) fn collect(data: &mut Snapshot, query: &mut Option<Query>) {
    // SAFETY: IDXGIFactory1 is a supported DXGI factory type. No user pointers are passed.
    let Ok(factory) = (unsafe { CreateDXGIFactory1::<IDXGIFactory1>() }) else {
        data.errors.push("GPU inventory unavailable");
        return;
    };
    let first = query.is_none();
    if first {
        *query = Query::open();
    }
    let mut loads = HashMap::<String, f64>::new();
    let mut dedicated = HashMap::new();
    let mut shared = HashMap::new();
    if let Some(q) = query.as_ref()
        // SAFETY: q owns a live local query and all of its counters.
        && unsafe { PdhCollectQueryData(q.handle) } == 0
    {
        if !first {
            q.read(q.load, |name, value| {
                if let Some(key) = engine_name(name) {
                    *loads.entry(key.to_ascii_lowercase()).or_default() += value;
                }
            });
        }
        dedicated = memory(q, q.dedicated);
        shared = memory(q, q.shared);
    }
    for index in 0..32 {
        // SAFETY: live DXGI interfaces, with results checked before use.
        let Ok(adapter) = (unsafe { factory.EnumAdapters1(index) }) else {
            break;
        };
        // SAFETY: GetDesc1 has no preconditions beyond a valid adapter.
        let Ok(desc) = (unsafe { adapter.GetDesc1() }) else {
            continue;
        };
        if desc.Flags & DXGI_ADAPTER_FLAG_SOFTWARE.0 as u32 != 0 {
            continue;
        }
        let id = format!(
            "luid_0x{:08x}_0x{:08x}_phys_0",
            desc.AdapterLuid.HighPart, desc.AdapterLuid.LowPart
        );
        let name = String::from_utf16_lossy(
            desc.Description
                .split(|&x| x == 0)
                .next()
                .unwrap_or_default(),
        );
        data.gpus.push(Gpu {
            name,
            usage_percent: busiest(&loads, &id),
            used_bytes: dedicated.get(&id).copied(),
            shared_bytes: shared.get(&id).copied(),
            total_bytes: Some(desc.DedicatedVideoMemory as u64),
            temperature_c: None,
            provider: "DXGI / Windows PDH",
        });
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn gpu_usage_is_busiest_engine_per_adapter() {
        let name = "pid_42_luid_0x00000000_0x12345678_phys_0_eng_1_engtype_3D";
        let key = engine_name(name).unwrap();
        let id = "luid_0x00000000_0x12345678_phys_0";
        let values = HashMap::from([
            (key.into(), 14.0),
            (key.replace("eng_1", "eng_2"), 46.0),
            (key.replace("eng_1", "eng_3"), 150.0),
        ]);
        assert_eq!(busiest(&values, id), Some(46.0));
        assert_eq!(busiest(&values, "luid_0x00000000_0x12345677_phys_0"), None);
        assert_eq!(engine_name("unexpected"), None);
    }
}
