// The C bridge between Inertia.Net.Ssr.QuickJs and QuickJS (Bellard's, or quickjs-ng). Only the qb_* functions are exported.
// A qb_runtime is used by one thread at a time (each entry point calls JS_UpdateStackTop, as the host may move it between threads);
// qb_interrupt is the only function another thread may call while it runs.
#include "quickjs.h"
#include "../embedded-console.h"
#include <stdatomic.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#if defined(_WIN32)
#define QB_API __declspec(dllexport)
#else
#define QB_API __attribute__((visibility("default")))
#endif

// Why qb_render returned no page.
enum {
    QB_OK = 0,
    QB_ERROR = 1,         // the bundle threw or its promise was rejected
    QB_INTERRUPTED = 2,   // qb_interrupt: the deadline passed or the request ended
    QB_OUT_OF_MEMORY = 3, // the runtime's memory limit
    QB_STUCK = 4,         // the promise is still pending with no job left to run
};

typedef struct {
    JSRuntime *rt;
    atomic_int interrupted;
    char error[8192];
    inertia_console console;
} qb_runtime;

typedef struct {
    qb_runtime *r;
    JSContext *ctx;
    JSValue fn;
    char *object_out; // the last {head, body} render's output, freed by qb_release
} qb_context;

// The first parameter is the JSRuntime in Bellard's QuickJS and the JSContext in quickjs-ng; unused either way.
static int on_interrupt(void *unused, void *opaque) {
    (void)unused;
    return atomic_load_explicit(&((qb_runtime *)opaque)->interrupted, memory_order_relaxed);
}

// Records `what: message` plus the stack (if any) as the runtime's last error, and frees `value`.
static void record(qb_runtime *r, JSContext *ctx, const char *what, JSValue value) {
    const char *msg = JS_ToCString(ctx, value);
    const char *stack = NULL;
    JSValue s = JS_UNDEFINED;
    if (JS_IsObject(value)) {
        s = JS_GetPropertyStr(ctx, value, "stack");
        if (!JS_IsUndefined(s) && !JS_IsException(s)) stack = JS_ToCString(ctx, s);
    }
    snprintf(r->error, sizeof r->error, "%s: %s%s%s", what, msg ? msg : "(not a string)", stack ? "\n" : "", stack ? stack : "");
    if (stack) JS_FreeCString(ctx, stack);
    if (msg) JS_FreeCString(ctx, msg);
    JS_FreeValue(ctx, s);
    JS_FreeValue(ctx, value);
}

// The failure kind of the exception just recorded.
static int classify(qb_runtime *r) {
    if (atomic_load_explicit(&r->interrupted, memory_order_relaxed)) return QB_INTERRUPTED;
    return strstr(r->error, "out of memory") ? QB_OUT_OF_MEMORY : QB_ERROR;
}

QB_API const char *qb_error(qb_runtime *r) { return r->error; }

QB_API void qb_console_enable(qb_runtime *r) { r->console.enabled = 1; }

// Read before the next render or freeing the runtime, on the owning thread.
QB_API const uint8_t *qb_console_read(qb_runtime *r, int *length) {
    *length = (int)r->console.length;
    return r->console.bytes;
}

