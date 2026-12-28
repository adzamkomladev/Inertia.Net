using Inertia.Net;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Inertia.Net.Pwa;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;

// The sample login form only demonstrates validation. Give consenting users a separate per-login demo identity.
internal static class FieldDemo
{
    internal static void Add(WebApplicationBuilder builder)
    {
        builder.Services.AddAuthentication().AddCookie("Field", cookie =>
        {
            cookie.Cookie.Name = "Field." + builder.Environment.ApplicationName;
            cookie.ExpireTimeSpan = DeviceStore.Lifetime;
            cookie.SlidingExpiration = false;
            cookie.Events.OnValidatePrincipal = context =>
            {
                if (context.Principal?.FindFirstValue("field") is not { } owner || !DeviceStore.Active(owner, FieldStore.Database))
                    context.RejectPrincipal();
                return Task.CompletedTask;
            };
        });
        builder.Services.AddSingleton<IOfflineStore, FieldStore>();
        builder.Services.AddSingleton<IOfflineCommandStore, FieldStore>();
        var push = builder.Configuration.GetSection("Push");
        if (push["PublicKey"] != null)
        {
            builder.Services.AddSingleton<IPushSubscriptionStore>(sp =>
                new DeviceStore(sp.GetRequiredService<IDataProtectionProvider>(), FieldStore.Database));
            builder.Services.AddHostedService<InboxDelivery>();
        }
        builder.Services.AddInertiaPwa(o =>
        {
            o.Name = "Field Notes";
            o.Partition = http => http.User.FindFirstValue("field");
            o.EnableOffline("inspections");
            o.EnableBackgroundSync();
            o.ReturnSyncSnapshot = true;
            o.CustomizeManifest = manifest =>
            {
                manifest["launch_handler"] = new JsonObject { ["client_mode"] = "focus-existing" };
                manifest["file_handlers"] = new JsonArray(new JsonObject
                {
                    ["action"] = "/pwa/field.html", ["accept"] = new JsonObject { ["text/plain"] = new JsonArray(".txt") }
                });
                manifest["shortcuts"] = new JsonArray(
                    new JsonObject { ["name"] = "Drafts", ["url"] = "/pwa/field.html" },
                    new JsonObject { ["name"] = "Inbox", ["url"] = "/live" });
            };
            if (push["PublicKey"] != null) o.EnablePushNotifications(p =>
            {
                p.PublicKey = push["PublicKey"];
                p.PrivateKey = push["PrivateKey"];
                p.Subject = push["Subject"];
            });
        });
    }

    internal static void Map(WebApplication app, Func<IInertiaLive, Task> changed)
    {
        app.UseWhen(c => c.IsInertiaPwaRequest(), branch => branch.Use(async (http, next) =>
        {
            var auth = await http.AuthenticateAsync("Field");
            if (auth.Succeeded)
            {
                http.User = auth.Principal!;
                if (HttpMethods.IsPut(http.Request.Method) && http.User.FindFirstValue("field") is { } owner &&
                    !FieldStore.TryWrite(owner, http.Request.Path.StartsWithSegments("/pwa/subscriptions")))
                {
                    http.Response.Headers.RetryAfter = "60";
                    http.Response.Headers.CacheControl = "no-store";
                    http.Response.StatusCode = 429;
                    return;
                }
            }
            await next();
        }));
        app.MapInertiaPwa();
        if (app.Services.GetService<IPushSubscriptionStore>() is { } store)
        {
            app.MapPost("/pwa/inbox", async (HttpContext http, IAntiforgery csrf, IInertiaLive live) =>
            {
                if (http.User.FindFirstValue("field") is not { } owner) return Results.Unauthorized();
                if (!await csrf.IsRequestValidAsync(http)) return Results.StatusCode(419);
                var jobs = await InboxDelivery.EnqueueAsync(owner, store, http.Request.Query["later"] == "1", http.RequestAborted);
                if (jobs == null)
                {
                    http.Response.Headers.RetryAfter = "60";
                    return Results.StatusCode(429);
                }
                await changed(live);
                return jobs > 0 ? Results.Accepted() : Results.NoContent();
            });
        }
        app.MapGet("/pwa/start", (HttpContext http, IAntiforgery csrf) =>
        {
            http.Response.Headers.CacheControl = "no-store";
            return Results.Text(csrf.GetAndStoreTokens(http).RequestToken!);
        });
        app.MapPost("/pwa/start", async (HttpContext http, IAntiforgery csrf) =>
        {
            if (!await csrf.IsRequestValidAsync(http)) return Results.StatusCode(419);
            if (!http.User.HasClaim(c => c.Type == "field"))
            {
                var id = DeviceStore.StartSession(FieldStore.Database);
                FieldStore.Prune();
                await http.SignInAsync("Field", new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, id), new Claim("field", id)], "Field")),
                    new AuthenticationProperties { IsPersistent = true });
            }
            return Results.NoContent();
        });
        app.MapPost("/pwa/end", async (HttpContext http, IAntiforgery csrf) =>
        {
            if (!await csrf.IsRequestValidAsync(http)) return Results.StatusCode(419);
            if (http.User.FindFirstValue("field") is { } owner)
            {
                DeviceStore.EndSession(owner, FieldStore.Database);
                FieldStore.Prune();
                await http.SignOutAsync("Field");
            }
            return Results.NoContent();
        });
    }
}
