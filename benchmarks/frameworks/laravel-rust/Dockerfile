# syntax=docker/dockerfile:1
# run.sh builds the Vite client and SSR bundles on the host first (public/build, bootstrap/ssr); the host has no Rust, so cargo runs in
# the build stage here. Build from this folder: docker build --target spa|ssr .
# The binary is dynamically linked against glibc, so the runtime is Debian slim (the same release as the build image). Only the SSR image
# carries Node (copied from the official image), for Inertia's SSR server.
FROM rust:1.99.1-bookworm AS build
WORKDIR /src
COPY Cargo.toml Cargo.lock ./
# Dependencies first, so a source-only change does not rebuild them.
RUN mkdir src && echo 'fn main() {}' > src/main.rs && : > src/lib.rs && cargo build --release --locked && rm -rf src
COPY src src
RUN touch src/main.rs src/lib.rs && cargo build --release --locked

FROM debian:bookworm-slim AS spa
RUN apt-get update && apt-get install -y --no-install-recommends ca-certificates && rm -rf /var/lib/apt/lists/*
WORKDIR /app
COPY --from=build /src/target/release/app ./app
RUN mkdir -p storage
COPY resources/views resources/views
COPY public/build public/build
# A fixed key: this is a benchmark, not a deployment. Sessions are cookies (the Laravel app's choice too) and the cache is Redis.
ENV APP_NAME=Bench APP_ENV=production APP_DEBUG=false APP_URL=http://localhost:8080 APP_KEY=base64:qel9ExGaIY4LFcFrl+kuCKW32dWrTDTB+dLXKzn3Dn4= LOG_CHANNEL=stderr LOG_LEVEL=warn \
    SERVER_HOST=0.0.0.0 SERVER_PORT=8080 DB_CONNECTION=postgres SESSION_DRIVER=cookie CACHE_STORE=redis
EXPOSE 8080
CMD ["./app"]

FROM spa AS ssr
COPY --from=node:24.22.2-bookworm-slim /usr/local/bin/node /usr/local/bin/node
COPY bootstrap/ssr bootstrap/ssr
COPY start.sh ./
RUN chmod +x start.sh
CMD ["./start.sh"]
