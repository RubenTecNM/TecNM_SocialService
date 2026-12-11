#!/usr/bin/env bash
set -euo pipefail

# ==============================================================================
# TecNM SSPP — Orquestador Integral de Despliegue (Debian 13 / Linux)
#
# Acciones:
#   deploy   (default) Bootstrap/clone/pull, preflight, .env idempotente, TLS,
#            PostgreSQL 19 (host o docker en personal), build, --check-fonts,
#            importación de plantillas/branding, levantamiento y validación.
#   update   Respaldo lógico previo (host), git pull, --apply-migrations, build,
#            --check-fonts, plantillas y reinicio sin pérdida de datos.
#   rollback Vuelve al commit/tag indicado (--ref) y reconstruye sin borrar datos.
#   status   Estado de contenedores, salud HTTP y verificación de fuentes.
#
# Perfiles:
#   --profile personal       Servidor personal Debian 13 (permite --db-mode docker|host,
#                            TLS autofirmado automático y --with-demo-seed explícito).
#   --profile institutional  Servidor institucional (estricto --db-mode host, 0 seeds demo,
#                            sin modificar postgresql.conf, pg_hba.conf ni firewall).
# ==============================================================================

ACTION="deploy"
if [[ $# -gt 0 && "$1" =~ ^(deploy|update|rollback|status)$ ]]; then
  ACTION="$1"
  shift
fi

REPO_URL="https://github.com/RubenTecNM/TecNM_SocialService.git"
TARGET_DIR="TecNM_SocialService"
BRANCH="main"
TARGET_REF=""
PROFILE=""
DB_MODE=""
ENV_FILE=".env"
NON_INTERACTIVE=0
DRY_RUN=0
SKIP_BUILD=0
APPLY_MIGRATIONS=0
WITH_DEMO_SEED=0
ALLOW_SELF_SIGNED=0

usage() {
  cat <<'EOF'
Uso: ./scripts/deploy-server.sh [deploy|update|rollback|status] [opciones]

Opciones:
  --profile <personal|institutional>  Escenario de despliegue
  --db-mode <docker|host>             Modo PostgreSQL 19 (institucional exige host)
  --branch <rama>                     Rama Git a desplegar (default: main)
  --ref <commit|tag>                  Commit o tag específico (requerido en rollback)
  --repo-url <url>                    URL Git para clonación en servidor limpio
  --dir <carpeta>                     Carpeta destino al clonar (default: TecNM_SocialService)
  --env-file <ruta>                   Archivo de entorno (default: .env)
  --with-demo-seed                    Cargar datos demo (SOLO en --profile personal)
  --allow-self-signed                 Permitir generar TLS autofirmado en --profile institutional (útil con --non-interactive)
  --apply-migrations                  Aplicar migraciones SQL pendientes en modo host
  --skip-build                        Omitir docker compose build
  --non-interactive                   Sin prompts (usa .env existente y defaults)
  --dry-run                           Simula sin modificar archivos ni contenedores
  -h, --help                          Muestra esta ayuda
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --profile) PROFILE="$2"; shift 2 ;;
    --db-mode) DB_MODE="$2"; shift 2 ;;
    --branch) BRANCH="$2"; shift 2 ;;
    --ref) TARGET_REF="$2"; shift 2 ;;
    --repo-url) REPO_URL="$2"; shift 2 ;;
    --dir) TARGET_DIR="$2"; shift 2 ;;
    --env-file) ENV_FILE="$2"; shift 2 ;;
    --with-demo-seed) WITH_DEMO_SEED=1; shift 1 ;;
    --allow-self-signed) ALLOW_SELF_SIGNED=1; shift 1 ;;
    --apply-migrations) APPLY_MIGRATIONS=1; shift 1 ;;
    --skip-build) SKIP_BUILD=1; shift 1 ;;
    --non-interactive) NON_INTERACTIVE=1; shift 1 ;;
    --dry-run) DRY_RUN=1; shift 1 ;;
    -h|--help) usage; exit 0 ;;
    *) echo "[ERROR] Argumento desconocido: $1" >&2; usage; exit 2 ;;
  esac
done

# Logging sanitizado (nunca escribe contraseñas/keys en claro)
LOG_FILE=""
init_logging() {
  local log_dir="$1/logs"
  if [[ "$DRY_RUN" -eq 0 ]]; then
    mkdir -p "$log_dir"
    LOG_FILE="${log_dir}/deploy_$(date -u +%Y%m%d_%H%M%S).log"
  fi
}

