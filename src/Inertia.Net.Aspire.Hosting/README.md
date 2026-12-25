# Inertia.Net.Aspire.Hosting

[.NET Aspire](https://aspire.dev) AppHost support for [Inertia.Net](https://inertia-dotnet.temtem.dev/) apps.
`WithInertiaVite()` runs the app's Vite dev server as its own AppHost resource and passes its URL to the app, so the pages load
their scripts from it with hot reload.

```sh
dotnet add MyApp.AppHost package Inertia.Net.Aspire.Hosting --version 1.14.5
```

```csharp
var builder = DistributedApplication.CreateBuilder(args);

builder.AddDotnetProject("web", "../Web/Web.csproj") // Aspire.Hosting.Dotnet; AddProject<Projects.Web>("web") works too
    .WithInertiaVite(); // adds "web-vite": the package's dev script, run in the project's directory

builder.Build().Run();
```

- The Vite resource is `AddViteApp` from `Aspire.Hosting.JavaScript`. Configure it with the last argument, for example
  `.WithInertiaVite(configureVite: vite => vite.WithPnpm())`. Pass `appDirectory` when `package.json` is not in the project's
  directory, and `runScriptName` for a script other than `dev`.
- The app gets the URL as `Inertia__Vite__DevServerUrl`, which Inertia.Net reads as `o.Vite.DevServerUrl` when the code leaves it
  unset (default mount only) and in the Development environment only: keep a launch profile that sets
  `ASPNETCORE_ENVIRONMENT=Development`. The app then never starts a dev server of its own, so `o.Vite.StartDevServer` can stay on for
  `dotnet watch` without Aspire.
- The app waits for Vite to start. With SSR enabled, first visits render through the Vite dev server, so no Node SSR resource is
  needed while developing.
- `aspire publish` adds nothing: a published app serves the built assets from `wwwroot/build`.
- It works with `AddDotnetProject` and any executable resource (the directory is its working directory) and with `AddProject<T>`
  (the project's directory).
