# Seguridad de Variables de Entorno, Límites de Recursos y Monitoreo de Contenedores

Especificación canónica para la configuración estricta de secretos (`.env`), asignación de límites de recursos en contenedores y monitoreo operativo en **TecNM SSPP**.

---

## 1. Configuración Estricta de Variables de Entorno (`.env`)

### 1.1 Reglas Obligatorias

- **Cero credenciales en código fuente o archivos versionados:** Ningún archivo rastreado por Git (`docker-compose.yml`, `appsettings*.json`, `.env.example`, scripts) puede contener contraseñas, llaves JWT o API Keys reutilizables.
- **Fail-fast en Docker Compose:** Las variables sensibles en `docker-compose.yml` usan sintaxis obligatoria `${VAR:?mensaje}` sin valores por defecto. El stack no arranca si faltan.
- **Integración opcional sin clave por defecto:** `INTEGRATION_CLIENT_ENABLED` inicia en `false` por defecto y `INTEGRATION_CLIENT_KEY` no tiene valor fallback.
- **Carga de `.env` en ejecución local:** `backend/Program.cs` carga `backend/.env` o, en su defecto, el `.env` de la raíz del repositorio sin sobrescribir variables ya presentes en el entorno del proceso.

### 1.2 Variables de Entorno Requeridas y Opcionales

