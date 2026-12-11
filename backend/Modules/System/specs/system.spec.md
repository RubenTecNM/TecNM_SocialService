# Spec Local Backend — Módulo `System`

Vertical slice en `backend/Modules/System/` para administración técnica exclusiva de `admin`.

## Componentes

- `SystemOptions.cs`: sección `Backups` (`RootPath`, `PgBinPath`, `RetentionDays`, `TimeoutSeconds`).
- `SystemDTOs.cs`: contratos inmutables alineados con `docs/specs/system-admin.spec.md`.
- `PgToolResolver.cs`: resuelve rutas de `pg_dump` y `pg_restore` (configuración, `PATH`, rutas estándar Linux/Windows).
- `BackupJobCoordinator.cs` (Singleton): controla ejecución única vía `SemaphoreSlim(1, 1)`, ejecuta `pg_dump -Fc -Z 6`, valida con `pg_restore --list`, genera `.sha256`, empaqueta `Storage:RootPath` con `TarWriter` + `GZipStream` y actualiza `system_backup_runs`.
- `BackupCatalogService.cs`: inventario físico + metadatos BD, verificación de integridad, descarga segura, borrado y purga por retención.
- `SystemHealthService.cs`: diagnóstico de PostgreSQL 19, `ReadReplicaHealthGuard`, espacio en disco, integraciones y fuentes PDF.
- `SystemMaintenanceService.cs`: `schema_migrations`, tamaños de tablas, integridad de storage, presencia SignalR y revocación global de sesiones.
- `SystemController.cs`: endpoints delgados bajo `/api/system` con `[Authorize(Roles = AppRoles.Admin)]`.
