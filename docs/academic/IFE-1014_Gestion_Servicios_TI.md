# Documentación Académica — Fundamentos de Gestión de Servicios de TI (`IFE-1014`)

> **Proyecto:** TecNM SSPP — Servicio Institucional de Gestión de Servicio Social y Prácticas Profesionales  
> **Institución:** Tecnológico Nacional de México — Campus Monclova (ITSM)  
> **Autores:** Héctor Gabriel Torres Arzola ([@Gabiel89zz](https://github.com/Gabiel89zz)) · Edwin Medrano Montemayor ([@EdwinMonte](https://github.com/EdwinMonte))  
> **Marco de referencia:** ITIL v4 · ISO/IEC 20000 · SGC ISO 9001:2015

---

## 1. Modelado del Proyecto como Servicio de TI Institucional

**TecNM SSPP** no se concibe como un software aislado, sino como un **Servicio de TI institucional de misión operativa** adscrito al **Departamento de Gestión Tecnológica y Vinculación (DGTV)** del TecNM Campus Monclova. Su propósito es co-crear valor medible habilitando el cumplimiento normativo de Servicio Social (480 horas) y Prácticas Profesionales (200–480 horas) de forma digital, auditable y trazable.

### 1.1 Cadena de Valor del Servicio (ITIL v4)

| Dimensión | Definición en TecNM SSPP |
| :--- | :--- |
| **Consumidores del servicio** | Estudiantes elegibles ($\ge 70\%$ de créditos en SS o estancia laboral en PP), Encargado de Servicio Social, Coordinador de Prácticas Profesionales, Jefatura de Vinculación y áreas consumidoras vía API (Servicios Escolares, Titulación, Planeación/Reporte 911). |
| **Utilidad (*Fit for Purpose*)** | Digitalización de expedientes (10 hitos en SS, 5 hitos en PP), validación automática de prerrequisitos (créditos y vigencia IMSS), emisión atómica de folios, prellenado oficial de anexos PDF (Anexos XVII, XVIII, XX, XXII, XXIII, XXIV, XXV y Acta Individual), matriz de seguimiento tipo Excel y reportes estadísticos 911.10. |
| **Garantía (*Fit for Use*)** | Disponibilidad $\ge 99\%$, tiempo de respuesta $\le 2\text{ s}$, cifrado TLS 1.2/1.3, autenticación federada (`TecNM_LoginControl`), bitácora inmutable de auditoría (`audit_logs`), respaldos automatizados verificados y actualizaciones sin pérdida de datos. |
| **Valor Cuantificable Entregado al Campus** | Reducción del tiempo de dictamen y emisión de constancias de días a minutos; eliminación de folios duplicados o perdidos mediante `document_series`; trazabilidad 100 % auditable ante revisiones del SGC ISO 9001:2015 (control de Productos No Conformes — PNC); y generación instantánea de estadísticas 911 y sábana de vinculación sin captura manual en hojas dispersas. |

---

## 2. Catálogo de Servicios y Acuerdos de Nivel de Servicio (SLA)

### 2.1 Catálogo de Servicios Expuestos por TecNM SSPP

| ID | Servicio Operativo | Usuarios Objetivo | Horario de Operación | Dependencias Críticas |
| :--- | :--- | :--- | :--- | :--- |
| **SRV-01** | Portal del Estudiante (consulta de elegibilidad, apertura de SS/PP, descarga de anexos PDF prellenados y carga de evidencias) | `student` | 24×7 (ventana de mantenimiento programada) | `tecnm_frontend`, `tecnm_backend`, PostgreSQL 19, `TecNM_LoginControl` |
| **SRV-02** | Bandeja de Revisión Documental y Dictamen en Tiempo Real (aprobación/rechazo con presencia SignalR) | `social_service_officer`, `internship_coordinator`, `department_head` | Lunes–Viernes 08:00–18:00 (disponible 24×7) | SignalR `/api/hubs/sspp`, almacenamiento `tecnm_storage_data` |
| **SRV-03** | Emisión de Oficios, Folios Consecutivos, Liberación y Gestión de Plantillas PDF | `department_head`, `social_service_officer`, `internship_coordinator` | Lunes–Viernes 08:00–18:00 | Motor PDF + fuentes SIL OFL (`--check-fonts`), `institutional_authorities` |
| **SRV-04** | Inteligencia Operativa, Sábana de Seguimiento, Reporte 911.10 y Gestión de PNC (ISO 9001) | `department_head`, `admin`, personal de Vinculación | 24×7 | `TecNMReadOnlyDbContext` (réplica o primario con fallback) |
| **SRV-05** | API de Integración Institucional (`/api/v1/institutional/*`) | Servicios Escolares, Titulación, SIE | 24×7 | Autenticación `X-Api-Key`, `distributed_transaction_logs` |
| **SRV-06** | Gobierno Administrativo, Usuarios/Roles y Auditoría Inmutable | `admin`, `department_head` | 24×7 | Triggers `trg_audit_*`, `audit_logs` |

### 2.2 Acuerdos de Nivel de Servicio (SLA) y Objetivos de Recuperación

| Métrica Operativa | Compromiso Formal (SLA) | Mecanismo Técnico de Cumplimiento y Medición |
| :--- | :---: | :--- |
| **Disponibilidad mensual** | **$\ge 99.0\%$** *(máx. ~7.2 h de indisponibilidad/mes)* | Contenedores con `restart: unless-stopped`, *healthchecks* automáticos (`/health`, `/api/health`), límites de CPU/RAM para evitar *OOM kills*, y alertas Prometheus (`ContainerDown` a 1 min). |
| **Tiempo de respuesta máximo por transacción** | **$\le 2.0\text{ s}$** *(p95 en operaciones transaccionales)* | Índices en todas las FKs, paginación obligatoria, lecturas analíticas enrutadas a `TecNMReadOnlyDbContext` (con `NoTracking` y réplica opcional) y compresión `gzip` en Nginx. |
| **RTO (*Recovery Time Objective*)** | **$\le 30\text{ minutos}$** | Restauración automatizada e indolora mediante [scripts/backup/restore-db.sh](../../scripts/backup/restore-db.sh) (detiene solo `tecnm_backend`, sin afectar otras BDs del host) y despliegue reproducible con [scripts/deploy-server.sh](../../scripts/deploy-server.sh). |
| **RPO (*Recovery Point Objective*)** | **$\le 24\text{ horas}$** *(diario) / **$\approx 0\text{ min}$** *(pre-cambio)* | Respaldo lógico diario automatizado (`02:00`, `pg_dump -Fc -Z 6` + SHA-256 + `tar.gz` de `tecnm_storage_data`) más respaldo obligatorio automático antes de cada `update` o migración. |
| **Verificación de Respaldos** | **Mensual (Día 1, 03:30)** | Simulacro automatizado con [scripts/backup/verify-backup.sh](../../scripts/backup/verify-backup.sh) restaurando el respaldo en contenedor efímero `postgres:19-alpine`. |

---

## 3. Modelado de Procesos de Negocio (BPM / BPMN)

### 3.1 Proceso Institucional Propuesto: Gestión Integral de Servicio Social (Anexos XVIII–XXV y Liberación)

```mermaid
flowchart TD
    subgraph EST["Carril 1: Estudiante (Portal SSPP)"]
        E0(("Inicio: Solicitud de SS"))
        E1["Ingresar vía SSO TecNM_LoginControl"]
        E2["Consultar elegibilidad y vigencia IMSS"]
        E3["Registrar solicitud de Servicio Social (Anexo XVIII)"]
        E4["Descargar anexos PDF prellenados y cargar evidencias firmadas"]
        E5["Subir Reportes Bimestrales R1, R2, R3 (480h) y Evaluaciones (XXIII-XXV)"]
        E6["Corregir documento observado y volver a cargar"]
        E7(("Fin: Constancia de Liberación y Acta Individual"))
    end

    subgraph VINC["Carril 2: Encargado de Servicio Social (Vinculación)"]
        V1{"¿Cumple >=70% créditos e IMSS vigente?"}
        V2["Recibir alerta en tiempo real (SignalR) y revisar expediente"]
        V3{"¿Documento conforme a norma SGC?"}
        V4["Rechazar con observación y notificar por SignalR"]
        V5["Aprobar documento y actualizar avance de 10 hitos"]
        V6{"¿Completó 480h y 10 hitos aprobados?"}
        V7["Registrar Producto No Conforme (PNC) si hay incumplimiento"]
    end

    subgraph JEF["Carril 3: Jefatura de Vinculación / Servicios Escolares"]
        J1["Emitir folio consecutivo atómico y Constancia de Liberación"]
        J2["Generar Acta Individual de Servicio Social"]
        J3["Exponer estatus de acreditación vía API /api/v1/institutional"]
    end

    E0 --> E1 --> E2 --> V1
    V1 -- "No" --> E2
    V1 -- "Sí" --> E3 --> E4 --> V2
    V2 --> V3
    V3 -- "No" --> V4 --> E6 --> V2
    V3 -- "Incumplimiento grave" --> V7
    V3 -- "Sí" --> V5 --> V6
    V6 -- "No (faltan bimestres)" --> E5 --> V2
    V6 -- "Sí" --> J1 --> J2 --> J3 --> E7
```

### 3.2 Proceso Institucional: Gestión de Prácticas Profesionales (Anexo XVII)

```mermaid
flowchart LR
    subgraph EST_PP["Estudiante"]
        P0(("Inicio")) --> P1["Registrar solicitud PP (200-480h) y convenio vigente"]
        P1 --> P2["Cargar Carta de Presentación, Aceptación, Evaluación (Anexo XVII) y Terminación"]
        P5(("Fin: Acreditación 2 créditos"))
    end

    subgraph COORD_PP["Coordinador de Prácticas Prof."]
        P3{"¿5 hitos aprobados (CP, CA, EV, CT, CC)?"}
        P4["Dictaminar documentos y validar evaluación del supervisor"]
    end

    subgraph JEF_PP["Jefatura de Vinculación"]
        P6["Emitir Constancia de Cumplimiento y acreditar Productividad Laboral"]
    end

    P2 --> P4 --> P3
    P3 -- "Faltan o rechazados" --> P2
    P3 -- "Sí" --> P6 --> P5
```

**Valor entregado en cada punto de decisión:**
- **Gateway de Elegibilidad ($\ge 70\%$ + IMSS):** bloquea aperturas improcedentes antes de emitir oficios oficiales.
- **Gateway de Revisión Documental (con bloqueo de presencia SignalR):** evita retrabajo entre dos revisores y notifica al alumno en segundos.
- **Gateway de Liberación (480 h / 10 hitos o 5 hitos PP):** garantiza integridad auditable ante ISO 9001:2015 y habilita consulta inmediata desde Servicios Escolares / Titulación.

---

## 4. Estrategia y Gestión del Servicio

### 4.1 Procedimiento de Gestión de Incidentes y Solicitudes de Servicio

#### Clasificación y Tiempos Objetivo de Atención

| Prioridad | Tipo | Ejemplos en TecNM SSPP | Tiempo de Respuesta | Tiempo de Resolución Objetivo |
| :---: | :--- | :--- | :---: | :---: |
| **P1 — Crítico** | Incidente mayor | Caída total del portal (`frontend`/`backend`), falla de conectividad con PostgreSQL 19 o `TecNM_LoginControl` inaccesible en periodo de inscripciones. | $\le 15\text{ min}$ | $\le 1\text{ hora}$ |
| **P2 — Alto** | Incidente degradado | Error al generar PDFs oficiales, fallo en carga de evidencias o SignalR desconectado masivamente. | $\le 30\text{ min}$ | $\le 4\text{ horas}$ |
| **P3 — Medio** | Incidente menor | Error en un filtro específico de reporte o bloqueo de registro puntual con solución alterna (*workaround*). | $\le 4\text{ horas}$ | $\le 1\text{ día hábil}$ |
| **P4 — Bajo** | Solicitud de servicio | Alta/cambio de rol de personal (`/users`), creación/activación de nuevo periodo académico (`/catalogs/academic-periods`), actualización de autoridad institucional o logotipo oficial. | $\le 1\text{ día hábil}$ | $\le 2\text{ días hábiles}$ |

#### Flujo Operativo de Atención de Incidentes
1. **Detección y Registro:** alerta de monitoreo (`monitoring/alerts.yml` / `scripts/monitor-containers.sh`) o reporte de usuario en DGTV.
2. **Clasificación y Diagnóstico Inicial:** ejecución de `bash scripts/deploy-server.sh status --profile institutional --db-mode host`, revisión de logs (`docker compose logs --tail 100 backend frontend`) y verificación de salud `/api/health` y fuentes (`--check-fonts`).
3. **Contención / Escalamiento:**
   - **Nivel 1 (Jefatura de Vinculación / `department_head`):** solicitudes operativas (roles operativos, periodos académicos, autoridades, catálogos).
   - **Nivel 2 (Administrador de Aplicación SSPP / `admin`):** diagnóstico de contenedores, restauración lógica de `POSTGRES_DB`, rollback de versión, auditoría de registros (`/audit`).
   - **Nivel 3 (Centro de Cómputo / Infraestructura Campus):** servicio nativo `postgresql` 19, certificados TLS oficiales, red/firewall y `TecNM_LoginControl`.
4. **Resolución, Cierre y Post-Mortem:** verificación funcional con el usuario afectado y registro de causa raíz (si impactó el SGC, vinculación con Producto No Conforme).

### 4.2 Plan de Gestión de Cambios sin Interrupción Operativa

Toda actualización de TecNM SSPP en el servidor institucional sigue un procedimiento estandarizado, auditable y reversible apoyado por [scripts/deploy-server.sh](../../scripts/deploy-server.sh):

1. **Solicitud y Especificación (SDD):** todo cambio actualiza primero su especificación canónica en `docs/specs/` y pasa compilación (`dotnet build`, `pnpm --prefix frontend run build`) y pruebas aisladas contra PostgreSQL 19 (`backend.Tests/run-isolated.ps1`).
2. **Evaluación y Simulación Previa (`--dry-run`):**
   ```bash
   bash scripts/deploy-server.sh update --profile institutional --db-mode host --non-interactive --dry-run
   ```
3. **Ventana Controlada de Despliegue:** preferentemente fuera de horario pico (después de las 18:00 o fin de semana; tiempo de recarga de contenedores $< 30\text{ s}$).
4. **Ejecución Automatizada Segura (`update`):**
   - Genera **respaldo lógico previo verificado** (`pg_dump -Fc -Z 6` + SHA-256) antes de tocar cualquier esquema.
   - Sincroniza la rama aprobada (`git pull --ff-only`).
   - Aplica únicamente **migraciones SQL incrementales pendientes** registradas en `schema_migrations` (nunca destruye ni re-ejecuta `schema.sql`).
   - Reconstruye imágenes, ejecuta `--check-fonts` y revalida plantillas PDF de forma idempotente.
   - Reinicia `backend` y `frontend` y valida automáticamente `/api/health` y `/health`.
5. **Plan de Reversión Inmediata (*Rollback*):** si una actualización presenta anomalías en producción, se revierte al commit/tag estable anterior sin pérdida de datos:
   ```bash
   bash scripts/deploy-server.sh rollback --profile institutional --db-mode host --ref <commit_o_tag_estable>
   ```
   *(En caso de requerir reversión de datos por una migración fallida, se aplica [docs/operations/DISASTER_RECOVERY.md](../operations/DISASTER_RECOVERY.md) con el snapshot previo al cambio.)*
