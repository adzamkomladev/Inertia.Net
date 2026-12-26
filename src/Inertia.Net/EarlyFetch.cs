using System.Buffers;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace Inertia.Net;

/// <summary>
/// The inline script of <see cref="InertiaOptions.FetchDeferredPropsEarly"/>: it requests each deferred group with the headers the client will
/// use, and leaves the responses in <c>window.__inertiaEarly</c> for the <c>inertia-props.ts</c> helper.
/// </summary>
internal sealed class EarlyFetch(string component, string version, List<string> groups, string? once)
{
    /// <summary>The page's script, once: whoever writes the first tag of the head takes it.</summary>
    public static EarlyFetch? Take(HttpContext httpContext)
    {
        if (httpContext.Features.Get<InertiaFeature>() is not { EarlyFetch: { } script } feature) return null;
        feature.EarlyFetch = null;
        return script;
    }

    public void Write(IBufferWriter<byte> writer, string? nonce)
    {
        writer.Write("<script"u8);
        Utf8Output.Write(writer, CspNonce.Attribute(nonce));
        // Going back or forward restores the page from history, deferred props included.
        writer.Write(""">(function(p){var n=performance.getEntriesByType("navigation")[0];if(n&&n.type==="back_forward")return;var u=location.href.split("#")[0],c=new AbortController(),e=window.__inertiaEarly={url:u,component:p.component,version:p.version,once:p.once,controller:c,groups:Object.create(null)};setTimeout(function(){c.abort();for(var k in e.groups)delete e.groups[k]},30000);p.groups.forEach(function(o){var h={"Cache-Control":"no-cache","X-Inertia":"true","X-Requested-With":"XMLHttpRequest",Accept:"text/html, application/xhtml+xml","X-Inertia-Partial-Component":p.component,"X-Inertia-Partial-Data":o,"X-Inertia-Held-Props":"none"};if(p.once)h["X-Inertia-Except-Once-Props"]=p.once;if(p.version)h["X-Inertia-Version"]=p.version;e.groups[o]=fetch(u,{credentials:"same-origin",mode:"same-origin",redirect:"error",signal:c.signal,headers:h}).then(function(r){if(r.status!==200||!r.headers.get("X-Inertia"))return null;return r.text().then(function(d){return{status:r.status,data:d,headers:Object.fromEntries(r.headers)}})}).catch(function(){return null})})})("""u8);
        using (var json = new Utf8JsonWriter(writer)) // the default encoder escapes '<', so the values cannot close the script
        {
            json.WriteStartObject();
            json.WriteString("component", component);
            json.WriteString("version", version);
            if (once is not null) json.WriteString("once", once);
            json.WriteStartArray("groups");
            foreach (var group in groups) json.WriteStringValue(group);
            json.WriteEndArray();
            json.WriteEndObject();
        }

        writer.Write(")</script>"u8);
    }
}
