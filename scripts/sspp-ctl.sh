#!/usr/bin/env bash
set -uo pipefail

# ==============================================================================
# TecNM SSPP — Panel Interactivo de Control Operativo (Terminal / SSH)
#
# Uso:
#   bash scripts/sspp-ctl.sh
#
# Envuelve de forma segura deploy-server.sh, init-host-db.sh, grant-role.sh,
# backup-db.sh, verify-backup.sh, monitor-containers.sh y docker compose.
# No incluye comandos destructivos (down -v / DROP DATABASE).
# ==============================================================================

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_ROOT="$(cd "${SCRIPT_DIR}/.." && pwd)"
cd "$PROJECT_ROOT"

ENV_FILE="${PROJECT_ROOT}/.env"

# Colores ANSI (solo si es terminal interactiva)
if [[ -t 1 ]]; then
  C_RESET=$'\033[0m'
  C_BOLD=$'\033[1m'
  C_DIM=$'\033[2m'
  C_BLUE=$'\033[38;5;33m'
  C_CYAN=$'\033[36m'
  C_GREEN=$'\033[32m'
  C_YELLOW=$'\033[33m'
  C_RED=$'\033[31m'
else
  C_RESET="" C_BOLD="" C_DIM="" C_BLUE="" C_CYAN="" C_GREEN="" C_YELLOW="" C_RED=""
fi

env_get() {
  local key="$1"
  [[ -f "$ENV_FILE" ]] || return 0
  grep -E "^${key}=" "$ENV_FILE" 2>/dev/null | tail -n 1 | cut -d= -f2- | sed -E 's/^"(.*)"$/\1/' || true
}

env_set() {
  local key="$1" val="$2"
  [[ -f "$ENV_FILE" ]] || { echo "${C_RED}[ERROR] No existe ${ENV_FILE}. Ejecuta primero la opción 1 (Despliegue inicial).${C_RESET}"; return 1; }
  local tmp
  tmp="$(mktemp)"
  awk -v k="$key" -v v="$val" '
    BEGIN { found=0 }
    index($0, k "=") == 1 { print k "=" v; found=1; next }
    { print }
    END { if (!found) print k "=" v }
  ' "$ENV_FILE" > "$tmp" && mv "$tmp" "$ENV_FILE"
  chmod 600 "$ENV_FILE" 2>/dev/null || true
}

pause_menu() {
  echo ""
  read -r -p "${C_DIM}Presiona [Enter] para volver al menú...${C_RESET}" _
}

confirm_action() {
  local prompt="$1"
  local ans=""
  read -r -p "${prompt} [s/N]: " ans
  [[ "$ans" =~ ^[sSyY]$ ]]
}

check_docker_access() {
  if ! command -v docker >/dev/null 2>&1; then
    echo "${C_RED}[ERROR] Docker no está instalado en este servidor.${C_RESET}"
    return 1
  fi
  if ! docker info >/dev/null 2>&1; then
    echo "${C_RED}[ERROR] No hay permiso o conexión con el demonio de Docker (unix:///var/run/docker.sock).${C_RESET}"
    echo "        Verifica con 'id -nG' que tu usuario pertenezca al grupo 'docker'."
    return 1
  fi
  return 0
}

container_status() {
  local name="$1"
  if ! command -v docker >/dev/null 2>&1; then
    echo "sin docker"
    return
  fi
  local st
  st="$(docker inspect --format '{{.State.Status}}{{if .State.Health}} ({{.State.Health.Status}}){{end}}' "$name" 2>/dev/null || true)"
  if [[ -z "$st" ]]; then
    echo "detenido"
  else
    echo "$st"
  fi
}

format_status_badge() {
  local st="$1"
  if [[ "$st" == *"healthy"* || "$st" == "running" ]]; then
    echo "${C_GREEN}${st}${C_RESET}"
  elif [[ "$st" == *"starting"* || "$st" == *"restarting"* ]]; then
    echo "${C_YELLOW}${st}${C_RESET}"
  else
    echo "${C_RED}${st}${C_RESET}"
  fi
}

