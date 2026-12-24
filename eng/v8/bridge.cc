#include "bridge.h"
#include "../embedded-console.h"

#include <libplatform/libplatform.h>
#include <v8.h>
#include <unicode/udata.h>

#include <algorithm>
#include <atomic>
#include <memory>
#include <string>

extern "C" const unsigned char iv8_icu_data[];

namespace {
constexpr uint64_t mib = 1024 * 1024;
v8::Platform* platform = nullptr;

bool initialize() {
    // The platform and engine stay loaded for the life of the process.
    static const bool initialized = [] {
        UErrorCode icu_error = U_ZERO_ERROR;
        udata_setCommonData(iv8_icu_data, &icu_error);
        if (U_FAILURE(icu_error)) return false;
        platform = v8::platform::NewDefaultPlatform().release();
        v8::V8::InitializePlatform(platform);
        return v8::V8::Initialize();
    }();
    return initialized;
}

// V8's own allocator keeps backing stores in the sandbox when enabled. Count
// those stores separately from the managed JS heap. Other V8/native memory
// still contributes to process RSS.
class BackingStoreAllocator final : public v8::ArrayBuffer::Allocator {
public:
    explicit BackingStoreAllocator(size_t limit) : limit_(limit) {}

    void* Allocate(size_t length) override { return allocate(length, true); }
    void* AllocateUninitialized(size_t length) override { return allocate(length, false); }
    void Free(void* data, size_t length) override {
        allocator_->Free(data, length);
        used_.fetch_sub(length, std::memory_order_relaxed);
    }

    bool limit_exceeded() const { return limit_exceeded_.load(std::memory_order_relaxed); }

private:
    void* allocate(size_t length, bool zero) {
        auto current = used_.load(std::memory_order_relaxed);
        do {
            if (length > limit_ - current) {
                limit_exceeded_.store(true, std::memory_order_relaxed);
                return nullptr;
            }
        } while (!used_.compare_exchange_weak(current, current + length, std::memory_order_relaxed));
        auto* data = zero ? allocator_->Allocate(length) : allocator_->AllocateUninitialized(length);
        if (!data) used_.fetch_sub(length, std::memory_order_relaxed);
        return data;
    }

    size_t limit_;
    std::atomic<size_t> used_{0};
    std::atomic<bool> limit_exceeded_{false};
    std::unique_ptr<v8::ArrayBuffer::Allocator> allocator_{v8::ArrayBuffer::Allocator::NewDefaultAllocator()};
};

struct Worker {
    std::shared_ptr<BackingStoreAllocator> allocator;
    v8::Isolate* isolate = nullptr;
    v8::Global<v8::Context> context;
    v8::Global<v8::Function> function;
    v8::Global<v8::UnboundScript> script;
    std::atomic<bool> interrupted{false};
    bool heap_limited = false;
    std::string output;
    inertia_console console{};

    int failure(int fallback) const {
        if (heap_limited || allocator->limit_exceeded()) return IV8_HEAP_LIMIT;
        return interrupted.load(std::memory_order_acquire) ? IV8_INTERRUPTED : fallback;
    }

