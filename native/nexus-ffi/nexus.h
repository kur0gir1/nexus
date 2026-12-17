#pragma once
#include <stdint.h>
#ifdef __cplusplus
extern "C" {
#endif

// Windows x64 C ABI v1. One synchronous engine per process. No callbacks.
// Results: -1 invalid arguments or stale handle, -2 busy, -3 buffer too small,
// -4 sampling/initialization failed, -5 panic trapped (recreate engine).
uint32_t nexus_abi_version(void);  // 1
int32_t nexus_create(void);        // positive handle on success
int32_t nexus_destroy(int32_t handle);  // 0 on success, repeat safe until next create

// Returns positive length of UTF-8 JSON, no NUL. Caller supplies exclusive writable
// storage of capacity bytes. No pointer is retained and no native free is needed.
// On failure output is unchanged. A retry collects a new snapshot.
// Schema: SystemSample in src/Nexus.App/Interop/NativeEngine.cs with PascalCase keys.
// ObservedAt uses UTC Unix milliseconds. Optional metrics use JSON null.
int32_t nexus_snapshot(int32_t handle, uint8_t *output, uint32_t capacity);

#ifdef __cplusplus
}
#endif