log() {
  local msg="[$(date -u +%H:%M:%S)] $*"
  echo "$msg"
  if [[ -n "$LOG_FILE" ]]; then
    echo "$msg" | sed -E 's/(Password|POSTGRES_PASSWORD|Jwt__SecretKey|LOGIN_CONTROL_API_KEY|INTEGRATION_CLIENT_KEY)=[^;[:space:]]+/\1=***REDACTED***/g' >> "$LOG_FILE"
  fi
}

run_cmd() {
  if [[ "$DRY_RUN" -eq 1 ]]; then
    log "[DRY-RUN] $*"
  else
    "$@"
  fi
}

confirm_yes() {
  local prompt="$1"
  local default="${2:-N}"
  if [[ "$NON_INTERACTIVE" -eq 1 ]]; then
    [[ "$default" == "S" ]] && return 0 || return 1
  fi
  local ans
  read -r -p "${prompt} " ans
  ans="${ans:-$default}"
  [[ "$ans" =~ ^[SsYy]$ ]]
}

# 1. Resolver perfil y modo de BD
if [[ -z "$PROFILE" ]]; then
  if [[ "$NON_INTERACTIVE" -eq 1 ]]; then
    PROFILE="institutional"
  else
    echo "Selecciona el perfil de despliegue:"
    echo "  1) personal      (Servidor Debian 13 de pruebas — Docker o Host PG 19)"
    echo "  2) institutional (Producción institucional — PostgreSQL 19 en Host)"
    read -r -p "Opción [1-2, default 1]: " p_opt
    [[ "${p_opt:-1}" == "2" ]] && PROFILE="institutional" || PROFILE="personal"
  fi
fi

if [[ "$PROFILE" != "personal" && "$PROFILE" != "institutional" ]]; then
  echo "[ERROR] Perfil inválido: '$PROFILE'. Use 'personal' o 'institutional'." >&2
  exit 2
fi

if [[ "$PROFILE" == "institutional" ]]; then
  if [[ "$DB_MODE" == "docker" ]]; then
    echo "[ERROR] --db-mode docker está prohibido en --profile institutional." >&2
    exit 2
  fi
  if [[ "$WITH_DEMO_SEED" -eq 1 ]]; then
    echo "[ERROR] --with-demo-seed está prohibido en --profile institutional." >&2
    exit 2
  fi
  DB_MODE="host"
else
  if [[ -z "$DB_MODE" ]]; then
    if [[ "$NON_INTERACTIVE" -eq 1 ]]; then
      DB_MODE="docker"
    else
      echo "Modo de PostgreSQL 19 para servidor personal:"
      echo "  1) docker (Levanta postgres:19-alpine en Docker, cero instalación manual)"
      echo "  2) host   (Conecta a PostgreSQL 19 ya instalado en el servidor)"
      read -r -p "Opción [1-2, default 1]: " d_opt
      [[ "${d_opt:-1}" == "2" ]] && DB_MODE="host" || DB_MODE="docker"
    fi
  fi
fi

