# syntax=docker/dockerfile:1
# =============================================================================
# Multi-stage Dockerfile for oTelIntel
# Build context: repository root
#   docker build -f oTelIntel/Deployment/Dockerfile -t otelIntel .
# =============================================================================

# ── Stage 1: Restore ─────────────────────────────────────────────────────────
# Separate restore layer so NuGet cache is not invalidated by source changes.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS restore
WORKDIR /src

COPY oTelIntel/oTelIntel.csproj oTelIntel/
RUN dotnet restore oTelIntel/oTelIntel.csproj

# ── Stage 2: Build & Publish ──────────────────────────────────────────────────
FROM restore AS build

COPY oTelIntel/ oTelIntel/

RUN dotnet publish oTelIntel/oTelIntel.csproj \
        --configuration Release \
        --output /app/publish

# ── Stage 3: Runtime ──────────────────────────────────────────────────────────
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime

WORKDIR /app

# Install git — required by RepoAnalysisService for git clone/pull.
RUN apt-get update \
    && apt-get install -y --no-install-recommends git \
    && rm -rf /var/lib/apt/lists/*

# Create writable directories for the SQLite database and cloned repos;
# transfer ownership to the built-in non-root app user (UID 1654).
RUN mkdir -p /app/data /app/repos && chown app:app /app/data /app/repos

USER app

COPY --from=build --chown=app:app /app/publish .

# ── Environment ───────────────────────────────────────────────────────────────
# HTTP only inside the container; TLS termination belongs in the ingress/load balancer.
ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production

# Override the default SQLite path so the database lands in the mounted volume.
# Override at runtime with:  -e ConnectionStrings__DefaultConnection="..."
ENV ConnectionStrings__DefaultConnection="Data Source=/app/data/otelIntel.01.db"

EXPOSE 8080

# ── SQLite persistence ────────────────────────────────────────────────────────
# Mount a volume at /app/data to persist the database across container restarts.
# Example:
#   docker run -v otelIntel-data:/app/data -p 8080:8080 otelIntel
VOLUME ["/app/data"]

ENTRYPOINT ["dotnet", "oTelIntel.dll"]
