using Microsoft.AspNetCore.Http;

namespace Inertia.Net;

internal static class PreviousUrlCookie
{
    internal static string? Read(HttpRequest request, InertiaStateOptions? options)
    {
        if (options?.RememberPreviousUrl != true) return null;
        var value = request.Cookies[options.PreviousUrlCookieName];
        if (options.PreviousUrlPathOnly && value is not null && value.IndexOfAny(['?', '#']) is var end && end >= 0)
            value = value[..end];
        return IsLocalPath(value) ? value : null;
    }

    // Browsers drop a cookie over about 4 KB, and a long URL would only be a forged or unusual one.
    internal const int MaxLength = 2048;

    private static bool IsLocalPath(string? value) => value is ['/', ..]
        && value.Length <= MaxLength
        && (value.Length == 1 || (value[1] != '/' && value[1] != '\\'))
        && !ContainsControl(value)
        // The app only writes percent-encoded values, and Kestrel refuses a non-ASCII Location header.
        && System.Text.Ascii.IsValid(value);

    private static bool ContainsControl(string value)
    {
        foreach (var character in value)
        {
            if (char.IsControl(character)) return true;
        }

        return false;
    }

    // The cookie writer escapes everything but unreserved characters, so "%2F" is stored as "%252F".
    private static int EncodedLength(string value)
    {
        var length = 0;
        foreach (var character in value)
            length += char.IsAsciiLetterOrDigit(character) || character is '-' or '.' or '_' or '~' ? 1 : 3;
        return length;
    }

    internal static void Store(HttpContext context, InertiaRequest request, InertiaStateOptions options, string component)
    {
        if (!HttpMethods.IsGet(context.Request.Method) || request.IsPrefetch || request.IsPrecognition
            || (!request.IsInertia && string.Equals(context.Request.Headers["X-Requested-With"], "XMLHttpRequest", StringComparison.OrdinalIgnoreCase))
            || (!options.RememberPartialReloads && string.Equals(request.PartialComponent, component, StringComparison.Ordinal))) return;

        var url = context.Request.PathBase.ToUriComponent() + context.Request.Path.ToUriComponent()
            + (options.PreviousUrlPathOnly ? "" : context.Request.QueryString.ToUriComponent());
        // Validate on write as well: unusual paths must never replace a usable back URL.
        if (!IsLocalPath(url) || EncodedLength(url) > MaxLength || string.Equals(context.Request.Cookies[options.PreviousUrlCookieName], url, StringComparison.Ordinal)) return;
        context.Response.Cookies.Append(options.PreviousUrlCookieName, url, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = InertiaCookies.IsSecure(options.CookieSecurePolicy, context.Request),
            Path = "/",
            IsEssential = true,
        });
    }
}
