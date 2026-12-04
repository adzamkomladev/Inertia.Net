// Minimal C bridge used by the SSR engine benchmark harness. It compiles against both Bellard's QuickJS and quickjs-ng.
// A qb_runtime is owned by ONE thread at a time; every entry point calls JS_UpdateStackTop because the host may move it.
#include "quickjs.h"
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>

typedef struct {
    JSRuntime *rt;
    int64_t deadline_ns; // 0 = no deadline
    size_t gc_threshold; // 0 = engine default
    char error[4096];
} qb_runtime;

typedef struct {
    qb_runtime *r;
    JSContext *ctx;
    JSValue fn;
} qb_context;

static int64_t now_ns(void) {
    struct timespec t;
    clock_gettime(CLOCK_MONOTONIC, &t);
    return (int64_t)t.tv_sec * 1000000000LL + t.tv_nsec;
}

// First parameter is JSRuntime* in Bellard's QuickJS and JSContext* in quickjs-ng; unused either way.
static int on_interrupt(void *unused, void *opaque) {
    (void)unused;
    qb_runtime *r = opaque;
    return r->deadline_ns != 0 && now_ns() > r->deadline_ns;
}

// Records `what: value` plus its stack (if any) as the runtime's last error. Frees `value`.
static void record(qb_runtime *r, JSContext *ctx, const char *what, JSValue value) {
    const char *msg = JS_ToCString(ctx, value);
    const char *stack = NULL;
    JSValue s = JS_UNDEFINED;
    if (JS_IsObject(value)) {
        s = JS_GetPropertyStr(ctx, value, "stack");
        if (!JS_IsUndefined(s)) stack = JS_ToCString(ctx, s);
    }
    snprintf(r->error, sizeof r->error, "%s: %s%s%s", what, msg ? msg : "(not a string)", stack ? "\n" : "", stack ? stack : "");
    if (stack) JS_FreeCString(ctx, stack);
    if (msg) JS_FreeCString(ctx, msg);
    JS_FreeValue(ctx, s);
    JS_FreeValue(ctx, value);
}

const char *qb_error(qb_runtime *r) { return r->error; }

qb_runtime *qb_runtime_new(size_t memory_limit, size_t max_stack) {
    qb_runtime *r = calloc(1, sizeof *r);
    r->rt = JS_NewRuntime();
    if (memory_limit) JS_SetMemoryLimit(r->rt, memory_limit);
    if (max_stack) JS_SetMaxStackSize(r->rt, max_stack);
    JS_SetInterruptHandler(r->rt, (JSInterruptHandler *)on_interrupt, r);
    return r;
}

void qb_runtime_free(qb_runtime *r) {
    JS_FreeRuntime(r->rt);
    free(r);
}

// Allocation threshold that triggers the cycle collector; (size_t)-1 turns automatic cycle collection off. QuickJS resets the
// threshold to 1.5x the live heap after every collection, so qb_render re-applies it before each render.
void qb_set_gc_threshold(qb_runtime *r, size_t threshold) {
    r->gc_threshold = threshold;
    JS_SetGCThreshold(r->rt, threshold);
}

void qb_gc(qb_runtime *r) {
    JS_UpdateStackTop(r->rt);
    JS_RunGC(r->rt);
}

// Bytes malloc'ed by the runtime (all its contexts), as JS_ComputeMemoryUsage reports them.
int64_t qb_memory(qb_runtime *r) {
    JSMemoryUsage s;
    JS_ComputeMemoryUsage(r->rt, &s);
    return s.malloc_size;
}

// Compiles a global script to bytecode. src must be NUL-terminated at src[len]. Free the result with qb_free.
uint8_t *qb_compile(qb_runtime *r, const char *src, size_t len, size_t *out_len) {
    JS_UpdateStackTop(r->rt);
    JSContext *ctx = JS_NewContext(r->rt);
    uint8_t *copy = NULL;
    JSValue fn = JS_Eval(ctx, src, len, "embedded.js", JS_EVAL_TYPE_GLOBAL | JS_EVAL_FLAG_COMPILE_ONLY);
    if (JS_IsException(fn)) {
        record(r, ctx, "compile", JS_GetException(ctx));
    } else {
        size_t n = 0;
        uint8_t *buf = JS_WriteObject(ctx, &n, fn, JS_WRITE_OBJ_BYTECODE);
        if (buf) {
            copy = malloc(n);
            memcpy(copy, buf, n);
            *out_len = n;
            js_free(ctx, buf);
        } else {
            record(r, ctx, "write bytecode", JS_GetException(ctx));
        }
    }
    JS_FreeValue(ctx, fn);
    JS_FreeContext(ctx);
    return copy;
}