| Variable | Obligatoria | Descripción |
| :--- | :---: | :--- |
| `POSTGRES_HOST` | No | Host de PostgreSQL 19 visto desde el contenedor `backend` (default `host.docker.internal`). |
| `POSTGRES_HOST_CLI` | No | Host de PostgreSQL 19 visto desde el host/shell para scripts CLI (`init-host-db.sh`, `backup-db.sh`; si se omite, `host.docker.internal` se resuelve a `127.0.0.1`). |
| `POSTGRES_PORT` | No | Puerto de PostgreSQL 19 (default `5432`). |
| `POSTGRES_DB` | Sí | Nombre de la base de datos PostgreSQL 19. |
| `POSTGRES_USER` | Sí | Usuario de aplicación PostgreSQL 19 (mínimo privilegio sobre `POSTGRES_DB`). |
| `POSTGRES_PASSWORD` | Sí | Contraseña de PostgreSQL 19 (sin valor por defecto). |
| `POSTGRES_SSL_MODE` | No | Política TLS de Npgsql (`Prefer`, `Require`, `VerifyFull`; default `Prefer`). |
| `POSTGRES_MAINTENANCE_DB` | No | Base de mantenimiento usada solo en Escenario B (`CREATEDB`) para comprobar/crear `POSTGRES_DB` (default `postgres`). |
| `DB_READONLY_CONNECTION_STRING` | No | Cadena opcional hacia una réplica de solo lectura. Si se omite o queda vacía, `TecNMReadOnlyDbContext` usa automáticamente `DefaultConnection`. |
| `POSTGRES_REPLICATION_USER` | No | Usuario de replicación física (`REPLICATION LOGIN`); requerido solo con `docker-compose.local-db.yml --profile replica` o servidor dedicado con réplica. |
| `POSTGRES_REPLICATION_PASSWORD` | No | Contraseña del usuario de replicación (solo cuando aplica replicación física). |
| `Database__ReplicaMaxLagSeconds` | No | Lag máximo tolerado en segundos antes de fallback al primario (default `30`). |
| `Database__ReplicaFallbackSeconds` | No | Ventana de enfriamiento del fallback al primario en segundos (default `30`). |
| `Jwt__SecretKey` | Sí | Llave simétrica HMAC-SHA256 de al menos 32 bytes UTF-8. |
| `Cors__AllowedOrigin` | Sí | Lista de orígenes HTTPS absolutos o loopback local separados por coma/punto y coma. |
| `FRONTEND_PORT` | No | Puerto HTTPS publicado por `frontend` (`nginx:alpine`, default `6070`). |
| `TLS_CERTS_PATH` | No | Directorio local con `server.crt` y `server.key` montado `:ro` en `frontend` (default `./.docker/certs`). |
| `TLS_TRUST_PATH` | No | Directorio local montado `:ro` en `backend` (`/etc/ssl/tecnm`) para CA institucional opcional (default `./.docker/trust`). |
| `LOGIN_CONTROL_MODULE_ID` | Si SSO activo | UUID del módulo asignado por `TecNM_LoginControl`. |
| `LOGIN_CONTROL_API_KEY` | Si SSO activo | Llave hexadecimal de 64 caracteres emitida por `TecNM_LoginControl` para `exchange` y `validate-session`. |
| `LOGIN_CONTROL_PORTAL_URL`, `LOGIN_CONTROL_AUTHORIZE_URL`, `LOGIN_CONTROL_EXCHANGE_URL` | Si SSO activo | URLs HTTPS del entorno `TecNM_LoginControl`. |
| `LOGIN_CONTROL_VALIDATE_SESSION_URL` | No | URL HTTPS de `POST /api/modules/validate-session` (si se omite, se deriva automáticamente desde `LOGIN_CONTROL_EXCHANGE_URL`). |
| `LOGIN_CONTROL_TRUSTED_CA_CERT_PATH` | No | Ruta dentro del contenedor `backend` al archivo `.crt`/`.pem` de la CA institucional (Nivel 2 TLS, mutuamente excluyente con pinning). |
| `LOGIN_CONTROL_PINNED_CERT_SHA256` | No | 1 o 2 huellas SHA-256 (64 hex, separadas por coma) del certificado de `TecNM_LoginControl` (Nivel 3 TLS para autofirmados). |
| `VITE_LOGIN_CONTROL_URL` | No | URL pública del portal `TecNM_LoginControl` usada en la vista puente del frontend. |
| `POSTGRES_REPLICA_PORT` | No | Puerto local en `127.0.0.1` de la réplica en `docker-compose.dev.yml` (default `5433`). |
| `INTEGRATION_CLIENT_ENABLED` | No | Habilita cliente inicial de integración `X-Api-Key` (default `false`). |
| `INTEGRATION_CLIENT_NAME` | Si habilitado | Identificador del cliente institucional. |
| `INTEGRATION_CLIENT_KEY` | Si habilitado | Llave `X-Api-Key` de al menos 32 bytes UTF-8. |
| `OPENAPI_EXPOSE_PUBLIC_SPEC` | No | Expone `/openapi/v1-institutional.json` (default `true`). |
| `OPENAPI_EXPOSE_INTERNAL_SPEC` | No | Expone `/openapi/internal.json` (default `false`). |
| `APP_DEBUG_ERRORS` | No | Activa `Diagnostics__ExposeExceptionDetails` para mostrar el detalle técnico de excepciones `500` en `ProblemDetails.detail` durante diagnóstico (default `false`; mantener en `false` en producción normal). |
| `EXTERNAL_POSTAL_CODE_*` | No | Configuración del servicio externo de códigos postales. |
| `DB_*`, `DB_REPLICA_*`, `BACKEND_*`, `FRONTEND_*` | No | Límites y reservas de CPU, RAM y PIDs por contenedor (ver sección 2). |
| `BACKUP_DIR`, `BACKUP_RETENTION_DAYS` | No | Ruta local y retención en días para scripts CLI de respaldo (default `./backups` y `28`). |
| `CADVISOR_PORT`, `PROMETHEUS_PORT` | No | Puertos locales en `127.0.0.1` del perfil `monitoring` (defaults `8081` y `9090`). |

### 1.3 Validación Fail-Fast en el Backend

