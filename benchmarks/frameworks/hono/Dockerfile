# syntax=docker/dockerfile:1
# Runtime-only images: run.sh runs `npm ci && npm run build` on the host first (client and Hono server bundles into dist/).
# Build from this folder: docker build --target spa|ssr .  The server bundle inlines its dependencies; BENCH_SSR=1 makes it
# server-render first visits in its own process (the adapter's in-process SSR), so both targets run the same command.
FROM node:24.22.3-alpine3.24 AS spa
WORKDIR /app
ENV NODE_ENV=production PORT=8080
COPY dist dist
EXPOSE 8080
CMD ["node", "dist/server/main.js"]

FROM spa AS ssr
