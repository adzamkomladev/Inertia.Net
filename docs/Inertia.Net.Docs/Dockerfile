# syntax=docker/dockerfile:1.7
# Production image for the docs website only. Build from this directory: docs/Inertia.Net.Docs.
# Pages are server-rendered inside the app's process with QuickJS (ssr/embedded.js): no Node or Bun at run time.

# 1. Frontend: client bundle (wwwroot/build) + embedded SSR bundle (ssr/embedded.js)
FROM oven/bun:1-debian AS web
WORKDIR /src
COPY package.json bun.lock ./
RUN bun install --frozen-lockfile
COPY . .
# No type check here: `bun run build` does it locally and in CI.
RUN bun run bundle

# 2. Backend: restore Inertia.Net from NuGet so this context stays inside docs/. Native AOT for the target platform
# (linux-x64 or linux-arm64): one native binary with QuickJS beside it, no .NET runtime in the final image.
# Built on the target platform (no --platform=$BUILDPLATFORM): Native AOT compiles for the machine it runs on.
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble-aot AS api
ARG TARGETARCH
WORKDIR /src
RUN if [ "$TARGETARCH" = "arm64" ]; then echo linux-arm64; else echo linux-x64; fi > /rid
COPY Directory.Build.props Inertia.Net.Docs.csproj ./
RUN dotnet restore Inertia.Net.Docs.csproj -r "$(cat /rid)" /p:InertiaDocsPackage=true
COPY . .
RUN dotnet publish Inertia.Net.Docs.csproj -c Release -r "$(cat /rid)" --no-restore \
    -o /app /p:InertiaDocsPackage=true /p:DebugType=none /p:StripSymbols=true /p:GenerateDocumentationFile=false

# 3. Runtime: chiseled runtime-deps (Ubuntu with only the native libraries .NET needs; no shell, package manager, curl
# or .NET runtime), as the non-root app user. The app uses invariant globalization, so the image without ICU is enough.
FROM mcr.microsoft.com/dotnet/runtime-deps:10.0-noble-chiseled
WORKDIR /app
COPY --from=api /app ./
# After publish, which skips dot-directories and would drop build/.vite/manifest.json.
COPY --from=web /src/wwwroot/build ./wwwroot/build
# The llms.txt files as the frontend build just regenerated them.
COPY --from=web /src/wwwroot/llms.txt /src/wwwroot/llms-full.txt ./wwwroot/
COPY --from=web /src/ssr ./ssr

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    INERTIA_SSR=1 \
    DOTNET_gcServer=0 \
    DOTNET_GCConserveMemory=5
EXPOSE 8080

# The app is its own health check (Program.cs): it asks the running instance for /health.
HEALTHCHECK --interval=15s --timeout=5s --start-period=30s --retries=3 \
  CMD ["/app/Inertia.Net.Docs", "--healthcheck"]

ENTRYPOINT ["/app/Inertia.Net.Docs"]
