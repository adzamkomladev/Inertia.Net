using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Inertia.Net;

/// <summary>
/// Precognition (live validation) as the laravel-precognition client expects it: the request carries <c>Precognition: true</c> and
/// optionally <c>Precognition-Validate-Only: a,b.c</c>; precognitive responses carry <c>Precognition: true</c> (the client throws without it)
/// and <c>Vary: Precognition</c>; valid is <c>204</c> + <c>Precognition-Success: true</c>, invalid is <c>422</c> with
/// <c>{ "message", "errors": { field: [messages] } }</c>. The handler never runs.
/// </summary>
public static class InertiaPrecognition
{
    /// <summary>The request and response header identifying a precognitive validation request.</summary>
    public const string Header = "Precognition";
    /// <summary>The request header listing the client field paths whose errors should be returned.</summary>
    public const string ValidateOnlyHeader = "Precognition-Validate-Only";
    /// <summary>The response header indicating that precognitive validation succeeded.</summary>
    public const string SuccessHeader = "Precognition-Success";

    /// <summary>
    /// Returns whether the request carries <c>Precognition: true</c>. For a separate validation rate-limit bucket, also check
    /// the endpoint's <see cref="InertiaPrecognitionMetadata"/>; the header alone does not guarantee that the handler is skipped.
    /// </summary>
    public static bool IsPrecognitive(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return string.Equals(request.Headers[Header], "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Whether to run an opt-in validation rule for the supplied client paths, including every field the rule depends on.
    /// An empty list (an undeclared cross-field rule), a full submit or an endpoint without
    /// <see cref="InertiaPrecognitionMetadata"/> always runs the rule. Never use this for authorization.
    /// </summary>
    public static bool ShouldValidate(HttpRequest request, params string[] fields) =>
        ShouldValidate(request, null, fields);

    /// <summary>
    /// Like <see cref="ShouldValidate(HttpRequest,string[])"/>, resolving CLR paths such as <c>Items[0].Email</c>
    /// through the request JSON contract, including member aliases. Pass all dependencies of a cross-field rule.
    /// </summary>
    public static bool ShouldValidate(HttpRequest request, JsonTypeInfo? schema, params string[] fields)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(fields);
        if (fields.Length == 0 || !IsPrecognitive(request)
            || request.HttpContext.GetEndpoint()?.Metadata.GetMetadata<InertiaPrecognitionMetadata>() is null)
            return true;

        var only = RequestedFields(request, remember: true);
        if (only is null) return true;
        var lookup = only.GetAlternateLookup<ReadOnlySpan<char>>();
        foreach (var field in fields)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(field);
            var path = schema is null && !field.Contains('[') ? field
                : InertiaValidationFilter.ToClientPath(field, schema?.Options.PropertyNamingPolicy, schema);
            if (Matches(path, lookup)) return true;
            // A rule declared on a whole collection may contribute errors to a requested child.
            foreach (var requested in only)
                if (requested.Length > path.Length && requested[path.Length] is '.' or '['
                    && requested.StartsWith(path, StringComparison.Ordinal)) return true;
        }

        return false;
    }

    private sealed record Selection(string Header, HashSet<string> Fields);

    private static HashSet<string>? RequestedFields(HttpRequest request, bool remember = false)
    {
        var only = request.Headers[ValidateOnlyHeader].ToString();
        if (only.Length == 0) return null;
        // Multiple rules and the final error filter share one parse, scoped to this request.
        if (request.HttpContext.Features.Get<Selection>() is { } cached && cached.Header == only)
            return cached.Fields;
        // Like the partial reload lists, a longer list (no client sends one) is ignored: everything is validated and returned.
        var entries = 0;
        foreach (var range in only.AsSpan().Split(','))
            if (!only.AsSpan()[range].Trim().IsEmpty && ++entries > InertiaRequest.MaxListEntries) return null;
        var fields = only.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(f => InertiaValidationFilter.ToClientPath(f, null)).ToHashSet(StringComparer.Ordinal);
        if (fields.Count == 0) return null;
        if (remember) request.HttpContext.Features.Set(new Selection(only, fields));
        return fields;
    }

    internal static void AppendVary(IHeaderDictionary headers) => headers.Vary = StringValues.Concat(headers.Vary, Header);

    /// <summary>The response for a precognitive request; <paramref name="errors"/> use CLR member paths, keyed to JSON names here.</summary>
    internal static IResult Result(HttpContext httpContext, Dictionary<string, string[]>? errors, JsonNamingPolicy? naming, JsonTypeInfo? schema = null)
    {
        if (errors is not { Count: > 0 })
        {
            return new ValidationErrorsResult(null, precognitive: true);
        }

        errors = InertiaValidationFilter.ToClientKeys(errors, naming, schema);
        if (RequestedFields(httpContext.Request) is { } fields)
        {
            var lookup = fields.GetAlternateLookup<ReadOnlySpan<char>>();
            errors = errors
                .Where(e => Matches(e.Key, lookup))
                .ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
        }

        return new ValidationErrorsResult(errors.Count == 0 ? null : errors, precognitive: true);
    }

    /// <summary>A <c>422</c> with <c>{ message, errors }</c> (client keys), the body <c>useHttp</c> reads into <c>form.errors</c>.</summary>
    internal static IResult Unprocessable(Dictionary<string, string[]> errors) => new ValidationErrorsResult(errors, precognitive: false);

    // A precognitive 422 not limited by Precognition-Validate-Only: for failures that happened before any field was validated.
    internal static IResult Rejected(Dictionary<string, string[]> errors) => new ValidationErrorsResult(errors, precognitive: true);

    // A field matches itself and, when it names an object or array, everything below it: the key, or a prefix of it ending before a
    // '.' or '['. One lookup per prefix, so a long header costs no more per error than a short one.
    private static bool Matches(string key, HashSet<string>.AlternateLookup<ReadOnlySpan<char>> fields)
    {
        if (fields.Contains(key)) return true;
        for (var i = 0; i < key.Length; i++)
        {
            var next = key.AsSpan(i).IndexOfAny(PathSeparators);
            if (next < 0) break;
            i += next;
            if (i > 0 && fields.Contains(key.AsSpan(0, i))) return true;
        }

        return false;
    }

    private static readonly SearchValues<char> PathSeparators = SearchValues.Create(".[");

    private sealed class ValidationErrorsResult(Dictionary<string, string[]>? errors, bool precognitive) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            var response = httpContext.Response;
            if (precognitive)
            {
                response.Headers[Header] = "true";
                AppendVary(response.Headers);
            }

            if (errors is null)
            {
                response.StatusCode = StatusCodes.Status204NoContent;
                response.Headers[SuccessHeader] = "true";
                return;
            }

            response.StatusCode = StatusCodes.Status422UnprocessableEntity;
            response.ContentType = "application/json";
            await using var writer = new Utf8JsonWriter(response.BodyWriter);
            writer.WriteStartObject();
            var first = errors.Values.FirstOrDefault(v => v.Length > 0)?[0] ?? "The given data was invalid.";
            writer.WriteString("message", errors.Count == 1 ? first : $"{first} (and {errors.Count - 1} more error{(errors.Count == 2 ? "" : "s")})");
            writer.WriteStartObject("errors");
            foreach (var (field, messages) in errors)
            {
                writer.WriteStartArray(field);
                foreach (var message in messages)
                {
                    writer.WriteStringValue(message);
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }
    }
}