print_header() {
  clear 2>/dev/null || true
  local branch commit port debug_val env_status be_st fe_st
  branch="$(git rev-parse --abbrev-ref HEAD 2>/dev/null || echo '?')"
  commit="$(git rev-parse --short HEAD 2>/dev/null || echo '?')"
  if [[ -f "$ENV_FILE" ]]; then
    env_status="${C_GREEN}OK${C_RESET}"
    port="$(env_get FRONTEND_PORT)"; port="${port:-6070}"
    debug_val="$(env_get APP_DEBUG_ERRORS)"; debug_val="${debug_val:-false}"
  else
    env_status="${C_YELLOW}Sin configurar${C_RESET}"
    port="6070"
    debug_val="false"
  fi
  local debug_badge
  if [[ "$debug_val" == "true" ]]; then
    debug_badge="${C_YELLOW}ON${C_RESET}"
  else
    debug_badge="${C_GREEN}OFF${C_RESET}"
  fi
  be_st="$(format_status_badge "$(container_status tecnm_backend)")"
  fe_st="$(format_status_badge "$(container_status tecnm_frontend)")"

  echo "${C_BLUE}${C_BOLD}========================================================================${C_RESET}"
  echo "${C_BLUE}${C_BOLD}   TecNM SSPP — Panel Interactivo de Control Operativo (Campus Monclova)${C_RESET}"
  echo "${C_BLUE}${C_BOLD}========================================================================${C_RESET}"
  echo "  Repo     : ${C_CYAN}${branch}${C_RESET} @ ${C_BOLD}${commit}${C_RESET}   |  .env: ${env_status}  |  HTTPS: :${port}  |  Debug 500: ${debug_badge}"
  echo "  Backend  : ${be_st}   |  Frontend: ${fe_st}"
  echo "${C_DIM}------------------------------------------------------------------------${C_RESET}"
}

print_menu() {
  echo "${C_BOLD}  [DESPLIEGUE Y CONTROL DE SERVICIOS]${C_RESET}"
  echo "   1) Despliegue inicial / completo        (deploy-server.sh deploy)"
  echo "   2) Actualización completa segura        (respaldo + pull + migraciones + rebuild)"
  echo "   3) Actualizar y recompilar solo Backend (git pull + build backend + --check-fonts)"
  echo "   4) Actualizar y recompilar solo Frontend(git pull + build frontend)"
  echo "   5) Recompilar y levantar ambos          (docker compose up -d --build)"
  echo "   6) Iniciar / Reiniciar contenedores     (backend, frontend o ambos)"
  echo "   7) Detener sistema sin borrar datos     (docker compose stop)"
  echo ""
  echo "${C_BOLD}  [DIAGNÓSTICO, LOGS Y UTILIDADES]${C_RESET}"
  echo "   8) Ver estado, salud HTTP y CPU/RAM     (status + monitor-containers)"
  echo "   9) Ver logs en vivo                     (backend / frontend / ambos / deploy)"
  echo "  10) Alternar modo Debug de errores 500   (APP_DEBUG_ERRORS true <-> false)"
  echo "  11) Verificar fuentes PDF e importar plantillas"
  echo ""
  echo "${C_BOLD}  [BASE DE DATOS, ROLES Y RECUPERACIÓN]${C_RESET}"
  echo "  12) Asignar / cambiar rol a un usuario   (grant-role.sh)"
  echo "  13) Crear respaldo manual ahora          (BD + almacenamiento PDF)"
  echo "  14) Verificar respaldo más reciente      (simulacro en postgres:19-alpine)"
  echo "  15) Aplicar migraciones SQL pendientes   (init-host-db.sh --apply-migrations)"
  echo "  16) Rollback a un commit / tag anterior  (deploy-server.sh rollback)"
  echo "  17) Ajustar límites de hardware          (RAM / CPU / PIDs en .env + up -d)"
  echo ""
  echo "   0) Salir"
  echo "${C_DIM}------------------------------------------------------------------------${C_RESET}"
}

select_profile_flags() {
  local p_opt="" d_opt=""
  echo "  Perfil de despliegue:"
  echo "    1) institutional (PostgreSQL 19 nativo en host, 0 seeds demo) [default]"
  echo "    2) personal      (Servidor de pruebas, permite docker o host)"
  read -r -p "  Selecciona perfil [1]: " p_opt
  if [[ "${p_opt:-1}" == "2" ]]; then
    echo "  Modo de base de datos:"
    echo "    1) host   (PostgreSQL 19 nativo en host) [default]"
    echo "    2) docker (Contenedor postgres:19-alpine)"
    read -r -p "  Selecciona modo BD [1]: " d_opt
    if [[ "${d_opt:-1}" == "2" ]]; then
      echo "--profile personal --db-mode docker"
    else
      echo "--profile personal --db-mode host"
    fi
  else
    echo "--profile institutional --db-mode host"
  fi
}

