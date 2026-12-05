// QuickJS has no Web APIs. While rendering, @inertiajs/core builds link URLs with URL and URLSearchParams and checks props with
// instanceof File, Blob, FileList and FormData: URL comes from core-js, and the others only need to exist (nothing on the server is one).
import 'core-js/actual/url'
import 'core-js/actual/url-search-params'

for (const name of ['FormData', 'Blob', 'File', 'FileList']) (globalThis as Record<string, unknown>)[name] ??= class {}
