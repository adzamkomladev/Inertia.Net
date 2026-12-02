using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.JavaScript;

namespace Aspire.Hosting;

/// <summary>AppHost extensions for Inertia.Net projects.</summary>
public static class InertiaAspireExtensions
{
    /// <summary>The environment variable that gives the app the Vite dev server: the configuration key <c>Inertia:Vite:DevServerUrl</c>.</summary>
    public const string DevServerUrlVariable = "Inertia__Vite__DevServerUrl";

    /// <summary>
    /// Runs the project's Vite dev server as an AppHost resource named <c>{project}-vite</c> (<c>AddViteApp</c>) and passes its URL to the
    /// project as <see cref="DevServerUrlVariable"/>, so the pages load their scripts from it with hot reload. The project starts once
    /// Vite runs. Leave <c>o.Vite.StartDevServer</c> on or off: the app never starts a second dev server when the URL is set. Outside
    /// run mode (<c>aspire publish</c>) nothing is added: published apps serve the built assets.
    /// </summary>
    /// <typeparam name="T">The app's resource: <c>AddDotnetProject</c> or <c>AddProject&lt;Projects.Web&gt;</c>.</typeparam>
    /// <param name="project">The Inertia.Net app.</param>
    /// <param name="appDirectory">
    /// The directory with <c>package.json</c> and <c>vite.config</c>. Default: the project's directory (<c>AddProject</c>), or the
    /// working directory of an executable resource such as <c>AddDotnetProject</c>.
    /// </param>
    /// <param name="runScriptName">The package script that starts Vite. Default <c>dev</c>.</param>
    /// <param name="configureVite">Configures the Vite resource, e.g. <c>vite =&gt; vite.WithPnpm()</c>.</param>
    /// <returns>The app's builder.</returns>
    /// <exception cref="InvalidOperationException">No <paramref name="appDirectory"/> was given and the resource has no directory.</exception>
    /// <example><code>builder.AddDotnetProject("web", "../Web/Web.csproj").WithInertiaVite();</code></example>
    public static IResourceBuilder<T> WithInertiaVite<T>(
        this IResourceBuilder<T> project,
        string? appDirectory = null,
        string runScriptName = "dev",
        Action<IResourceBuilder<ViteAppResource>>? configureVite = null)
        where T : IResourceWithEnvironment, IResourceWithWaitSupport
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentException.ThrowIfNullOrEmpty(runScriptName);
        var builder = project.ApplicationBuilder;
        if (!builder.ExecutionContext.IsRunMode)
        {
            return project;
        }

        appDirectory ??= project.Resource.Annotations.OfType<IProjectMetadata>().FirstOrDefault() is { } metadata
            ? Path.GetDirectoryName(metadata.ProjectPath)
            : (project.Resource as ExecutableResource)?.WorkingDirectory;
        if (string.IsNullOrEmpty(appDirectory))
            throw new InvalidOperationException($"The resource '{project.Resource.Name}' has no directory; pass appDirectory.");

        var vite = builder.AddViteApp(project.Resource.Name + "-vite", appDirectory, runScriptName);
        configureVite?.Invoke(vite);
        return project.WithEnvironment(DevServerUrlVariable, vite.GetEndpoint("http")).WaitFor(vite);
    }
}
