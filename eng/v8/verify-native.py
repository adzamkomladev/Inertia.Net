"""Check the native library and its statically linked ICU and Temporal data."""
import ctypes
import sys
from pathlib import Path

library = ctypes.CDLL(str(Path(sys.argv[1]).resolve()))
library.iv8_abi_version.restype = ctypes.c_int
library.iv8_version.restype = ctypes.c_char_p
assert library.iv8_abi_version() == 3
version = library.iv8_version().decode("ascii")
assert version.split("-")[0] == "15.8.62.23", version
library.iv8_create.argtypes = [ctypes.c_uint64]
library.iv8_create.restype = ctypes.c_void_p
library.iv8_load.argtypes = [ctypes.c_void_p, ctypes.c_char_p, ctypes.c_int, ctypes.c_char_p, ctypes.c_int]
library.iv8_code_cache.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_int)]
library.iv8_code_cache.restype = ctypes.c_void_p
library.iv8_load.restype = ctypes.c_int
library.iv8_render.argtypes = [ctypes.c_void_p, ctypes.c_char_p, ctypes.c_int,
                                ctypes.c_int, ctypes.POINTER(ctypes.c_int), ctypes.POINTER(ctypes.c_int)]
library.iv8_render.restype = ctypes.c_void_p
library.iv8_free.argtypes = [ctypes.c_void_p]
library.iv8_free.restype = None

worker = library.iv8_create(128 * 1024 * 1024)
assert worker, "Unable to create V8 isolate"
try:
    script = b"""
globalThis.renderInertiaPage = async () => [
    new Intl.NumberFormat('de-DE').format(1234.5),
    Temporal.PlainDate.from('2026-12-08').add({days: 1}).toString()
].join('|');
"""
    assert library.iv8_load(worker, script, len(script), None, 0) == 0
    size = ctypes.c_int()
    status = ctypes.c_int()
    output = library.iv8_render(worker, b"{}", 2, 1024, ctypes.byref(size), ctypes.byref(status))
    assert status.value == 0 and output, status.value
    assert ctypes.string_at(output, size.value) == b"1.234,5|2026-12-09"
    script = b"globalThis.renderInertiaPage = async () => ({head: ['<title>\u00e9</title>', '<meta>'], body: '<div>x</div>'});"
    assert library.iv8_load(worker, script, len(script), None, 0) == 0
    output = library.iv8_render(worker, b"{}", 2, 1024, ctypes.byref(size), ctypes.byref(status))
    head = "<title>\u00e9</title>\n<meta>".encode()
    assert status.value == 0 and output, status.value
    assert ctypes.string_at(output, size.value) == b"\0" + len(head).to_bytes(4, "little") + head + b"<div>x</div>"
    # A second isolate runs the first one's compiled code; data that is no cache is refused and the source compiled instead.
    data = library.iv8_code_cache(worker, ctypes.byref(size))
    assert data and size.value > 64
    cache = ctypes.string_at(data, size.value)
    for candidate in (cache, b"junk" * 64):
        other = library.iv8_create(128 * 1024 * 1024)
        try:
            assert library.iv8_load(other, script, len(script), candidate, len(candidate)) == 0
            output = library.iv8_render(other, b"{}", 2, 1024, ctypes.byref(size), ctypes.byref(status))
            assert status.value == 0 and output, status.value
            assert ctypes.string_at(output, size.value).endswith(b"<div>x</div>")
        finally:
            library.iv8_free(other)
finally:
    library.iv8_free(worker)
print(f"Native V8 {version}, Intl and Temporal passed")
