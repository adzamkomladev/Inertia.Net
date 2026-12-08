// Benchmark only. One isolate per dedicated thread, trusted fixture bundles only.
#include <v8.h>
#include <libplatform/libplatform.h>
#include <cstdio>
#include <cstdlib>
#include <dlfcn.h>
#include <memory>
#include <string>
#include <fstream>
#include <iterator>

using namespace v8;

static Platform* foreground_platform;

struct Worker {
    std::unique_ptr<ArrayBuffer::Allocator> allocator{ArrayBuffer::Allocator::NewDefaultAllocator()};
    Isolate* isolate;
    Global<Context> context;
    Global<Function> render;
    std::string output;
    bool pump_foreground = false;

    Worker() {
        Isolate::CreateParams params;
        params.array_buffer_allocator = allocator.get();
        if (auto profile = std::getenv("BENCH_HEAP")) {
            params.constraints.ConfigureDefaultsFromHeapSize(0, 128ull << 20);
            if (std::string(profile) == "small")
                params.constraints.set_max_young_generation_size_in_bytes(4ull << 20);
            pump_foreground = std::string(profile) == "pump";
        }
        isolate = Isolate::New(params);
        isolate->SetMicrotasksPolicy(MicrotasksPolicy::kExplicit);
    }

    ~Worker() {
        render.Reset();
        context.Reset();
        isolate->Dispose();
    }
};

extern "C" const char* bench_init() {
    static auto platform = platform::NewDefaultPlatform();
    foreground_platform = platform.get();
    V8::InitializePlatform(platform.get());
    V8::Initialize();
    return V8::GetVersion();
}

static void report(Isolate* isolate, Local<Value> problem) {
    if (problem.IsEmpty()) return;
    String::Utf8Value text(isolate, problem);
    if (*text) std::fprintf(stderr, "V8: %s\n", *text);
}

extern "C" Worker* bench_new(const char* source, int length) {
    auto worker = std::make_unique<Worker>();
    auto iso = worker->isolate;
    Isolate::Scope entered(iso);
    HandleScope handles(iso);
    auto ctx = Context::New(iso);
    Context::Scope active(ctx);
    TryCatch errors(iso);
    Local<String> code;
    Local<Script> script;
    Local<Value> fn;
    if (!String::NewFromUtf8(iso, source, NewStringType::kNormal, length).ToLocal(&code) ||
        !Script::Compile(ctx, code).ToLocal(&script) || script->Run(ctx).IsEmpty() ||
        !ctx->Global()->Get(ctx, String::NewFromUtf8Literal(iso, "renderInertiaPage")).ToLocal(&fn) ||
        !fn->IsFunction()) {
        report(iso, errors.Exception());
        return nullptr;
    }
    iso->PerformMicrotaskCheckpoint();
    worker->context.Reset(iso, ctx);
    worker->render.Reset(iso, fn.As<Function>());
    return worker.release();
}

extern "C" const char* bench_render(Worker* w, const char* page, int length, int* size) {
    auto iso = w->isolate;
    Isolate::Scope entered(iso);
    if (w->pump_foreground)
        platform::PumpMessageLoop(foreground_platform, iso, platform::MessageLoopBehavior::kDoNotWait);
    HandleScope handles(iso);
    auto ctx = w->context.Get(iso);
    Context::Scope active(ctx);
    TryCatch errors(iso);
    Local<String> input;
    if (!String::NewFromUtf8(iso, page, NewStringType::kNormal, length).ToLocal(&input)) return nullptr;
    Local<Value> args[] = {input}, result;
    if (!w->render.Get(iso)->Call(ctx, Undefined(iso), 1, args).ToLocal(&result)) {
        report(iso, errors.Exception());
        return nullptr;
    }
    iso->PerformMicrotaskCheckpoint();
    if (result->IsPromise()) {
        auto promise = result.As<Promise>();
        if (promise->State() == Promise::kPending) return nullptr;
        result = promise->Result();
        if (promise->State() == Promise::kRejected) {
            report(iso, result);
            return nullptr;
        }
    }
    if (!result->IsString()) return nullptr;
    auto text = result.As<String>();
    w->output.resize(text->Utf8Length(iso));
    *size = static_cast<int>(text->WriteUtf8(iso, w->output.data(), w->output.size()));
    return w->output.data();
}

extern "C" void bench_free(Worker* worker) { delete worker; }

// The prebuilt V8 archive uses executable-local TLS. Host .NET in this
// executable and resolve the four exported C entry points from it.
int main(int argc, char** argv) {
    if (argc == 4 && std::string(argv[1]) == "--heap") {
        auto read = [](const char* path) {
            std::ifstream file(path);
            return std::string(std::istreambuf_iterator<char>(file), {});
        };
        auto bundle = read(argv[2]), page = read(argv[3]);
        bench_init();
        std::unique_ptr<Worker> worker(bench_new(bundle.data(), bundle.size()));
        if (!worker || page.empty()) return 1;
        auto iso = worker->isolate;
        Isolate::Scope entered(iso);
        std::string golden;
        auto stats = [&](int count, const char* stage) {
            HeapStatistics h;
            iso->GetHeapStatistics(&h);
            std::printf("%d,%s,%zu,%zu,%zu,%zu\n", count, stage, h.used_heap_size(),
                        h.total_physical_size(), h.heap_size_limit(), h.external_memory());
        };
        stats(0, "init");
        for (int i = 1; i <= 4000; ++i) {
            int size = 0;
            auto result = bench_render(worker.get(), page.data(), page.size(), &size);
            if (!result || !size) return 1;
            if (i == 1) golden.assign(result, size);
            if (golden.compare(0, golden.size(), result, size)) return 1;
            if (i % 100 == 0) stats(i, "render");
            if (i % 2000 == 0) {
                iso->LowMemoryNotification();
                stats(i, "collected");
            }
        }
        return 0;
    }
    if (argc == 9 && std::string(argv[8]) == "aot") {
        auto library = dlopen(argv[1], RTLD_NOW | RTLD_LOCAL);
        if (!library) { std::fprintf(stderr, "%s\n", dlerror()); return 2; }
        using Run = int (*)(char**, decltype(&bench_init), decltype(&bench_new),
                            decltype(&bench_render), decltype(&bench_free));
        auto run = reinterpret_cast<Run>(dlsym(library, "run_benchmark"));
        if (!run) { std::fprintf(stderr, "%s\n", dlerror()); return 2; }
        return run(argv + 2, bench_init, bench_new, bench_render, bench_free);
    }
    auto fxr = std::getenv("BENCH_HOSTFXR");
    if (!fxr) return 2;
    auto handle = dlopen(fxr, RTLD_NOW | RTLD_LOCAL);
    if (!handle) { std::fprintf(stderr, "%s\n", dlerror()); return 2; }
    using Main = int (*)(int, const char**, const char*, const char*, const char*);
    auto run = reinterpret_cast<Main>(dlsym(handle, "hostfxr_main_startupinfo"));
    if (!run || argc < 2) return 2;
    return run(argc - 1, const_cast<const char**>(argv + 1), argv[0], std::getenv("DOTNET_ROOT"), argv[1]);
}
