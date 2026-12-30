# 1. Frontend build (React 19 + TypeScript + Vite 6 + Tailwind CSS 4)
FROM node:22-alpine AS web-build
WORKDIR /src/src/BizTools.Web
COPY src/BizTools.Web/package.json src/BizTools.Web/package-lock.json* ./
RUN npm ci
COPY src/BizTools.Web/ ./
RUN npm run build

# 2. Backend build & publish (.NET 8 LTS — Jezgra + moduli Bilans i Kamate)
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS api-build
WORKDIR /src
COPY BizTools.sln ./
COPY src/Core/BizTools.Core.Contracts/BizTools.Core.Contracts.csproj src/Core/BizTools.Core.Contracts/
COPY src/Core/BizTools.Core.Domain/BizTools.Core.Domain.csproj src/Core/BizTools.Core.Domain/
COPY src/Core/BizTools.Core.Application/BizTools.Core.Application.csproj src/Core/BizTools.Core.Application/
COPY src/Core/BizTools.Core.Infrastructure/BizTools.Core.Infrastructure.csproj src/Core/BizTools.Core.Infrastructure/
COPY src/Modules/BizTools.Modules.Bilans/BizTools.Modules.Bilans.csproj src/Modules/BizTools.Modules.Bilans/
COPY src/Modules/BizTools.Modules.Kamate/BizTools.Modules.Kamate.csproj src/Modules/BizTools.Modules.Kamate/
COPY src/BizTools.Api/BizTools.Api.csproj src/BizTools.Api/
RUN dotnet restore src/BizTools.Api/BizTools.Api.csproj

COPY src/ src/
COPY --from=web-build /src/src/BizTools.Api/wwwroot src/BizTools.Api/wwwroot
RUN dotnet publish src/BizTools.Api/BizTools.Api.csproj -c Release -o /app/publish --no-restore -p:SkipFrontendBuild=true

# 3. Produkcijski non-root runtime (jedan proces: wwwroot + /api/v1 + /mcp)
FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
RUN apt-get update \
    && apt-get install -y --no-install-recommends curl libfontconfig1 libfreetype6 \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /home/app/.aspnet/DataProtection-Keys \
    && chown -R $APP_UID:$APP_UID /home/app/.aspnet

COPY --from=api-build /app/publish ./

ENV ASPNETCORE_URLS=http://+:8080
ENV ASPNETCORE_ENVIRONMENT=Production
EXPOSE 8080

USER $APP_UID
HEALTHCHECK --interval=30s --timeout=5s --start-period=20s --retries=3 \
  CMD curl -fsS http://127.0.0.1:8080/health || exit 1

ENTRYPOINT ["dotnet", "BizTools.Api.dll"]