static JSValue console_write(JSContext *ctx, JSValueConst self, int argc, JSValueConst *argv, int level) {
    (void)self;
    qb_runtime *r = JS_GetContextOpaque(ctx);
    if (!inertia_console_begin(&r->console, (uint8_t)level)) return JS_UNDEFINED;
    for (int i = 0; i < argc && i < 8; ++i) {
        if (i) inertia_console_append(&r->console, " ", 1);
        JSValueConst value = argv[i];
        if (JS_IsString(value)) {
            // Avoid converting a potentially enormous string to UTF-8 just for logging.
            JSValue size = JS_GetPropertyStr(ctx, value, "length");
            int32_t chars = 0;
            int invalid = JS_IsException(size) || JS_ToInt32(ctx, &chars, size) < 0;
            JS_FreeValue(ctx, size);
            if (invalid) {
                JS_FreeValue(ctx, JS_GetException(ctx));
                break;
            }
            if (chars > 512) {
                inertia_console_append(&r->console, "[long string]", 13);
                continue;
            }
        } else if (!JS_IsNumber(value) && !JS_IsBool(value) && !JS_IsNull(value) && !JS_IsUndefined(value)) {
            // Never inspect an object or call a script-defined string conversion.
            inertia_console_append(&r->console, "[value]", 7);
            continue;
        }
        size_t length;
        const char *text = JS_ToCStringLen(ctx, &length, value);
        if (!text) {
            JS_FreeValue(ctx, JS_GetException(ctx));
            break;
        }
        inertia_console_append(&r->console, text, length);
        JS_FreeCString(ctx, text);
    }
    inertia_console_end(&r->console);
    return JS_UNDEFINED;
}

static int install_console(JSContext *ctx, qb_runtime *r) {
    JS_SetContextOpaque(ctx, r);
    JSValue console = JS_NewObject(ctx);
    if (JS_IsException(console)) return -1;
    const char *names[] = {"log", "info", "warn", "error", "debug"};
    for (int i = 0; i < 5; ++i) {
        JSValue method = JS_NewCFunctionMagic(ctx, console_write, names[i], 0, JS_CFUNC_generic_magic, i);
        if (JS_IsException(method) || JS_SetPropertyStr(ctx, console, names[i], method) < 0) {
            JS_FreeValue(ctx, console);
            return -1;
        }
    }
    JSValue global = JS_GetGlobalObject(ctx);
    int result = JS_SetPropertyStr(ctx, global, "console", console);
    JS_FreeValue(ctx, global);
    return result;
}

QB_API qb_runtime *qb_runtime_new(size_t memory_limit, size_t max_stack) {
    qb_runtime *r = calloc(1, sizeof *r);
    if (!r) return NULL;
    r->rt = JS_NewRuntime();
    if (!r->rt) {
        free(r);
        return NULL;
    }
    if (memory_limit) JS_SetMemoryLimit(r->rt, memory_limit);
    if (max_stack) JS_SetMaxStackSize(r->rt, max_stack);
    JS_SetInterruptHandler(r->rt, (JSInterruptHandler *)on_interrupt, r);
    return r;
}

QB_API void qb_runtime_free(qb_runtime *r) {
    JS_FreeRuntime(r->rt);
    free(r);
}

// Stops the render running on r at its next interrupt check; any thread may call it. qb_clear_interrupt re-arms the runtime.
QB_API void qb_interrupt(qb_runtime *r) { atomic_store(&r->interrupted, 1); }

QB_API void qb_clear_interrupt(qb_runtime *r) { atomic_store(&r->interrupted, 0); }

// Whether jobs are still queued, as after a failed render; the host then discards the context rather than let them run in another render.
QB_API int qb_jobs_pending(qb_runtime *r) { return JS_IsJobPending(r->rt) ? 1 : 0; }

QB_API void qb_gc(qb_runtime *r) {
    JS_UpdateStackTop(r->rt);
    JS_RunGC(r->rt);
}

// Bytes allocated by the runtime (all its contexts), as JS_ComputeMemoryUsage reports them. Walks the heap: not for every render.
QB_API int64_t qb_memory(qb_runtime *r) {
    JSMemoryUsage s;
    JS_ComputeMemoryUsage(r->rt, &s);
    return s.malloc_size;
}

