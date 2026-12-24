# Inertia.Net.FastEndpoints

FastEndpoints integration for [Inertia.Net](https://inertia-dotnet.temtem.dev/) 1.14.3 on .NET 10 and .NET 11 with Inertia.js 3.12.0. Install it next to `Inertia.Net`:

```sh
dotnet add package Inertia.Net --version 1.14.3
dotnet add package Inertia.Net.FastEndpoints --version 1.14.3
```

```csharp
builder.Services.AddInertia();
builder.Services.AddFastEndpoints();
builder.Services.AddAntiforgery(o => o.HeaderName = InertiaHeaders.XsrfToken);

var app = builder.Build();
app.UseStaticFiles();
app.UseInertia();
app.UseInertiaAntiforgery();   // CSRF: XSRF-TOKEN cookie, 419 for mutations without a valid token
app.UseFastEndpoints(c => c.ConfigureInertia(ep => ep.AllowAnonymous()));   // validation redirect + Precognition
```

```csharp
public sealed class UsersEndpoint : EndpointWithoutRequest
{
    public override void Configure() => Get("/users");
    public override Task HandleAsync(CancellationToken ct) =>
        Send.InertiaAsync("Users/Index", new InertiaProps { ["users"] = users });   // also InertiaLocationAsync, InertiaBackAsync
}
```

- An endpoint that implements `ExecuteAsync` can return `Render(...)`, `Back()` or `Location(...)` directly (`Endpoint<TReq, InertiaResult>`): FastEndpoints sends any `IResult`.
- `c.ConfigureInertia()` turns validation failures of Inertia requests (not GET) into a redirect back with the errors (JSON names, `X-Inertia-Error-Bag` honoured). A `useHttp` request (`X-Requested-With: XMLHttpRequest` without `X-Inertia`) gets a `422` `{ message, errors }`. Other requests keep the normal 400. An existing `c.Endpoints.Configurator` runs first, followed by the Inertia setup and the optional callback.
- It also answers Precognition requests (`Precognition: true`) with 204 or 422 `{ message, errors }`, without running the handler.
- Native AOT: register endpoints with the FastEndpoints source generator, `AddFastEndpoints(new[] { DiscoveredTypes.All })`.

## Skip unrelated validation rules

`ConfigureInertia()` filters the errors returned to the browser. To skip the work of running unrelated rules too, add `Options(b => b.WithMetadata(new InertiaPrecognitionMetadata()))` in the endpoint's `Configure()`. Register `builder.Services.AddHttpContextAccessor()` and inject `IHttpContextAccessor accessor` into the validator:

```csharp
RuleFor(x => x.Email).NotEmpty().EmailAddress()
    .When(_ => accessor.HttpContext is not { } http ||
        InertiaPrecognition.ShouldValidate(http.Request, "email"));
```

Pass every field a cross-field rule depends on. Full submissions still run all rules. See the [login validator and endpoint](https://github.com/adzamkomladev/Inertia.Net/blob/main/samples/FastEndpoints.Svelte/LoginDemo.cs).

Documentation:
- [Quick start (FastEndpoints)](https://github.com/adzamkomladev/Inertia.Net#fastendpoints)
- [Validation and Precognition](https://github.com/adzamkomladev/Inertia.Net#validation-and-error-bags)
- [Native AOT](https://github.com/adzamkomladev/Inertia.Net#native-aot)
