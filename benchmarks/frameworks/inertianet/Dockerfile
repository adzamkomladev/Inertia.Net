# syntax=docker/dockerfile:1
# Runtime-only images: run.sh builds everything on the host first (npm run build, dotnet publish; aot.Dockerfile for Native AOT)
# and this file copies the output onto Ubuntu. Build from this folder:
#   docker build --target jit-ssr|jit-spa|aot-ssr|aot-spa .
# Only SSR images carry the native V8 library.

FROM mcr.microsoft.com/dotnet/aspnet:11.0.1-resolute AS jit-spa
WORKDIR /app
COPY --exclude=libinertia_v8.so publish/jit ./
COPY wwwroot/build wwwroot/build
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "InertiaNetBench.dll"]

FROM jit-spa AS jit-ssr
COPY publish/jit/libinertia_v8.so ./
COPY ssr ssr

FROM mcr.microsoft.com/dotnet/runtime-deps:11.0.1-resolute AS aot-spa
WORKDIR /app
COPY --exclude=libinertia_v8.so publish/aot ./
COPY wwwroot/build wwwroot/build
ENV ASPNETCORE_HTTP_PORTS=8080
EXPOSE 8080
ENTRYPOINT ["./InertiaNetBench"]

FROM aot-spa AS aot-ssr
COPY publish/aot/libinertia_v8.so ./
COPY ssr ssr
