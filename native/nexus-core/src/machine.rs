use super::Snapshot;
use windows_sys::Win32::{
    Foundation::FILETIME,
    System::{
        SystemInformation::{GetTickCount64, GlobalMemoryStatusEx, MEMORYSTATUSEX},
        Threading::GetSystemTimes,
    },
};

#[derive(Clone, Copy)]
pub(super) struct Times {
    total: u64,
    idle: u64,
}

impl Times {
    fn read() -> Option<Self> {
        fn ticks(value: FILETIME) -> u64 {
            (u64::from(value.dwHighDateTime) << 32) | u64::from(value.dwLowDateTime)
        }

        let (mut idle, mut kernel, mut user) = (
            FILETIME::default(),
            FILETIME::default(),
            FILETIME::default(),
        );
        // SAFETY: all outputs reference independent writable FILETIME values.
        if unsafe { GetSystemTimes(&mut idle, &mut kernel, &mut user) } == 0 {
            return None;
        }
        // Windows kernel time includes idle time.
        Some(Self {
            total: ticks(kernel).checked_add(ticks(user))?,
            idle: ticks(idle),
        })
    }

    fn usage_since(self, previous: Self) -> Option<f64> {
        let total = self.total.checked_sub(previous.total)?;
        let idle = self.idle.checked_sub(previous.idle)?;
        let busy = total.checked_sub(idle)?;
        (total > 0).then(|| busy as f64 / total as f64 * 100.0)
    }
}

pub(super) fn collect(data: &mut Snapshot, previous: &mut Option<Times>) {
    // SAFETY: GetTickCount64 is a read-only query with no preconditions.
    data.uptime_seconds = Some(unsafe { GetTickCount64() } / 1000);
    let current = Times::read();
    data.cpu_percent = current
        .zip(*previous)
        .and_then(|(now, last)| now.usage_since(last));
    if current.is_none() || (previous.is_some() && data.cpu_percent.is_none()) {
        data.errors.push("CPU sample unavailable");
    }
    *previous = current;

    let mut status = MEMORYSTATUSEX {
        dwLength: size_of::<MEMORYSTATUSEX>() as u32,
        ..Default::default()
    };
    // SAFETY: status is writable and dwLength matches this exact structure.
    if unsafe { GlobalMemoryStatusEx(&mut status) } != 0
        && status.ullTotalPhys > 0
        && status.ullAvailPhys <= status.ullTotalPhys
    {
        data.total_bytes = Some(status.ullTotalPhys);
        data.used_bytes = Some(status.ullTotalPhys - status.ullAvailPhys);
    } else {
        data.errors.push("Physical memory unavailable");
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn deltas_require_a_valid_interval() {
        let old = Times {
            total: 100,
            idle: 20,
        };
        assert_eq!(
            Times {
                total: 200,
                idle: 95
            }
            .usage_since(old),
            Some(25.0)
        );
        assert_eq!(
            Times {
                total: 200,
                idle: 120
            }
            .usage_since(old),
            Some(0.0)
        );
        assert_eq!(
            Times {
                total: 200,
                idle: 20
            }
            .usage_since(old),
            Some(100.0)
        );
        assert_eq!(old.usage_since(old), None);
        assert_eq!(
            Times {
                total: 99,
                idle: 20
            }
            .usage_since(old),
            None
        );
        assert_eq!(
            Times {
                total: 110,
                idle: 40
            }
            .usage_since(old),
            None
        );
    }
}
