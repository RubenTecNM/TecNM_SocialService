#!/usr/bin/env bash
set -euo pipefail

# ==============================================================================
# TecNM SSPP — Respaldo Automatizado (PostgreSQL 19 Nativo + storage_data)
#
# Modo por defecto: logical (pg_dump -Fc -Z 6), seguro para servidor
# institucional compartido (respalda exclusivamente POSTGRES_DB sin requerir
# privilegios REPLICATION ni afectar otras bases).
# ==============================================================================

MODE="logical"
BACKUP_DIR=""
ENV_FILE=".env"
STORAGE_VOLUME="tecnm_storage_data"
INCLUDE_STORAGE="1"
RETENTION_DAYS=""

while [[ $# -gt 0 ]]; do
  case "$1" in
    --mode) MODE="$2"; shift 2 ;;
    --backup-dir) BACKUP_DIR="$2"; shift 2 ;;
    --env-file) ENV_FILE="$2"; shift 2 ;;
    --no-storage) INCLUDE_STORAGE="0"; shift 1 ;;
    --retention-days) RETENTION_DAYS="$2"; shift 2 ;;
    -h|--help)
      echo "Uso: $0 [--mode logical|full|incremental] [--backup-dir ./backups] [--env-file .env] [--no-storage] [--retention-days 28]"
      exit 0
      ;;
    *) echo "Argumento desconocido: $1" >&2; exit 2 ;;
  esac
done

if [[ -f "$ENV_FILE" ]]; then
  set -a
  # shellcheck disable=SC1090
  source "$ENV_FILE"
  set +a
fi

BACKUP_DIR="${BACKUP_DIR:-${BACKUP_DIR_DEFAULT:-./backups}}"
RETENTION_DAYS="${RETENTION_DAYS:-${BACKUP_RETENTION_DAYS:-28}}"
BACKEND_APP_UID="${BACKEND_APP_UID:-1654}"
mkdir -p "$BACKUP_DIR/physical" "$BACKUP_DIR/logical" "$BACKUP_DIR/storage"
ABS_BACKUP_DIR="$(cd "$BACKUP_DIR" && pwd)"
PHYSICAL_ROOT="$ABS_BACKUP_DIR/physical"
LOGICAL_ROOT="$ABS_BACKUP_DIR/logical"
STORAGE_ROOT="$ABS_BACKUP_DIR/storage"
TS="$(date -u +"%Y%m%d_%H%M%S")"
ISO_START="$(date -u +"%Y-%m-%dT%H:%M:%SZ")"
STORAGE_LEAF=""

ensure_backup_permissions() {
  if command -v docker >/dev/null 2>&1; then
    docker run --rm -v "${ABS_BACKUP_DIR}:/backups" alpine:3.21 \
      sh -c "chgrp -R ${BACKEND_APP_UID} /backups && chmod -R g+rwX /backups && find /backups -type d -exec chmod g+s {} +" \
      >/dev/null 2>&1 || true
  else
    chgrp -R "${BACKEND_APP_UID}" "${ABS_BACKUP_DIR}" 2>/dev/null || true
    chmod -R g+rwX "${ABS_BACKUP_DIR}" 2>/dev/null || true
    find "${ABS_BACKUP_DIR}" -type d -exec chmod g+s {} + 2>/dev/null || true
  fi
}

PG_HOST="${POSTGRES_HOST_CLI:-${POSTGRES_HOST:-127.0.0.1}}"
[[ "$PG_HOST" == "host.docker.internal" ]] && PG_HOST="127.0.0.1"
PG_PORT="${POSTGRES_PORT:-5432}"
PG_SSL_MODE="$(echo "${POSTGRES_SSL_MODE:-prefer}" | tr '[:upper:]' '[:lower:]')"
[[ "$PG_SSL_MODE" == "verifyfull" ]] && PG_SSL_MODE="verify-full"

resolve_pg_bin() {
  local tool="$1"
  local found
  found="$(command -v "$tool" || true)"
  if [[ -z "$found" && -x "/usr/lib/postgresql/19/bin/${tool}" ]]; then
    found="/usr/lib/postgresql/19/bin/${tool}"
  fi
  if [[ -z "$found" ]]; then
    echo "[ERROR] No se encontró '${tool}' (PostgreSQL 19) en el host." >&2
    exit 1
  fi
  echo "$found"
}

backup_storage() {
  local kind="$1"
  [[ "$INCLUDE_STORAGE" == "1" ]] || return 0
  if ! command -v docker >/dev/null 2>&1; then
    echo "[WARN] Docker no disponible; omitiendo respaldo de volumen ${STORAGE_VOLUME}." >&2
    return 0
  fi
  if [[ "$kind" == "incremental" && ! -f "$STORAGE_ROOT/.last_storage_sync" ]]; then
    kind="full"
  fi
  local archive="storage_${kind}_${TS}.tar.gz"
  if [[ "$kind" == "full" ]]; then
    docker run --rm -v "${STORAGE_VOLUME}:/source:ro" -v "${STORAGE_ROOT}:/out" alpine:3.21 \
      sh -c "tar -czf /out/${archive} -C /source . && sha256sum /out/${archive} > /out/${archive}.sha256 && touch /out/.last_storage_sync"
    STORAGE_LEAF="$archive"
  else
    local out
    out=$(docker run --rm -v "${STORAGE_VOLUME}:/source:ro" -v "${STORAGE_ROOT}:/out" alpine:3.21 \
      sh -c "set -eu; cd /source; LIST=\$(mktemp); find . -type f -newer /out/.last_storage_sync > \"\$LIST\"; if [ -s \"\$LIST\" ]; then tar -czf /out/${archive} -T \"\$LIST\" && sha256sum /out/${archive} > /out/${archive}.sha256 && echo CHANGED; else echo NO_CHANGES; fi; rm -f \"\$LIST\"; touch /out/.last_storage_sync")
    [[ "$out" == "CHANGED" ]] && STORAGE_LEAF="$archive" || STORAGE_LEAF=""
  fi
}