    ~Worker() {
        if (!isolate) return;
        function.Reset();
        script.Reset();
        context.Reset();
        isolate->Dispose();
    }
};

template<uint8_t Level>
void console_write(const v8::FunctionCallbackInfo<v8::Value>& args) {
    auto* isolate = args.GetIsolate();
    auto* worker = static_cast<Worker*>(isolate->GetData(0));
    if (!inertia_console_begin(&worker->console, Level)) return;
    for (int i = 0; i < args.Length() && i < 8; ++i) {
        if (i) inertia_console_append(&worker->console, " ", 1);
        const auto value = args[i];
        if (!value->IsString() && !value->IsNumber() && !value->IsBoolean() &&
            !value->IsNullOrUndefined()) {
            inertia_console_append(&worker->console, "[value]", 7);
            continue;
        }
        v8::Local<v8::String> text;
        if (!value->ToString(isolate->GetCurrentContext()).ToLocal(&text)) break;
        if (text->Length() > 512) {
            inertia_console_append(&worker->console, "[long string]", 13);
            continue;
        }
        char bytes[512];
        auto size = text->WriteUtf8(isolate, bytes, sizeof bytes, v8::String::WriteFlags::kReplaceInvalidUtf8);
        inertia_console_append(&worker->console, bytes, size);
    }
    inertia_console_end(&worker->console);
}

bool install_console(v8::Isolate* isolate, v8::Local<v8::Context> context) {
    const char* names[] = {"log", "info", "warn", "error", "debug"};
    const v8::FunctionCallback callbacks[] = {console_write<0>, console_write<1>, console_write<2>,
                                             console_write<3>, console_write<4>};
    const auto key = v8::String::NewFromUtf8Literal(isolate, "console");
    v8::Local<v8::Value> existing;
    if (!context->Global()->Get(context, key).ToLocal(&existing)) return false;
    auto console = existing->IsObject() ? existing.As<v8::Object>() : v8::Object::New(isolate);
    for (size_t i = 0; i < sizeof names / sizeof *names; ++i) {
        v8::Local<v8::String> name;
        v8::Local<v8::Function> method;
        if (!v8::String::NewFromUtf8(isolate, names[i]).ToLocal(&name) ||
            !v8::Function::New(context, callbacks[i]).ToLocal(&method) ||
            !console->Set(context, name, method).FromMaybe(false)) return false;
    }
    return existing->IsObject() || context->Global()->Set(context, key, console).FromMaybe(false);
}

size_t near_heap_limit(void* data, size_t current, size_t) {
    auto* worker = static_cast<Worker*>(data);
    worker->heap_limited = true;
    worker->isolate->TerminateExecution();
    // Give the current GC and JS stack enough space to unwind after termination.
    return current + std::max<size_t>(current, 16 * mib);
}
}  // namespace

extern "C" int iv8_abi_version(void) { return 3; }
extern "C" const char* iv8_version(void) { return v8::V8::GetVersion(); }

extern "C" void* iv8_create(uint64_t heap_limit) {
    if (heap_limit < 16 * mib || heap_limit > 1024 * mib) return nullptr;
    try {
        if (!initialize()) return nullptr;
        auto worker = std::make_unique<Worker>();
        worker->allocator = std::make_shared<BackingStoreAllocator>(heap_limit);
        v8::Isolate::CreateParams params;
        params.array_buffer_allocator_shared = worker->allocator;
        params.constraints.ConfigureDefaultsFromHeapSize(0, heap_limit);
        auto* isolate = v8::Isolate::New(params);
        if (!isolate) return nullptr;
        worker->isolate = isolate;
        isolate->SetData(0, worker.get());
        isolate->SetMicrotasksPolicy(v8::MicrotasksPolicy::kExplicit);
        isolate->AddNearHeapLimitCallback(near_heap_limit, worker.get());
        return worker.release();
    } catch (...) {
        return nullptr;
    }
}

extern "C" int iv8_load(void* handle, const uint8_t* bundle, int length, const uint8_t* cache, int cache_length) {
    auto* worker = static_cast<Worker*>(handle);
    if (!worker || !bundle || length <= 0) return IV8_EXECUTION_ERROR;
    if (auto stopped = worker->failure(IV8_OK); stopped != IV8_OK) return stopped;
    auto* isolate = worker->isolate;
    v8::Isolate::Scope entered(isolate);
    v8::HandleScope handles(isolate);
    auto context = v8::Context::New(isolate);
    v8::Context::Scope active(context);
    v8::TryCatch errors(isolate);
    if (!install_console(isolate, context)) return worker->failure(IV8_EXECUTION_ERROR);
    v8::Local<v8::String> text;
    v8::Local<v8::Script> script;
    v8::Local<v8::Value> function;
    if (!v8::String::NewFromUtf8(isolate, reinterpret_cast<const char*>(bundle),
                                 v8::NewStringType::kNormal, length).ToLocal(&text)) {
        return worker->failure(IV8_EXECUTION_ERROR);
    }
    // V8 checks the cache against its version, its flags and the source, and compiles the source when they do not match.
    const bool cached = cache && cache_length > 0;
    v8::ScriptCompiler::Source source(text, cached ? new v8::ScriptCompiler::CachedData(cache, cache_length) : nullptr);
    if (!v8::ScriptCompiler::Compile(context, &source, cached ? v8::ScriptCompiler::kConsumeCodeCache
                                                            : v8::ScriptCompiler::kNoCompileOptions).ToLocal(&script) ||
        script->Run(context).IsEmpty() ||
        !context->Global()->Get(context, v8::String::NewFromUtf8Literal(isolate, "renderInertiaPage"))
             .ToLocal(&function) || !function->IsFunction()) {
        return worker->failure(IV8_EXECUTION_ERROR);
    }
    isolate->PerformMicrotaskCheckpoint();
    if (auto stopped = worker->failure(IV8_OK); stopped != IV8_OK) return stopped;
    worker->context.Reset(isolate, context);
    worker->function.Reset(isolate, function.As<v8::Function>());
    worker->script.Reset(isolate, script->GetUnboundScript());
    return IV8_OK;
}

