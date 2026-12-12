FROM node:22-bookworm-slim AS web
WORKDIR /src
COPY src/web/package.json src/web/package-lock.json ./src/web/
RUN npm install --global npm@11.6.2 && cd src/web && npm ci
COPY src/web/ ./src/web/
RUN cd src/web && npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble AS build
WORKDIR /src
COPY global.json Directory.Build.props dotnet-tools.json ./
COPY src/backend/ ./src/backend/
RUN dotnet restore src/backend/OnEntrega.Api/OnEntrega.Api.csproj
RUN dotnet publish src/backend/OnEntrega.Api/OnEntrega.Api.csproj \
    --configuration Release --no-restore --no-self-contained \
    -p:UseAppHost=false --output /out
RUN dotnet tool restore --tool-manifest dotnet-tools.json \
    && dotnet ef migrations script --idempotent --configuration Release \
       --project src/backend/OnEntrega.Infrastructure \
       --startup-project src/backend/OnEntrega.Api \
       --output /out/deploy/migrations.sql
COPY --from=web /src/src/backend/OnEntrega.Api/wwwroot/ /out/wwwroot/

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble AS runtime
ARG VERSION=unreleased
ARG REVISION=unknown
LABEL org.opencontainers.image.title="OnEntrega" \
      org.opencontainers.image.source="https://github.com/JeanCMaestrelli/OnEntrega" \
      org.opencontainers.image.version="$VERSION" \
      org.opencontainers.image.revision="$REVISION"
WORKDIR /app
ENV ASPNETCORE_HTTP_PORTS=8080 \
    ASPNETCORE_ENVIRONMENT=Production \
    DataProtection__KeyPath=/data/keys \
    TZ=America/Sao_Paulo
COPY --from=build --chown=app:app /out/ ./
RUN mkdir -p /data/keys && chown -R app:app /data
USER app
EXPOSE 8080
ENTRYPOINT ["dotnet", "OnEntrega.Api.dll"]
