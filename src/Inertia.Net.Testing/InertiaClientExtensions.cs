namespace Inertia.Net.Testing;

/// <summary><see cref="HttpClient"/> and <see cref="HttpResponseMessage"/> entry points for Inertia testing.</summary>
public static class InertiaClientExtensions
{
    /// <summary>Sends an Inertia GET (<c>X-Inertia</c>, <c>X-Requested-With</c> and, when given, <c>X-Inertia-Version</c>).</summary>
    public static Task<HttpResponseMessage> InertiaGetAsync(this HttpClient client, string url, string? version = null,
        Action<HttpRequestMessage>? configure = null, CancellationToken cancellationToken = default) =>
        client.InertiaRequestAsync(HttpMethod.Get, url, null, version, configure, cancellationToken);

    /// <summary>Sends an Inertia request with any method and optional content.</summary>
    public static Task<HttpResponseMessage> InertiaRequestAsync(this HttpClient client, HttpMethod method, string url,
        HttpContent? content = null, string? version = null, Action<HttpRequestMessage>? configure = null,
        CancellationToken cancellationToken = default)
    {
        var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.TryAddWithoutValidation("X-Inertia", "true");
        request.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
        if (version is not null) request.Headers.TryAddWithoutValidation("X-Inertia-Version", version);
        configure?.Invoke(request);
        return client.SendAsync(request, cancellationToken);
    }

    /// <summary>Parses the response as an Inertia page (JSON or initial HTML).</summary>
    public static Task<InertiaPage> GetInertiaPageAsync(this HttpResponseMessage response, CancellationToken cancellationToken = default) =>
        InertiaPage.ParseAsync(response, cancellationToken);

    /// <summary>Parses the response as an Inertia page, runs the assertions, and returns the page.</summary>
    public static async Task<InertiaPage> AssertInertiaAsync(this HttpResponseMessage response, Action<AssertableInertia>? assert = null,
        CancellationToken cancellationToken = default)
    {
        var page = await InertiaPage.ParseAsync(response, cancellationToken);
        assert?.Invoke(new AssertableInertia(page));
        return page;
    }

    /// <summary>
    /// Asserts that the response is a redirect (301, 302, 303, 307 or 308), to <paramref name="expected"/> when given (compared with the
    /// <c>Location</c> header as sent, or with its path and query when the header is absolute). Returns the response.
    /// </summary>
    public static HttpResponseMessage AssertRedirect(this HttpResponseMessage response, string? expected = null)
    {
        ArgumentNullException.ThrowIfNull(response);
        var status = (int)response.StatusCode;
        if (status is not (301 or 302 or 303 or 307 or 308))
            throw new InertiaAssertionException($"Expected a redirect but the response was {status}.");
        var location = response.Headers.Location
            ?? throw new InertiaAssertionException($"The {status} redirect has no Location header.");
        if (expected is not null && !LocationMatches(location, expected))
            throw new InertiaAssertionException($"Expected a redirect to [{expected}] but it was to [{location}].");
        return response;
    }

    /// <summary>Asserts an accepted offline write (204 or 200) with exactly one matching operation ID and no-store.
    /// Check snapshot contents and durable side effects separately.</summary>
    public static HttpResponseMessage AssertOfflineReceipt(this HttpResponseMessage response, Guid operationId)
    {
        ArgumentNullException.ThrowIfNull(response);
        if (operationId == Guid.Empty) throw new ArgumentException("Expected a non-empty operation ID.", nameof(operationId));
        if ((int)response.StatusCode is not (200 or 204) || response.Headers.CacheControl?.NoStore != true
            || !response.Headers.TryGetValues("X-Operation-Id", out var ids)
            || !ids.SequenceEqual([operationId.ToString("D")], StringComparer.Ordinal))
            throw new InertiaAssertionException("Expected an accepted offline write with no-store and one matching operation ID.");
        return response;
    }

    /// <summary>Asserts that the response is a <c>409</c> with <c>X-Inertia-Location</c> (a full page visit), to <paramref name="expected"/> when given.</summary>
    public static HttpResponseMessage AssertInertiaLocation(this HttpResponseMessage response, string? expected = null)
    {
        ArgumentNullException.ThrowIfNull(response);
        if ((int)response.StatusCode != 409 || !response.Headers.TryGetValues("X-Inertia-Location", out var values))
            throw new InertiaAssertionException($"Expected a 409 with X-Inertia-Location but the response was {(int)response.StatusCode}.");
        var location = values.First();
        if (expected is not null && !string.Equals(location, expected, StringComparison.Ordinal))
            throw new InertiaAssertionException($"Expected X-Inertia-Location [{expected}] but it was [{location}].");
        return response;
    }

    /// <summary>
    /// Follows the redirect as the Inertia client does: an Inertia GET to the <c>Location</c> (relative to the request), with the
    /// original request's <c>X-Inertia-Version</c> unless <paramref name="version"/> is given. Cookies, including the state cookie with
    /// flash and errors, travel with the client when it handles cookies (the <c>WebApplicationFactory</c> default). Create the client with
    /// <c>AllowAutoRedirect = false</c> to see the redirect first. A redirect that a browser follows with the original method (307 or 308
    /// after anything but GET; 301 or 302 after PUT, PATCH or DELETE), and any redirect after HEAD, is refused here: replay that request yourself.
    /// </summary>
    public static Task<HttpResponseMessage> FollowRedirectAsync(this HttpResponseMessage response, HttpClient client, string? version = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        AssertRedirect(response);
        // Browsers repeat the method for 307/308, and for 301/302 after anything but GET, HEAD or POST.
        if (response.RequestMessage is { } original && original.Method != HttpMethod.Get && original.Method != HttpMethod.Head
            && ((int)response.StatusCode is 307 or 308 || ((int)response.StatusCode is 301 or 302 && original.Method != HttpMethod.Post)))
            throw new InertiaAssertionException($"A {(int)response.StatusCode} after {original.Method} repeats that request; send it yourself instead of FollowRedirectAsync.");
        if (version is null && response.RequestMessage?.Headers.TryGetValues("X-Inertia-Version", out var versions) == true) version = versions.First();
        var location = response.Headers.Location!;
        var target = location.IsAbsoluteUri || response.RequestMessage?.RequestUri is not { IsAbsoluteUri: true } from ? location : new Uri(from, location);
        if (response.RequestMessage?.Method == HttpMethod.Head)
            throw new InertiaAssertionException("A redirect after HEAD is followed with HEAD; send that request yourself instead of FollowRedirectAsync.");
        return client.InertiaGetAsync(target.ToString(), version, cancellationToken: cancellationToken);
    }

    private static bool LocationMatches(Uri location, string expected) =>
        string.Equals(location.OriginalString, expected, StringComparison.Ordinal)
        || (location.IsAbsoluteUri && string.Equals(location.PathAndQuery, expected, StringComparison.Ordinal));
}

