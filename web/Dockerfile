# syntax=docker/dockerfile:1
# Build from the repo root:  docker build -f web/Dockerfile .

# ---------- deps: install exactly what package-lock.json says ----------
FROM node:26-alpine AS deps
WORKDIR /app
COPY web/package.json web/package-lock.json ./
RUN npm ci

# ---------- build: next build with output: "standalone" ----------
FROM node:26-alpine AS build
WORKDIR /app
COPY --from=deps /app/node_modules ./node_modules
COPY web/ .
ENV NEXT_TELEMETRY_DISABLED=1
RUN npm run build

# ---------- runtime: only the traced server files, no node_modules install ----------
FROM node:26-alpine AS runtime
WORKDIR /app
ENV NODE_ENV=production NEXT_TELEMETRY_DISABLED=1 PORT=3000 HOSTNAME=0.0.0.0
# server.js doesn't serve public/ or .next/static unless they are copied next to it.
COPY --from=build --chown=node:node /app/.next/standalone ./
COPY --from=build --chown=node:node /app/.next/static ./.next/static
COPY --from=build --chown=node:node /app/public ./public
# The official node image ships a non-root "node" user.
USER node
EXPOSE 3000
CMD ["node", "server.js"]
