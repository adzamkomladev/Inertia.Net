# syntax=docker/dockerfile:1
# Runtime-only images: run.sh builds the app on the host first (`npm ci && npm run build` writes build/: the compiled server, the Vite client
# and the SSR bundle in build/public/assets). The production dependencies are installed here, from the lockfile `node ace build` copies
# into build/. Build from this folder: docker build --target spa|ssr .
# Adonis imports its SSR bundle into the server process (no separate Node SSR server), so both targets are the same image; BENCH_SSR=1 turns
# server rendering on at run time.
FROM node:24.22.3-alpine3.24 AS spa
WORKDIR /app
# APP_KEY only seeds the session and CSRF cookie encryption of this benchmark; it is not a secret.
ENV NODE_ENV=production TZ=UTC HOST=0.0.0.0 PORT=8080 LOG_LEVEL=warn APP_URL=http://localhost:8080 APP_KEY=bench-only-key-0123456789abcdefghij
COPY build/package.json build/package-lock.json ./
RUN npm ci --omit=dev --no-audit --no-fund --loglevel=error
COPY build ./
EXPOSE 8080
CMD ["node", "bin/server.js"]

FROM spa AS ssr