extern "C" const uint8_t* iv8_code_cache(void* handle, int* length) {
    *length = 0;
    auto* worker = static_cast<Worker*>(handle);
    if (!worker || worker->script.IsEmpty() || worker->failure(IV8_OK) != IV8_OK) return nullptr;
    auto* isolate = worker->isolate;
    v8::Isolate::Scope entered(isolate);
    v8::HandleScope handles(isolate);
    std::unique_ptr<v8::ScriptCompiler::CachedData> data(v8::ScriptCompiler::CreateCodeCache(worker->script.Get(isolate)));
    if (!data || data->length <= 0) return nullptr;
    try {
        worker->output.assign(reinterpret_cast<const char*>(data->data), static_cast<size_t>(data->length));
    } catch (...) {
        return nullptr;
    }
    *length = data->length;
    return reinterpret_cast<const uint8_t*>(worker->output.data());
}

// Writes a {head: string[], body: string} result as 0x00, the head's UTF-8 length (u32, little endian), the head entries joined
// with \n, then the body: the HTML itself, so neither JSON.stringify in the bundle nor an unescape in .NET runs.
static const uint8_t* render_object(Worker* worker, v8::Local<v8::Context> context, v8::Local<v8::Object> result,
                                    int max_response_bytes, int* output_length, int* status) {
    auto* isolate = worker->isolate;
    v8::Local<v8::Value> head, body;
    if (!result->Get(context, v8::String::NewFromUtf8Literal(isolate, "head")).ToLocal(&head) ||
        !result->Get(context, v8::String::NewFromUtf8Literal(isolate, "body")).ToLocal(&body)) {
        *status = worker->failure(IV8_EXECUTION_ERROR);
        return nullptr;
    }
    if (!head->IsArray() || !body->IsString()) {
        *status = worker->failure(IV8_INVALID_RESPONSE);
        return nullptr;
    }
    auto entries = head.As<v8::Array>();
    const auto count = entries->Length();
    const auto limit = static_cast<size_t>(max_response_bytes);
    worker->output.assign(5, '\0');
    auto append = [&](v8::Local<v8::String> text) {
        const auto start = worker->output.size();
        const auto size = static_cast<size_t>(text->Utf8Length(isolate));
        if (size > limit || start + size > limit) return false;
        worker->output.resize(start + size);
        const auto written = text->WriteUtf8(isolate, worker->output.data() + start, size,
                                             v8::String::WriteFlags::kReplaceInvalidUtf8);
        worker->output.resize(start + written);
        return true;
    };
    try {
        for (uint32_t i = 0; i < count; ++i) {
            v8::Local<v8::Value> entry;
            if (!entries->Get(context, i).ToLocal(&entry)) {
                *status = worker->failure(IV8_EXECUTION_ERROR);
                return nullptr;
            }
            if (!entry->IsString()) {
                *status = worker->failure(IV8_INVALID_RESPONSE);
                return nullptr;
            }
            if (i) worker->output.push_back('\n');
            if (!append(entry.As<v8::String>())) {
                *status = IV8_OUTPUT_TOO_LARGE;
                return nullptr;
            }
        }
        const auto head_length = static_cast<uint32_t>(worker->output.size() - 5);
        for (int b = 0; b < 4; ++b) worker->output[1 + b] = static_cast<char>((head_length >> (8 * b)) & 0xff);
        if (!append(body.As<v8::String>())) {
            *status = IV8_OUTPUT_TOO_LARGE;
            return nullptr;
        }
    } catch (...) {
        *status = IV8_EXECUTION_ERROR;
        return nullptr;
    }
    *status = worker->failure(IV8_OK);
    if (*status != IV8_OK) return nullptr;
    *output_length = static_cast<int>(worker->output.size());
    return reinterpret_cast<const uint8_t*>(worker->output.data());
}