action_deploy_full() {
  echo "${C_BOLD}==> Despliegue inicial / completo${C_RESET}"
  local flags
  flags="$(select_profile_flags)"
  echo "Ejecutando: bash scripts/deploy-server.sh deploy ${flags}"
  # shellcheck disable=SC2086
  bash "${PROJECT_ROOT}/scripts/deploy-server.sh" deploy $flags || echo "${C_RED}[ERROR] El despliegue terminó con código de error.${C_RESET}"
}

action_update_full() {
  echo "${C_BOLD}==> Actualización completa segura (respaldo + pull + migraciones + rebuild)${C_RESET}"
  check_docker_access || return
  local p_opt="" dry_opt=""
  read -r -p "¿Simular primero con --dry-run sin aplicar cambios? [s/N]: " dry_opt
  read -r -p "Perfil [1=institutional (default), 2=personal]: " p_opt
  local profile="institutional"
  [[ "${p_opt:-1}" == "2" ]] && profile="personal"
  local extra=""
  [[ "$dry_opt" =~ ^[sSyY]$ ]] && extra="--dry-run"
  # shellcheck disable=SC2086
  bash "${PROJECT_ROOT}/scripts/deploy-server.sh" update --profile "$profile" --db-mode host --non-interactive $extra \
    || echo "${C_RED}[ERROR] La actualización falló.${C_RESET}"
}

action_update_service() {
  local svc="$1"
  echo "${C_BOLD}==> Actualizar y recompilar solo ${svc}${C_RESET}"
  check_docker_access || return
  if confirm_action "¿Ejecutar 'git pull --ff-only' antes de compilar?"; then
    git pull --ff-only || { echo "${C_RED}[ERROR] Falló git pull --ff-only.${C_RESET}"; return; }
  fi
  docker compose build "$svc" || { echo "${C_RED}[ERROR] Falló la compilación de ${svc}.${C_RESET}"; return; }
  if [[ "$svc" == "backend" ]]; then
    echo "Verificando fuentes PDF (--check-fonts)..."
    docker compose run --rm --no-deps backend --check-fonts || { echo "${C_RED}[ERROR] Falló --check-fonts.${C_RESET}"; return; }
  fi
  docker compose up -d --no-deps "$svc" || { echo "${C_RED}[ERROR] No se pudo levantar ${svc}.${C_RESET}"; return; }
  sleep 3
  docker compose ps "$svc"
  echo "${C_GREEN}[OK] Servicio ${svc} actualizado.${C_RESET}"
}

action_rebuild_both() {
  echo "${C_BOLD}==> Recompilar y levantar ambos servicios (backend + frontend)${C_RESET}"
  check_docker_access || return
  if confirm_action "¿Ejecutar 'git pull --ff-only' antes de compilar?"; then
    git pull --ff-only || { echo "${C_RED}[ERROR] Falló git pull --ff-only.${C_RESET}"; return; }
  fi
  docker compose up -d --build || { echo "${C_RED}[ERROR] Falló docker compose up -d --build.${C_RESET}"; return; }
  docker compose ps
}

action_start_restart() {
  echo "${C_BOLD}==> Iniciar / Reiniciar contenedores${C_RESET}"
  check_docker_access || return
  echo "  1) Iniciar ambos (up -d)"
  echo "  2) Reiniciar ambos (restart)"
  echo "  3) Reiniciar solo backend"
  echo "  4) Reiniciar solo frontend"
  local sub=""
  read -r -p "Elige opción [1-4]: " sub
  case "$sub" in
    1) docker compose up -d ;;
    2) docker compose restart ;;
    3) docker compose restart backend ;;
    4) docker compose restart frontend ;;
    *) echo "Opción cancelada." ;;
  esac
  docker compose ps 2>/dev/null || true
}

action_stop_safe() {
  echo "${C_BOLD}==> Detener sistema sin borrar datos (docker compose stop)${C_RESET}"
  check_docker_access || return
  if confirm_action "¿Confirmas detener backend y frontend? (No borra BD ni archivos PDF)"; then
    docker compose stop
    echo "${C_GREEN}[OK] Servicios detenidos de forma segura.${C_RESET}"
  fi
}