# 2. Preflight del SO, recursos y herramientas
preflight_os() {
  log "[Preflight] Verificando sistema operativo, recursos y herramientas..."
  if [[ -f /etc/os-release ]]; then
    # shellcheck disable=SC1091
    source /etc/os-release
    log "  SO detectado: ${PRETTY_NAME:-Linux}"
  fi
  local avail_mb
  avail_mb="$(df -Pm . 2>/dev/null | awk 'NR==2 {print $4}' || echo 0)"
  log "  Espacio libre en disco: ${avail_mb} MB"
  if (( avail_mb > 0 && avail_mb < 2048 )); then
    log "  [WARN] Menos de 2 GB libres en disco; la compilación de imágenes Docker puede fallar."
  fi

  local missing=()
  for cmd in git docker curl openssl; do
    command -v "$cmd" >/dev/null 2>&1 || missing+=("$cmd")
  done
  if [[ "$DB_MODE" == "host" ]] && ! command -v psql >/dev/null 2>&1 && [[ ! -x /usr/lib/postgresql/19/bin/psql ]]; then
    missing+=("postgresql-client")
  fi

  if [[ ${#missing[@]} -gt 0 ]]; then
    log "  [WARN] Herramientas faltantes: ${missing[*]}"
    if [[ "$PROFILE" == "personal" ]] && command -v apt-get >/dev/null 2>&1; then
      if confirm_yes "¿Deseas instalar herramientas faltantes (${missing[*]}) usando sudo apt-get? [s/N]" "N"; then
        local apt_pkgs=()
        for m in "${missing[@]}"; do
          case "$m" in
            docker) apt_pkgs+=("docker.io" "docker-compose-v2") ;;
            *) apt_pkgs+=("$m") ;;
          esac
        done
        run_cmd sudo apt-get update
        run_cmd sudo apt-get install -y "${apt_pkgs[@]}"
      else
        echo "[ERROR] Instala primero: ${missing[*]}" >&2
        exit 1
      fi
    else
      echo "[ERROR] Faltan herramientas requeridas: ${missing[*]}. Solicita su instalación antes de continuar." >&2
      exit 1
    fi
  fi

  if [[ "$DRY_RUN" -eq 0 ]] && ! docker compose version >/dev/null 2>&1; then
    echo "[ERROR] 'docker compose' (plugin v2) no está disponible." >&2
    exit 1
  fi
}

# 3. Bootstrap / sincronización del repositorio
ensure_repo() {
  if [[ -f "docker-compose.yml" && -d "backend" && -d "scripts" ]]; then
    PROJECT_ROOT="$(pwd)"
  elif [[ -d "${TARGET_DIR}" && -f "${TARGET_DIR}/docker-compose.yml" ]]; then
    PROJECT_ROOT="$(cd "${TARGET_DIR}" && pwd)"
    cd "$PROJECT_ROOT"
  else
    log "[Repo] Repositorio no detectado en $(pwd). Clonando ${REPO_URL} (rama ${BRANCH})..."
    run_cmd git clone --branch "$BRANCH" "$REPO_URL" "$TARGET_DIR"
    if [[ "$DRY_RUN" -eq 1 ]]; then
      PROJECT_ROOT="$(pwd)"
      return
    fi
    PROJECT_ROOT="$(cd "${TARGET_DIR}" && pwd)"
    cd "$PROJECT_ROOT"
  fi

  init_logging "$PROJECT_ROOT"

  if [[ "$ACTION" == "rollback" ]]; then
    [[ -n "$TARGET_REF" ]] || { echo "[ERROR] rollback requiere --ref <commit|tag>." >&2; exit 2; }
    if ! confirm_yes "Confirmas hacer rollback de código al ref '${TARGET_REF}' (los volúmenes de datos NO se borrarán)? [s/N]" "N"; then
      log "Rollback cancelado por el usuario."
      exit 0
    fi
    run_cmd git fetch --all --tags
    run_cmd git checkout "$TARGET_REF"
    return
  fi

  if [[ "$ACTION" == "deploy" || "$ACTION" == "update" ]]; then
    if [[ -d .git ]]; then
      log "[Repo] Sincronizando repositorio (rama ${BRANCH})..."
      run_cmd git fetch --all --tags || true
      if [[ -n "$TARGET_REF" ]]; then
        run_cmd git checkout "$TARGET_REF"
      else
        run_cmd git pull --ff-only origin "$BRANCH" || true
      fi
    fi
  fi
}

# Helpers de .env (preserva valores existentes y nunca imprime secretos)
env_get() {
  local key="$1"
  [[ -f "$ENV_FILE" ]] || return 0
  local line
  line="$(grep -E "^${key}=" "$ENV_FILE" | tail -n 1 || true)"
  line="${line#*=}"
  line="${line%\"}"
  line="${line#\"}"
  echo "$line"
}

env_set() {
  local key="$1"
  local val="$2"
  if [[ "$DRY_RUN" -eq 1 ]]; then
    log "[DRY-RUN] .env -> ${key}=<actualizado>"
    return
  fi
  if grep -qE "^${key}=" "$ENV_FILE"; then
    local escaped
    escaped="$(printf '%s' "$val" | sed -e 's/[&|\\]/\\&/g')"
    sed -i -E "s|^${key}=.*|${key}=\"${escaped}\"|" "$ENV_FILE"
  else
    printf '\n%s="%s"\n' "$key" "$val" >> "$ENV_FILE"
  fi
}

is_placeholder() {
  local v="$1"
  [[ -z "$v" || "$v" == *CHANGE_ME* || "$v" == *REPLACE_ME* ]]
}

# 4. Configuración idempotente de .env
configure_env() {
  log "[Config] Preparando ${ENV_FILE} (perfil=${PROFILE}, db-mode=${DB_MODE})..."
  if [[ ! -f "$ENV_FILE" ]]; then
    run_cmd cp .env.example "$ENV_FILE"
    run_cmd chmod 600 "$ENV_FILE"
  elif [[ "$DRY_RUN" -eq 0 ]]; then
    cp "$ENV_FILE" "${ENV_FILE}.bak.$(date -u +%Y%m%d_%H%M%S)"
    chmod 600 "$ENV_FILE"
  fi

  # 4.1 Secreto JWT propio (siempre autogenerable si falta o es placeholder)
  local cur_jwt
  cur_jwt="$(env_get Jwt__SecretKey)"
  if is_placeholder "$cur_jwt"; then
    local gen_jwt
    gen_jwt="$(openssl rand -base64 48 | tr -d '\n')"
    env_set "Jwt__SecretKey" "$gen_jwt"
    log "  [OK] Jwt__SecretKey generado automáticamente (48 bytes aleatorios)."
  else
    log "  [OK] Jwt__SecretKey existente conservado."
  fi

  # 4.2 Host, puerto HTTPS y CORS
  local detected_ip
  detected_ip="$(hostname -I 2>/dev/null | awk '{print $1}' || echo '127.0.0.1')"
  [[ -z "$detected_ip" ]] && detected_ip="127.0.0.1"

  local cur_port cur_cors server_host
  cur_port="$(env_get FRONTEND_PORT)"
  cur_port="${cur_port:-6070}"
  cur_cors="$(env_get Cors__AllowedOrigin)"

  if [[ "$NON_INTERACTIVE" -eq 0 ]]; then
    read -r -p "IP o dominio de este servidor [${detected_ip}]: " server_host
    server_host="${server_host:-$detected_ip}"
    read -r -p "Puerto HTTPS de TecNM SSPP [${cur_port}]: " input_port
    cur_port="${input_port:-$cur_port}"
    env_set "FRONTEND_PORT" "$cur_port"
    local suggested_cors="https://${server_host}:${cur_port},https://localhost:${cur_port},https://127.0.0.1:${cur_port}"
    if [[ -z "$cur_cors" || "$cur_cors" == "https://localhost:6070,https://127.0.0.1:6070" ]]; then
      env_set "Cors__AllowedOrigin" "$suggested_cors"
    fi
  else
    server_host="$detected_ip"
  fi
  SERVER_HOST_RESOLVED="$server_host"
  FRONTEND_PORT_RESOLVED="$cur_port"

  # 4.3 Base de datos PostgreSQL 19
  local cur_pg_pass cur_pg_db cur_pg_user cur_pg_host cur_pg_port
  cur_pg_db="$(env_get POSTGRES_DB)"; cur_pg_db="${cur_pg_db:-tecnm_sspp}"
  cur_pg_user="$(env_get POSTGRES_USER)"; cur_pg_user="${cur_pg_user:-tecnm_app}"
  cur_pg_pass="$(env_get POSTGRES_PASSWORD)"
  cur_pg_host="$(env_get POSTGRES_HOST)"; cur_pg_host="${cur_pg_host:-host.docker.internal}"
  cur_pg_port="$(env_get POSTGRES_PORT)"; cur_pg_port="${cur_pg_port:-5432}"

  if [[ "$DB_MODE" == "docker" ]]; then
    if is_placeholder "$cur_pg_pass"; then
      cur_pg_pass="$(openssl rand -hex 24)"
      env_set "POSTGRES_PASSWORD" "$cur_pg_pass"
      log "  [OK] POSTGRES_PASSWORD generada automáticamente para PostgreSQL 19 en Docker."
    fi
    env_set "POSTGRES_DB" "$cur_pg_db"
    env_set "POSTGRES_USER" "$cur_pg_user"
    env_set "ConnectionStrings__DefaultConnection" "Host=127.0.0.1;Port=15432;Database=${cur_pg_db};Username=${cur_pg_user};Password=${cur_pg_pass};Ssl Mode=Prefer"
  else
    if [[ "$NON_INTERACTIVE" -eq 0 ]] && is_placeholder "$cur_pg_pass"; then
      read -r -p "Host PostgreSQL 19 desde Docker [${cur_pg_host}]: " in_host
      env_set "POSTGRES_HOST" "${in_host:-$cur_pg_host}"
      read -r -p "Puerto PostgreSQL 19 [${cur_pg_port}]: " in_port
      env_set "POSTGRES_PORT" "${in_port:-$cur_pg_port}"
      read -r -p "Nombre de la BD PostgreSQL 19 [${cur_pg_db}]: " in_db
      env_set "POSTGRES_DB" "${in_db:-$cur_pg_db}"
      read -r -p "Usuario PostgreSQL 19 [${cur_pg_user}]: " in_user
      env_set "POSTGRES_USER" "${in_user:-$cur_pg_user}"
      read -r -s -p "Contraseña PostgreSQL 19 (provista por el administrador): " in_pass
      echo ""
      [[ -n "$in_pass" ]] && env_set "POSTGRES_PASSWORD" "$in_pass"
      local cli_host="${in_host:-$cur_pg_host}"
      [[ "$cli_host" == "host.docker.internal" ]] && cli_host="127.0.0.1"
      [[ -n "$in_pass" ]] && env_set "ConnectionStrings__DefaultConnection" "Host=${cli_host};Port=${in_port:-$cur_pg_port};Database=${in_db:-$cur_pg_db};Username=${in_user:-$cur_pg_user};Password=${in_pass};Ssl Mode=Prefer"
    fi
  fi

  # 4.4 Integración TecNM_LoginControl (credenciales externas: NUNCA se inventan)
  local cur_lc_mod
  cur_lc_mod="$(env_get LOGIN_CONTROL_MODULE_ID)"
  if [[ "$NON_INTERACTIVE" -eq 0 && -z "$cur_lc_mod" ]]; then
    if confirm_yes "¿Deseas configurar la integración con TecNM_LoginControl ahora? [s/N]" "N"; then
      local lc_portal lc_exchange lc_mod lc_key
      read -r -p "URL pública del portal LoginControl (ej. https://<HOST_LC>:5173): " lc_portal
      read -r -p "URL backend exchange de LoginControl (ej. https://<HOST_LC>:7001/api/modules/exchange): " lc_exchange
      read -r -p "Module ID (UUID entregado por LoginControl): " lc_mod
      read -r -s -p "API Key (64 hex entregada por LoginControl): " lc_key
      echo ""
      if [[ -n "$lc_portal" ]]; then
        env_set "LOGIN_CONTROL_PORTAL_URL" "${lc_portal%/}"
        env_set "LOGIN_CONTROL_AUTHORIZE_URL" "${lc_portal%/}/api/modules/authorize"
        env_set "VITE_LOGIN_CONTROL_URL" "${lc_portal%/}"
      fi
      [[ -n "$lc_exchange" ]] && env_set "LOGIN_CONTROL_EXCHANGE_URL" "$lc_exchange"
      [[ -n "$lc_mod" ]] && env_set "LOGIN_CONTROL_MODULE_ID" "$lc_mod"
      [[ -n "$lc_key" ]] && env_set "LOGIN_CONTROL_API_KEY" "$lc_key"

      # Extraer huella SHA-256 opcional para certificados autofirmados
      if [[ -n "$lc_exchange" ]] && confirm_yes "¿Extraer huella SHA-256 del certificado TLS de LoginControl (Nivel 3)? [s/N]" "N"; then
        local lc_hostport
        lc_hostport="$(echo "$lc_exchange" | sed -E 's|^https://([^/]+).*|\1|')"
        local sha
        sha="$(echo | openssl s_client -connect "$lc_hostport" -servername "${lc_hostport%%:*}" 2>/dev/null \
          | openssl x509 -noout -fingerprint -sha256 2>/dev/null | sed -E 's/.*=//; s/://g' | tr '[:upper:]' '[:lower:]' || true)"
        if [[ "${#sha}" -eq 64 ]]; then
          log "  Huella SHA-256 detectada: ${sha}"
          if confirm_yes "¿Guardar esta huella en LOGIN_CONTROL_PINNED_CERT_SHA256? [S/n]" "S"; then
            env_set "LOGIN_CONTROL_PINNED_CERT_SHA256" "$sha"
          fi
        else
          log "  [WARN] No se pudo obtener el certificado TLS desde ${lc_hostport}; configúralo manualmente en .env."
        fi
      fi
    fi
  fi

  if [[ "$DRY_RUN" -eq 0 ]] && grep -Ev '^[[:space:]]*#' "$ENV_FILE" | grep -Eq '(CHANGE_ME|REPLACE_ME)'; then
    echo "[ERROR] '${ENV_FILE}' aún contiene placeholders (CHANGE_ME / REPLACE_ME) en variables activas:" >&2
    grep -Ev '^[[:space:]]*#' "$ENV_FILE" | grep -En '(CHANGE_ME|REPLACE_ME)' | cut -d= -f1 >&2
    exit 1
  fi
}

# 5. Certificados TLS
ensure_tls() {
  local tls_dir
  tls_dir="$(env_get TLS_CERTS_PATH)"
  tls_dir="${tls_dir:-./.docker/certs}"

  if [[ -f "${tls_dir}/server.crt" && -f "${tls_dir}/server.key" ]]; then
    log "[TLS] Certificados existentes encontrados en ${tls_dir}."
    return
  fi

  local generate_self_signed=0
  if [[ "$PROFILE" == "personal" ]]; then
    generate_self_signed=1
  elif [[ "$ALLOW_SELF_SIGNED" -eq 1 ]]; then
    log "[WARN] No se encontraron certificados TLS institucionales en '${tls_dir}'. Se generarán autofirmados (--allow-self-signed)."
    generate_self_signed=1
  elif [[ "$NON_INTERACTIVE" -eq 0 ]]; then
    log "[WARN] No se encontraron certificados TLS institucionales en '${tls_dir}' (server.crt y server.key)."
    local gen_opt=""
    read -r -p "¿Deseas generar certificados autofirmados para continuar? [s/N]: " gen_opt
    if [[ "$gen_opt" =~ ^[sSyY]$ ]]; then
      generate_self_signed=1
    else
      echo "[ERROR] Coloca server.crt y server.key en '${tls_dir}' y vuelve a ejecutar el despliegue." >&2
      exit 1
    fi
  else
    echo "[ERROR] Faltan certificados TLS institucionales en '${tls_dir}' (server.crt y server.key). Colócalos o pasa --allow-self-signed." >&2
    exit 1
  fi

  if [[ "$generate_self_signed" -eq 1 ]]; then
    log "[TLS] Generando certificados autofirmados (host=${SERVER_HOST_RESOLVED})..."
    local cert_args=(--out "$tls_dir")
    if [[ "$SERVER_HOST_RESOLVED" =~ ^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
      cert_args+=(--ip "$SERVER_HOST_RESOLVED")
    else
      cert_args+=(--host "$SERVER_HOST_RESOLVED")
    fi
    run_cmd bash "${PROJECT_ROOT}/scripts/generate-dev-certs.sh" "${cert_args[@]}"
    if [[ "$PROFILE" == "institutional" ]]; then
      log "[WARN] Certificados autofirmados activos en perfil institucional. Los navegadores mostrarán advertencia hasta sustituirlos por el certificado oficial en '${tls_dir}'."
    fi
  fi
}

compose_files() {
  if [[ "$DB_MODE" == "docker" ]]; then
    echo "-f docker-compose.yml -f docker-compose.local-db.yml"
  else
    echo "-f docker-compose.yml"
  fi
}

# Ejecutar flujo principal
preflight_os
ensure_repo

if [[ "$ACTION" == "status" ]]; then
  # shellcheck disable=SC2046
  docker compose $(compose_files) ps
  bash "${PROJECT_ROOT}/scripts/monitor-containers.sh" || true
  PORT="$(env_get FRONTEND_PORT)"; PORT="${PORT:-6070}"
  curl -kfsS "https://127.0.0.1:${PORT}/api/health" && echo ""
  exit 0
fi

configure_env
ensure_tls

# Respaldo lógico preventivo antes de actualizar en modo host
if [[ "$ACTION" == "update" && "$DB_MODE" == "host" ]]; then
  log "[Backup] Tomando respaldo lógico preventivo antes de actualizar..."
  run_cmd bash "${PROJECT_ROOT}/scripts/backup/backup-db.sh" --mode logical --env-file "$ENV_FILE"
  APPLY_MIGRATIONS=1
fi

# Inicialización / migración de base de datos
if [[ "$DB_MODE" == "host" ]]; then
  log "[DB] Inicializando / verificando PostgreSQL 19 en host..."
  init_args=(--env-file "$ENV_FILE")
  [[ "$APPLY_MIGRATIONS" -eq 1 ]] && init_args+=(--apply-migrations)
  if [[ "$WITH_DEMO_SEED" -eq 1 && "$PROFILE" == "personal" ]]; then
    run_cmd env APP_ENV=development bash "${PROJECT_ROOT}/scripts/db/init-host-db.sh" "${init_args[@]}" --with-demo-seed
  else
    run_cmd bash "${PROJECT_ROOT}/scripts/db/init-host-db.sh" "${init_args[@]}"
  fi
else
  log "[DB] Levantando PostgreSQL 19 en Docker (perfil personal)..."
  # shellcheck disable=SC2046
  run_cmd docker compose $(compose_files) up -d db
fi

# Compilar imágenes
if [[ "$SKIP_BUILD" -eq 0 ]]; then
  log "[Build] Compilando imágenes Docker (backend y frontend)..."
  # shellcheck disable=SC2046
  run_cmd docker compose $(compose_files) build
fi

# Verificación obligatoria de fuentes PDF dentro del contenedor Linux
log "[Fonts] Verificando fuentes tipográficas y prellenado PDF dentro de Docker..."
# shellcheck disable=SC2046
run_cmd docker compose $(compose_files) run --rm --no-deps backend --check-fonts

# Importación idempotente de plantillas PDF y branding (prueba también red Docker -> PG 19)
log "[Templates] Importando plantillas PDF y branding en PostgreSQL 19..."
# shellcheck disable=SC2046
run_cmd docker compose $(compose_files) run --rm --no-deps backend --import-document-templates --import-document-branding

# Asegurar directorio y permisos de respaldos para el usuario no-root del backend (UID 1654)
BACKUP_DIR_EFFECTIVE="${BACKUP_DIR:-./backups}"
if [[ "$DRY_RUN" -eq 0 ]]; then
  mkdir -p "${BACKUP_DIR_EFFECTIVE}/logical" "${BACKUP_DIR_EFFECTIVE}/storage" "${BACKUP_DIR_EFFECTIVE}/physical"
  ABS_BACKUP_DIR_EFFECTIVE="$(cd "${BACKUP_DIR_EFFECTIVE}" && pwd)"
  log "[Backups] Ajustando permisos de ${ABS_BACKUP_DIR_EFFECTIVE} para UID 1654 (tecnm_backend)..."
  docker run --rm -v "${ABS_BACKUP_DIR_EFFECTIVE}:/backups" alpine:3.21 \
    sh -c "chgrp -R 1654 /backups && chmod -R g+rwX /backups && find /backups -type d -exec chmod g+s {} +" \
    >/dev/null 2>&1 || true
fi

# Levantar stack completo
log "[Up] Levantando servicios..."
# shellcheck disable=SC2046
run_cmd docker compose $(compose_files) up -d

# Validación post-despliegue
if [[ "$DRY_RUN" -eq 0 ]]; then
  log "[Verify] Verificando healthchecks y endpoints HTTPS..."
  sleep 5
  # shellcheck disable=SC2046
  docker compose $(compose_files) ps
  curl -kfsS "https://127.0.0.1:${FRONTEND_PORT_RESOLVED}/health" >/dev/null
  curl -kfsS "https://127.0.0.1:${FRONTEND_PORT_RESOLVED}/api/health" >/dev/null
fi

echo ""
echo "============================================================"
echo "  DESPLIEGUE COMPLETADO (${ACTION} | perfil=${PROFILE} | db=${DB_MODE})"
echo "  URL de acceso:    https://${SERVER_HOST_RESOLVED}:${FRONTEND_PORT_RESOLVED}"
echo "  Health Check:     https://${SERVER_HOST_RESOLVED}:${FRONTEND_PORT_RESOLVED}/api/health"
echo "  Fuentes PDF:      Verificadas (--check-fonts OK)"
[[ -n "$LOG_FILE" ]] && echo "  Log sanitizado:   ${LOG_FILE}"
echo "  Primer admin:     Tras ingresar por TecNM_LoginControl ejecutar:"
echo "                    ./scripts/db/grant-role.sh --email \"<correo>\" --role admin"
echo "============================================================"
