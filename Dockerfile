# Quefy API image. It also serves the web app, so one image is the whole server.
# Build from the repository root:  docker build -t quefy-api .

# 1. Web app: the same Expo code as the phone app, exported as static files.
FROM node:24-bookworm-slim AS web
ENV CI=1 EXPO_NO_TELEMETRY=1
WORKDIR /src/mobile
COPY mobile/package.json mobile/package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY mobile/ ./
RUN npx expo export -p web --output-dir /web

# 2. API: restore (cached while the project files don't change), then publish in Release.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS api
WORKDIR /src
COPY backend/Directory.Build.props backend/Directory.Packages.props ./
COPY backend/src/Quefy.Domain/Quefy.Domain.csproj src/Quefy.Domain/
COPY backend/src/Quefy.Application/Quefy.Application.csproj src/Quefy.Application/
COPY backend/src/Quefy.Infrastructure/Quefy.Infrastructure.csproj src/Quefy.Infrastructure/
COPY backend/src/Quefy.Api/Quefy.Api.csproj src/Quefy.Api/
RUN dotnet restore src/Quefy.Api/Quefy.Api.csproj
COPY backend/src/ src/
RUN dotnet publish src/Quefy.Api/Quefy.Api.csproj -c Release -o /app --no-restore -p:UseAppHost=false

# 3. Runtime: Ubuntu "chiseled" image (no shell, no package manager), runs as the non-root "app" user.
#    "-extra" adds ICU and time zones, which the API needs for culture-aware text matching.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble-chiseled-extra
WORKDIR /app
COPY --from=api /app ./
COPY --from=web /web ./wwwroot
# 8080 serves the API, hubs and web app; 9464 serves only /metrics and is not published.
ENV ASPNETCORE_HTTP_PORTS=8080;9464 \
    App__MetricsPort=9464
EXPOSE 8080 9464
ENTRYPOINT ["dotnet", "Quefy.Api.dll"]
