//! See ../nexus.h for ABI v1 ownership and return codes.
use nexus_core::Engine;
use std::{
    panic::{AssertUnwindSafe, catch_unwind},
    sync::Mutex,
};

const INVALID: i32 = -1;
const BUSY: i32 = -2;
const TOO_SMALL: i32 = -3;
const FAILURE: i32 = -4;
const PANIC: i32 = -5;

#[derive(Default)]
struct Slot {
    generation: i64,
    engine: Option<Engine>,
}

static SLOT: Mutex<Slot> = Mutex::new(Slot {
    generation: 0,
    engine: None,
});

fn guarded(task: impl FnOnce(&mut Slot) -> i32) -> i32 {
    // Catch inside the lock to avoid poisoning it. Discard a potentially inconsistent engine.
    let mut slot = SLOT.lock().unwrap_or_else(|e| e.into_inner());
    catch_unwind(AssertUnwindSafe(|| task(&mut slot))).unwrap_or_else(|_| {
        slot.engine = None;
        PANIC
    })
}

// SAFETY: the DLL exclusively defines the nexus_* symbol names declared in nexus.h.
#[unsafe(no_mangle)]
pub extern "C" fn nexus_abi_version() -> u32 {
    1
}

// SAFETY: unique exported symbol as declared in nexus.h.
#[unsafe(no_mangle)]
pub extern "C" fn nexus_create() -> i32 {
    guarded(|slot| {
        if slot.engine.is_some() {
            return BUSY;
        }
        if slot.generation == i32::MAX as i64 {
            return FAILURE;
        }
        slot.generation += 1;
        slot.engine = Some(Engine::default());
        slot.generation as i32
    })
}

// SAFETY: unique exported symbol as declared in nexus.h.
#[unsafe(no_mangle)]
pub extern "C" fn nexus_destroy(handle: i32) -> i32 {
    guarded(|slot| {
        if handle <= 0 || slot.generation != i64::from(handle) {
            return INVALID;
        }
        slot.engine = None;
        0
    })
}

/// # Safety
/// `output` must point to caller-owned writable memory of at least `capacity` bytes,
/// exclusively available for the duration of the call. Null pointers are rejected.
// SAFETY: unique exported symbol as declared in nexus.h.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn nexus_snapshot(handle: i32, output: *mut u8, capacity: u32) -> i32 {
    if output.is_null() || capacity == 0 || handle <= 0 {
        return INVALID;
    }
    guarded(|slot| {
        if slot.generation != i64::from(handle) {
            return INVALID;
        }
        let Some(engine) = &mut slot.engine else {
            return INVALID;
        };
        let Some(bytes) = engine.sample() else {
            return FAILURE;
        };
        if bytes.len() > capacity as usize || bytes.len() > i32::MAX as usize {
            return TOO_SMALL;
        }
        // SAFETY: the caller provides exclusive storage, checked above for capacity;
        // the source is a separate Rust allocation borrowed while holding the mutex.
        unsafe {
            std::ptr::copy_nonoverlapping(bytes.as_ptr(), output, bytes.len());
        }
        bytes.len() as i32
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn lifecycle_and_buffers() {
        assert_eq!(nexus_abi_version(), 1);
        let id = nexus_create();
        assert!(id > 0);
        assert_eq!(nexus_create(), BUSY);
        let mut bytes = vec![0; 4 * 1024 * 1024];
        let p = bytes.as_mut_ptr();
        let len = bytes.len() as u32;
        // SAFETY: buffer is exclusive and capacities in range; null explicitly rejected.
        unsafe {
            assert_eq!(nexus_snapshot(id, std::ptr::null_mut(), len), INVALID);
            assert_eq!(nexus_snapshot(id, p, 0), INVALID);
            assert_eq!(nexus_snapshot(id, p, 1), TOO_SMALL);
            assert_eq!(nexus_snapshot(id + 1, p, len), INVALID);
            let n = nexus_snapshot(id, p, len);
            assert!(n > 0);
            assert_eq!(bytes[n as usize - 1], b'}');
            assert_eq!(nexus_destroy(id), 0);
            assert_eq!(nexus_destroy(id), 0);
            assert_eq!(nexus_snapshot(id, p, len), INVALID);
        }
        let next = nexus_create();
        assert_ne!(id, next);
        assert_eq!(nexus_destroy(id), INVALID);
        assert_eq!(guarded(|_| panic!("test")), PANIC);
        assert_eq!(nexus_destroy(next), 0);
    }
}
