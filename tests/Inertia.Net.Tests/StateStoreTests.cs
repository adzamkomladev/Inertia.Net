using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Inertia.Net.Tests;

/// <summary>The cookie state store and the persisted payload.</summary>
public class StateStoreTests
{
    private readonly Harness _harness = new(configureServices: s => s.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider()));

    private IInertiaStateStore Store => _harness.Services.GetRequiredService<IInertiaStateStore>();

    [Fact]
    public void Cookie_store_is_the_default()
    {
        Assert.IsType<CookieInertiaStateStore>(Store);
        Assert.IsType<SessionInertiaStateStore>(new Harness(o => o.State.UseSession()).Services.GetRequiredService<IInertiaStateStore>());
    }

    // A captured state cookie must not stay valid for ever.
    [Fact]
    public async Task State_cookies_expire_after_their_lifetime()
    {
        var protector = new EphemeralDataProtectionProvider().CreateProtector("Inertia.Net.State.v3").ToTimeLimitedDataProtector();
        var store = new CookieInertiaStateStore(new FixedProvider(protector), Microsoft.Extensions.Options.Options.Create(new InertiaOptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CookieInertiaStateStore>.Instance);
        var fresh = _harness.Context();
        fresh.Request.Headers.Cookie = ".Inertia.State=" + Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(protector.Protect([1, 2], TimeSpan.FromHours(1)));
        var loaded = await store.LoadAsync(fresh);
        Assert.Equal(new byte[] { 1, 2 }, loaded);
        var expired = _harness.Context();
        expired.Request.Headers.Cookie = ".Inertia.State=" + Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(protector.Protect([1, 2], DateTimeOffset.UtcNow.AddSeconds(-1)));
        var stale = await store.LoadAsync(expired);
        Assert.Equal(Array.Empty<byte>(), stale); // unreadable, as a tampered cookie is
        Assert.Equal(TimeSpan.FromDays(1), CookieInertiaStateStore.Lifetime);
    }

    private sealed class FixedProvider(IDataProtector protector) : IDataProtectionProvider
    {
        public IDataProtector CreateProtector(string purpose) => protector;
    }

    // The request after the redirect reads the cookie this process just wrote without unprotecting it, once; a replay is unprotected.
    [Fact]
    public async Task A_cookie_this_store_wrote_is_read_once_without_unprotecting()
    {
        var counting = new CountingProvider(new EphemeralDataProtectionProvider());
        var options = new InertiaOptions();
        options.State.RememberWrittenCookies = true;
        var store = new CookieInertiaStateStore(counting, Microsoft.Extensions.Options.Options.Create(options),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CookieInertiaStateStore>.Instance);
        var write = _harness.Context();
        await store.SaveAsync(write, [1, 2, 3]);
        var setCookie = write.Response.Headers.SetCookie.ToString();
        var cookie = setCookie[..setCookie.IndexOf(';', StringComparison.Ordinal)];

        var next = _harness.Context();
        next.Request.Headers.Cookie = cookie;
        Assert.Equal(new byte[] { 1, 2, 3 }, await store.LoadAsync(next));
        Assert.Equal(0, counting.Unprotects);

        var replay = _harness.Context();
        replay.Request.Headers.Cookie = cookie;
        Assert.Equal(new byte[] { 1, 2, 3 }, await store.LoadAsync(replay));
        Assert.Equal(1, counting.Unprotects);

        // Past the limit the memo starts over; the newest cookie is still remembered and the oldest is unprotected.
        var cookies = new List<string>();
        for (var i = 0; i <= CookieInertiaStateStore.MemoLimit; i++)
        {
            var more = _harness.Context();
            await store.SaveAsync(more, BitConverter.GetBytes(i));
            var header = more.Response.Headers.SetCookie.ToString();
            cookies.Add(header[..header.IndexOf(';', StringComparison.Ordinal)]);
        }

        var newest = _harness.Context();
        newest.Request.Headers.Cookie = cookies[^1];
        Assert.Equal(BitConverter.GetBytes(CookieInertiaStateStore.MemoLimit), await store.LoadAsync(newest));
        Assert.Equal(1, counting.Unprotects);
        var oldest = _harness.Context();
        oldest.Request.Headers.Cookie = cookies[0];
        Assert.Equal(BitConverter.GetBytes(0), await store.LoadAsync(oldest));
        Assert.Equal(2, counting.Unprotects);
    }

    // Off by default: every read unprotects, as before 1.13.4.
    [Fact]
    public async Task Written_cookies_are_not_remembered_by_default()
    {
        var counting = new CountingProvider(new EphemeralDataProtectionProvider());
        var store = new CookieInertiaStateStore(counting, Microsoft.Extensions.Options.Options.Create(new InertiaOptions()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CookieInertiaStateStore>.Instance);
        var write = _harness.Context();
        await store.SaveAsync(write, [1, 2, 3]);
        var setCookie = write.Response.Headers.SetCookie.ToString();
        var next = _harness.Context();
        next.Request.Headers.Cookie = setCookie[..setCookie.IndexOf(';', StringComparison.Ordinal)];
        Assert.Equal(new byte[] { 1, 2, 3 }, await store.LoadAsync(next));
        Assert.Equal(1, counting.Unprotects);
    }

    private sealed class CountingProvider(IDataProtectionProvider inner) : IDataProtectionProvider
    {
        private readonly int[] _unprotects = [0];

        public int Unprotects => _unprotects[0];

        public IDataProtector CreateProtector(string purpose) => new Counting(inner.CreateProtector(purpose), _unprotects);

        private sealed class Counting(IDataProtector inner, int[] unprotects) : IDataProtector
        {
            public IDataProtector CreateProtector(string purpose) => new Counting(inner.CreateProtector(purpose), unprotects);
            public byte[] Protect(byte[] plaintext) => inner.Protect(plaintext);
            public byte[] Unprotect(byte[] protectedData)
            {
                Interlocked.Increment(ref unprotects[0]);
                return inner.Unprotect(protectedData);
            }
        }
    }

    [Fact]
    public async Task State_round_trips_through_the_cookie_into_the_next_page()
    {
        var first = _harness.Context();
        first.Inertia()
            .Flash("user", new User("Ann", "ann@example.com"))
            .Flash("count", 3)
            .WithErrors(new Dictionary<string, string[]> { ["email"] = ["Taken", "Invalid"] }, "login")
            .ClearHistory()
            .PreserveFragment();
        var cookie = await SaveAsync(first);

        var next = _harness.Context();
        next.Request.Headers.Cookie = cookie;
        Assert.True(InertiaStateSerializer.TryRestore(next.Inertia(), (await Store.LoadAsync(next))!));
        var page = Harness.ParsePage(await Harness.ExecuteAsync(next.AsInertia(), Inertia.Render("Page")));

        JsonAssert.Equal("""{"user":{"name":"Ann","email":"ann@example.com"},"count":3}""", page["flash"]);
        JsonAssert.Equal("""{"login":{"email":"Taken"}}""", page["props"]!["errors"]);
        Assert.True((bool)page["clearHistory"]!);
        Assert.True((bool)page["preserveFragment"]!);
    }

    [Fact]
    public async Task Cookie_is_http_only_lax_root_path_and_secure_on_https()
    {
        var context = _harness.Context();
        context.Inertia().Flash("a", 1);
        var header = await SaveAsync(context, rawHeader: true);
        Assert.Contains("httponly", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", header, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("path=/", header, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secure", header, StringComparison.OrdinalIgnoreCase);

        var https = _harness.Context();
        https.Request.Scheme = "https";
        https.Inertia().Flash("a", 1);
        Assert.Contains("secure", await SaveAsync(https, rawHeader: true), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Session_store_skips_the_session_load_without_a_session_cookie(bool cookie)
    {
        var harness = new Harness(o => o.State.UseSession());
        var store = harness.Services.GetRequiredService<IInertiaStateStore>();
        var session = new CountingSession();
        var context = harness.Context();
        context.Features.Set<Microsoft.AspNetCore.Http.Features.ISessionFeature>(new SessionFeature(session));
        if (cookie)
        {
            context.Request.Headers.Cookie = ".AspNetCore.Session=abc";
        }

        Assert.Null(await store.LoadAsync(context));
        Assert.Equal(cookie ? 1 : 0, session.Loads);
    }

    [Theory]
    [InlineData("case")]
    [InlineData("percent")]
    [InlineData("headers")]
    [InlineData("none")]
    public async Task State_loads_from_any_cookie_header_form_the_parser_accepts(string form)
    {
        var first = _harness.Context();
        first.Inertia().Flash("count", 3);
        var cookie = await SaveAsync(first);
        var value = cookie[(cookie.IndexOf('=', StringComparison.Ordinal) + 1)..];

        var next = _harness.Context();
        next.Request.Headers.Cookie = form switch
        {
            "case" => new Microsoft.Extensions.Primitives.StringValues("theme=dark; .INERTIA.state=" + value),
            "percent" => new Microsoft.Extensions.Primitives.StringValues("theme=dark; %2EInertia%2EState=" + value),
            "headers" => new Microsoft.Extensions.Primitives.StringValues(["theme=dark", "a=b; " + cookie]),
            _ => new Microsoft.Extensions.Primitives.StringValues(["theme=dark", "a=b"]),
        };
        var loaded = await Store.LoadAsync(next);
        if (form is "case" or "headers") Assert.NotNull(loaded);
        if (form is "none") Assert.Null(loaded);
        // The pre-check never disagrees with the framework's cookie parser.
        Assert.Equal(next.Request.Cookies.ContainsKey(".Inertia.State"), loaded is not null);
    }

    [Fact]
    public async Task State_loads_from_a_cookie_collection_supplied_without_a_cookie_header()
    {
        var first = _harness.Context();
        first.Inertia().Flash("count", 3);
        var cookie = await SaveAsync(first);
        var next = _harness.Context();
        next.Features.Set<Microsoft.AspNetCore.Http.Features.IRequestCookiesFeature>(new SuppliedCookies(new Dictionary<string, string>
        {
            [".Inertia.State"] = cookie[(cookie.IndexOf('=', StringComparison.Ordinal) + 1)..],
        }));
        Assert.NotNull(await Store.LoadAsync(next));
    }

    private sealed class SuppliedCookies(Dictionary<string, string> values) : Microsoft.AspNetCore.Http.Features.IRequestCookiesFeature
    {
        public IRequestCookieCollection Cookies { get; set; } = new Collection(values);

        private sealed class Collection(Dictionary<string, string> values) : IRequestCookieCollection
        {
            public string? this[string key] => values.GetValueOrDefault(key);
            public int Count => values.Count;
            public ICollection<string> Keys => values.Keys;
            public bool ContainsKey(string key) => values.ContainsKey(key);
            public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => values.GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
            public bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out string value) => values.TryGetValue(key, out value);
        }
    }

    [Theory]
    [InlineData(".aspnetcore.session=abc")]
    [InlineData("theme=dark; %2EAspNetCore%2ESession=abc")]
    [InlineData("theme=dark; other=1")]
    public async Task Session_store_finds_the_session_cookie_in_any_form_the_parser_accepts(string header)
    {
        var harness = new Harness(o => o.State.UseSession());
        var store = harness.Services.GetRequiredService<IInertiaStateStore>();
        var session = new CountingSession();
        var context = harness.Context();
        context.Features.Set<Microsoft.AspNetCore.Http.Features.ISessionFeature>(new SessionFeature(session));
        context.Request.Headers.Cookie = header;
        Assert.Null(await store.LoadAsync(context));
        var parsed = new DefaultHttpContext();
        parsed.Request.Headers.Cookie = header;
        Assert.Equal(parsed.Request.Cookies.ContainsKey(".AspNetCore.Session") ? 1 : 0, session.Loads);
        if (header.StartsWith(".aspnetcore", StringComparison.Ordinal)) Assert.Equal(1, session.Loads);
    }

    private sealed class SessionFeature(ISession session) : Microsoft.AspNetCore.Http.Features.ISessionFeature
    {
        public ISession Session { get; set; } = session;
    }

    private sealed class CountingSession : ISession
    {
        public int Loads { get; private set; }
        public bool IsAvailable => true;
        public string Id => "id";
        public IEnumerable<string> Keys => [];
        public void Clear() { }
        public Task CommitAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task LoadAsync(CancellationToken cancellationToken = default) { Loads++; return Task.CompletedTask; }
        public void Remove(string key) { }
        public void Set(string key, byte[] value) { }
        public bool TryGetValue(string key, out byte[] value) { value = []; return false; }
    }

    [Theory]
    [InlineData(CookieSecurePolicy.Always, "http", true)]
    [InlineData(CookieSecurePolicy.None, "https", false)]
    [InlineData(CookieSecurePolicy.SameAsRequest, "https", true)]
    public async Task Cookie_secure_flag_follows_the_policy(CookieSecurePolicy policy, string scheme, bool secure)
    {
        var harness = new Harness(o => o.State.CookieSecurePolicy = policy,
            configureServices: s => s.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider()));
        var store = harness.Services.GetRequiredService<IInertiaStateStore>();
        var context = harness.Context();
        context.Request.Scheme = scheme;
        await store.SaveAsync(context, [1]);
        Assert.Equal(secure, context.Response.Headers.SetCookie.ToString().Contains("secure", StringComparison.OrdinalIgnoreCase));

        var cleared = harness.Context();
        cleared.Request.Scheme = scheme;
        await store.ClearAsync(cleared);
        Assert.Equal(secure, cleared.Response.Headers.SetCookie.ToString().Contains("secure", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("not+base64!")]
    [InlineData("")]
    public async Task Tampered_cookies_are_ignored(string value)
    {
        var context = _harness.Context();
        context.Request.Headers.Cookie = $".Inertia.State={value}";
        var loaded = await Store.LoadAsync(context);
        if (value.Length == 0)
        {
            Assert.Null(loaded);
            return;
        }

        Assert.NotNull(loaded);
        Assert.Empty(loaded); // "clear it": the middleware deletes the cookie
        Assert.False(InertiaStateSerializer.TryRestore(context.Inertia(), loaded));
    }

    [Fact]
    public async Task A_modified_cookie_fails_authentication()
    {
        var context = _harness.Context();
        context.Inertia().Flash("a", 1);
        var cookie = await SaveAsync(context);
        var value = cookie[(cookie.IndexOf('=', StringComparison.Ordinal) + 1)..];
        var tampered = value[..10] + (value[10] == 'A' ? 'B' : 'A') + value[11..];

        var next = _harness.Context();
        next.Request.Headers.Cookie = $".Inertia.State={tampered}";
        Assert.Empty((await Store.LoadAsync(next))!);
    }

    [Fact]
    public async Task Large_cookies_log_a_warning()
    {
        var context = _harness.Context();
        context.Inertia().Flash("big", new string('x', 2000));
        await SaveAsync(context);
        Assert.DoesNotContain(_harness.Logs.Entries, e => e.Level == LogLevel.Warning);

        context = _harness.Context();
        context.Inertia().Flash("big", new string('x', 4000));
        await SaveAsync(context);
        Assert.Contains(_harness.Logs.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("4096", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Too_many_errors_keep_the_first_ones_and_the_flash_in_a_cookie_the_browser_accepts()
    {
        var context = _harness.Context();
        context.Inertia().Flash("saved", "no");
        var errors = Enumerable.Range(0, 200).ToDictionary(i => $"items.{i}.name", _ => new[] { "The é name is required." });
        context.Inertia().WithErrors(errors);
        await SaveAsync(context);

        var cookie = context.Response.Headers.SetCookie.ToString();
        Assert.InRange(cookie.Split(';')[0].Length, 1, 4096);
        var next = _harness.Context();
        next.Request.Headers.Cookie = cookie.Split(';')[0];
        var feature = new InertiaFeature();
        Assert.True(InertiaStateSerializer.TryRestore(feature, (await Store.LoadAsync(next))!));
        Assert.Equal(["The é name is required."], feature.Errors!.Single().Value["items.0.name"]);
        Assert.InRange(feature.Errors!.Single().Value.Count, 10, 199);
        Assert.Single(feature.FlashData!);
        Assert.Contains(_harness.Logs.Entries, e => e.Level == LogLevel.Warning && e.Message.Contains("only the first validation errors", StringComparison.Ordinal));
    }

    [Fact]
    public void Restoring_error_arrays_preserves_order_nulls_first_field_and_empty_arrays()
    {
        var feature = new InertiaFeature();
        var state = """{"errors":{"form":{"a":[],"b":[null],"c":["one","two",null],"c":["ignored"]}},"flash":{"n":1}}"""u8.ToArray();
        Assert.True(InertiaStateSerializer.TryRestore(feature, state));
        var bag = feature.Errors!["form"];
        Assert.Empty(bag["a"]);
        Assert.Equal([""], bag["b"]);
        Assert.Equal(["one", "two", ""], bag["c"]);
        Assert.Single(feature.FlashData!);
    }

    [Fact]
    public void A_failed_state_write_cannot_leak_data_into_the_next_write()
    {
        var options = PageOptions();
        var saved = InertiaStateSerializer.Serialize(new InertiaFeature().Flash("s", new string('x', 8000)), options);
        var copy = saved.ToArray();
        var bad = new InertiaFeature().Flash("secret", new string('y', 6000)).Flash("bad", double.NaN);
        Assert.ThrowsAny<ArgumentException>(() => InertiaStateSerializer.Serialize(bad, options));
        var next = InertiaStateSerializer.Serialize(new InertiaFeature().Flash("n", 1), options);
        Assert.Equal("""{"flash":{"n":1}}""", Encoding.UTF8.GetString(next));
        Assert.Equal(copy, saved);
    }

    [Fact]
    public void Restored_state_is_carried_on_with_new_state_when_persisted_again()
    {
        var feature = new InertiaFeature();
        Assert.True(InertiaStateSerializer.TryRestore(feature, """{"flash":{"a":1},"errors":{"default":{"f":["m"]}},"clearHistory":true}"""u8.ToArray()));
        Assert.True(feature.HasState);
        Assert.True(feature.HistoryCleared);

        feature.Flash("b", 2);
        Assert.Equal("""{"errors":{"default":{"f":["m"]}},"flash":{"a":1,"b":2},"clearHistory":true}""", Encoding.UTF8.GetString(InertiaStateSerializer.Serialize(feature, PageOptions())));
        Assert.Equal(["a", "b"], feature.FlashData!.Keys);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"errors":{"default":{"ok":["first"],"bad":["second",2]}}}""")]
    [InlineData("{\"errors\":{\"default\":{\"f\":\"not an array\"}}}")]
    [InlineData("{not json")]
    [InlineData("{}x")]
    [InlineData("{\"errors\":null}")]
    [InlineData("{\"flash\":[]}")]
    [InlineData("{\"flash\":{\"a\":1},\"errors\":{\"default\":{\"f\":[1]}}}")]
    public void Malformed_state_restores_nothing(string json)
    {
        var feature = new InertiaFeature();
        Assert.False(InertiaStateSerializer.TryRestore(feature, Encoding.UTF8.GetBytes(json)));
        Assert.Null(feature.Errors);
        Assert.Null(feature.FlashData);
    }

    private System.Text.Json.JsonSerializerOptions PageOptions() => _harness.Services.GetRequiredService<InertiaPageWriter>().SerializerOptions;

    // Saves the context's pending state and returns the request Cookie header for the next request (or the raw Set-Cookie header).
    private async Task<string> SaveAsync(HttpContext context, bool rawHeader = false)
    {
        await Store.SaveAsync(context, InertiaStateSerializer.Serialize(context.Inertia(), PageOptions()));
        var setCookie = context.Response.Headers.SetCookie.ToString();
        return rawHeader ? setCookie : setCookie[..setCookie.IndexOf(';', StringComparison.Ordinal)];
    }
}
