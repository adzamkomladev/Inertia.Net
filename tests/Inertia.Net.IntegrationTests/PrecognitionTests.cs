using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Inertia.Net.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.IntegrationTests;

/// <summary>
/// Minimal API Precognition (<c>WithInertiaPrecognition()</c>), against the protocol of the laravel-precognition client: request
/// <c>Precognition: true</c> + <c>Precognition-Validate-Only</c>; response <c>Precognition: true</c>, <c>Vary: Precognition</c>,
/// 204 + <c>Precognition-Success: true</c> or 422 <c>{ message, errors }</c>; the handler never runs.
/// </summary>
public sealed class PrecognitionTests
{
    private static Task<ConformanceApp> StartAsync() => ConformanceApp.StartAsync<Host>();

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string url, object body, string? only = null, bool precognitive = true, bool inertia = false)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        if (precognitive)
        {
            request.WithHeader("Precognition", "true");
        }

        if (inertia)
        {
            request.WithHeader(InertiaHeaders.Inertia, "true");
        }

        if (only is not null)
        {
            request.WithHeader("Precognition-Validate-Only", only);
        }

        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static async Task<JsonObject> ErrorsAsync(HttpResponseMessage response) =>
        JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["errors"]!.AsObject();

    [Theory]
    [InlineData("/mvc/preview")]
    [InlineData("/mvc/api-preview")]
    public async Task Marked_controller_actions_validate_before_automatic_400_and_never_submit_previews(string path)
    {
        await using var app = await ConformanceApp.StartAsync<MvcHost>();
        using var client = app.CreateClient();
        var calls = app.App.Services.GetRequiredService<ConformanceCounters>();
        var good = new { items = new[] { new { email = "a@b.c" } } };
        var bad = new { items = new[] { new { email = "" } } };
        using var valid = await PostAsync(client, path, good);
        valid.AssertSuccessfulPrecognition();
        using var excluded = await PostAsync(client, path, bad, "other");
        excluded.AssertSuccessfulPrecognition();
        using var invalid = await PostAsync(client, path, bad, "items[0].email", inertia: true);
        await invalid.AssertPrecognitionErrorAsync("items.0.email", cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(invalid.Headers.Contains("Set-Cookie"));
        using var ordinary = await PostAsync(client, path, bad, precognitive: false, inertia: true);
        Assert.Equal(HttpStatusCode.Found, ordinary.StatusCode);
        Assert.Equal(0, calls.Page);
        using var submitted = await PostAsync(client, path, good, precognitive: false);
        Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
        Assert.Contains("Precognition", submitted.Header("Vary"), StringComparison.Ordinal);
        Assert.Equal(1, calls.Page);
        using var unmarked = await PostAsync(client, "/mvc/collection", good);
        Assert.Null(unmarked.Header("Precognition"));
    }

    [Fact]
    public async Task Test_helpers_validate_a_real_form_without_running_its_handler()
    {
        await using var app = await StartAsync();
        using var client = app.CreateClient();
        var ct = TestContext.Current.CancellationToken;
        using var validRequest = new HttpRequestMessage(HttpMethod.Post, "/precog") { Content = JsonContent.Create(new { name = "Ann", email = "a@b.c" }) };
        using var valid = await client.SendAsync(validRequest.WithPrecognition("email"), ct);
        valid.AssertSuccessfulPrecognition();

        using var invalidRequest = new HttpRequestMessage(HttpMethod.Post, "/precog") { Content = JsonContent.Create(new { name = "", email = "" }) };
        using var invalid = await client.SendAsync(invalidRequest.WithPrecognition("email"), ct);
        await invalid.AssertPrecognitionErrorAsync("email", cancellationToken: ct);
        await Assert.ThrowsAsync<InertiaAssertionException>(() => invalid.AssertPrecognitionErrorAsync("name", cancellationToken: ct));
        Assert.Empty(app.App.Services.GetRequiredService<Calls>().Names);

        using var ordinary = new HttpResponseMessage(HttpStatusCode.NoContent);
        Assert.Throws<InertiaAssertionException>(() => ordinary.AssertSuccessfulPrecognition());
        using var throttled = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        throttled.Headers.Add("Precognition", "true");
        Assert.Throws<InertiaAssertionException>(() => throttled.AssertSuccessfulPrecognition());
    }

    [Fact]
    public async Task Failure_is_a_422_with_message_and_errors_and_the_handler_does_not_run()
    {
        await using var app = await StartAsync();
        var response = await PostAsync(app.CreateClient(), "/precog", new { name = "", email = "" });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("true", response.Header("Precognition"));
        Assert.Contains("Precognition", response.Header("Vary"), StringComparison.Ordinal);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;
        Assert.Contains("(and 1 more error)", (string?)body["message"], StringComparison.Ordinal);
        var errors = body["errors"]!.AsObject();
        Assert.Equal(["email", "name"], errors.Select(e => e.Key).Order());
        Assert.All(errors, e => Assert.IsType<JsonArray>(e.Value));
        Assert.Empty(app.App.Services.GetRequiredService<Calls>().Names);
    }

    [Fact]
    public async Task Success_is_a_204_with_precognition_success()
    {
        await using var app = await StartAsync();
        var response = await PostAsync(app.CreateClient(), "/precog", new { name = "Ann", email = "a@b.c" });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("true", response.Header("Precognition"));
        Assert.Equal("true", response.Header("Precognition-Success"));
        Assert.Contains("Precognition", response.Header("Vary"), StringComparison.Ordinal);
        Assert.Empty(app.App.Services.GetRequiredService<Calls>().Names); // neither the handler nor the inner filter ran
    }

    [Fact]
    public async Task Validate_only_limits_the_errors_to_the_named_fields()
    {
        await using var app = await StartAsync();
        var client = app.CreateClient();

        var email = await PostAsync(client, "/precog", new { name = "", email = "" }, only: "email");
        Assert.Equal(["email"], (await ErrorsAsync(email)).Select(e => e.Key));

        var both = await PostAsync(client, "/precog", new { name = "", email = "" }, only: "name, email");
        Assert.Equal(["email", "name"], (await ErrorsAsync(both)).Select(e => e.Key).Order());

        // Only valid fields were asked for: success although others are invalid.
        var ok = await PostAsync(client, "/precog", new { name = "", email = "a@b.c" }, only: "email");
        Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);

        // Like the other header lists, an oversized list is ignored: every field is validated.
        var many = string.Join(',', Enumerable.Range(0, InertiaRequest.MaxListEntries).Select(i => $"f{i}"));
        var capped = await PostAsync(client, "/precog", new { name = "", email = "" }, only: "email," + many);
        Assert.Equal(["email", "name"], (await ErrorsAsync(capped)).Select(e => e.Key).Order());
        var atCap = await PostAsync(client, "/precog", new { name = "", email = "" }, only: "email," + many[(many.IndexOf(',', StringComparison.Ordinal) + 1)..]);
        Assert.Equal(["email"], (await ErrorsAsync(atCap)).Select(e => e.Key));
    }

    [Fact]
    public async Task Nested_errors_use_json_names_and_match_validate_only_by_prefix()
    {
        await using var app = await StartAsync();
        var client = app.CreateClient();

        Assert.Equal(["address.street"], (await ErrorsAsync(await PostAsync(client, "/precog-nested", new { address = new { street = "" } }))).Select(e => e.Key));
        Assert.Equal(["address.street"], (await ErrorsAsync(await PostAsync(client, "/precog-nested", new { address = new { street = "" } }, only: "address"))).Select(e => e.Key));
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(client, "/precog-nested", new { address = new { street = "" } }, only: "other")).StatusCode);
        // A prefix matches whole path segments only, and a long list of fields still matches.
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(client, "/precog-nested", new { address = new { street = "" } }, only: "addr, address.str")).StatusCode);
        var many = string.Join(',', Enumerable.Range(0, 2000).Select(i => $"f{i}")) + ",address";
        Assert.Equal(["address.street"], (await ErrorsAsync(await PostAsync(client, "/precog-nested", new { address = new { street = "" } }, only: many))).Select(e => e.Key));
    }

    [Fact]
    public async Task Endpoints_without_validatable_parameters_succeed()
    {
        await using var app = await StartAsync();
        var response = await PostAsync(app.CreateClient(), "/precog-none", new { });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("true", response.Header("Precognition-Success"));
    }

    [Fact]
    public async Task Other_requests_behave_like_with_inertia_validation()
    {
        await using var app = await StartAsync();
        var client = app.CreateClient();
        var calls = app.App.Services.GetRequiredService<Calls>();

        var plain = await PostAsync(client, "/precog", new { name = "", email = "" }, precognitive: false);
        Assert.Equal(HttpStatusCode.BadRequest, plain.StatusCode);
        Assert.Null(plain.Header("Precognition"));
        Assert.Contains("Precognition", plain.Header("Vary"), StringComparison.Ordinal);

        var inertia = await PostAsync(client, "/precog", new { name = "", email = "" }, precognitive: false, inertia: true);
        Assert.Equal(HttpStatusCode.Found, inertia.StatusCode);
        Assert.Empty(calls.Names);

        var valid = await PostAsync(client, "/precog", new { name = "Ann", email = "a@b.c" }, precognitive: false);
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        Assert.Equal(["inner", "handler"], calls.Names);
    }

    // .NET 11 runs endpoint filters after a binding failure (status already 400, argument missing): a malformed body must not
    // pass Precognition as valid or redirect back without errors. .NET 10 never runs the filters here; both answer 400.
    [Fact]
    public async Task A_malformed_body_is_a_400_for_precognitive_and_inertia_requests()
    {
        await using var app = await StartAsync();
        var client = app.CreateClient();

        foreach (var (precognitive, inertia) in new[] { (true, false), (false, true) })
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/precog") { Content = new StringContent("{", System.Text.Encoding.UTF8, "application/json") };
            if (precognitive) request.WithHeader("Precognition", "true");
            if (inertia) request.WithHeader(InertiaHeaders.Inertia, "true");
            var response = await client.SendAsync(request, TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Null(response.Header("Precognition-Success"));
        }

        Assert.Empty(app.App.Services.GetRequiredService<Calls>().Names);
    }

#if NET11_0_OR_GREATER
    [Fact]
    public async Task Async_validation_attributes_report_through_precognition_and_inertia_validation()
    {
        await using var app = await StartAsync();
        var client = app.CreateClient();

        var precognitive = await PostAsync(client, "/precog-async", new { name = "taken" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, precognitive.StatusCode);
        Assert.Equal(["name"], (await ErrorsAsync(precognitive)).Select(e => e.Key));
        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(client, "/precog-async", new { name = "free" })).StatusCode);

        var inertia = await PostAsync(client, "/validate-async", new { name = "taken" }, precognitive: false, inertia: true);
        Assert.Equal(HttpStatusCode.Found, inertia.StatusCode);
        var page = await (await client.InertiaGetAsync("/page")).PageAsync();
        Assert.Equal("The name is taken.", (string?)page["props"]!["errors"]!["name"]);
    }
