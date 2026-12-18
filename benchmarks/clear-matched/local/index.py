"""Generate just the test variant in obj; leave the linked baseline untouched."""
from pathlib import Path

source = Path("../../../src/Inertia.Net/InertiaLocalCache.cs").read_text()
source = source[:source.index("/// <summary>Settings for the in-process cache")]
source = source.replace("InertiaLocalCache", "IndexedLocalCache")


def insert(after, code):
    global source
    if source.count(after) != 1:
        raise ValueError(f"source changed: {after}")
    source = source.replace(after, after + "\n" + code)


insert("Entry> _entries = new();",
       "    private readonly ConcurrentDictionary<InertiaCacheKey, Entry>[] _byKind = [new(), new()];")
insert("_entries[key] = entry;", "            _byKind[(int)key.Kind][key] = entry;")
insert("if (!_entries.TryRemove(key, out var old)) return;",
       "        _byKind[(int)key.Kind].TryRemove(key, out _);")
insert("_entries.Clear();", "            foreach (var index in _byKind) index.Clear();")
anchor = "// Scan outside the write lock. Remove only the exact entry observed by this scan."
insert(anchor, """        var candidates = tag switch
        {
            InertiaCacheTags.Props => _byKind[(int)InertiaCacheEntryKind.Prop],
            InertiaCacheTags.Ssr => _byKind[(int)InertiaCacheEntryKind.Ssr],
            _ => _entries
        };""")
start = source.index(anchor)
source = source[:start] + source[start:].replace("pair in _entries", "pair in candidates", 1)
Path("obj/IndexedLocalCache.cs").write_text(source)
