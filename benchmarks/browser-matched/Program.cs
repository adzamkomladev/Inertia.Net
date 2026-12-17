var builder = WebApplication.CreateBuilder(args);
var hints = builder.Configuration["Hints"] ?? throw new InvalidOperationException("Missing Hints");
var extension = builder.Configuration["Extension"] ?? throw new InvalidOperationException("Missing Extension");
builder.Services.AddResponseCompression();
builder.Services.AddInertia(o =>
{
    o.Share("appName", "Inertia.Net Sample");
    o.Vite.Integrity = true;
    if (hints != "entry")
        o.Vite.PageModule = component => $"ClientApp/pages/{component}.{extension}";
#if PAGE_IMPORTS
    o.Vite.PreloadPageImports = hints == "static";
#else
    if (hints == "static")
        o.RootView = "manual.html";
#endif
    if (builder.Configuration["Rendering"] == "ssr")
    {
        o.Ssr.BundlePath = "ssr/ssr.js";
        o.Ssr.UseNodeProcess();
        o.Ssr.Mode = SsrMode.Required;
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
    context.Response.Headers["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'";
    await next();
});
app.UseInertia();
app.MapInertia("/", "Home");
app.MapInertia("/contacts/create", "Contacts/Create");
app.Run();