action_status_monitor() {
  echo "${C_BOLD}==> Estado, salud HTTP y recursos${C_RESET}"
  check_docker_access || return
  docker compose ps
  echo ""
  local port
  port="$(env_get FRONTEND_PORT)"; port="${port:-6070}"
  if curl -kfsS "https://127.0.0.1:${port}/health" >/dev/null 2>&1; then
    echo "  Frontend (/health)     : ${C_GREEN}OK${C_RESET}"
  else
    echo "  Frontend (/health)     : ${C_RED}SIN RESPUESTA${C_RESET}"
  fi
  if curl -kfsS "https://127.0.0.1:${port}/api/health" >/dev/null 2>&1; then
    echo "  Backend  (/api/health) : ${C_GREEN}OK${C_RESET}"
  else
    echo "  Backend  (/api/health) : ${C_RED}SIN RESPUESTA${C_RESET}"
  fi
  echo ""
  if [[ -f "${PROJECT_ROOT}/scripts/monitor-containers.sh" ]]; then
    bash "${PROJECT_ROOT}/scripts/monitor-containers.sh" || true
  fi
}

action_logs() {
  echo "${C_BOLD}==> Ver logs${C_RESET}"
  echo "  1) Backend en vivo   (Ctrl+C para volver al menú)"
  echo "  2) Frontend en vivo  (Ctrl+C para volver al menú)"
  echo "  3) Ambos en vivo     (Ctrl+C para volver al menú)"
  echo "  4) Últimas 100 líneas de Backend (sin seguir)"
  echo "  5) Último log de deploy-server.sh (logs/deploy_*.log)"
  local sub=""
  read -r -p "Elige opción [1-5]: " sub
  case "$sub" in
    1) check_docker_access && (trap 'exit 0' INT; docker compose logs -f --tail 60 backend) || true ;;
    2) check_docker_access && (trap 'exit 0' INT; docker compose logs -f --tail 60 frontend) || true ;;
    3) check_docker_access && (trap 'exit 0' INT; docker compose logs -f --tail 40 backend frontend) || true ;;
    4) check_docker_access && docker compose logs --tail 100 backend || true ;;
    5)
      local latest
      latest="$(ls -t "${PROJECT_ROOT}"/logs/deploy_*.log 2>/dev/null | head -n 1 || true)"
      if [[ -n "$latest" ]]; then
        echo "${C_CYAN}Archivo: ${latest}${C_RESET}"
        tail -n 100 "$latest"
      else
        echo "${C_YELLOW}No hay archivos logs/deploy_*.log todavía.${C_RESET}"
      fi
      ;;
    *) echo "Opción cancelada." ;;
  esac
}

action_toggle_debug() {
  echo "${C_BOLD}==> Modo Debug de errores 500 (APP_DEBUG_ERRORS)${C_RESET}"
  [[ -f "$ENV_FILE" ]] || { echo "${C_RED}[ERROR] No existe .env.${C_RESET}"; return; }
  local cur next
  cur="$(env_get APP_DEBUG_ERRORS)"; cur="${cur:-false}"
  if [[ "$cur" == "true" ]]; then
    next="false"
  else
    next="true"
  fi
  echo "Estado actual: APP_DEBUG_ERRORS=${cur}"
  if confirm_action "¿Cambiar APP_DEBUG_ERRORS a '${next}' y reiniciar backend?"; then
    env_set "APP_DEBUG_ERRORS" "$next" || return
    check_docker_access && docker compose up -d backend
    echo "${C_GREEN}[OK] APP_DEBUG_ERRORS=${next} aplicado.${C_RESET}"
  fi
}

action_fonts_and_templates() {
  echo "${C_BOLD}==> Verificar fuentes PDF e importar plantillas${C_RESET}"
  check_docker_access || return
  docker compose run --rm --no-deps backend --check-fonts \
    && docker compose run --rm --no-deps backend --import-document-templates --import-document-branding \
    || echo "${C_RED}[ERROR] Falló la verificación de fuentes o importación de plantillas.${C_RESET}"
}

action_grant_role() {
  echo "${C_BOLD}==> Asignar / cambiar rol a un usuario${C_RESET}"
  local email="" role_opt="" role=""
  read -r -p "Correo institucional del usuario: " email
  [[ -n "$email" ]] || { echo "Cancelado: correo vacío."; return; }
  echo "  Roles disponibles:"
  echo "    1) admin                  (Administrador total + Auditoría de registros)"
  echo "    2) department_head        (Jefatura de Vinculación)"
  echo "    3) social_service_officer (Encargado de Servicio Social)"
  echo "    4) internship_coordinator (Coordinador de Prácticas Profesionales)"
  echo "    5) student                (Estudiante)"
  read -r -p "  Selecciona rol [1-5]: " role_opt
  case "$role_opt" in
    1) role="admin" ;;
    2) role="department_head" ;;
    3) role="social_service_officer" ;;
    4) role="internship_coordinator" ;;
    5) role="student" ;;
    *) echo "Opción cancelada."; return ;;
  esac
  bash "${PROJECT_ROOT}/scripts/db/grant-role.sh" --email "$email" --role "$role" \
    || echo "${C_RED}[ERROR] No se pudo asignar el rol.${C_RESET}"
}

