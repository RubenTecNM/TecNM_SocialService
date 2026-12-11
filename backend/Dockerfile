# Etapa 1: Build de la aplicación .NET 10
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /src

COPY ["TecNM.Api.csproj", "./"]
RUN dotnet restore "TecNM.Api.csproj"

COPY . .
RUN dotnet publish "TecNM.Api.csproj" -c Release -o /app/publish --no-restore /p:UseAppHost=false

# Etapa 1b: Binarios cliente PostgreSQL 19 (pg_dump / pg_restore) y sus librerías compartidas
FROM postgres:19-alpine AS pgtools
RUN mkdir -p /pgbundle/bin /pgbundle/lib \
    && cp /usr/local/bin/pg_dump /usr/local/bin/pg_restore /pgbundle/bin/ \
    && ldd /usr/local/bin/pg_dump /usr/local/bin/pg_restore \
       | awk '/=> \// {print $3}' \
       | grep -v '^/lib/ld-musl' \
       | sort -u \
       | xargs -r -I{} cp -L {} /pgbundle/lib/

# Etapa 2: Runtime ligero y endurecido (no-root)
FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime
WORKDIR /app

COPY --from=pgtools /pgbundle/bin/ /usr/local/bin/
COPY --from=pgtools /pgbundle/lib/ /usr/local/lib/

RUN apk add --no-cache icu-libs icu-data-full tzdata font-liberation \
    && pg_dump --version \
    && pg_restore --version \
    && mkdir -p /app/storage /app/backups \
    && chown -R $APP_UID:$APP_UID /app

ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_URLS=http://+:8080 \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false

COPY --from=build --chown=$APP_UID:$APP_UID /app/publish .

USER $APP_UID

EXPOSE 8080

HEALTHCHECK --interval=10s --timeout=5s --start-period=15s --retries=5 \
    CMD wget -qO- http://127.0.0.1:8080/api/health > /dev/null || exit 1

ENTRYPOINT ["dotnet", "TecNM.Api.dll"]