if [[ "$MODE" == "logical" ]]; then
  : "${POSTGRES_DB:?Defina POSTGRES_DB}"
  : "${POSTGRES_USER:?Defina POSTGRES_USER}"
  : "${POSTGRES_PASSWORD:?Defina POSTGRES_PASSWORD}"
  PG_DUMP_BIN="$(resolve_pg_bin pg_dump)"
  PG_RESTORE_BIN="$(resolve_pg_bin pg_restore)"

  DUMP_NAME="${POSTGRES_DB}_${TS}.dump"
  export PGPASSWORD="$POSTGRES_PASSWORD"
  export PGSSLMODE="$PG_SSL_MODE"
  trap 'unset PGPASSWORD' EXIT

  "$PG_DUMP_BIN" -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc -Z 6 \
    > "${LOGICAL_ROOT}/${DUMP_NAME}"
  "$PG_RESTORE_BIN" --list "${LOGICAL_ROOT}/${DUMP_NAME}" >/dev/null
  (cd "$LOGICAL_ROOT" && sha256sum "$DUMP_NAME" > "${DUMP_NAME}.sha256")
  backup_storage "full"
  find "$LOGICAL_ROOT" -type f -mtime +"$RETENTION_DAYS" -delete 2>/dev/null || true
  ensure_backup_permissions
  echo "OK: Respaldo lógico PG 19 verificado en ${LOGICAL_ROOT}/${DUMP_NAME}"
else
  # Modo físico opcional (solo servidor dedicado con usuario REPLICATION)
  : "${POSTGRES_REPLICATION_USER:?Defina POSTGRES_REPLICATION_USER para modo físico}"
  : "${POSTGRES_REPLICATION_PASSWORD:?Defina POSTGRES_REPLICATION_PASSWORD para modo físico}"
  PG_BASEBACKUP_BIN="$(resolve_pg_bin pg_basebackup)"
  PG_VERIFYBACKUP_BIN="$(resolve_pg_bin pg_verifybackup)"

  EFFECTIVE_MODE="$MODE"
  PARENT_NAME=""
  if [[ "$EFFECTIVE_MODE" == "incremental" ]]; then
    LATEST=$(ls -1d "$PHYSICAL_ROOT"/* 2>/dev/null | sort -r | while read -r d; do
      if [[ -f "$d/backup_manifest" ]]; then basename "$d"; break; fi
    done)
    if [[ -z "$LATEST" ]]; then
      echo "[backup-db] Sin base física previa; escalando a full."
      EFFECTIVE_MODE="full"
    else
      PARENT_NAME="$LATEST"
    fi
  fi

  PREFIX="full"
  [[ "$EFFECTIVE_MODE" == "incremental" ]] && PREFIX="inc"
  BKP_NAME="${PREFIX}_${TS}"

  export PGPASSWORD="$POSTGRES_REPLICATION_PASSWORD"
  export PGSSLMODE="$PG_SSL_MODE"
  trap 'unset PGPASSWORD' EXIT

  if [[ "$EFFECTIVE_MODE" == "full" ]]; then
    "$PG_BASEBACKUP_BIN" -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_REPLICATION_USER" \
      -D "${PHYSICAL_ROOT}/${BKP_NAME}" -Fp -X stream --checkpoint=fast --manifest-checksums=SHA256
  else
    "$PG_BASEBACKUP_BIN" -h "$PG_HOST" -p "$PG_PORT" -U "$POSTGRES_REPLICATION_USER" \
      -D "${PHYSICAL_ROOT}/${BKP_NAME}" --incremental="${PHYSICAL_ROOT}/${PARENT_NAME}/backup_manifest" \
      -Fp -X stream --checkpoint=fast --manifest-checksums=SHA256
  fi
  "$PG_VERIFYBACKUP_BIN" "${PHYSICAL_ROOT}/${BKP_NAME}"

  backup_storage "$EFFECTIVE_MODE"
  ISO_END="$(date -u +"%Y-%m-%dT%H:%M:%SZ")"
  cat > "${PHYSICAL_ROOT}/${BKP_NAME}/metadata.json" <<EOF
{
  "name": "${BKP_NAME}",
  "mode": "${EFFECTIVE_MODE}",
  "parent": $([[ -n "$PARENT_NAME" ]] && printf '"%s"' "$PARENT_NAME" || printf 'null'),
  "createdAtUtc": "${ISO_START}",
  "completedAtUtc": "${ISO_END}",
  "storageBackup": $([[ -n "$STORAGE_LEAF" ]] && printf '"%s"' "$STORAGE_LEAF" || printf 'null'),
  "verified": true
}
EOF
  echo "OK: Respaldo físico PG 19 (${EFFECTIVE_MODE}) verificado en ${PHYSICAL_ROOT}/${BKP_NAME}"
fi