action_backup_now() {
  echo "${C_BOLD}==> Crear respaldo manual (PostgreSQL + almacenamiento PDF)${C_RESET}"
  bash "${PROJECT_ROOT}/scripts/backup/backup-db.sh" --mode logical \
    || echo "${C_RED}[ERROR] Falló el respaldo.${C_RESET}"
}

action_verify_backup() {
  echo "${C_BOLD}==> Verificar respaldo más reciente (simulacro DR)${C_RESET}"
  check_docker_access || return
  bash "${PROJECT_ROOT}/scripts/backup/verify-backup.sh" \
    || echo "${C_RED}[ERROR] Falló la verificación del respaldo.${C_RESET}"
}

action_apply_migrations() {
  echo "${C_BOLD}==> Aplicar migraciones SQL pendientes${C_RESET}"
  bash "${PROJECT_ROOT}/scripts/db/init-host-db.sh" --apply-migrations \
    || echo "${C_RED}[ERROR] Falló la aplicación de migraciones.${C_RESET}"
}

action_rollback() {
  echo "${C_BOLD}==> Rollback a un commit / tag anterior${C_RESET}"
  check_docker_access || return
  echo "Últimos 10 commits en el repositorio:"
  git log -n 10 --oneline
  echo ""
  local ref=""
  read -r -p "Escribe el commit o tag destino (Enter para cancelar): " ref
  [[ -n "$ref" ]] || { echo "Rollback cancelado."; return; }
  if confirm_action "¿Confirmas hacer rollback a '${ref}'?"; then
    bash "${PROJECT_ROOT}/scripts/deploy-server.sh" rollback --profile institutional --db-mode host --ref "$ref" --non-interactive \
      || echo "${C_RED}[ERROR] Falló el rollback.${C_RESET}"
  fi
}