// Compiles a classic script to bytecode. src must be NUL-terminated at src[len]. Free the result with qb_free; NULL: see qb_error.
QB_API uint8_t *qb_compile(qb_runtime *r, const char *src, size_t len, size_t *out_len) {
    JS_UpdateStackTop(r->rt);
    JSContext *ctx = JS_NewContext(r->rt);
    if (!ctx) {
        snprintf(r->error, sizeof r->error, "compile: out of memory");
        return NULL;
    }
    uint8_t *copy = NULL;
    JSValue fn = JS_Eval(ctx, src, len, "bundle.js", JS_EVAL_TYPE_GLOBAL | JS_EVAL_FLAG_COMPILE_ONLY);
    if (JS_IsException(fn)) {
        record(r, ctx, "compile", JS_GetException(ctx));
    } else {
        size_t n = 0;
        uint8_t *buf = JS_WriteObject(ctx, &n, fn, JS_WRITE_OBJ_BYTECODE);
        if (buf) {
            copy = malloc(n);
            if (copy) {
                memcpy(copy, buf, n);
                *out_len = n;
            }
            js_free(ctx, buf);
        } else {
            record(r, ctx, "write bytecode", JS_GetException(ctx));
        }
    }
    JS_FreeValue(ctx, fn);
    JS_FreeContext(ctx);
    return copy;
}

QB_API void qb_free(void *p) { free(p); }

// A new context with the bundle evaluated from qb_compile bytecode; renders call globalThis[function]. NULL: see qb_error.
QB_API qb_context *qb_context_new(qb_runtime *r, const uint8_t *bytecode, size_t len, const char *function) {
    JS_UpdateStackTop(r->rt);
    JSContext *ctx = JS_NewContext(r->rt);
    if (!ctx) {
        snprintf(r->error, sizeof r->error, "load bundle: out of memory");
        return NULL;
    }
    JSContext *job;
    if (install_console(ctx, r) < 0) {
        record(r, ctx, "load console", JS_GetException(ctx));
        JS_FreeContext(ctx);
        return NULL;
    }
    JSValue v = JS_ReadObject(ctx, bytecode, len, JS_READ_OBJ_BYTECODE);
    if (!JS_IsException(v)) v = JS_EvalFunction(ctx, v);
    if (JS_IsException(v)) {
        record(r, ctx, "load bundle", JS_GetException(ctx));
        JS_FreeContext(ctx);
        return NULL;
    }
    JS_FreeValue(ctx, v);
    int rc;
    while ((rc = JS_ExecutePendingJob(r->rt, &job)) > 0) {}
    if (rc < 0) {
        record(r, job, "load bundle", JS_GetException(job));
        JS_FreeContext(ctx);
        return NULL;
    }
    JSValue global = JS_GetGlobalObject(ctx);
    JSValue fn = JS_GetPropertyStr(ctx, global, function);
    JS_FreeValue(ctx, global);
    if (!JS_IsFunction(ctx, fn)) {
        snprintf(r->error, sizeof r->error, "load bundle: globalThis.%s is not a function", function);
        JS_FreeValue(ctx, fn);
        JS_FreeContext(ctx);
        return NULL;
    }
    qb_context *c = malloc(sizeof *c);
    if (!c) {
        JS_FreeValue(ctx, fn);
        JS_FreeContext(ctx);
        snprintf(r->error, sizeof r->error, "load bundle: out of memory");
        return NULL;
    }
    c->r = r;
    c->ctx = ctx;
    c->fn = fn;
    c->object_out = NULL;
    return c;
}

QB_API void qb_context_free(qb_context *c) {
    JS_FreeValue(c->ctx, c->fn);
    JS_FreeContext(c->ctx);
    free(c);
}

// Calls the render function with the page JSON and runs pending jobs until its promise (or plain value) settles, then the jobs left.
#ifdef QUICKJS_NG_BUILD
#define qb_is_array(ctx, value) JS_IsArray(value)
#else
#define qb_is_array(ctx, value) (JS_IsArray(ctx, value) > 0)
#endif

