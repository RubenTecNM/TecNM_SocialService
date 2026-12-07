# Documentación Académica — Administración de Servidores (`IFH-1002`)

> **Proyecto:** TecNM SSPP — Servicio Institucional de Gestión de Servicio Social y Prácticas Profesionales  
> **Infraestructura Objetivo:** Debian 13 (Linux) · Docker Engine + Docker Compose v2 · Nginx Alpine · PostgreSQL 19 nativo en host  
> **Autores:** Héctor Gabriel Torres Arzola ([@Gabiel89zz](https://github.com/Gabiel89zz)) · Edwin Medrano Montemayor ([@EdwinMonte](https://github.com/EdwinMonte))

---

## 1. Contenerización y Redes

### 1.1 Dockerfiles Optimizados (*Multi-Stage Builds*)
Ambos servicios emplean compilación multietapa para minimizar la superficie de ataque y el peso final de las imágenes en producción:

1. **Backend — [backend/Dockerfile](../../backend/Dockerfile):**
   - **Etapa `build`:** `mcr.microsoft.com/dotnet/sdk:10.0-alpine` restaura y publica en modo `Release` (`--no-restore /p:UseAppHost=false`).
   - **Etapa `runtime`:** `mcr.microsoft.com/dotnet/aspnet:10.0-alpine` (sin SDK ni compiladores).
   - **Dependencias mínimas y tipografía oficial:** instala `icu-libs`, `icu-data-full`, `tzdata` y `font-liberation` + fuentes open-source SIL OFL embebidas (verificadas al despliegue con `dotnet TecNM.Api.dll --check-fonts`).
   - **Principio de mínimo privilegio:** crea `/app/storage` y ejecuta el proceso bajo usuario no-root (`USER $APP_UID`).
   - **Healthcheck nativo:** `wget -qO- http://127.0.0.1:8080/api/health` cada 10 s.
2. **Frontend + Proxy Inverso — [frontend/Dockerfile](../../frontend/Dockerfile):**
   - **Etapa `build`:** `node:22-alpine` con `corepack` + `pnpm@11.22.0` (`pnpm install --frozen-lockfile && pnpm run build`).
   - **Etapa `runtime`:** `nginx:alpine` sirviendo únicamente los estáticos compilados (`/usr/share/nginx/html`) y [frontend/nginx.conf](../../frontend/nginx.conf).
   - **Healthcheck nativo:** `wget --no-check-certificate https://127.0.0.1:443/health` cada 15 s.

### 1.2 Orquestación, Volúmenes Persistentes y Segmentación de Redes ([docker-compose.yml](../../docker-compose.yml))

```mermaid
flowchart LR
    CLIENT["Navegadores Campus / Intranet (HTTPS :6070)"]
    subgraph HOST["Servidor Debian 13 (Host)"]
        PG19[("PostgreSQL 19 Nativo (127.0.0.1 / host-gateway :5432)")]
        CERTS["Host ./.docker/certs (:ro)"]
        TRUST["Host ./.docker/trust (:ro)"]
        subgraph NET_APP["Red Interna: tecnm_app_net (bridge)"]
            FE["tecnm_frontend (nginx:alpine) — Puerto expuesto :6070 -> :443"]
            BE["tecnm_backend (aspnet:10.0-alpine) — SIN puertos públicos (:8080 interno)"]
            VOL[("Volumen Persistente: tecnm_storage_data (/app/storage)")]
        end
        subgraph NET_MON["Red Aislada: tecnm_monitoring_net (perfil monitoring)"]
            CAD["tecnm_cadvisor (127.0.0.1:8081)"]
            PROM["tecnm_prometheus (127.0.0.1:9090) + prometheus_data"]
        end
    end

    CLIENT --> FE
    CERTS -.-> FE
    FE -- "HTTP interno /api, /auth/remote-login, WebSocket" --> BE
    TRUST -.-> BE
    BE --> VOL
    BE -- "extra_hosts: host.docker.internal:host-gateway" --> PG19
    CAD --> PROM
```

- **Aislamiento de red:** el contenedor `tecnm_backend` **no publica ningún puerto al exterior**; solo es accesible desde `tecnm_frontend` dentro de la red puente interna `tecnm_app_net`.
- **Volúmenes persistentes:** `tecnm_storage_data` almacena los expedientes PDF cargados (sobrevive a reconstrucciones y actualizaciones); `tecnm_prometheus_data` conserva 15 días de métricas.
- **Integración con PostgreSQL 19 nativo del servidor:** el backend alcanza la instancia del host vía `extra_hosts: ["host.docker.internal:host-gateway"]` (y en desarrollo local existe [docker-compose.local-db.yml](../../docker-compose.local-db.yml) con `postgres:19-alpine` y perfil opcional `replica`).

---

## 2. Servidor Web y Proxy Inverso ([frontend/nginx.conf](../../frontend/nginx.conf))

Nginx actúa simultáneamente como servidor de la SPA y **proxy inverso de borde (terminación TLS)** frente a la API .NET 10:

- **Terminación HTTPS endurecida:** escucha únicamente en `443 ssl` con `TLSv1.2` y `TLSv1.3`, `server_tokens off` (oculta versión de Nginx) y redirección automática de error `497` (HTTP sobre puerto HTTPS) a `301 https://...`.
- **Cabeceras de seguridad HTTP:**
  - `X-Content-Type-Options: nosniff`
  - `X-Frame-Options: SAMEORIGIN`
  - `Referrer-Policy: strict-origin-when-cross-origin` (y `no-referrer` estricto en `/auth/remote-login` para no filtrar `ticket`/`code` SSO).
- **Enrutamiento de proxy inverso:**
  - `location = /health` → respuesta local `200 '{"status":"ok"}'` sin contaminar logs.
  - `location = /auth/remote-login` → proxy directo a `http://backend:8080/auth/remote-login` preservando `Host`, `X-Forwarded-Proto` y `X-Forwarded-Host`.
  - `location /api/` → proxy hacia `http://backend:8080/api/` con soporte completo para **WebSockets / SignalR** (`Upgrade`, `Connection $connection_upgrade`) y `client_max_body_size 6m` en cargas de plantillas/logotipos PDF/PNG.
  - Rutas SPA (`try_files $uri $uri/ /index.html`) y compresión `gzip` para JSON/JS/CSS/SVG.

---

## 3. Seguridad y Parámetros del Sistema Operativo

Regido por [docs/specs/deployment-security-resources.spec.md](../specs/deployment-security-resources.spec.md):

1. **Cero credenciales en código duro (*hardcoded credentials*):**
   - Todas las contraseñas, llaves JWT (`Jwt__SecretKey`), credenciales `TecNM_LoginControl` y llaves de integración (`INTEGRATION_CLIENT_KEY`) residen exclusivamente en `.env` (ignorado por Git).
   - `docker-compose.yml` usa validación *fail-fast* (`${POSTGRES_PASSWORD:?...}`, `${Jwt__SecretKey:?...}`): el stack rehúsa arrancar si falta un secreto.
   - `SecurityConfigurationValidator` en el backend valida al arrancar longitud mínima de llaves ($\ge 32$ bytes UTF-8), orígenes CORS HTTPS válidos y **rechaza placeholders o llaves de desarrollo** en producción.
2. **Despliegue idempotente y logs sanitizados ([scripts/deploy-server.sh](../../scripts/deploy-server.sh)):**
   - Genera automáticamente `Jwt__SecretKey` criptográfico de 48 bytes aleatorios si no existe.
   - Redacta automáticamente contraseñas y API Keys (`***REDACTED***`) en `logs/deploy_*.log`.
   - Ofrece perfil `personal` (pruebas) e `institutional` (producción estricta en PostgreSQL 19 nativo, 0 datos demo, sin tocar `postgresql.conf`, `pg_hba.conf` ni firewall, con certificados institucionales en `.docker/certs/` o respaldo autofirmado opcional previa confirmación).
   - Permite extraer automáticamente la huella SHA-256 del certificado de `TecNM_LoginControl` (Nivel 3 TLS pinning).
3. **Rotación de logs a nivel Docker:** todos los servicios configuran `driver: json-file` con `max-size: 10m` y `max-file: 3` para evitar llenado de disco en `/var/lib/docker`.

---

## 4. Monitoreo de Recursos y Límites de CPU / RAM

### 4.1 Cuotas y Reservas por Contenedor (`deploy.resources`)

| Servicio | Contenedor | Límite CPU | Reserva CPU | Límite RAM | Reserva RAM | Límite PIDs | Parámetro Adicional |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :--- |
| `backend` | `tecnm_backend` | `1.0` | `0.25` | `512M` | `128M` | `128` | `DOTNET_GCHeapHardLimitPercent=75` |
| `frontend` | `tecnm_frontend` | `0.5` | `0.10` | `128M` | `32M` | `64` | Nginx ligero (`443` → `6070`) |
| `cadvisor` *(opcional)* | `tecnm_cadvisor` | `0.25` | `0.05` | `128M` | `64M` | `64` | Solo `127.0.0.1:8081` |
| `prometheus` *(opcional)* | `tecnm_prometheus` | `0.25` | `0.05` | `256M` | `64M` | `64` | Retención `15d`, solo `127.0.0.1:9090` |

> **Huella máxima en servidor institucional (operación base sin monitoreo):** $\le 640\text{ MB}$ de RAM y $1.5\text{ vCPU}$, protegiendo la estabilidad del servidor host compartido y de PostgreSQL 19 nativo.

### 4.2 Stack de Observabilidad y Scripts Operativos
- **Perfil opcional `monitoring` (`docker compose --profile monitoring up -d`):** levanta **cAdvisor** (`v0.51.0`) y **Prometheus** (`v3.2.1`) en la red aislada `tecnm_monitoring_net`, publicados exclusivamente en `127.0.0.1` (sin exposición pública) y listos para conectarse a Grafana.
- **Alertas configuradas en `monitoring/alerts.yml`:**
  - `ContainerHighMemoryUsage`: memoria $> 85\%$ del límite durante 2 minutos.
  - `ContainerHighCpuUsage`: CPU $> 85\%$ del límite durante 5 minutos.
  - `ContainerDown`: contenedor crítico sin métricas por 1 minuto.
- **Monitoreo ligero por CLI:** [scripts/monitor-containers.sh](../../scripts/monitor-containers.sh) (y `.ps1`) inspecciona en consola el estado de salud, uso actual de CPU/RAM, PIDs y alertas rápidas sin requerir levantar Prometheus.