action_scale_resources() {
  echo "${C_BOLD}==> Ajustar límites de hardware (RAM / CPU / PIDs)${C_RESET}"
  [[ -f "$ENV_FILE" ]] || { echo "${C_RED}[ERROR] No existe ${ENV_FILE}. Ejecuta primero la opción 1.${C_RESET}"; return; }
  check_docker_access || return

  local cur_be_mem cur_be_cpu cur_be_pids cur_fe_mem cur_fe_cpu cur_fe_pids
  cur_be_mem="$(env_get BACKEND_MEMORY_LIMIT)"; cur_be_mem="${cur_be_mem:-512M}"
  cur_be_cpu="$(env_get BACKEND_CPU_LIMIT)"; cur_be_cpu="${cur_be_cpu:-1.0}"
  cur_be_pids="$(env_get BACKEND_PIDS_LIMIT)"; cur_be_pids="${cur_be_pids:-128}"
  cur_fe_mem="$(env_get FRONTEND_MEMORY_LIMIT)"; cur_fe_mem="${cur_fe_mem:-128M}"
  cur_fe_cpu="$(env_get FRONTEND_CPU_LIMIT)"; cur_fe_cpu="${cur_fe_cpu:-0.5}"
  cur_fe_pids="$(env_get FRONTEND_PIDS_LIMIT)"; cur_fe_pids="${cur_fe_pids:-64}"

  echo "  Límites actuales en .env:"
  echo "    Backend  : RAM=${cur_be_mem}  CPU=${cur_be_cpu}  PIDs=${cur_be_pids}"
  echo "    Frontend : RAM=${cur_fe_mem}  CPU=${cur_fe_cpu}  PIDs=${cur_fe_pids}"
  echo ""
  echo "  Perfiles disponibles:"
  echo "    1) Estándar            (Backend: 512M / 1.0 vCPU / 128 PIDs · Frontend: 128M / 0.5 vCPU / 64 PIDs)"
  echo "    2) Cierre de periodo   (Backend: 768M / 1.5 vCPU / 192 PIDs · Frontend: 192M / 0.5 vCPU / 64 PIDs)"
  echo "    3) Alto tráfico        (Backend: 1G   / 2.0 vCPU / 256 PIDs · Frontend: 256M / 0.75 vCPU / 96 PIDs)"
  echo "    4) Personalizado"

  local opt="" be_mem="" be_cpu="" be_pids="" fe_mem="" fe_cpu="" fe_pids=""
  read -r -p "  Selecciona perfil [1-4]: " opt
  case "$opt" in
    1) be_mem="512M"; be_cpu="1.0"; be_pids="128"; fe_mem="128M"; fe_cpu="0.5"; fe_pids="64" ;;
    2) be_mem="768M"; be_cpu="1.5"; be_pids="192"; fe_mem="192M"; fe_cpu="0.5"; fe_pids="64" ;;
    3) be_mem="1G";   be_cpu="2.0"; be_pids="256"; fe_mem="256M"; fe_cpu="0.75"; fe_pids="96" ;;
    4)
      read -r -p "  BACKEND_MEMORY_LIMIT [${cur_be_mem}]: " be_mem; be_mem="${be_mem:-$cur_be_mem}"
      read -r -p "  BACKEND_CPU_LIMIT    [${cur_be_cpu}]: " be_cpu; be_cpu="${be_cpu:-$cur_be_cpu}"
      read -r -p "  BACKEND_PIDS_LIMIT   [${cur_be_pids}]: " be_pids; be_pids="${be_pids:-$cur_be_pids}"
      read -r -p "  FRONTEND_MEMORY_LIMIT[${cur_fe_mem}]: " fe_mem; fe_mem="${fe_mem:-$cur_fe_mem}"
      read -r -p "  FRONTEND_CPU_LIMIT   [${cur_fe_cpu}]: " fe_cpu; fe_cpu="${fe_cpu:-$cur_fe_cpu}"
      read -r -p "  FRONTEND_PIDS_LIMIT  [${cur_fe_pids}]: " fe_pids; fe_pids="${fe_pids:-$cur_fe_pids}"
      ;;
    *) echo "Operación cancelada."; return ;;
  esac

  echo ""
  echo "  Nuevos límites propuestos:"
  echo "    Backend  : RAM=${be_mem}  CPU=${be_cpu}  PIDs=${be_pids}"
  echo "    Frontend : RAM=${fe_mem}  CPU=${fe_cpu}  PIDs=${fe_pids}"
  if confirm_action "¿Guardar en .env y aplicar con 'docker compose up -d' (sin perder datos)?"; then
    env_set "BACKEND_MEMORY_LIMIT" "$be_mem" || return
    env_set "BACKEND_CPU_LIMIT" "$be_cpu" || return
    env_set "BACKEND_PIDS_LIMIT" "$be_pids" || return
    env_set "FRONTEND_MEMORY_LIMIT" "$fe_mem" || return
    env_set "FRONTEND_CPU_LIMIT" "$fe_cpu" || return
    env_set "FRONTEND_PIDS_LIMIT" "$fe_pids" || return
    docker compose up -d || { echo "${C_RED}[ERROR] Falló docker compose up -d.${C_RESET}"; return; }
    sleep 3
    docker compose ps
    echo "${C_GREEN}[OK] Límites de hardware actualizados y aplicados.${C_RESET}"
  fi
}

# Bucle principal del menú
while true; do
  print_header
  print_menu
  read -r -p "${C_BOLD}Elige una opción [0-17]: ${C_RESET}" choice
  echo ""
  case "${choice:-}" in
    1)  action_deploy_full; pause_menu ;;
    2)  action_update_full; pause_menu ;;
    3)  action_update_service "backend"; pause_menu ;;
    4)  action_update_service "frontend"; pause_menu ;;
    5)  action_rebuild_both; pause_menu ;;
    6)  action_start_restart; pause_menu ;;
    7)  action_stop_safe; pause_menu ;;
    8)  action_status_monitor; pause_menu ;;
    9)  action_logs; pause_menu ;;
    10) action_toggle_debug; pause_menu ;;
    11) action_fonts_and_templates; pause_menu ;;
    12) action_grant_role; pause_menu ;;
    13) action_backup_now; pause_menu ;;
    14) action_verify_backup; pause_menu ;;
    15) action_apply_migrations; pause_menu ;;
    16) action_rollback; pause_menu ;;
    17) action_scale_resources; pause_menu ;;
    0|q|Q)
      echo "Saliendo del panel de control TecNM SSPP."
      exit 0
      ;;
    *)
      echo "${C_YELLOW}Opción no válida: '${choice}'. Elige un número del 0 al 17.${C_RESET}"
      sleep 1
      ;;
  esac
done
