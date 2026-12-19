# syntax=docker/dockerfile:1

# ---------- Build stage ----------
FROM node:25-alpine AS build
WORKDIR /app

# Install dependencies first for better layer caching.
COPY package.json package-lock.json ./
RUN --mount=type=cache,target=/root/.npm \
    npm ci --no-audit --no-fund

COPY . .

# Optional absolute API origin baked into the bundle; empty = same origin (via nginx proxy).
ARG VITE_API_BASE_URL=""
ENV VITE_API_BASE_URL=${VITE_API_BASE_URL}

RUN npm run build

# ---------- Runtime stage ----------
FROM nginxinc/nginx-unprivileged:1.29-alpine AS runtime

# Upstream for /api/ requests and the DNS resolver used to resolve it at request time
# (127.0.0.11 is Docker's embedded DNS; override e.g. with kube-dns in Kubernetes).
ENV API_UPSTREAM=http://api:8080 \
    NGINX_RESOLVER=127.0.0.11

COPY nginx/default.conf.template /etc/nginx/templates/default.conf.template
COPY nginx/security-headers.conf /etc/nginx/snippets/security-headers.conf
COPY --from=build /app/dist /usr/share/nginx/html

EXPOSE 8080
USER 101

HEALTHCHECK --interval=30s --timeout=3s --start-period=5s --retries=3 \
    CMD wget -q --spider http://127.0.0.1:8080/healthz || exit 1
