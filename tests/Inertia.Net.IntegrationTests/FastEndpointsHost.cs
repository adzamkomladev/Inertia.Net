using FastEndpoints;
using FluentValidation;
using Inertia.Net.FastEndpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Void = FastEndpoints.Void;

namespace Inertia.Net.IntegrationTests;

/// <summary>
/// The FastEndpoints conformance host. Only the endpoints in <see cref="FastEndpointsRoutes"/> are discovered, so other test
/// types (MVC controllers, the Minimal API host) are never picked up.
/// </summary>
public sealed class FastEndpointsHost : IConformanceHost
{
    // FastEndpoints discovers endpoints once per process (static state), so the extra routes that FastEndpointsTests adds
    // under /fe are discovered here as well.
    public static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<FastEndpointsTests.HandlerCalls>();
        services.AddFastEndpoints(o => o.Filter = t =>
            t.Namespace == typeof(FastEndpointsRoutes.PageEndpoint).Namespace || t.DeclaringType == typeof(FastEndpointsTests));
    }

    public static void MapRoutes(WebApplication app) => app.UseFastEndpoints(c => c.ConfigureInertia(AllowAnonymous));

    // FastEndpoints keeps endpoint definitions for the process: the cookie authentication tests' endpoints keep their own
    // requirements in every app that maps them, or a later app finds them anonymous.
    public static void AllowAnonymous(EndpointDefinition ep)
    {
        if (!ep.EndpointType.Name.StartsWith("Secret", StringComparison.Ordinal))
        {
            ep.AllowAnonymous();
        }
    }
}

/// <summary>The route contract as FastEndpoints endpoints.</summary>
public static class FastEndpointsRoutes
{
    private static readonly string[] Mutations = ["POST", "PUT", "PATCH", "DELETE", "QUERY"];

