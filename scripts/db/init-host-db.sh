#!/usr/bin/env bash
set -euo pipefail

# ==============================================================================
# TecNM SSPP — Inicialización y Migración Segura de PostgreSQL 19 en Host
#
# Soporta:
#   - Escenario A (prioritario, mínimo privilegio): BD vacía y usuario provistos
#     por el administrador institucional.
#   - Escenario B: usuario autorizado con CREATEDB para crear POSTGRES_DB si no
#     existe.
#
# Seguridad:
#   - NUNCA modifica postgresql.conf, pg_hba.conf, firewall ni otras BDs.
#   - NUNCA ejecuta schema.sql sobre una BD que ya contenga tablas del sistema.
#   - NUNCA carga seeds de desarrollo en producción (--with-demo-seed exige
#     APP_ENV=development).
# ==============================================================================

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd "${SCRIPT_DIR}/../.." && pwd)"

ENV_FILE="${PROJECT_ROOT}/.env"
HOST_OVERRIDE=""
PORT_OVERRIDE=""
APPLY_MIGRATIONS=0
WITH_DEMO_SEED=0
CHECK_DOCKER_NET=0

usage() {
  cat <<'EOF'
Uso: ./scripts/db/init-host-db.sh [opciones]

Opciones:
  --env-file <ruta>      Archivo .env a cargar (default: ./.env)
  --host <host>          Sobreescribe el host PostgreSQL para esta ejecución CLI
  --port <puerto>        Sobreescribe el puerto PostgreSQL (default: POSTGRES_PORT o 5432)
  --apply-migrations     Aplica migraciones SQL pendientes en database/migrations/
  --check-docker-net     Verifica conectividad desde Docker hacia POSTGRES_HOST:POSTGRES_PORT
  --with-demo-seed       Carga database/seed/01_dev_*.sql (BLOQUEADO salvo APP_ENV=development)
  -h, --help             Muestra esta ayuda
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --env-file) ENV_FILE="$2"; shift 2 ;;
    --host) HOST_OVERRIDE="$2"; shift 2 ;;
    --port) PORT_OVERRIDE="$2"; shift 2 ;;
    --apply-migrations) APPLY_MIGRATIONS=1; shift 1 ;;
    --check-docker-net) CHECK_DOCKER_NET=1; shift 1 ;;
    --with-demo-seed) WITH_DEMO_SEED=1; shift 1 ;;
    -h|--help) usage; exit 0 ;;
    *) echo "[ERROR] Argumento desconocido: $1" >&2; usage; exit 2 ;;
  esac
done

if [[ ! -f "$ENV_FILE" ]]; then
  echo "[ERROR] No se encontró el archivo de entorno: $ENV_FILE" >&2
  echo "        Copia .env.example a .env y completa las variables de PostgreSQL 19." >&2
  exit 1
fi

set -a
# shellcheck disable=SC1090
source "$ENV_FILE"
set +a

: "${POSTGRES_DB:?[ERROR] Defina POSTGRES_DB en $ENV_FILE}"
: "${POSTGRES_USER:?[ERROR] Defina POSTGRES_USER en $ENV_FILE}"
: "${POSTGRES_PASSWORD:?[ERROR] Defina POSTGRES_PASSWORD en $ENV_FILE}"

if [[ "$POSTGRES_PASSWORD" == *CHANGE_ME* || "$POSTGRES_PASSWORD" == *REPLACE_ME* ]]; then
  echo "[ERROR] POSTGRES_PASSWORD contiene un placeholder (CHANGE_ME/REPLACE_ME). Defina la contraseña real en $ENV_FILE." >&2
  exit 1
fi

if [[ "$WITH_DEMO_SEED" -eq 1 && "${APP_ENV:-production}" != "development" ]]; then
  echo "[ERROR] --with-demo-seed está bloqueado fuera de desarrollo. Defina APP_ENV=development explícitamente solo en entornos de prueba." >&2
  exit 1
fi

# Resolver binario psql (prioriza PATH y luego ruta estándar Debian/Ubuntu PG 19)
PSQL_BIN="$(command -v psql || true)"
if [[ -z "$PSQL_BIN" && -x "/usr/lib/postgresql/19/bin/psql" ]]; then
  PSQL_BIN="/usr/lib/postgresql/19/bin/psql"
fi
if [[ -z "$PSQL_BIN" ]]; then
  echo "[ERROR] No se encontró 'psql' en el servidor." >&2
  echo "        Solicite al administrador instalar postgresql-client-19 o agregue /usr/lib/postgresql/19/bin al PATH." >&2
  exit 1
fi

