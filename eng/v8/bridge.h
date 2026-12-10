#pragma once

#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

// The caller owns each worker and serializes load, render and free on the
// creating thread. Interrupt is cross-thread and may precede load or render.
// Join/dispose all interrupt callbacks before freeing the worker.
enum iv8_status {
    IV8_OK = 0,
    IV8_EXECUTION_ERROR = 1,
    IV8_INTERRUPTED = 2,
    IV8_HEAP_LIMIT = 3,
    IV8_INVALID_RESPONSE = 4,
    IV8_OUTPUT_TOO_LARGE = 5,
};

int iv8_abi_version(void);
const char* iv8_version(void);
void* iv8_create(uint64_t heap_limit);
int iv8_load(void* worker, const uint8_t* bundle, int length);
// Returned bytes belong to the worker and are valid until the next call to
// render or free. No script or exception text crosses the ABI. A string result
// is returned as its UTF-8; a {head, body} object as 0x00, the head's length
// (u32 LE), the head entries joined with \n, then the body.
const uint8_t* iv8_render(void* worker, const uint8_t* page, int length,
                          int max_response_bytes, int* output_length, int* status);
void iv8_interrupt(void* worker);
void iv8_free(void* worker);
void iv8_console_enable(void* worker);
// Read once after a render, before the next render or free, on the owning thread.
const uint8_t* iv8_console_read(void* worker, int* length);

#ifdef __cplusplus
}
#endif