extern "C" const uint8_t* iv8_render(void* handle, const uint8_t* page, int length,
                                    int max_response_bytes, int* output_length, int* status) {
    *output_length = 0;
    auto* worker = static_cast<Worker*>(handle);
    if (worker) inertia_console_reset(&worker->console);
    if (!worker || !page || length <= 0 || max_response_bytes <= 0 || worker->function.IsEmpty()) {
        *status = IV8_EXECUTION_ERROR;
        return nullptr;
    }
    *status = worker->failure(IV8_OK);
    if (*status != IV8_OK) return nullptr;
    auto* isolate = worker->isolate;
    v8::Isolate::Scope entered(isolate);
    v8::HandleScope handles(isolate);
    auto context = worker->context.Get(isolate);
    v8::Context::Scope active(context);
    v8::TryCatch errors(isolate);
#ifdef INERTIA_V8_PUMP_FOREGROUND
    v8::platform::PumpMessageLoop(platform, isolate);
    *status = worker->failure(IV8_OK);
    if (*status != IV8_OK) return nullptr;
#endif
    v8::Local<v8::String> text;
    if (!v8::String::NewFromUtf8(isolate, reinterpret_cast<const char*>(page),
                                 v8::NewStringType::kNormal, length).ToLocal(&text)) {
        *status = worker->failure(IV8_EXECUTION_ERROR);
        return nullptr;
    }
    v8::Local<v8::Value> args[] = {text}, result;
    if (!worker->function.Get(isolate)->Call(context, v8::Undefined(isolate), 1, args).ToLocal(&result)) {
        *status = worker->failure(IV8_EXECUTION_ERROR);
        return nullptr;
    }
    isolate->PerformMicrotaskCheckpoint();
    *status = worker->failure(IV8_OK);
    if (*status != IV8_OK) return nullptr;
    if (result->IsPromise()) {
        auto promise = result.As<v8::Promise>();
        if (promise->State() != v8::Promise::kFulfilled) {
            *status = IV8_EXECUTION_ERROR;
            return nullptr;
        }
        result = promise->Result();
    }
    if (result->IsObject() && !result->IsString()) {
        return render_object(worker, context, result.As<v8::Object>(), max_response_bytes, output_length, status);
    }
    if (!result->IsString()) {
        *status = IV8_INVALID_RESPONSE;
        return nullptr;
    }

    auto str = result.As<v8::String>();
    const auto size = static_cast<size_t>(str->Utf8Length(isolate));
    if (!size) {
        *status = IV8_INVALID_RESPONSE;
        return nullptr;
    }
    if (size > static_cast<size_t>(max_response_bytes)) {
        *status = IV8_OUTPUT_TOO_LARGE;
        return nullptr;
    }
    try {
        worker->output.resize(size);
    } catch (...) {
        *status = IV8_EXECUTION_ERROR;
        return nullptr;
    }
    // The parser receives a byte span. Replace unpaired JS surrogates and omit
    // the terminator so output_length is exactly the payload length.
    auto written = str->WriteUtf8(isolate, worker->output.data(), size,
                                  v8::String::WriteFlags::kReplaceInvalidUtf8);
    *status = worker->failure(IV8_OK);
    if (*status != IV8_OK) return nullptr;
    *output_length = static_cast<int>(written);
    return reinterpret_cast<const uint8_t*>(worker->output.data());
}

extern "C" void iv8_interrupt(void* handle) {
    auto* worker = static_cast<Worker*>(handle);
    if (!worker) return;
    worker->interrupted.store(true, std::memory_order_release);
    worker->isolate->TerminateExecution();
}

extern "C" void iv8_free(void* handle) { delete static_cast<Worker*>(handle); }

extern "C" void iv8_console_enable(void* handle) { static_cast<Worker*>(handle)->console.enabled = 1; }

extern "C" const uint8_t* iv8_console_read(void* handle, int* length) {
    auto& console = static_cast<Worker*>(handle)->console;
    *length = static_cast<int>(console.length);
    return console.bytes;
}