Al arrancar, `SecurityConfigurationValidator` valida:
1. `ConnectionStrings:DefaultConnection` presente y no vacío.
2. `Jwt:SecretKey` presente con longitud `>= 32` bytes UTF-8.
3. `Jwt:Issuer`, `Jwt:Audience` no vacíos y `Jwt:LifetimeHours == 8`.
4. `Cors:AllowedOrigin` con al menos un origen válido (HTTPS absoluto o loopback local).
5. Todo cliente habilitado en `Integration:Clients` debe definir `Name` no vacío y `Key` de al menos 32 bytes UTF-8.
6. En entornos productivos (`!Development && !Testing`), se rechazan secretos con valores placeholder o conocidos de desarrollo (`tecnm_dev_pass`, `CHANGE_ME`, `REPLACE_ME`, `reemplazar_con`, `tu_password_aqui`, `TecNM_SSPP_Secret_Key_Dev_2026`, `dev-tecnm-sspp-integration-key-2026`).

---

## 2. Límites de Recursos de Contenedores

Todos los servicios en `docker-compose.yml` definen `deploy.resources.limits` (`cpus`, `memory`, `pids`), `deploy.resources.reservations` y rotación de logs (`json-file`, `max-size: 10m`, `max-file: 3`). Los valores son ajustables mediante `.env`:

| Servicio | Contenedor | CPU Limit (default) | CPU Reservation | RAM Limit (default) | RAM Reservation | PIDs Limit | Tuning Adicional |
| :--- | :--- | :---: | :---: | :---: | :---: | :---: | :--- |
| `backend` | `tecnm_backend` | `1.0` (`BACKEND_CPU_LIMIT`) | `0.25` | `512M` (`BACKEND_MEMORY_LIMIT`) | `128M` | `128` | `DOTNET_GCHeapHardLimitPercent=75`, `font-liberation` + fuentes SIL OFL embebidas (`--check-fonts`), conecta a PostgreSQL 19 externo vía `host.docker.internal` |
| `frontend` | `tecnm_frontend` | `0.5` (`FRONTEND_CPU_LIMIT`) | `0.10` | `128M` (`FRONTEND_MEMORY_LIMIT`) | `32M` | `64` | Nginx Alpine ligero (único puerto HTTPS `6070:443`) |
| `cadvisor` *(perfil `monitoring`)* | `tecnm_cadvisor` | `0.25` | `0.05` | `128M` | `64M` | `64` | Solo `127.0.0.1:8081` |
| `prometheus` *(perfil `monitoring`)* | `tecnm_prometheus` | `0.25` | `0.05` | `256M` | `64M` | `64` | Retención `15d`, solo `127.0.0.1:9090` |
| `db` *(solo `docker-compose.local-db.yml`)* | `tecnm_postgres` | `1.0` (`DB_CPU_LIMIT`) | `0.25` | `512M` (`DB_MEMORY_LIMIT`) | `128M` | `100` | `postgres:19-alpine` solo para desarrollo local |
| `db_replica` *(solo `local-db.yml --profile replica`)* | `tecnm_postgres_replica` | `0.5` (`DB_REPLICA_CPU_LIMIT`) | `0.15` | `256M` (`DB_REPLICA_MEMORY_LIMIT`) | `96M` | `80` | `postgres:19-alpine` Hot Standby opcional en local |

> **Presupuesto base en servidor institucional (sin monitoreo, PostgreSQL 19 nativo en host):** máximo ~640 MB RAM y 1.5 vCPU.

---

## 3. Monitoreo de Recursos

### 3.1 Perfil Opcional `monitoring` (cAdvisor + Prometheus)

- **No se inicia por defecto:** `docker compose up -d` levanta únicamente `backend` y `frontend` (PostgreSQL 19 corre nativamente en el servidor institucional).
- **Acceso exclusivo en localhost:** cAdvisor (`http://127.0.0.1:8081`) y Prometheus (`http://127.0.0.1:9090`) se publican exclusivamente en `127.0.0.1`.
- **Preparado para Grafana:** Prometheus opera en la red interna `monitoring_net` con el nombre de servicio `prometheus:9090`, permitiendo conectar Grafana posteriormente sin alterar la configuración base.
- **Reglas de alerta (`monitoring/alerts.yml`):**
  - `ContainerHighMemoryUsage`: memoria > 85% del límite por 2m.
  - `ContainerHighCpuUsage`: CPU > 85% del límite por 5m.
  - `ContainerDown`: ausencia de métricas de un contenedor base por 1m.

