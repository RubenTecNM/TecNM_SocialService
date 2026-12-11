# Spec Local Frontend — Módulo `system`

Vertical slice en `frontend/src/modules/system/` para la Consola de Administración del Sistema (`/system`).

## Reglas

- Acceso exclusivo `admin` (`meta: { requiresAuth: true, roles: ['admin'], title: 'Sistema y Respaldos' }`).
- Enlace en `MainLayout` visible únicamente cuando `roles.includes('admin')`.
- Raíz `<UiBasePage :fluid="true">` con reutilización de `UiPageHeader`, `UiCard`, `UiMetric`, `UiBadge`, `UiButton`, `UiDialog`, `UiAlert`, `UiTable`.
- 3 pestañas:
  1. **Respaldos y Retención**: generación bajo demanda, progreso con polling mientras `isRunning`, listado filtrable, verificación, descarga, modal de comando DR, borrado y purga con `dryRun`.
  2. **Salud e Infraestructura**: tarjetas de BD, réplica, almacenamiento/disco, integraciones y runtime.
  3. **Mantenimiento y Diagnóstico**: migraciones, tamaños de tablas, diagnóstico de integridad documental, presencia SignalR y revocación global de sesiones con confirmación.
