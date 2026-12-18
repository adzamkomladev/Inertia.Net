using Inertia.Net;

var builder = WebApplication.CreateBuilder(args);
var target = $"ClientApp/pages/Contacts/Create.{builder.Configuration["Extension"]}";
builder.Services.AddResponseCompression();
builder.Services.AddInertia(o =>
{
    o.Share("appName", "Inertia.Net Sample");
    o.CspNonce = context => (string?)context.Items["nonce"];
    o.Vite.Integrity = true;
    if (builder.Configuration["Prefetch"] == "on")
    {
        o.Vite.Prefetch = VitePrefetch.Waterfall;
        o.Vite.PrefetchConcurrency = 1;
#if PAGE_SELECTOR
        o.Vite.PrefetchEntriesForPage = component => component == "Home" ? [target] : [];
        o.Vite.PrefetchMaxFiles = 1;
#else
        o.Vite.PrefetchEntries = [target];
#endif
    }
});

var app = builder.Build();
app.UseResponseCompression();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable",
});
app.Use(async (context, next) =>
{
    var nonce = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
    context.Items["nonce"] = nonce;
    context.Response.Headers.ContentSecurityPolicy =
        $"default-src 'self'; script-src 'self' 'nonce-{nonce}'; img-src 'self' data:; style-src 'self' 'unsafe-inline'";
    await next();
});
app.UseInertia();
app.MapInertia("/", "Home");
app.MapInertia("/contacts/create", "Contacts/Create");
app.Run();
