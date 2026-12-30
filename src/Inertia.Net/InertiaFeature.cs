using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Inertia.Net;

/// <summary>
/// Per-request Inertia state (shared props, flash, errors, history flags). Get it with <see cref="InertiaHttpContextExtensions.Inertia"/>.
/// Flash, errors, <see cref="ClearHistory"/> and <see cref="PreserveFragment"/> set during a request that ends in a redirect are
/// carried by the <see cref="IInertiaStateStore"/> (see <c>app.UseInertia()</c>) through any further redirects to the next response
/// that is not a redirect, which renders (consumes) them.
/// </summary>
public sealed class InertiaFeature
{
    internal HttpContext? Context { get; set; }

    // Retain the policy if exception handling clears the original endpoint before rendering.
    internal bool Sensitive { get; set; }

    internal string? OutputCacheBypass { get; set; }

    /// <summary>
    /// The remembered previous page URL, or null when disabled, missing or invalid. User-controlled input, validated only as a relative path.
    /// </summary>
    public string? PreviousUrl => Context is { } context
        ? PreviousUrlCookie.Read(context.Request, InertiaMountServices.Options(context)?.State)
        : null;

    /// <summary>
    /// The mount selected by <c>app.UseInertia(name)</c> for this request (see <c>services.AddInertia(name, ...)</c>), or null for the default mount.
    /// </summary>
    public string? Mount { get; internal set; }

    // Effective state: pending writes override restored entries.
    private Dictionary<string, object?>? _flash;
    private Dictionary<string, Dictionary<string, string[]>>? _errors;
    private bool _clearHistory;
    private bool _preserveFragment;

    internal Dictionary<string, object?>? SharedProps { get; private set; }
    internal bool SharedDefaultsCleared { get; private set; }
    internal bool OmitSharedData { get; set; }

    /// <summary>The client's asset version, when this is a partial reload answered although it is out of date.</summary>
    internal string? OldVersion { get; set; }

    /// <summary>The inline script that requests the page's deferred props, until the root view writes it.</summary>
    internal EarlyFetch? EarlyFetch { get; set; }

    /// <summary>The value of the <see cref="InertiaHeaders.PropTags"/> response header.</summary>
    internal string? PropTags { get; set; }

    private InertiaHead? _head;

    /// <summary>
    /// The head tags of the page rendered for this request (see <see cref="InertiaHead"/>): set shared defaults here from middleware;
    /// <c>Render(...).WithHead(...)</c> replaces tags with the same key.
    /// </summary>
    public InertiaHead Head => _head ??= new InertiaHead();

    internal InertiaHead? HeadOrNull
    {
        get => _head;
        set => _head = value;
    }

    /// <summary>The head tags written in the page, for the root view when there is no SSR head.</summary>
    internal string[]? HeadHtml { get; set; }

    /// <summary>Restored and pending flash data, as rendered on the page.</summary>
    internal Dictionary<string, object?>? FlashData => _flash;

    /// <summary>Restored and pending error bags, as rendered on the page.</summary>
    internal Dictionary<string, Dictionary<string, string[]>>? Errors => _errors;

    internal bool HistoryCleared => _clearHistory;

    internal bool? HistoryEncrypted { get; private set; }

    internal bool FragmentPreserved => _preserveFragment;

    /// <summary>The state store had data for this request; the middleware clears it unless it persists new state.</summary>
    internal bool StateLoaded { get; set; }

    /// <summary>The middleware has already saved or cleared the stored state for this request.</summary>
    internal bool StateFinished { get; set; }

    /// <summary>
    /// State to carry across a redirect: set during this request, or restored and not rendered yet (like Laravel, which re-flashes
    /// on every redirect and keeps the history flags until a page renders).
    /// </summary>
    internal bool HasState => FlashData is { Count: > 0 } || Errors is { Count: > 0 } || HistoryCleared || FragmentPreserved;

    /// <summary>Shares a prop with the page rendered for this request. Page props with the same key win.</summary>
    public InertiaFeature Share(string key, object? value)
    {
        ArgumentNullException.ThrowIfNull(key);
        (SharedProps ??= new(StringComparer.Ordinal))[key] = value;
        return this;
    }

    /// <summary>Clears configured and request shared props for this request only. Validation errors remain; subsequent <see cref="Share"/> calls add new request shares.</summary>
    public InertiaFeature FlushShared()
    {
        SharedDefaultsCleared = true;
        SharedProps = null;
        return this;
    }

    /// <summary>Adds flash data, emitted as <c>page.flash</c> on this page or, after a redirect, on the next one.</summary>
    public InertiaFeature Flash(string key, object? value)
    {
        ArgumentNullException.ThrowIfNull(key);
        (_flash ??= new(StringComparer.Ordinal))[key] = value;
        return this;
    }

    /// <summary>Removes flash values. Literal keys take precedence over nested dot paths. Remaining values keep their normal lifetime.</summary>
    public InertiaFeature ForgetFlashed(params string[] keys) => ForgetFlashed((IEnumerable<string>)keys);