// Appends a JS string's UTF-8 to the buffer; 0 with *failure set when it throws or memory runs out.
static int append_text(qb_context *c, JSValueConst value, char **buffer, size_t *length, size_t *capacity, int *failure) {
    size_t size;
    const char *text = JS_ToCStringLen(c->ctx, &size, value);
    if (!text) {
        record(c->r, c->ctx, "render", JS_GetException(c->ctx));
        *failure = classify(c->r);
        return 0;
    }
    if (*length + size > *capacity) {
        size_t grown = (*length + size) * 2;
        char *next = js_realloc(c->ctx, *buffer, grown);
        if (!next) {
            JS_FreeCString(c->ctx, text);
            JS_FreeValue(c->ctx, JS_GetException(c->ctx));
            snprintf(c->r->error, sizeof c->r->error, "render: out of memory");
            *failure = QB_OUT_OF_MEMORY;
            return 0;
        }
        *buffer = next;
        *capacity = grown;
    }
    memcpy(*buffer + *length, text, size);
    *length += size;
    JS_FreeCString(c->ctx, text);
    return 1;
}

// A {head: string[], body: string} result as 0x00, the head's UTF-8 length (u32, little endian), the head entries joined with \n,
// then the body: the HTML itself, so neither JSON.stringify in the bundle nor an unescape in .NET runs.
static const char *render_object(qb_context *c, JSValueConst result, size_t *out_len, int *failure) {
    JSContext *ctx = c->ctx;
    JSValue head = JS_GetPropertyStr(ctx, result, "head"), body = JS_UNDEFINED, entry = JS_UNDEFINED;
    char *buffer = NULL;
    size_t length = 5, capacity = 0;
    int64_t count = 0;
    if (JS_IsException(head) || JS_IsException(body = JS_GetPropertyStr(ctx, result, "body"))) {
        record(c->r, ctx, "render", JS_GetException(ctx));
        *failure = classify(c->r);
        goto fail;
    }
    if (qb_is_array(ctx, head) && JS_IsString(body)) {
        JSValue size = JS_GetPropertyStr(ctx, head, "length");
        int bad = JS_IsException(size) || JS_ToInt64(ctx, &count, size) < 0;
        JS_FreeValue(ctx, size);
        if (bad) {
            record(c->r, ctx, "render", JS_GetException(ctx));
            *failure = classify(c->r);
            goto fail;
        }
    } else {
        snprintf(c->r->error, sizeof c->r->error, "render: the result needs a head array of strings and a body string");
        *failure = QB_ERROR;
        goto fail;
    }
    capacity = 4096;
    if (!(buffer = js_malloc(ctx, capacity))) {
        JS_FreeValue(ctx, JS_GetException(ctx));
        snprintf(c->r->error, sizeof c->r->error, "render: out of memory");
        *failure = QB_OUT_OF_MEMORY;
        goto fail;
    }
    for (int64_t i = 0; i < count; ++i) {
        entry = JS_GetPropertyUint32(ctx, head, (uint32_t)i);
        if (JS_IsException(entry)) {
            record(c->r, ctx, "render", JS_GetException(ctx));
            *failure = classify(c->r);
            goto fail;
        }
        if (!JS_IsString(entry)) {
            snprintf(c->r->error, sizeof c->r->error, "render: the result needs a head array of strings and a body string");
            *failure = QB_ERROR;
            goto fail;
        }
        if (i) {
            if (length == capacity) {
                char *next = js_realloc(ctx, buffer, capacity * 2);
                if (!next) { snprintf(c->r->error, sizeof c->r->error, "render: out of memory"); *failure = QB_OUT_OF_MEMORY; goto fail; }
                buffer = next;
                capacity *= 2;
            }
            buffer[length++] = '\n';
        }
        if (!append_text(c, entry, &buffer, &length, &capacity, failure)) goto fail;
        JS_FreeValue(ctx, entry);
        entry = JS_UNDEFINED;
    }
    uint32_t head_length = (uint32_t)(length - 5);
    buffer[0] = 0;
    for (int b = 0; b < 4; ++b) buffer[1 + b] = (char)((head_length >> (8 * b)) & 0xff);
    if (!append_text(c, body, &buffer, &length, &capacity, failure)) goto fail;
    JS_FreeValue(ctx, head);
    JS_FreeValue(ctx, body);
    c->object_out = buffer;
    *out_len = length;
    return buffer;
fail:
    JS_FreeValue(ctx, entry);
    JS_FreeValue(ctx, head);
    JS_FreeValue(ctx, body);
    if (buffer) js_free(ctx, buffer);
    return NULL;
}

