using System.Security.Cryptography;

internal static class DocumentNonce
{
    private static readonly object Key = new();

    // Razor and the adapter can ask more than once for the same document.
    public static string Get(HttpContext context)
    {
        if (context.Items[Key] is string existing) return existing;
        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16));
        context.Items[Key] = nonce;
        context.Response.Headers["Content-Security-Policy-Report-Only"] =
            $"script-src 'nonce-{nonce}' 'strict-dynamic'; style-src 'self' 'nonce-{nonce}'; object-src 'none'; base-uri 'none'";
        return nonce;
    }
}