    /// <summary>Removes flash values, including values restored from the previous request.</summary>
    public InertiaFeature ForgetFlashed(IEnumerable<string> keys)
    {
        ArgumentNullException.ThrowIfNull(keys);
        foreach (var key in keys)
        {
            ArgumentNullException.ThrowIfNull(key);
            if (_flash is null || _flash.Remove(key)) continue;
            var parts = key.Split('.');
            if (parts.Length < 2 || !_flash.TryGetValue(parts[0], out var value) || value is null) continue;
            var options = Context is { } context ? InertiaMountServices.PageWriter(context)?.SerializerOptions : null;
            var node = value is JsonNode json ? json.DeepClone()
                : JsonSerializer.SerializeToNode(value, (options ?? InertiaJsonContext.Default.Options).GetTypeInfo(value.GetType()));
            var parent = node;
            for (var i = 1; i < parts.Length - 1; i++)
            {
                parent = parent is JsonObject obj ? obj[parts[i]]
                    : parent is JsonArray array && int.TryParse(parts[i], out var index) && index >= 0 && index < array.Count ? array[index] : null;
            }
            if (parent is JsonObject target) target.Remove(parts[^1]);
            else if (parent is JsonArray array && int.TryParse(parts[^1], out var index) && index >= 0 && index < array.Count) array[index] = null;
            if (node is not null) _flash[parts[0]] = node;
        }
        return this;
    }

    /// <summary>Adds validation errors (field to messages) to an error bag.</summary>
    public InertiaFeature WithErrors(IDictionary<string, string[]> errors, string bag = "default")
    {
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(bag);
        var target = GetBag(_errors ??= new(StringComparer.Ordinal), bag);
        foreach (var (field, messages) in errors)
        {
            target[field] = messages;
        }

        return this;
    }

    /// <summary>Adds validation errors (field to message) to an error bag.</summary>
    public InertiaFeature WithErrors(IDictionary<string, string> errors, string bag = "default")
    {
        ArgumentNullException.ThrowIfNull(errors);
        ArgumentNullException.ThrowIfNull(bag);
        var target = GetBag(_errors ??= new(StringComparer.Ordinal), bag);
        foreach (var (field, message) in errors)
        {
            target[field] = [message];
        }

        return this;
    }

    /// <summary>Asks the client to clear its history state (<c>clearHistory</c>).</summary>
    public InertiaFeature ClearHistory()
    {
        _clearHistory = true;
        return this;
    }

    /// <summary>Overrides <see cref="InertiaOptions.EncryptHistory"/> for this request.</summary>
    public InertiaFeature EncryptHistory(bool encrypt = true)
    {
        HistoryEncrypted = encrypt;
        return this;
    }

    /// <summary>Keeps the URL fragment across the next redirect (<c>preserveFragment</c>).</summary>
    public InertiaFeature PreserveFragment()
    {
        _preserveFragment = true;
        return this;
    }

    internal void RestoreFlash(string key, object? value) => (_flash ??= new(StringComparer.Ordinal)).TryAdd(key, value);

    internal void RestoreError(string bag, string field, string[] messages) =>
        GetBag(_errors ??= new(StringComparer.Ordinal), bag).TryAdd(field, messages);

    internal void RestoreFlags(bool clearHistory, bool preserveFragment)
    {
        _clearHistory |= clearHistory;
        _preserveFragment |= preserveFragment;
    }

    private static Dictionary<string, string[]> GetBag(Dictionary<string, Dictionary<string, string[]>> bags, string bag)
    {
        if (!bags.TryGetValue(bag, out var target))
        {
            bags[bag] = target = new(StringComparer.Ordinal);
        }

        return target;
    }
}

/// <summary><see cref="HttpContext"/> extensions for Inertia.</summary>
public static class InertiaHttpContextExtensions
{
    /// <summary>Gets (or creates) the per-request <see cref="InertiaFeature"/>.</summary>
    public static InertiaFeature Inertia(this HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var feature = httpContext.Features.Get<InertiaFeature>();
        if (feature is null)
        {
            feature = new InertiaFeature();
            httpContext.Features.Set(feature);
        }

        feature.Context ??= httpContext;
        return feature;
    }

    /// <summary>Parses the request's Inertia headers, e.g. <c>context.InertiaRequest().SocketId</c>.</summary>
    public static InertiaRequest InertiaRequest(this HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        return new InertiaRequest(httpContext.Request.Headers);
    }
}

/// <summary>Resolves the services of the request's mount: keyed by <see cref="InertiaFeature.Mount"/>, or unkeyed for the default mount.</summary>
internal static class InertiaMountServices
{
    public static string? Mount(HttpContext context) => context.Features.Get<InertiaFeature>()?.Mount;

    public static InertiaPageWriter? PageWriter(HttpContext context) => Mount(context) is { } mount
        ? context.RequestServices?.GetKeyedService<InertiaPageWriter>(mount)
        : context.RequestServices?.GetService<InertiaPageWriter>();

    public static IInertiaRootView RootView(HttpContext context) => Mount(context) is { } mount
        ? context.RequestServices.GetRequiredKeyedService<IInertiaRootView>(mount)
        : context.RequestServices.GetRequiredService<IInertiaRootView>();

    public static IInertiaSsrRenderer? SsrRenderer(HttpContext context) => Mount(context) is { } mount
        ? context.RequestServices?.GetKeyedService<IInertiaSsrRenderer>(mount)
        : context.RequestServices?.GetService<IInertiaSsrRenderer>();

    public static InertiaOptions? Options(HttpContext context) => Mount(context) is { } mount
        ? context.RequestServices?.GetService<IOptionsMonitor<InertiaOptions>>()?.Get(mount)
        : context.RequestServices?.GetService<IOptions<InertiaOptions>>()?.Value;
}