// Returns its string result as UTF-8 (free with qb_release), or NULL with *failure set (QB_*) and the message in qb_error.
QB_API const char *qb_render(qb_context *c, const char *json, size_t len, size_t *out_len, int *failure) {
    qb_runtime *r = c->r;
    JSContext *ctx = c->ctx, *job;
    const char *out = NULL;
    JSValue result = JS_UNDEFINED;
    JSValue p = JS_UNDEFINED;
    int rc;
    JS_UpdateStackTop(r->rt);
    inertia_console_reset(&r->console);
    *failure = QB_OK;
    JSValue arg = JS_NewStringLen(ctx, json, len);
    if (JS_IsException(arg)) { // the page does not fit in the memory limit
        record(r, ctx, "render", JS_GetException(ctx));
        *failure = classify(r);
        goto done;
    }
    p = JS_Call(ctx, c->fn, JS_UNDEFINED, 1, &arg);
    JS_FreeValue(ctx, arg);
    if (JS_IsException(p)) {
        record(r, ctx, "render", JS_GetException(ctx));
        *failure = classify(r);
        goto done;
    }
    // Not a promise: a synchronous render. Bellard's enum has no negative member, so the -1 it returns for a non-promise is compared as int.
    int sync = (int)JS_PromiseState(ctx, p) < 0;
    if (sync) {
        result = JS_DupValue(ctx, p);
    } else {
        while (JS_PromiseState(ctx, p) == JS_PROMISE_PENDING) {
            rc = JS_ExecutePendingJob(r->rt, &job);
            if (rc < 0) {
                record(r, job, "render", JS_GetException(job));
                *failure = classify(r);
                goto done;
            }
            if (rc == 0) {
                snprintf(r->error, sizeof r->error, "render: the promise is still pending with no job left to run");
                *failure = QB_STUCK;
                goto done;
            }
        }
    }
    // Jobs left after the render (a synchronous one may queue them too) run now, under this render's deadline, so the next render
    // starts with an empty queue; one that throws fails this render. A failed render may leave jobs: see qb_jobs_pending.
    while ((rc = JS_ExecutePendingJob(r->rt, &job)) > 0) {}
    if (rc < 0) {
        record(r, job, "render", JS_GetException(job));
        *failure = classify(r);
        goto done;
    }
    if (!sync) { // the promise settled
        if (JS_PromiseState(ctx, p) == JS_PROMISE_REJECTED) {
            record(r, ctx, "render", JS_PromiseResult(ctx, p));
            *failure = classify(r);
            goto done;
        }
        result = JS_PromiseResult(ctx, p);
    }
    if (JS_IsObject(result)) {
        out = render_object(c, result, out_len, failure);
        goto done;
    }
    if (!JS_IsString(result)) {
        snprintf(r->error, sizeof r->error, "render: the render function did not return a string or a {head, body} object");
        *failure = QB_ERROR;
        goto done;
    }
    out = JS_ToCStringLen(ctx, out_len, result);
    if (!out) {
        record(r, ctx, "render", JS_GetException(ctx));
        *failure = classify(r);
    }
done:
    JS_FreeValue(ctx, result);
    JS_FreeValue(ctx, p);
    return out;
}

QB_API void qb_release(qb_context *c, const char *p) {
    if (p && p == c->object_out) {
        js_free(c->ctx, c->object_out);
        c->object_out = NULL;
    } else {
        JS_FreeCString(c->ctx, p);
    }
}