#endif

    public sealed class Calls
    {
        public List<string> Names { get; } = [];
    }

    [Fact]
    public void Selection_resolves_aliases_indices_and_dependencies_only_on_marked_endpoints()
    {
        var http = new DefaultHttpContext();
        var request = http.Request;
        request.Headers[InertiaPrecognition.Header] = "true";
        request.Headers[InertiaPrecognition.ValidateOnlyHeader] = "items[1].mail, other";
        Assert.True(InertiaPrecognition.ShouldValidate(request, "unrelated"));
        http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(new InertiaPrecognitionMetadata()), "test"));
        var schema = new NamingJsonContext(new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)).NamingInput;
        Assert.True(InertiaPrecognition.ShouldValidate(request, schema, "Items"));
        Assert.True(InertiaPrecognition.ShouldValidate(request, schema, "DisplayName", "Items[1].Email"));
        Assert.False(InertiaPrecognition.ShouldValidate(request, schema, "Items.0.Email", "Items[10].Email"));
        Assert.False(InertiaPrecognition.ShouldValidate(request, "items.1.ma"));
        Assert.True(InertiaPrecognition.ShouldValidate(request));
        request.Headers[InertiaPrecognition.ValidateOnlyHeader] = "items.1";
        Assert.True(InertiaPrecognition.ShouldValidate(request, schema, "Items[1].Email"));
        request.Headers[InertiaPrecognition.ValidateOnlyHeader] = " , ";
        Assert.True(InertiaPrecognition.ShouldValidate(request, "unrelated"));
        request.Headers[InertiaPrecognition.ValidateOnlyHeader] = string.Join(',', Enumerable.Range(0, InertiaRequest.MaxListEntries + 1).Select(i => $"f{i}"));
        Assert.True(InertiaPrecognition.ShouldValidate(request, "unrelated"));
    }

    [Fact]
    public async Task Field_rules_skip_work_after_access_checks_and_run_on_full_submits_with_a_bag()
    {
        await using var app = await StartAsync();
        var client = app.CreateClient();
        var calls = app.App.Services.GetRequiredService<Calls>();
        var input = new { email = "taken", name = "Ann" };
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(client, "/checked", input, "email")).StatusCode);
        Assert.Empty(calls.Names);
        client.DefaultRequestHeaders.Add("X-Test-Access", "yes");
        (await PostAsync(client, "/checked", input, "name")).AssertSuccessfulPrecognition();
        Assert.Equal(["cross"], calls.Names);
        var invalid = await PostAsync(client, "/checked", input, "email");
        await invalid.AssertPrecognitionErrorAsync("email", cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(["cross", "cross", "lookup"], calls.Names);
        client.DefaultRequestHeaders.Add(InertiaHeaders.ErrorBag, "profile");
        var submit = await PostAsync(client, "/checked", input, "name", precognitive: false, inertia: true);
        Assert.Equal(HttpStatusCode.Found, submit.StatusCode);
        Assert.Equal(["cross", "cross", "lookup", "cross", "lookup"], calls.Names);
        client.DefaultRequestHeaders.Remove(InertiaHeaders.ErrorBag);
        var page = await (await client.InertiaGetAsync("/page")).PageAsync();
        Assert.Equal("Already taken", (string?)page["props"]!["errors"]!["profile"]!["email"]);
    }

    [Fact]
    public async Task Collection_validate_only_keeps_the_invalid_indexed_field()
    {
        await using var app = await StartAsync();
        var response = await PostAsync(app.CreateClient(), "/precog-collection", new { items = new[] { new { email = "" } } }, "items.0.email");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(["items.0.email"], (await ErrorsAsync(response)).Select(e => e.Key));
    }

    public sealed class Host : IConformanceHost
    {
        public static void ConfigureServices(IServiceCollection services)
        {
            MinimalApiHost.ConfigureServices(services); // AddValidation(): the generator allows one call site per project
            services.AddSingleton<Calls>();
            services.AddHttpContextAccessor();
        }

        public static void MapRoutes(WebApplication app)
        {
            app.MapGet("/page", () => Render("Page"));
            app.MapPost("/checked", ([FromBody] CheckedInput input) => Results.Ok())
                .AddEndpointFilter((context, next) => context.HttpContext.Request.Headers.ContainsKey("X-Test-Access")
                    ? next(context) : ValueTask.FromResult<object?>(Results.StatusCode(403)))
                .WithInertiaPrecognition();
            app.MapPost("/precog", ([FromBody] PrecogInput input, Calls calls) =>
                {
                    calls.Names.Add("handler");
                    return Results.Ok();
                })
                .WithInertiaPrecognition()
                .AddEndpointFilter(async (context, next) =>
                {
                    context.HttpContext.RequestServices.GetRequiredService<Calls>().Names.Add("inner");
                    return await next(context);
                });
            app.MapPost("/precog-nested", ([FromBody] NestedInput input) => Results.Ok()).WithInertiaPrecognition();
            app.MapPost("/precog-none", () => Results.Ok()).WithInertiaPrecognition();
            app.MapPost("/precog-collection", ([FromBody] CollectionInput input) => Results.Ok()).WithInertiaPrecognition();
#if NET11_0_OR_GREATER
            app.MapPost("/precog-async", ([FromBody] AsyncInput input) => Results.Ok()).WithInertiaPrecognition();
            app.MapPost("/validate-async", ([FromBody] AsyncInput input) => Results.Ok()).WithInertiaValidation();
#endif
        }
    }

    public sealed class PrecogInput
    {
        [Required]
        public string? Name { get; set; }

        [Required]
        public string? Email { get; set; }
    }

    public sealed class CheckedInput
    {
        [CheckEmail] public string? Email { get; set; }
        public string? Name { get; set; }
    }

    [AttributeUsage(AttributeTargets.Property)]
    public sealed class CheckEmailAttribute : ValidationAttribute
    {
        protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
        {
            var http = validationContext.GetRequiredService<IHttpContextAccessor>().HttpContext!;
            var calls = validationContext.GetRequiredService<Calls>();
            if (InertiaPrecognition.ShouldValidate(http.Request)) calls.Names.Add("cross");
            if (!InertiaPrecognition.ShouldValidate(http.Request, "email")) return ValidationResult.Success;
            calls.Names.Add("lookup");
            return value as string == "taken" ? new ValidationResult("Already taken") : ValidationResult.Success;
        }
    }

#if NET11_0_OR_GREATER
    public sealed class AsyncInput
    {
        [NotTakenAsync]
        public string? Name { get; set; }
    }

    // Async only: the synchronous path accepts everything, so an error proves the async validator ran.
    [AttributeUsage(AttributeTargets.Property)]
    public sealed class NotTakenAsyncAttribute : AsyncValidationAttribute
    {
        protected override ValidationResult? IsValid(object? value, ValidationContext validationContext) => ValidationResult.Success;

        protected override async Task<ValidationResult?> IsValidAsync(object? value, ValidationContext validationContext, CancellationToken cancellationToken)
        {
            await Task.Yield();
            return value as string == "taken" ? new ValidationResult("The name is taken.") : ValidationResult.Success;
        }
    }
#endif

    public sealed class NestedInput
    {
        [Required]
        public NestedAddress? Address { get; set; }
    }

    public sealed class NestedAddress
    {
        [Required]
        public string? Street { get; set; }
    }

    public sealed class CollectionInput
    {
        public List<CollectionItem> Items { get; set; } = [];
    }
    public sealed class CollectionItem
    {
        [Required] public string? Email { get; set; }
    }
}
