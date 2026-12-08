using System.Runtime.InteropServices;

namespace Inertia.Net;

/// <summary>The bridge library built from eng/quickjs/bridge.c; every signature is blittable.</summary>
internal static unsafe partial class QuickJsNative
{
    private const string Library = "inertia_quickjs";

    // qb_render failure kinds.
    public const int Ok = 0;
    public const int Error = 1;
    public const int Interrupted = 2;
    public const int OutOfMemory = 3;
    public const int Stuck = 4;

    [LibraryImport(Library)]
    public static partial nint qb_runtime_new(nuint memoryLimit, nuint maxStack);

    [LibraryImport(Library)]
    public static partial void qb_runtime_free(nint runtime);

    [LibraryImport(Library)]
    public static partial void qb_interrupt(nint runtime);

    [LibraryImport(Library)]
    public static partial void qb_clear_interrupt(nint runtime);

    [LibraryImport(Library)]
    public static partial void qb_console_enable(nint runtime);

    [LibraryImport(Library)]
    public static partial byte* qb_console_read(nint runtime, out int length);

    [LibraryImport(Library)]
    public static partial int qb_jobs_pending(nint runtime);

    [LibraryImport(Library)]
    public static partial long qb_memory(nint runtime);

    [LibraryImport(Library)]
    public static partial byte* qb_error(nint runtime);

    [LibraryImport(Library)]
    public static partial byte* qb_compile(nint runtime, byte* source, nuint length, nuint* outLength);

    [LibraryImport(Library)]
    public static partial void qb_free(byte* pointer);

    [LibraryImport(Library)]
    public static partial nint qb_context_new(nint runtime, byte* bytecode, nuint length, byte* function);

    [LibraryImport(Library)]
    public static partial void qb_context_free(nint context);

    [LibraryImport(Library)]
    public static partial byte* qb_render(nint context, byte* json, nuint length, nuint* outLength, int* failure);

    [LibraryImport(Library)]
    public static partial void qb_release(nint context, byte* pointer);

    /// <summary>The runtime's last error message.</summary>
    public static string LastError(nint runtime) => Marshal.PtrToStringUTF8((nint)qb_error(runtime)) ?? "";
}