# Resolver host CLI (desde el host Linux, host.docker.internal se traduce a 127.0.0.1 si no se definió POSTGRES_HOST_CLI)
DOCKER_PG_HOST="${POSTGRES_HOST:-host.docker.internal}"
if [[ -n "$HOST_OVERRIDE" ]]; then
  PG_HOST="$HOST_OVERRIDE"
elif [[ -n "${POSTGRES_HOST_CLI:-}" ]]; then
  PG_HOST="$POSTGRES_HOST_CLI"
elif [[ "$DOCKER_PG_HOST" == "host.docker.internal" ]]; then
  PG_HOST="127.0.0.1"
else
  PG_HOST="$DOCKER_PG_HOST"
fi

PG_PORT="${PORT_OVERRIDE:-${POSTGRES_PORT:-5432}}"
PG_MAINT_DB="${POSTGRES_MAINTENANCE_DB:-postgres}"
PG_SSL_MODE="$(echo "${POSTGRES_SSL_MODE:-prefer}" | tr '[:upper:]' '[:lower:]')"
[[ "$PG_SSL_MODE" == "verifyfull" ]] && PG_SSL_MODE="verify-full"

export PGPASSWORD="$POSTGRES_PASSWORD"
export PGSSLMODE="$PG_SSL_MODE"
trap 'unset PGPASSWORD' EXIT

sha256_file() {
  if command -v sha256sum >/dev/null 2>&1; then
    sha256sum "$1" | awk '{print $1}'
  else
    shasum -a 256 "$1" | awk '{print $1}'
  fi
}

diagnose_pg_error() {
  local err="$1"
  echo "[DIAGNÓSTICO] Detalle del error de PostgreSQL:" >&2
  echo "  $err" >&2
  if grep -Eqi "password authentication failed|autentificaci[oó]n password fall[oó]|autenticaci[oó]n .* fall[oó]" <<<"$err"; then
    echo "  -> Credenciales inválidas. Verifica POSTGRES_USER y POSTGRES_PASSWORD en ${ENV_FILE}." >&2
  elif grep -Eqi "no pg_hba\.conf entry|no hay una l[ií]nea en pg_hba\.conf" <<<"$err"; then
    echo "  -> El servidor rechazó la conexión por pg_hba.conf. Solicita al administrador autorizar al usuario '${POSTGRES_USER}' desde este origen." >&2
  elif grep -Eqi "permission denied for schema public|permiso denegado para el esquema public" <<<"$err"; then
    echo "  -> El usuario '${POSTGRES_USER}' carece de permisos USAGE/CREATE en SCHEMA public. Solicita al administrador otorgarlos." >&2
  elif grep -qi "SSL" <<<"$err"; then
    echo "  -> Ajusta POSTGRES_SSL_MODE en ${ENV_FILE} (ej. Require o Prefer)." >&2
  elif grep -Eqi "Connection refused|could not connect|conexi[oó]n rehusada" <<<"$err"; then
    echo "  -> PostgreSQL no responde en ${PG_HOST}:${PG_PORT}. Verifica que el servicio esté activo y el host/puerto sean correctos." >&2
  fi
}

echo "============================================================"
echo "  TecNM SSPP — Inicialización Segura de PostgreSQL 19"
echo "  Host CLI: ${PG_HOST}:${PG_PORT} | BD: ${POSTGRES_DB} | Usuario: ${POSTGRES_USER}"
echo "============================================================"

