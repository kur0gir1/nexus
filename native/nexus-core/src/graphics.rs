use super::Snapshot;
use serde::Serialize;
use std::collections::HashMap;
use std::ffi::{CStr, c_char, c_int, c_uint, c_void};
use windows::{
    Win32::{Graphics::Dxgi::*, System::Performance::*},
    core::{PCWSTR, w},
};

#[link(name = "kernel32")]
unsafe extern "system" {
    fn LoadLibraryW(name: *const u16) -> *mut c_void;
    fn GetProcAddress(module: *mut c_void, name: *const c_char) -> *const c_void;
    fn FreeLibrary(module: *mut c_void) -> c_int;
}

type NvmlInitFn = unsafe extern "C" fn() -> c_int;
type NvmlShutdownFn = unsafe extern "C" fn() -> c_int;
type NvmlCountFn = unsafe extern "C" fn(*mut c_uint) -> c_int;
type NvmlHandleFn = unsafe extern "C" fn(c_uint, *mut *mut c_void) -> c_int;
type NvmlNameFn = unsafe extern "C" fn(*mut c_void, *mut c_char, c_uint) -> c_int;
type NvmlTempFn = unsafe extern "C" fn(*mut c_void, c_uint, *mut c_uint) -> c_int;

struct Nvml {
    module: *mut c_void,
    shutdown: NvmlShutdownFn,
    get_count: NvmlCountFn,
    get_handle: NvmlHandleFn,
    get_name: NvmlNameFn,
    get_temp: NvmlTempFn,
}

impl Nvml {
    fn load() -> Option<Self> {
        let wide: Vec<u16> = "nvml.dll\0".encode_utf16().collect();
        // SAFETY: wide is NUL-terminated UTF-16; returned module handle is checked for null.
        let module = unsafe { LoadLibraryW(wide.as_ptr()) };
        if module.is_null() {
            return None;
        }
        // SAFETY: symbol names are NUL-terminated ASCII C strings against a live DLL handle.
        let sym = |name: &[u8]| unsafe { GetProcAddress(module, name.as_ptr().cast()) };
        let init_ptr = sym(b"nvmlInit_v2\0");
        let shutdown_ptr = sym(b"nvmlShutdown\0");
        let count_ptr = sym(b"nvmlDeviceGetCount_v2\0");
        let handle_ptr = sym(b"nvmlDeviceGetHandleByIndex_v2\0");
        let name_ptr = sym(b"nvmlDeviceGetName\0");
        let temp_ptr = sym(b"nvmlDeviceGetTemperature\0");
        if [
            init_ptr,
            shutdown_ptr,
            count_ptr,
            handle_ptr,
            name_ptr,
            temp_ptr,
        ]
        .iter()
        .any(|p| p.is_null())
        {
            // SAFETY: module was returned by LoadLibraryW and has not been freed yet.
            unsafe {
                FreeLibrary(module);
            }
            return None;
        }
        // SAFETY: pointers were resolved from official NVML C exports with matching ABIs.
        let init: NvmlInitFn = unsafe { std::mem::transmute(init_ptr) };
        let shutdown: NvmlShutdownFn = unsafe { std::mem::transmute(shutdown_ptr) };
        let get_count: NvmlCountFn = unsafe { std::mem::transmute(count_ptr) };
        let get_handle: NvmlHandleFn = unsafe { std::mem::transmute(handle_ptr) };
        let get_name: NvmlNameFn = unsafe { std::mem::transmute(name_ptr) };
        let get_temp: NvmlTempFn = unsafe { std::mem::transmute(temp_ptr) };
        // SAFETY: nvmlInit_v2 has no pointer preconditions.
        if unsafe { init() } != 0 {
            // SAFETY: module is valid and NVML failed to initialize.
            unsafe {
                FreeLibrary(module);
            }
            return None;
        }
        Some(Self {
            module,
            shutdown,
            get_count,
            get_handle,
            get_name,
            get_temp,
        })
    }

    fn temperatures(&self) -> Vec<(String, f64)> {
        let mut out = Vec::new();
        let mut count: c_uint = 0;
        // SAFETY: NVML is initialized and count is valid writable storage.
        if unsafe { (self.get_count)(&mut count) } != 0 {
            return out;
        }
        for i in 0..count.min(16) {
            let mut dev: *mut c_void = std::ptr::null_mut();
            // SAFETY: i < count and dev is valid output storage.
            if unsafe { (self.get_handle)(i, &mut dev) } != 0 || dev.is_null() {
                continue;
            }
            let mut temp: c_uint = 0;
            // SAFETY: NVML_TEMPERATURE_GPU = 0; dev is a live handle and temp is valid storage.
            if unsafe { (self.get_temp)(dev, 0, &mut temp) } != 0 || temp > 130 {
                continue;
            }
            let mut buf = [0u8; 96];
            // SAFETY: buf has capacity 96 bytes and NVML writes a NUL-terminated ASCII name.
            let name = if unsafe { (self.get_name)(dev, buf.as_mut_ptr().cast(), buf.len() as u32) }
                == 0
            {
                CStr::from_bytes_until_nul(&buf)
                    .ok()
                    .and_then(|s| s.to_str().ok())
                    .unwrap_or_default()
                    .trim()
                    .to_ascii_lowercase()
            } else {
                String::new()
            };
            out.push((name, temp as f64));
        }
        out
    }
}

impl Drop for Nvml {
    fn drop(&mut self) {
        // SAFETY: NVML was initialized in Nvml::load and module is owned until drop.
        unsafe {
            (self.shutdown)();
            FreeLibrary(self.module);
        }
    }
}

fn match_temp(temps: &[(String, f64)], adapter_name: &str, vendor_id: u32) -> Option<f64> {
    if vendor_id != 0x10DE || temps.is_empty() {
        return None;
    }
    let needle = adapter_name.trim().to_ascii_lowercase();
    temps
        .iter()
        .find(|(n, _)| !n.is_empty() && (n == &needle || needle.contains(n) || n.contains(&needle)))
        .map(|(_, t)| *t)
        .or_else(|| (temps.len() == 1).then_some(temps[0].1))
}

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
    nvml: Option<Nvml>,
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
            nvml: Nvml::load(),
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
    let temps = query
        .as_ref()
        .and_then(|q| q.nvml.as_ref())
        .map(Nvml::temperatures)
        .unwrap_or_default();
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
        let temperature_c = match_temp(&temps, &name, desc.VendorId);
        data.gpus.push(Gpu {
            name,
            usage_percent: busiest(&loads, &id),
            used_bytes: dedicated.get(&id).copied(),
            shared_bytes: shared.get(&id).copied(),
            total_bytes: Some(desc.DedicatedVideoMemory as u64),
            temperature_c,
            provider: if temperature_c.is_some() {
                "DXGI / PDH / NVML"
            } else {
                "DXGI / Windows PDH"
            },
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

    #[test]
    fn nvml_temperature_matches_nvidia_adapters_only() {
        let temps = vec![("nvidia geforce rtx 3050 6gb laptop gpu".into(), 58.0)];
        assert_eq!(
            match_temp(&temps, "NVIDIA GeForce RTX 3050 6GB Laptop GPU", 0x10DE),
            Some(58.0)
        );
        assert_eq!(match_temp(&temps, "Intel UHD Graphics", 0x8086), None);
        assert_eq!(match_temp(&[], "NVIDIA GeForce RTX 3050", 0x10DE), None);
    }
}