void qb_free(void *p) { free(p); }

static void drain_jobs(JSRuntime *rt) {
    JSContext *job;
    while (JS_ExecutePendingJob(rt, &job) > 0) {}
}

// New context with the bundle evaluated (from source, NUL-terminated at code[len], or from qb_compile bytecode); renders call
// globalThis[function] (renderInertiaPage, or renderInertiaPageRaw to skip the JSON envelope).
qb_context *qb_context_new(qb_runtime *r, const uint8_t *code, size_t len, int is_bytecode, const char *function) {
    JS_UpdateStackTop(r->rt);
    JSContext *ctx = JS_NewContext(r->rt);
    JSValue v = is_bytecode
        ? JS_ReadObject(ctx, code, len, JS_READ_OBJ_BYTECODE)
        : JS_Eval(ctx, (const char *)code, len, "embedded.js", JS_EVAL_TYPE_GLOBAL);
    if (is_bytecode && !JS_IsException(v)) v = JS_EvalFunction(ctx, v);
    if (JS_IsException(v)) {
        record(r, ctx, "load bundle", JS_GetException(ctx));
        JS_FreeContext(ctx);
        return NULL;
    }
    JS_FreeValue(ctx, v);
    drain_jobs(r->rt);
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
    c->r = r;
    c->ctx = ctx;
    c->fn = fn;
    return c;
}

void qb_context_free(qb_context *c) {
    JS_FreeValue(c->ctx, c->fn);
    JS_FreeContext(c->ctx);
    free(c);
}

// Calls renderInertiaPage(json) and runs pending jobs until its promise settles. Returns UTF-8 (free with qb_release) or NULL
// (see qb_error). leftover_jobs gets the number of jobs still queued after the promise settled (they are run, then counted).
const char *qb_render(qb_context *c, const char *json, size_t len, int timeout_ms, size_t *out_len, int *leftover_jobs) {
    qb_runtime *r = c->r;
    JSContext *ctx = c->ctx, *job;
    const char *out = NULL;
    JS_UpdateStackTop(r->rt);
    if (r->gc_threshold) JS_SetGCThreshold(r->rt, r->gc_threshold);
    r->deadline_ns = timeout_ms > 0 ? now_ns() + (int64_t)timeout_ms * 1000000 : 0;
    JSValue arg = JS_NewStringLen(ctx, json, len);
    JSValue p = JS_Call(ctx, c->fn, JS_UNDEFINED, 1, &arg);
    JS_FreeValue(ctx, arg);
    *leftover_jobs = 0;
    if (JS_IsException(p)) {
        record(r, ctx, "render", JS_GetException(ctx));
        goto done;
    }
    while (JS_PromiseState(ctx, p) == JS_PROMISE_PENDING) {
        int rc = JS_ExecutePendingJob(r->rt, &job);
        if (rc < 0) { record(r, job, "render job", JS_GetException(job)); goto done; }
        if (rc == 0) { snprintf(r->error, sizeof r->error, "render: promise still pending with no jobs left"); goto done; }
    }
    while (JS_ExecutePendingJob(r->rt, &job) > 0) (*leftover_jobs)++;
    if (JS_PromiseState(ctx, p) == JS_PROMISE_REJECTED) {
        record(r, ctx, "render rejected", JS_PromiseResult(ctx, p));
        goto done;
    }
    JSValue v = JS_PromiseResult(ctx, p);
    out = JS_ToCStringLen(ctx, out_len, v);
    JS_FreeValue(ctx, v);
done:
    JS_FreeValue(ctx, p);
    r->deadline_ns = 0;
    return out;
}

void qb_release(qb_context *c, const char *p) { JS_FreeCString(c->ctx, p); }