#### Comandos Operativos

```bash
# Arranque habitual (SIN monitoreo)
docker compose up -d

# Activar monitoreo junto con el stack
docker compose --profile monitoring up -d

# Activar solo monitoreo (si el stack ya está corriendo)
docker compose --profile monitoring up -d cadvisor prometheus

# Desactivar solo monitoreo sin detener la aplicación
docker compose --profile monitoring stop cadvisor prometheus
docker compose --profile monitoring rm -f cadvisor prometheus

# Detener todo incluyendo monitoreo
docker compose --profile monitoring down
```

#### Consulta de Métricas

- **cAdvisor UI:** `http://127.0.0.1:8081/containers/`
- **Prometheus UI / Targets:** `http://127.0.0.1:9090/targets`
- **Prometheus Alertas:** `http://127.0.0.1:9090/alerts`
- **Consultas PromQL útiles:**
  - Uso de RAM (%) respecto al límite:
    `100 * container_memory_working_set_bytes{name=~"tecnm_.*"} / container_spec_memory_limit_bytes{name=~"tecnm_.*"}`
  - Uso de CPU (núcleos):
    `rate(container_cpu_usage_seconds_total{name=~"tecnm_.*"}[1m])`

### 3.2 Scripts Ligeros CLI (Windows y Linux)

Para auditoría inmediata o ejecución programada (cron / Task Scheduler) sin contenedores adicionales:

- **Windows (PowerShell):** `pwsh ./scripts/monitor-containers.ps1 [-CpuThreshold 85] [-MemThreshold 85]`
- **Linux / macOS (Bash):** `./scripts/monitor-containers.sh [--cpu-threshold 85] [--mem-threshold 85]`

Reportan por contenedor: estado, healthcheck, CPU%, RAM usada vs límite, PIDs, reinicios y bandera `OOMKilled`. Retornan código de salida `1` si algún contenedor supera umbrales, presenta `OOMKilled=true`, no está `running` o está `unhealthy`.

---

## 4. Plan de Contingencia y Degradación Controlada ante Límites de Recursos

Para evitar caídas silenciosas o reinicios por `OOMKilled`, `ResourceMonitorService` evalúa cada `30 s` los límites de cgroups v2 (`memory.max`, `cpu.max`, `pids.max`), el disco y las conexiones PostgreSQL (más métricas opcionales de Prometheus si `Monitoring__PrometheusUrl` está configurado):

| Nivel | Umbrales | Acción Automática del Backend | Mitigación del Administrador (`/system` y `sspp-ctl.sh`) |
| :--- | :--- | :--- | :--- |
| **Normal** | RAM/CPU/PIDs/BD `< 75%`, Disco `< 80%` | Operación estándar. | Sin alertas. |
| **Preventivo (`warning`)** | RAM/CPU `75%–84%`, PIDs/BD `75%–89%`, Disco `80%–89%` | Registra advertencia en logs y emite evento SignalR `system.resource_alert` al grupo exclusivo `staff:admin`. | Revisar operaciones concurrentes; purgar respaldos antiguos en `/system` si es disco; planificar incremento en `.env`. |
| **Crítico (`critical`)** | RAM/CPU `>= 85%`, PIDs/BD/Disco `>= 90%` | **Auto-protección anti-OOM:** bloquea nuevos respaldos bajo demanda (`503 system.resources_constrained`) si RAM `>= 90%`, PIDs `>= 85%` o disco libre `< 500 MB` (anulable solo con `force: true`); emite alerta crítica vía SignalR a `staff:admin`. | 1) Ejecutar **Liberar caché / GC** (`POST /api/system/maintenance/clear-cache`).<br>2) Purgar respaldos vencidos o cerrar sesiones inactivas.<br>3) Ajustar `BACKEND_MEMORY_LIMIT`, `BACKEND_CPU_LIMIT` o `BACKEND_PIDS_LIMIT` en `.env` y reiniciar vía `bash scripts/sspp-ctl.sh` (opción `6`). |