    public sealed class ThrowEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/throw");
        public override Task HandleAsync(CancellationToken ct) => throw new InvalidOperationException("failed");
    }

    public sealed class ArrayEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/array");
        public override Task HandleAsync(CancellationToken ct) => Send.InertiaAsync("Array", MinimalApiHost.ArrayProps());
    }

    public sealed class PageEndpoint(ConformanceCounters counters) : EndpointWithoutRequest
    {
        public override void Configure() => Get("/page");

        public override async Task HandleAsync(CancellationToken ct)
        {
            counters.HitPage();
            await Send.InertiaAsync("Page", new InertiaProps { ["message"] = "hello" });
        }
    }

    public sealed class TypedRequest
    {
        public int Id { get; set; }
    }

    public sealed class TypedEndpoint : Endpoint<TypedRequest>
    {
        public override void Configure()
        {
            Get("/typed/{id:int}");
            Description(b => b.WithName("typed.show"));
        }

        public override Task HandleAsync(TypedRequest req, CancellationToken ct) => Send.InertiaAsync(new TypedHostPage(req.Id));
    }

    public sealed class TypedStoreEndpoint : Endpoint<TypedStoreInput>
    {
        public override void Configure()
        {
            Post("/typed");
            Description(b => b.WithName("typed.store"));
        }

        public override Task HandleAsync(TypedStoreInput req, CancellationToken ct) => Send.RedirectAsync($"/typed/{req.Id}");
    }

    public sealed class TypedDataEndpoint : EndpointWithoutRequest<TypedData[]>
    {
        public override void Configure()
        {
            Get("/typed/data");
            Description(b => b.WithName("typed.data"));
        }

        public override Task HandleAsync(CancellationToken ct) => Send.OkAsync([new TypedData(1)], ct);
    }

    public sealed class SecretEndpoint : EndpointWithoutRequest
    {
        public override void Configure()
        {
            Get("/secret");
            Description(b => b.WithInertiaSensitive());
        }

        public override Task HandleAsync(CancellationToken ct) => Send.InertiaAsync("Secret");
    }

    public sealed class SecretMutationEndpoint : EndpointWithoutRequest
    {
        public override void Configure()
        {
            Verbs(Mutations);
            Routes("/secret");
        }

        public override Task HandleAsync(CancellationToken ct) => Send.InertiaBackAsync();
    }

    public sealed class SecretAdminEndpoint : EndpointWithoutRequest
    {
        public override void Configure()
        {
            Get("/secret/admin");
            Roles("admin");
        }

        public override Task HandleAsync(CancellationToken ct) => Send.InertiaAsync("Admin");
    }

    public sealed class SignInEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Post("/sign-in");

        public override async Task HandleAsync(CancellationToken ct)
        {
            await AuthRoutes.SignInAsync(HttpContext);
            await Send.NoContentAsync(ct);
        }
    }

    public sealed class UsersEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/users");
        public override Task HandleAsync(CancellationToken ct) => Send.InertiaAsync("Users");
    }

    public sealed class BackTestEndpoint : EndpointWithoutRequest
    {
        public override void Configure()
        {
            Verbs(Http.POST, Http.PUT);
            Routes("/back-test");
        }

        public override Task HandleAsync(CancellationToken ct) => Send.InertiaBackAsync();
    }

    public sealed class CafeEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/café");

        public override Task HandleAsync(CancellationToken ct) => Send.InertiaAsync("Page");
    }

    public sealed class PagedEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/paged");
        public override async Task HandleAsync(CancellationToken ct) => await Send.InertiaAsync("Paged",
            await PagedPage.OffsetAsync(PageRequest.From(HttpContext.Request.Query, defaultPerPage: 10), false, ct));
    }

    public sealed class PagedScrollEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/paged/scroll");
        public override async Task HandleAsync(CancellationToken ct) => await Send.InertiaAsync("Paged",
            await PagedPage.OffsetAsync(PageRequest.From(HttpContext.Request.Query, defaultPerPage: 10), true, ct));
    }

    public sealed class PagedCursorEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/paged/cursor");
        public override async Task HandleAsync(CancellationToken ct) => await Send.InertiaAsync("Paged",
            await PagedPage.CursorAsync(CursorRequest.From(HttpContext.Request.Query, defaultPerPage: 10), ct));
    }

    public sealed class LiveEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/live");

        public override Task HandleAsync(CancellationToken ct)
        {
            HttpContext.Inertia().Share("bell", LivePage.Bell());
            return Send.InertiaAsync("Live", LivePage.Props(new InertiaRequest(HttpContext.Request.Headers).SocketId));
        }
    }

    public sealed class PartialEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/partial");

        public override Task HandleAsync(CancellationToken ct) => Send.InertiaAsync("Partial", new InertiaProps
        {
            ["a"] = 1,
            ["b"] = Prop(() => 2),
            ["c"] = Always(3),
            ["d"] = Optional(() => 4),
        });
    }

    public sealed class DeferredEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/deferred");

        public override Task HandleAsync(CancellationToken ct) => Send.InertiaAsync("Deferred", new InertiaProps
        {
            ["a"] = 1,
            ["b"] = Defer(_ => Task.FromResult("b")),
            ["c"] = Defer(() => "c", "other"),
        });
    }

    public sealed class FormRequest
    {
        public string? Name { get; set; }
    }

    public sealed class FormValidator : Validator<FormRequest>
    {
        public FormValidator() => RuleFor(x => x.Name).NotEmpty();
    }

    public sealed class FormEndpoint(ConformanceCounters counters) : Endpoint<FormRequest>
    {
        public override void Configure()
        {
            Verbs(Mutations);
            Routes("/form");
        }

        public override Task HandleAsync(FormRequest req, CancellationToken ct)
        {
            counters.Submit();
            HttpContext.Inertia().Flash("success", $"Saved {req.Name}");
            return Send.RedirectAsync("/page");
        }
    }

    public sealed class RedirectEndpoint : EndpointWithoutRequest
    {
        public override void Configure()
        {
            Verbs(Mutations);
            Routes("/redirect");
        }

        public override Task HandleAsync(CancellationToken ct) => Send.RedirectAsync("/page");
    }

    public sealed class NRequest
    {
        public int N { get; set; }
    }

    public sealed class FlashEndpoint : Endpoint<NRequest>
    {
        public override void Configure() => Post("/flash/{n}");

        public override Task HandleAsync(NRequest req, CancellationToken ct)
        {
            HttpContext.Inertia().Flash("n", req.N);
            return Send.RedirectAsync($"/isolated/{req.N}");
        }
    }

    public sealed class IsolatedEndpoint : Endpoint<NRequest>
    {
        public override void Configure() => Get("/isolated/{n}");

        public override Task HandleAsync(NRequest req, CancellationToken ct)
        {
            HttpContext.Inertia().Share("shared", req.N).EncryptHistory(req.N % 2 == 0);
            return Send.InertiaAsync("Isolated", new InertiaProps
            {
                ["n"] = Prop(async () =>
                {
                    await Task.Yield();
                    return req.N;
                }),
            });
        }
    }

    public sealed class FragmentRedirectEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/fragment-redirect");

        public override Task HandleAsync(CancellationToken ct) => Send.RedirectAsync("/page#section");
    }

    public sealed class ExternalEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/external");

        public override Task HandleAsync(CancellationToken ct) => Send.InertiaLocationAsync("https://external.example/path");
    }

    public sealed class EmptyEndpoint : EndpointWithoutRequest
    {
        public override void Configure()
        {
            Verbs("GET", "POST", "PUT", "PATCH", "DELETE", "QUERY");
            Routes("/empty");
        }

        public override Task HandleAsync(CancellationToken ct) => Send.ResultAsync(Results.Ok());
    }

    public sealed class ClearHistoryEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/clear-history");

        public override Task HandleAsync(CancellationToken ct)
        {
            HttpContext.Inertia().ClearHistory();
            return Send.RedirectAsync("/page");
        }
    }

    public sealed class PreserveFragmentEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/preserve-fragment");

        public override Task HandleAsync(CancellationToken ct)
        {
            HttpContext.Inertia().PreserveFragment();
            return Send.RedirectAsync("/page");
        }
    }

    public sealed class EncryptEndpoint : EndpointWithoutRequest
    {
        public override void Configure() => Get("/encrypt");

        public override Task HandleAsync(CancellationToken ct)
        {
            HttpContext.Inertia().EncryptHistory();
            return Send.InertiaAsync("Page");
        }
    }

    /// <summary>Returns the result from <c>ExecuteAsync</c> instead of using <c>Send</c>.</summary>
    public sealed class ErrorPageEndpoint : EndpointWithoutRequest<InertiaResult>
    {
        public override void Configure() => Get("/error-page");

        public override Task<InertiaResult> ExecuteAsync(CancellationToken ct) =>
            Task.FromResult(Render("Error", new InertiaProps { ["status"] = 404 }).WithStatusCode(404));
    }

    public sealed class SsrOffEndpoint : EndpointWithoutRequest<InertiaResult>
    {
        public override void Configure() => Get("/ssr-off");

        public override Task<InertiaResult> ExecuteAsync(CancellationToken ct) => Task.FromResult(Render("Page").WithoutSsr());
    }

    public sealed class SsrRequiredEndpoint : EndpointWithoutRequest<InertiaResult>
    {
        public override void Configure() => Get("/ssr-required");

        public override Task<InertiaResult> ExecuteAsync(CancellationToken ct) => Task.FromResult(Render("Page").WithSsr(SsrMode.Required));
    }
}
