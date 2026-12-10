# Especificación Frontend: Estudio de Plantillas Documentales

## Propósito

Vista especializada (`/catalogs/document-templates`) para consultar, editar visualmente, previsualizar, sustituir, publicar y restaurar las doce plantillas institucionales PDF de Servicio Social y Prácticas Profesionales (incluidas las Cartas de Presentación `ss-presentation-letter` y `pp-presentation-letter`) consumiendo `/api/template-management`.

## Permisos y Reglas de Negocio

- Acceso restringido a `department_head` (ambas áreas), `social_service_officer` (`social_service`) e `internship_coordinator` (`internship`).
- Toda operación de escritura solicita token antifalsificación (`GET /api/template-management/csrf` → cabecera `X-CSRF-TOKEN`) y envía la revisión optimista (`revision` / `templateRevision` / `draftRevision`).
- Solo puede existir un borrador abierto por plantilla; mientras existan cambios locales sin guardar (`dirty`), se bloquea el cambio accidental de plantilla, sustitución de PDF, previsualización y publicación, ofreciendo deshacer o guardar.
- Para publicar un borrador se exige: todos los campos ubicados, cero cambios locales pendientes, revisión explícita de `Muestra normal` y `Muestra larga`, y captura de `Motivo de publicación` (1–1000 caracteres).

## Arquitectura UI/UX

1. **Encabezado Ejecutivo y KPIs:**
   - Título `Plantillas documentales`, acción de actualización y 4 KPIs interactivos (`Total Formatos`, `Servicio Social`, `Prácticas Prof.`, `En Borrador`).
2. **Navegación Maestro-Detalle:**
   - Selector accesible `Formato institucional` sincronizado con tarjetas de catálogo que muestran clave normativa (Anexo XVII–XXV), área, modalidad (`Prellenado` / `Estático`), versión activa y borrador abierto.
   - Cuando aún no se elige un formato, el panel principal presenta una cuadrícula de acceso directo a todas las plantillas disponibles junto con la guía del flujo editorial.
3. **Estudio Visual del Borrador (`TemplateCanvas` & `TemplateLogoEditor`):**
   - Zona segura de `PDF sustituto` con validación preventiva de formato PDF y límite de `5 MiB`, casilla explícita para conservar zonas de identidad y modales `UiDialog` para confirmar descarte de borrador o restauración de versión histórica.
   - Lienzo PDF con controles de página, zoom (`Alejar`, `100%`, `Acercar`), arrastre/redimensionamiento de cajas, ajuste fino por teclado en puntos PDF y panel lateral `Configuración` / `Logotipos del formato` con vista previa de logotipo e indicador de campos ubicados.
4. **Checklist de Publicación e Historial:**
   - Lista visual de requisitos cumplidos para habilitar `Publicar para nuevas aperturas`.
   - Tabla/lista cronológica de versiones publicadas con previsualización directa, restauración con motivo auditado y bitácora desplegable de eventos de activación.
