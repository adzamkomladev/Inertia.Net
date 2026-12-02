using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.Extensions.DependencyInjection;

namespace Inertia.Net.IntegrationTests;

/// <summary><c>ExcludeInertiaPagesFromDescription()</c> keeps page endpoints out of API Explorer and leaves the others.</summary>
public sealed class ApiDescriptionTests
{
    [Fact]
    public async Task Page_endpoints_are_left_out_and_api_endpoints_stay()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseSetting("urls", "http://127.0.0.1:0");
        builder.Services.AddInertia();
        builder.Services.AddEndpointsApiExplorer();
        await using var app = builder.Build();
        var group = app.MapGroup("").ExcludeInertiaPagesFromDescription();
        group.MapGet("/page", () => Inertia.Render("Page"));
        group.MapInertia("/about", "About");
        group.MapGet("/api/items", () => new[] { 1, 2 });
        group.MapGet("/mixed", Microsoft.AspNetCore.Http.HttpResults.Results<InertiaResult, Microsoft.AspNetCore.Http.HttpResults.Ok<int[]>> (bool api) =>
            api ? TypedResults.Ok(new[] { 1 }) : Inertia.Render("Mixed"));
        app.MapGet("/other-page", () => Inertia.Render("Other"));
        await app.StartAsync(TestContext.Current.CancellationToken);

        var paths = app.Services.GetRequiredService<IApiDescriptionGroupCollectionProvider>().ApiDescriptionGroups.Items
            .SelectMany(g => g.Items).Select(d => d.RelativePath).Order().ToArray();

        Assert.Equal(["api/items", "mixed", "other-page"], paths);
        await app.StopAsync(TestContext.Current.CancellationToken);
    }
}
