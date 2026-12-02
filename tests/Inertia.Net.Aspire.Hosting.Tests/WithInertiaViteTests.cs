using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Dotnet;
using Aspire.Hosting.JavaScript;

namespace Inertia.Net.Aspire.Hosting.Tests;

public sealed class WithInertiaViteTests
{
    // AddDotnetProject checks that the project file exists: an empty one is enough, nothing is built or run.
    private static readonly string WebDirectory = CreateWebDirectory();

    private static string CreateWebDirectory()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "web");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "Web.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk.Web\" />");
        return dir;
    }

    private static (IDistributedApplicationBuilder Builder, IResourceBuilder<DotnetProjectResource> Web) Create(params string[] args)
    {
        var builder = DistributedApplication.CreateBuilder(args);
        return (builder, builder.AddDotnetProject("web", Path.Combine(WebDirectory, "Web.csproj")));
    }

    [Fact]
    public async Task Run_mode_adds_vite_and_passes_its_endpoint_to_the_app()
    {
        var (builder, web) = Create();
        var configured = false;

        web.WithInertiaVite(configureVite: _ => configured = true);

        var vite = Assert.Single(builder.Resources.OfType<ViteAppResource>());
        Assert.Equal("web-vite", vite.Name);
        Assert.Equal(WebDirectory, vite.WorkingDirectory);
        Assert.True(configured);
        Assert.Contains(vite.Annotations.OfType<EndpointAnnotation>(), e => e.Name == "http");
        Assert.Contains(web.Resource.Annotations.OfType<WaitAnnotation>(), w => w.Resource == vite);

        var env = new Dictionary<string, object>();
        var context = new EnvironmentCallbackContext(builder.ExecutionContext, env, TestContext.Current.CancellationToken);
        foreach (var callback in web.Resource.Annotations.OfType<EnvironmentCallbackAnnotation>())
        {
            await callback.Callback(context);
        }

        var endpoint = Assert.IsType<EndpointReference>(env[InertiaAspireExtensions.DevServerUrlVariable]);
        Assert.Same(vite, endpoint.Resource);
        Assert.Equal("http", endpoint.EndpointName);
    }

    // What the AppHost's generated Projects.Web class is.
    private sealed class WebProject : IProjectMetadata
    {
        public string ProjectPath => Path.Combine(WebDirectory, "Web.csproj");
    }

    [Fact]
    public void A_project_resource_uses_its_project_directory()
    {
        var builder = DistributedApplication.CreateBuilder();
#pragma warning disable CS0618 // AddProject<T> is obsolete in Aspire 17, but existing AppHosts still use it.
        var web = builder.AddProject<WebProject>("web");
#pragma warning restore CS0618

        web.WithInertiaVite();

        Assert.Equal(WebDirectory, Assert.Single(builder.Resources.OfType<ViteAppResource>()).WorkingDirectory);
    }

    [Fact]
    public void Publish_mode_adds_nothing()
    {
        var (builder, web) = Create("--publisher", "manifest", "--output-path", Path.GetTempPath());
        var before = web.Resource.Annotations.Count;

        web.WithInertiaVite();

        Assert.Empty(builder.Resources.OfType<ViteAppResource>());
        Assert.Equal(before, web.Resource.Annotations.Count);
    }

    [Fact]
    public void An_explicit_directory_and_script_are_used()
    {
        var (builder, web) = Create();
        var dir = Path.Combine(Path.GetTempPath(), "client");

        web.WithInertiaVite(dir, "serve");

        Assert.Equal(dir, Assert.Single(builder.Resources.OfType<ViteAppResource>()).WorkingDirectory);
    }
}
