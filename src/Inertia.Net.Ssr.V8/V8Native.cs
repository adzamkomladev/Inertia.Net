using System.Runtime.InteropServices;

namespace Inertia.Net;

internal static partial class V8Native
{
    private const string Library = "inertia_v8";
    internal const int Abi = 3;

    internal enum Status
    {
        Ok,
        ScriptError,
        Interrupted,
        HeapLimit,
        InvalidOutput,
        ResponseTooLarge,
    }

    [LibraryImport(Library, EntryPoint = "iv8_abi_version")]
    internal static partial int AbiVersion();

    [LibraryImport(Library, EntryPoint = "iv8_create")]
    internal static partial nint Create(ulong heapLimit);

    [LibraryImport(Library, EntryPoint = "iv8_console_enable")]
    internal static partial void EnableConsole(nint worker);

    [LibraryImport(Library, EntryPoint = "iv8_console_read")]
    internal static unsafe partial byte* ReadConsole(nint worker, out int length);

    [LibraryImport(Library, EntryPoint = "iv8_load")]
    internal static unsafe partial Status Load(nint worker, byte* script, int length, byte* cache, int cacheLength);

    [LibraryImport(Library, EntryPoint = "iv8_code_cache")]
    internal static unsafe partial byte* CodeCache(nint worker, out int length);

    [LibraryImport(Library, EntryPoint = "iv8_render")]
    internal static unsafe partial byte* Render(nint worker, byte* page, int length, int maxResponseBytes,
        out int responseLength, out Status status);

    [LibraryImport(Library, EntryPoint = "iv8_interrupt")]
    internal static partial void Interrupt(nint worker);

    [LibraryImport(Library, EntryPoint = "iv8_free")]
    internal static partial void Free(nint worker);
}