# 1. Comprobar conectividad directa a POSTGRES_DB (Escenario A prioritario)
echo "[1/6] Verificando conectividad y existencia de la base de datos '${POSTGRES_DB}'..."
ERR_OUT=""
if ERR_OUT=$("$PSQL_BIN" -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" -tAc "SELECT 1;" 2>&1); then
  echo "  [OK] Conectado directamente a '${POSTGRES_DB}' (Escenario A)."
else
  if grep -Eqi "does not exist|no existe la base de datos" <<<"$ERR_OUT"; then
    echo "  [INFO] La base '${POSTGRES_DB}' no existe aún. Verificando Escenario B (permiso CREATEDB)..."
    if ! MAINT_OUT=$("$PSQL_BIN" -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$PG_MAINT_DB" -tAc "SELECT rolcreatedb FROM pg_roles WHERE rolname = current_user;" 2>&1); then
      diagnose_pg_error "$MAINT_OUT"
      echo "[ERROR] No se pudo conectar a '${PG_MAINT_DB}' para verificar CREATEDB." >&2
      exit 1
    fi
    if [[ "$(echo "$MAINT_OUT" | tr -d '[:space:]')" == "t" ]]; then
      echo "  [INFO] Usuario '${POSTGRES_USER}' tiene CREATEDB. Creando base '${POSTGRES_DB}' (UTF-8)..."
      "$PSQL_BIN" -v ON_ERROR_STOP=1 -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$PG_MAINT_DB" \
        -v dbname="$POSTGRES_DB" <<< 'CREATE DATABASE :"dbname" ENCODING '\''UTF8'\'';'
      echo "  [OK] Base de datos '${POSTGRES_DB}' creada (Escenario B)."
    else
      echo "[ERROR] La base de datos '${POSTGRES_DB}' no existe y el usuario '${POSTGRES_USER}' NO tiene permiso CREATEDB." >&2
      echo "        Solicite al administrador institucional crear la base '${POSTGRES_DB}' con owner '${POSTGRES_USER}'." >&2
      exit 1
    fi
  else
    diagnose_pg_error "$ERR_OUT"
    exit 1
  fi
fi

# 2. Verificar versión de PostgreSQL
echo "[2/6] Verificando versión del motor PostgreSQL..."
SERVER_VERSION=$("$PSQL_BIN" -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" -tAc "SHOW server_version;")
SERVER_NUM=$("$PSQL_BIN" -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" -tAc "SHOW server_version_num;")
echo "  [OK] Motor detectado: PostgreSQL ${SERVER_VERSION} (num=${SERVER_NUM})."
if (( SERVER_NUM < 190000 )); then
  echo "  [WARN] Se detectó PostgreSQL < 19. El motor objetivo institucional es PostgreSQL 19." >&2
fi

# 3. Verificar permisos mínimos en SCHEMA public
echo "[3/6] Verificando permisos en SCHEMA public..."
PERM_OUT=$("$PSQL_BIN" -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" -tAc \
  "SELECT has_schema_privilege(current_user, 'public', 'USAGE') AND has_schema_privilege(current_user, 'public', 'CREATE');")
if [[ "$(echo "$PERM_OUT" | tr -d '[:space:]')" != "t" ]]; then
  echo "[ERROR] El usuario '${POSTGRES_USER}' no tiene permisos USAGE y CREATE sobre SCHEMA public en '${POSTGRES_DB}'." >&2
  echo "        Solicite al administrador ejecutar: GRANT USAGE, CREATE ON SCHEMA public TO \"${POSTGRES_USER}\";" >&2
  exit 1
fi
echo "  [OK] Permisos USAGE y CREATE verificados en SCHEMA public."

# 4. Guardia Anti-Destrucción: detectar si la BD está vacía o ya inicializada
echo "[4/6] Evaluando estado del esquema (guardia anti-destrucción)..."
EXISTING_CORE=$("$PSQL_BIN" -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" -tAc \
  "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name IN ('roles', 'users', 'students');")
EXISTING_CORE="$(echo "$EXISTING_CORE" | tr -d '[:space:]')"

if [[ "$EXISTING_CORE" == "0" ]]; then
  echo "  [INFO] Base de datos vacía detectada. Ejecutando inicialización limpia..."
  "$PSQL_BIN" -v ON_ERROR_STOP=1 -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" \
    -f "${PROJECT_ROOT}/database/design/schema.sql"
  echo "  [OK] Esquema base aplicado (database/design/schema.sql)."

  "$PSQL_BIN" -v ON_ERROR_STOP=1 -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" \
    -f "${PROJECT_ROOT}/database/bootstrap/00_production_bootstrap.sql"
  echo "  [OK] Catálogos oficiales de producción aplicados (database/bootstrap/00_production_bootstrap.sql)."

  # Registrar las migraciones históricas ya consolidadas en schema.sql como baseline
  echo "  [INFO] Registrando baseline de migraciones consolidadas en schema_migrations..."
  for mig in "${PROJECT_ROOT}"/database/migrations/*.sql; do
    [[ -f "$mig" ]] || continue
    fname="$(basename "$mig")"
    csum="$(sha256_file "$mig")"
    "$PSQL_BIN" -v ON_ERROR_STOP=1 -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" \
      -v fname="$fname" -v csum="$csum" >/dev/null <<< "INSERT INTO schema_migrations (filename, checksum_sha256) VALUES (:'fname', :'csum') ON CONFLICT (filename) DO NOTHING;"
  done
  echo "  [OK] Baseline registrado en schema_migrations."

  if [[ "$WITH_DEMO_SEED" -eq 1 ]]; then
    echo "  [DEV] Cargando seeds de desarrollo (APP_ENV=development)..."
    for seed in "${PROJECT_ROOT}"/database/seed/[0-9][0-9]_dev_*.sql; do
      [[ -f "$seed" ]] || continue
      "$PSQL_BIN" -v ON_ERROR_STOP=1 -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" -f "$seed"
    done
    echo "  [OK] Seeds de desarrollo aplicados."
  fi
else
  echo "  [OK] Base de datos YA inicializada (${EXISTING_CORE}/3 tablas núcleo presentes). Se OMITE schema.sql para proteger datos."

  # Garantizar existencia de schema_migrations en instalaciones previas
  "$PSQL_BIN" -v ON_ERROR_STOP=1 -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" -c \
    "CREATE TABLE IF NOT EXISTS schema_migrations (
       filename varchar(255) PRIMARY KEY,
       checksum_sha256 char(64) NOT NULL,
       applied_at timestamp with time zone NOT NULL DEFAULT CURRENT_TIMESTAMP,
       applied_by varchar(128) NOT NULL DEFAULT session_user
     );" >/dev/null

  if [[ "$APPLY_MIGRATIONS" -eq 1 ]]; then
    echo "  [INFO] Revisando migraciones incrementales pendientes en database/migrations/..."
    APPLIED_COUNT=0
    for mig in $(ls -1 "${PROJECT_ROOT}"/database/migrations/*.sql 2>/dev/null | sort); do
      [[ -f "$mig" ]] || continue
      fname="$(basename "$mig")"
      csum="$(sha256_file "$mig")"
      existing_csum=$("$PSQL_BIN" -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" -tAc \
        "SELECT checksum_sha256 FROM schema_migrations WHERE filename = '${fname}';" | tr -d '[:space:]')
      if [[ -n "$existing_csum" ]]; then
        if [[ "$existing_csum" != "$csum" ]]; then
          echo "  [WARN] Checksum diferente para migración ya registrada: ${fname} (no se re-ejecuta)." >&2
        fi
        continue
      fi
      echo "  [MIGRACIÓN] Aplicando ${fname}..."
      "$PSQL_BIN" -v ON_ERROR_STOP=1 -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" -f "$mig"
      "$PSQL_BIN" -v ON_ERROR_STOP=1 -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" \
        -v fname="$fname" -v csum="$csum" >/dev/null <<< "INSERT INTO schema_migrations (filename, checksum_sha256) VALUES (:'fname', :'csum');"
      APPLIED_COUNT=$((APPLIED_COUNT + 1))
    done
    echo "  [OK] Migraciones pendientes aplicadas: ${APPLIED_COUNT}."
  else
    echo "  [INFO] Para aplicar migraciones futuras pendientes ejecute: $0 --apply-migrations"
  fi
fi

# 5. Verificación post-inicialización
echo "[5/6] Verificando integridad base (roles y triggers de auditoría)..."
DEFAULT_ROLE_OK=$("$PSQL_BIN" -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" -tAc \
  "SELECT count(*) FROM roles WHERE id = 1 AND name = 'default' AND deleted_at IS NULL;" | tr -d '[:space:]')
AUDIT_TRIGGERS=$("$PSQL_BIN" -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" -tAc \
  "SELECT count(*) FROM pg_trigger WHERE tgname LIKE 'trg_audit_%';" | tr -d '[:space:]')
if [[ "$DEFAULT_ROLE_OK" != "1" ]]; then
  echo "[ERROR] Post-condición fallida: roles.id = 1 ('default') no está activo." >&2
  exit 1
fi
echo "  [OK] Rol id=1 ('default') activo y ${AUDIT_TRIGGERS} triggers de auditoría instalados."

# 6. Verificación opcional de red desde Docker hacia PostgreSQL 19 del host
if [[ "$CHECK_DOCKER_NET" -eq 1 ]]; then
  echo "[6/6] Verificando conectividad desde red Docker hacia ${DOCKER_PG_HOST}:${PG_PORT}..."
  if ! command -v docker >/dev/null 2>&1; then
    echo "  [WARN] Docker CLI no disponible; omitiendo prueba de red Docker." >&2
  else
    if ! DOCKER_ERR=$(docker run --rm --add-host=host.docker.internal:host-gateway \
        -e "PGPASSWORD=${POSTGRES_PASSWORD}" -e "PGSSLMODE=${PG_SSL_MODE}" \
        postgres:19-alpine \
        psql -h "$DOCKER_PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" -tAc "SELECT 1;" 2>&1); then
      echo "[ERROR] El host sí conectó a PostgreSQL 19, pero el contenedor Docker NO pudo conectar a ${DOCKER_PG_HOST}:${PG_PORT}." >&2
      diagnose_pg_error "$DOCKER_ERR"
      exit 1
    fi
    echo "  [OK] Conectividad Docker -> PostgreSQL 19 (${DOCKER_PG_HOST}:${PG_PORT}) verificada."
  fi
else
  echo "[6/6] Prueba de red Docker omitida (use --check-docker-net o deploy-server.sh para validarla)."
fi

echo "============================================================"
echo "  OK: Inicialización / verificación de base de datos completa."
echo "============================================================"
