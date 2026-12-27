# ==============================================================================
# Stage 1: Build & publish .NET 9 ASP.NET Core API
# ==============================================================================
FROM mcr.microsoft.com/dotnet/sdk:9.0 AS dotnet-build
WORKDIR /src

COPY Directory.Build.props NuGet.Config PortfolioAi.sln ./
COPY src/PortfolioAi.Contracts/PortfolioAi.Contracts.csproj src/PortfolioAi.Contracts/
COPY src/PortfolioAi.Mcp.ThemeRegistry/PortfolioAi.Mcp.ThemeRegistry.csproj src/PortfolioAi.Mcp.ThemeRegistry/
COPY src/PortfolioAi.AiPipeline/PortfolioAi.AiPipeline.csproj src/PortfolioAi.AiPipeline/
COPY src/PortfolioAi.Infrastructure/PortfolioAi.Infrastructure.csproj src/PortfolioAi.Infrastructure/
COPY src/PortfolioAi.Api/PortfolioAi.Api.csproj src/PortfolioAi.Api/

RUN dotnet restore src/PortfolioAi.Api/PortfolioAi.Api.csproj --configfile NuGet.Config

COPY src/ src/
RUN dotnet publish src/PortfolioAi.Api/PortfolioAi.Api.csproj -c Release -o /app/publish --no-restore

# ==============================================================================
# Stage 2: Install Node 22 + Astro static renderer dependencies
# ==============================================================================
FROM node:22-bookworm-slim AS renderer-deps
WORKDIR /app/apps/portfolio-renderer
COPY apps/portfolio-renderer/package.json apps/portfolio-renderer/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY apps/portfolio-renderer/ ./

# ==============================================================================
# Stage 3: Lean runtime image (.NET 9 ASP.NET + Node 22 + Astro renderer)
# ==============================================================================
FROM mcr.microsoft.com/dotnet/aspnet:9.0-bookworm-slim AS runtime
WORKDIR /app

# libstdc++6 is required by Node.js 22; ca-certificates enables HTTPS calls to Groq/Neon
RUN apt-get update \
    && apt-get install -y --no-install-recommends libstdc++6 ca-certificates \
    && rm -rf /var/lib/apt/lists/*

# Copy Node.js 22 binary from official image so Astro static builds work in-container
COPY --from=renderer-deps /usr/local/bin/node /usr/local/bin/node
COPY --from=renderer-deps /app/apps/portfolio-renderer /app/apps/portfolio-renderer
COPY --from=dotnet-build /app/publish /app/api

ENV ASPNETCORE_ENVIRONMENT=Production
ENV ASTRO_TELEMETRY_DISABLED=1
ENV Renderer__ProjectPath=/app/apps/portfolio-renderer
ENV Renderer__PreviewsDir=/tmp/portfolio-previews
ENV Ai__Provider=OpenAI
ENV Ai__OpenAi__BaseUrl=https://api.groq.com/openai/v1
ENV Ai__OpenAi__Model=llama-3.3-70b-versatile
ENV Storage__Provider=InMemory

# Render injects PORT dynamically (default 8080 locally)
EXPOSE 8080
ENTRYPOINT ["sh", "-c", "ASPNETCORE_URLS=http://0.0.0.0:${PORT:-8080} exec dotnet /app/api/PortfolioAi.Api.dll"]
