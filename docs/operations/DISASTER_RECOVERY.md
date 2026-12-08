# Procedimiento de Respaldo, Restauración y Recuperación ante Desastres (Disaster Recovery)

Runbook operativo para **TecNM SSPP** sobre **PostgreSQL 19 nativo en servidor institucional** + almacenamiento documental `tecnm_storage_data`.

- **Objetivos operativos realistas:** **RTO $\le 2$ horas** (detección, ensayo `--dry-run`, restauración de BD + PDFs y verificación) y **RPO $\le 24$ horas** (respaldo diario a las `02:00` + respaldo obligatorio previo a cada actualización).

---

## 1. Delimitación de Responsabilidades

- **Administrador del servidor institucional:** servicio `postgresql` 19, `postgresql.conf`, `pg_hba.conf`, firewall, replicación física del clúster compartido y respaldo de sistema operativo.
- **Equipo TecNM SSPP:** respaldos lógicos aislados de `POSTGRES_DB` (`pg_dump -Fc -Z 6`), respaldo del volumen `tecnm_storage_data`, restauración aislada sin detener el servicio `postgresql` compartido y simulacros DR periódicos.

---

## 2. Calendario de Respaldos (`scripts/backup/`)

| Frecuencia | Modo | Herramienta | Contenido |
| :--- | :--- | :--- | :--- |
| **Diario (`02:00`)** | `logical` *(default)* | `pg_dump` 19 nativo + `alpine:3.21` | Dump binario comprimido de `POSTGRES_DB` + `pg_restore --list` + `.sha256` + `tar.gz` de `tecnm_storage_data` |
| **Pre-migración** | `logical` | `./scripts/backup/backup-db.sh --mode logical` | Snapshot verificado previo a `--apply-migrations` |
| **Mensual (Día 1, `03:30`)** | `verify` | `./scripts/backup/verify-backup.sh` | Simulacro automatizado restaurando el `.dump` más reciente en contenedor efímero `postgres:19-alpine` y validando conteos de tablas críticas |

Instalación en Linux (`cron`): consultar [scripts/backup/crontab.example](file:///c:/Dev/tecnm-sspp/scripts/backup/crontab.example).

---

## 3. Procedimiento de Restauración Lógica (Aislada a `POSTGRES_DB`)

1. **Ensayar sin modificar datos (`--dry-run`):**
   ```bash
   ./scripts/backup/restore-db.sh --backup-path /var/backups/tecnm-sspp/logical/<archivo>.dump --dry-run
   ```
2. **Ejecutar restauración confirmada (detiene únicamente `tecnm_backend`, sin afectar otras BDs del servidor):**
   ```bash
   ./scripts/backup/restore-db.sh \
     --backup-path /var/backups/tecnm-sspp/logical/<archivo>.dump \
     --storage-backup-path /var/backups/tecnm-sspp/storage/<storage>.tar.gz \
     --confirm-destructive
   ```
3. **Validar salud y conteos:**
   ```bash
   ./scripts/monitor-containers.sh
   curl -kfsS "https://127.0.0.1:${FRONTEND_PORT:-6070}/api/health"
   ```

---

## 4. Migración Segura de Volúmenes Locales (PostgreSQL 18 → PostgreSQL 19)

> [!CAUTION]
> Los volúmenes `PGDATA` de PostgreSQL 18 (`tecnm_pg18_data`) **no** son compatibles directamente con PostgreSQL 19.

1. Con PostgreSQL 18 aún activo, generar respaldo lógico:
   `docker exec -e PGPASSWORD="$POSTGRES_PASSWORD" tecnm_postgres pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc -Z 6 > backup_pg18.dump`
2. Detener el stack anterior **sin `-v`** (`docker compose down`) para conservar `tecnm_pg18_data` como rollback.
3. Levantar PostgreSQL 19 (`docker-compose.local-db.yml`, volumen nuevo `tecnm_pg19_data`) o la BD vacía en el host PG 19.
4. Restaurar con `pg_restore` 19 (`--no-owner --no-privileges`) y validar conteos de tablas antes de retirar el volumen antiguo.
