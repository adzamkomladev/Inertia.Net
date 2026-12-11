// One-off: what the old serializer path (source-generated Dictionary<string, ViteManifestChunk> from a stream) did with each input of
// the new reader's tests (T5).
using System.Text.Json;
using System.Text.Json.Serialization;
string[] inputs = ["", "[]", "{\"a\":{\"isEntry\":\"yes\"}}", "{\"a\":{\"css\":\"a.css\"}}", "{\"a\":{\"file\":1}}", "{\"a\":[]}", "{\"a\":{}} x", "{\"a\":{\"file\":\"a.js\"}", "{\"a\":{}, }", "{/* c */\"a\":{}}", "null", "{}",
  "﻿{\"a.js\":{\"file\":\"a-1.js\",\"src\":\"a.js\",\"isEntry\":true,\"css\":[\"a.css\"],\"imports\":[\"_v.js\"],\"extra\":{\"x\":[1,{\"file\":\"no\"}]},\"fi\\u006ce\":\"a-2.js\",\"integrity\":null},\"n\":null,\"_v.js\":{\"file\":\"v.js\",\"isDynamicEntry\":true,\"dynamicImports\":[],\"assets\":null,\"name\":\"v\",\"File\":\"case\"}}"];
foreach (var i in inputs)
{
    try
    {
        var d = JsonSerializer.Deserialize(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(i)), Ctx.Default.DictionaryStringChunk);
        Console.WriteLine($"OK   {i.Length,4} {(d is null ? "null" : string.Join(";", d.Select(kv => kv.Key + "=" + (kv.Value is null ? "null" : $"{kv.Value.File}|{kv.Value.Src}|{kv.Value.IsEntry}|{kv.Value.IsDynamicEntry}|{kv.Value.Name}|{kv.Value.Css?.Length}|{kv.Value.Imports?.Length}|{kv.Value.DynamicImports?.Length}|{kv.Value.Assets?.Length}|{kv.Value.Integrity}"))))}");
    }
    catch (Exception e) { Console.WriteLine($"FAIL {i.Length,4} {e.GetType().Name}"); }
}

internal sealed class Chunk
{
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("src")] public string? Src { get; set; }
    [JsonPropertyName("css")] public string[]? Css { get; set; }
    [JsonPropertyName("assets")] public string[]? Assets { get; set; }
    [JsonPropertyName("isEntry")] public bool IsEntry { get; set; }
    [JsonPropertyName("name")] public string? Name { get; set; }
    [JsonPropertyName("isDynamicEntry")] public bool IsDynamicEntry { get; set; }
    [JsonPropertyName("imports")] public string[]? Imports { get; set; }
    [JsonPropertyName("dynamicImports")] public string[]? DynamicImports { get; set; }
    [JsonPropertyName("integrity")] public string? Integrity { get; set; }
}

[JsonSerializable(typeof(Dictionary<string, Chunk>))]
internal sealed partial class Ctx : JsonSerializerContext;
