use super::Snapshot;
use serde::Serialize;
use std::{collections::HashMap, ffi::OsString, os::windows::ffi::OsStringExt, time::Instant};
use sysinfo::{DiskRefreshKind, Disks, Networks};
use windows_sys::Win32::{
    NetworkManagement::{
        IpHelper::{FreeMibTable, GetIfTable2, MIB_IF_TABLE2, MIB_IF_TYPE_LOOPBACK},
        Ndis::{IfOperStatusDormant, IfOperStatusDown, IfOperStatusUp},
    },
    System::Power::{GetSystemPowerStatus, SYSTEM_POWER_STATUS},
};

#[derive(Serialize)]
#[serde(rename_all = "PascalCase")]
pub(super) struct Power {
    battery_percent: Option<u8>,
    on_ac: Option<bool>,
    charging: Option<bool>,
}

fn power(status: SYSTEM_POWER_STATUS) -> Power {
    let present = status.BatteryFlag != 128;
    Power {
        battery_percent: (present && status.BatteryLifePercent <= 100)
            .then_some(status.BatteryLifePercent),
        on_ac: (status.ACLineStatus <= 1).then_some(status.ACLineStatus == 1),
        charging: (present && status.BatteryFlag != 255).then_some(status.BatteryFlag & 8 != 0),
    }
}

#[derive(Serialize)]
#[serde(rename_all = "PascalCase")]
pub(super) struct Drive {
    mount: String,
    name: String,
    total_bytes: u64,
    free_bytes: u64,
}

#[derive(Serialize)]
#[serde(rename_all = "PascalCase")]
pub(super) struct Network {
    name: String,
    state: &'static str,
    addresses: Vec<String>,
    receive_bytes_per_second: Option<f64>,
    send_bytes_per_second: Option<f64>,
}

struct Table(*mut MIB_IF_TABLE2);
impl Drop for Table {
    fn drop(&mut self) {
        // SAFETY: Table owns one successful GetIfTable2 allocation.
        unsafe { FreeMibTable(self.0.cast()) }
    }
}

struct Counters {
    at: Instant,
    received: u64,
    sent: u64,
}

#[derive(Default)]
pub(super) struct Interfaces(HashMap<u64, Counters>);

fn rate(now: u64, old: u64, seconds: f64) -> Option<f64> {
    let delta = now.checked_sub(old)?;
    (seconds > 0.).then(|| delta as f64 / seconds)
}

impl Interfaces {
    fn sample(&mut self) -> Option<Vec<Network>> {
        let mut raw = std::ptr::null_mut();
        // SAFETY: writable out pointer. On success a guard releases the table.
        if unsafe { GetIfTable2(&mut raw) } != 0 || raw.is_null() {
            return None;
        }
        let table = Table(raw);
        let at = Instant::now();
        // SAFETY: Win32 provides NumEntries consecutive rows within the same allocation.
        // Form the pointer without first borrowing the one-element flexible array.
        let rows = unsafe {
            std::slice::from_raw_parts(
                std::ptr::addr_of!((*table.0).Table)
                    .cast::<windows_sys::Win32::NetworkManagement::IpHelper::MIB_IF_ROW2>(),
                (*table.0).NumEntries as usize,
            )
        };
        let ips = Networks::new_with_refreshed_list().ok();
        let mut next = HashMap::new();
        let mut result = Vec::new();
        for row in rows
            .iter()
            .filter(|r| r.Type != MIB_IF_TYPE_LOOPBACK && r.PhysicalAddressLength > 0)
        {
            let name = OsString::from_wide(row.Alias.split(|&c| c == 0).next()?);
            // SAFETY: the LUID union stores the same 64 bits in all representations.
            let id = unsafe { row.InterfaceLuid.Value };
            let mut network = Network {
                name: name.to_string_lossy().into_owned(),
                state: if row.OperStatus == IfOperStatusUp {
                    "Connected"
                } else if row.OperStatus == IfOperStatusDown {
                    "Disconnected"
                } else if row.OperStatus == IfOperStatusDormant {
                    "Dormant"
                } else {
                    "Unavailable"
                },
                addresses: ips
                    .as_ref()
                    .and_then(|items| items.get(&name))
                    .map(|iface| {
                        iface
                            .ip_networks()
                            .iter()
                            .map(|i| i.addr.to_string())
                            .collect()
                    })
                    .unwrap_or_default(),
                receive_bytes_per_second: None,
                send_bytes_per_second: None,
            };
            if row.OperStatus == IfOperStatusUp {
                if let Some(old) = self.0.get(&id) {
                    let elapsed = at.duration_since(old.at).as_secs_f64();
                    network.receive_bytes_per_second = rate(row.InOctets, old.received, elapsed);
                    network.send_bytes_per_second = rate(row.OutOctets, old.sent, elapsed);
                }
                next.insert(
                    id,
                    Counters {
                        at,
                        received: row.InOctets,
                        sent: row.OutOctets,
                    },
                );
            }
            result.push(network);
        }
        self.0 = next;
        result.sort_by(|a, b| a.state.cmp(b.state).then_with(|| a.name.cmp(&b.name)));
        Some(result)
    }
}

pub(super) fn collect(data: &mut Snapshot, interfaces: &mut Interfaces) {
    let mut status = SYSTEM_POWER_STATUS::default();
    // SAFETY: the output spans one writable SYSTEM_POWER_STATUS.
    if unsafe { GetSystemPowerStatus(&mut status) } != 0 {
        data.power = Some(power(status));
    } else {
        data.errors.push("Power status unavailable");
    }

    match interfaces.sample() {
        Some(rows) => data.networks = rows,
        None => {
            interfaces.0.clear();
            data.errors.push("Network status unavailable");
        }
    }
    match Disks::new_with_refreshed_list_specifics(DiskRefreshKind::nothing().with_storage()) {
        Ok(disks) => {
            for d in disks.iter() {
                if d.total_space() == 0 || d.available_space() > d.total_space() {
                    continue;
                }
                data.drives.push(Drive {
                    mount: d.mount_point().to_string_lossy().into_owned(),
                    name: d.name().to_string_lossy().into_owned(),
                    total_bytes: d.total_space(),
                    free_bytes: d.available_space(),
                });
            }
        }
        Err(_) => data.errors.push("Storage unavailable"),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn invalid_intervals_and_counter_resets_do_not_report_traffic() {
        assert_eq!(rate(1500, 500, 0.5), Some(2000.0));
        assert_eq!(rate(200, 200, 1.0), Some(0.0));
        assert_eq!(rate(10, 20, 1.0), None);
        assert_eq!(rate(10, 0, 0.0), None);
    }

    #[test]
    fn unknown_power_differs_from_zero() {
        let status = SYSTEM_POWER_STATUS {
            ACLineStatus: 255,
            BatteryLifePercent: 255,
            BatteryFlag: 255,
            ..Default::default()
        };
        let missing = power(status);
        assert_eq!(missing.battery_percent, None);
        assert_eq!(missing.on_ac, None);
        assert_eq!(missing.charging, None);
        let empty = power(SYSTEM_POWER_STATUS {
            ACLineStatus: 1,
            BatteryLifePercent: 0,
            BatteryFlag: 8,
            ..Default::default()
        });
        assert_eq!(empty.battery_percent, Some(0));
        assert_eq!(empty.charging, Some(true));
    }
}
