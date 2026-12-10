# TecNM SSPP — Sistema de Servicio Social y Prácticas Profesionales

Plataforma institucional web para la gestión integral, digitalización, seguimiento normativo (SGC ISO 9001:2015) y acreditación del **Servicio Social** y las **Prácticas Profesionales** (Productividad Laboral) en el **Tecnológico Nacional de México (TecNM) — Campus Monclova (ITSM)**.

---

## 🎯 Propósito y Alcance

**TecNM SSPP** sustituye los flujos manuales dispersos en hojas de cálculo y expedientes físicos, centralizando en una sola plataforma auditable la operación del **Departamento de Gestión Tecnológica y Vinculación (DGTV)**:

- **Servicio Social (SS — 10 hitos / 480 h):** validación de elegibilidad ($\ge 70\%$ de créditos y vigencia IMSS), prellenado oficial de anexos PDF (**XVIII, XX, XXII R1–R3, XXIII, XXIV, XXV y Acta Individual**), emisión atómica de folios y constancia de liberación.
- **Prácticas Profesionales (PP — 5 hitos / 200–480 h):** gestión de empresas, convenios vigentes, supervisores, evaluación laboral (**Anexo XVII**) y acreditación de créditos complementarios.
- **Calidad, Reportes e Integración:** Sábana de Seguimiento (exportable a `.xlsx` / `.csv`), Estadístico y **Reporte 911.10**, control de **Producto No Conforme (PNC)**, **Estudio de Plantillas PDF versionadas**, bitácora inmutable de auditoría (`audit_logs`) y **API REST institucional** (`/api/v1/institutional/*`, OpenAPI/Swagger).

### Roles del Sistema

| Rol | Identificador | Responsabilidades Principales |
| :--- | :--- | :--- |
| **Administrador** | `admin` | Gobierno completo del sistema, gestión de usuarios/roles (incluyendo `department_head`), configuración institucional y **Auditoría de Registros** exclusiva (`/api/audit-logs/records`). |
| **Jefatura de Vinculación** | `department_head` | Gestión operativa integral de SS y PP, catálogos oficiales, periodos académicos, autoridades/logotipos, plantillas PDF, reportes 911, PNC, usuarios operativos y bitácora de eventos. |
| **Encargado de Servicio Social** | `social_service_officer` | Dictamen de solicitudes SS, revisión documental de 10 hitos, reportes bimestrales y plantillas de SS. |
| **Coordinador de Prácticas** | `internship_coordinator` | Gestión de convenios y estancias PP, dictamen de 5 hitos, evaluación Anexo XVII y plantillas de PP. |
| **Estudiante** | `student` | Consulta de elegibilidad y vigencia IMSS, apertura de trámite, descarga de formatos prellenados y carga de evidencias PDF. |
| **Acceso Básico** | `default` | Rol inicial automático al ingresar por primera vez vía SSO hasta ser vinculado o promovido. |

---

## 🏗️ Arquitectura y Funcionamiento del Sistema

### 1. Arquitectura General (Cliente-Servidor Multicapa + Red Docker + PostgreSQL 19)

```mermaid
flowchart TB
    USR["Navegador Institucional (HTTPS :6070)"]
    LC["TecNM_LoginControl (SSO Google / Microsoft)"]
    ZIP["API Externa Códigos Postales (Zippopotam.us)"]
    EXT["Otros Módulos Campus (Servicios Escolares / Titulación / SIE)"]

    subgraph HOST["Servidor Debian 13 (Host)"]
        subgraph NET["Red Interna Docker: tecnm_app_net"]
            FE["tecnm_frontend (Vue 3 SPA + Nginx TLS 1.2/1.3)"]
            BE["tecnm_backend (.NET 10 API + SignalR + Motor PDF)"]
            VOL[("tecnm_storage_data (/app/storage)")]
        end
        PG_M[("PostgreSQL 19 Nativo (Primario OLTP + Triggers Auditoría)")]
        PG_R[("PostgreSQL 19 Réplica Opcional (Hot Standby OLAP)")]
        MON["Perfil monitoring: cAdvisor (:8081) + Prometheus (:9090)"]
    end

    USR -- "HTTPS + WebSocket" --> FE
    FE -- "/api, /auth/remote-login, /api/hubs/sspp" --> BE
    EXT -- "HTTPS + X-Api-Key (/api/v1/institutional)" --> FE
    BE -- "POST /api/modules/exchange & validate-session" --> LC
    BE -- "GET /mx/{cp}" --> ZIP
    BE -- "TecNMDbContext (R/W)" --> PG_M
    BE -- "TecNMReadOnlyDbContext (Fallback automático)" --> PG_R
    PG_M -. "Streaming Replication (WAL)" .-> PG_R
    BE --> VOL
    MON -. "Métricas CPU/RAM/PIDs (127.0.0.1)" .-> NET
```

### 2. Flujo de Autenticación Federada (`TecNM_LoginControl` SSO)

```mermaid
sequenceDiagram
    autonumber
    actor U as Usuario Institucional
    participant LC as TecNM_LoginControl
    participant FE as Nginx (:6070)
    participant BE as TecNM.Api (/auth/remote-login)
    participant DB as PostgreSQL 19

    U->>LC: Inicia sesión institucional y elige módulo SSPP
    LC-->>U: Redirige a /auth/remote-login?ticket=<hex64>
    U->>FE: GET /auth/remote-login?ticket=...
    FE->>BE: Proxy interno
    BE-->>U: Cookie HttpOnly module_state + redirección a /authorize?ticket&moduleId&state
    LC-->>U: Redirige a /auth/remote-login?code=<hex64>&state=<hex64>
    U->>FE: GET /auth/remote-login?code=...&state=...
    FE->>BE: Proxy interno (valida state == cookie module_state)
    BE->>LC: POST /api/modules/exchange (X-Module-Id, X-Api-Key, code)
    LC-->>BE: Identidad verificada (correo, nombre, matrícula)
    BE->>DB: Aprovisiona usuario local y consulta roles activos
    BE-->>U: Cookie JWT HttpOnly + Secure (auth_token) y redirección a /
```

### 3. Ciclo Operativo de Expedientes y Notificaciones en Tiempo Real (SignalR)

```mermaid
flowchart LR
    A["Estudiante registra trámite SS / PP"] --> B["Descarga anexos PDF prellenados (versión fija al expediente)"]
    B --> C["Sube evidencia PDF firmada"]
    C --> D["SignalR (/api/hubs/sspp) notifica a bandeja de Vinculación"]
    D --> E{"Revisor dictamina (bloqueo presencia activo)"}
    E -- "Rechazado" --> F["Notificación en vivo al alumno con observación"] --> C
    E -- "Aprobado" --> G{"¿Todos los hitos completos?"}
    G -- "No" --> B
    G -- "Sí" --> H["Folio atómico, Constancia de Liberación, Acta Individual y API 911/Integración"]
```

---

## 🗄️ Modelo de Base de Datos (PostgreSQL 19 — 3FN)

El esquema canónico ([database/design/schema.sql](database/design/schema.sql)) cuenta con **35 tablas** en `snake_case`, auditoría transversal (`created_*`, `updated_*`, `deleted_*`), 17 triggers `trg_audit_*` hacia `audit_logs` (*append-only*) y control de migraciones en `schema_migrations`.

### Diagrama ER 1 — Núcleo de Seguridad, Catálogos, Padrón y Vinculación

```mermaid
erDiagram
    roles ||--o{ user_roles : "asigna"
    users ||--o{ user_roles : "posee"
    users ||--o| students : "vincula_cuenta"
    careers ||--o{ students : "pertenece"
    student_import_batches ||--o{ students : "importa"
    academic_periods ||--o{ student_import_batches : "periodo_carga"
    companies ||--o{ company_supervisors : "tiene"
    companies ||--o{ agreements : "suscribe"

    roles {
        bigint id PK
        varchar name UK
    }
    users {
        bigint id PK
        varchar username UK
        varchar email UK
        varchar full_name
        boolean is_active
    }
    careers {
        bigint id PK
        varchar code UK
        varchar name
        int total_credits
    }
    academic_periods {
        bigint id PK
        varchar code UK
        varchar name
        varchar school_year
        date start_date
        date end_date
        boolean is_active
    }
    students {
        bigint id PK
        varchar control_number UK
        varchar curp UK
        bigint career_id FK
        bigint user_id FK
        int current_semester
        numeric credits_percentage
    }
    companies {
        bigint id PK
        varchar name
        varchar rfc
        varchar sector
        varchar postal_code
    }
    agreements {
        bigint id PK
        bigint company_id FK
        varchar agreement_number UK
        date signed_date
        date expiration_date
    }
```

### Diagrama ER 2 — Trámites (SS / PP), Expediente Documental, Plantillas PDF y Calidad

```mermaid
erDiagram
    students ||--o{ social_services : "realiza"
    academic_periods ||--o{ social_services : "ciclo"
    social_service_programs ||--o{ social_services : "programa"
    companies ||--o{ social_services : "dependencia"
    activity_types ||--o{ social_services : "actividad"

    social_services ||--o| social_service_applications : "anexo_XVIII"
    social_services ||--o| social_service_commitments : "anexo_XX"
    social_services ||--o{ social_service_bi_monthly_reports : "anexo_XXII_R1_R3"
    social_services ||--o{ social_service_evaluations : "anexos_XXIII_XXIV"
    social_services ||--o| social_service_activity_assessments : "anexo_XXV"
    social_services ||--o{ social_service_follow_up_reviews : "seguimiento"

    students ||--o{ internships : "realiza"
    academic_periods ||--o{ internships : "ciclo"
    companies ||--o{ internships : "empresa"
    agreements ||--o{ internships : "convenio"
    internships ||--o| internship_evaluations : "anexo_XVII"

    document_templates ||--o{ document_template_versions : "versiones"
    document_template_versions ||--o{ document_template_assignments : "fija_en_tramite"
    document_template_versions ||--o{ document_template_activations : "historial_activacion"
    document_template_versions ||--o{ document_template_logos : "zonas_logo"
    document_logos ||--o{ document_template_logos : "imagen_png"

    social_services ||--o{ document_template_assignments : "pin_ss"
    internships ||--o{ document_template_assignments : "pin_pp"

    social_services {
        bigint id PK
        bigint student_id FK
        bigint period_id FK
        varchar status
        int accumulated_hours
        varchar release_certificate_folio
    }
    internships {
        bigint id PK
        bigint student_id FK
        bigint period_id FK
        bigint agreement_id FK
        varchar status
        int agreed_hours
    }
    document_templates {
        varchar key PK
        varchar area
        varchar mode
        bigint active_version_id FK
    }
    document_template_versions {
        bigint id PK
        varchar template_key FK
        varchar sha256
        jsonb layout
        timestamptz published_at
    }
```

> **Tablas transversales adicionales:** `expedient_documents`, `tramite_status_logs`, `non_conformances`, `institutional_authorities`, `document_series`, `distributed_transaction_logs`, `audit_logs` y `schema_migrations`. Detalle completo en [database/design/README.md](database/design/README.md).

---

## 🚀 Guía para Levantar el Sistema

### Opción A — Servidor Debian 13 (Producción Institucional o Servidor Personal de Pruebas)

> Requisitos: Debian 13 con Docker Engine + Compose v2 y PostgreSQL 19 nativo (guía detallada en [docs/operations/DEPLOY_DEBIAN13.md](docs/operations/DEPLOY_DEBIAN13.md)).

1. **Clonar el repositorio y ejecutar el orquestador:**
   ```bash
   git clone https://github.com/RubenTecNM/TecNM_SocialService.git
   cd TecNM_SocialService

   # En servidor personal de pruebas (genera TLS autofirmado automático):
   bash scripts/deploy-server.sh deploy --profile personal --db-mode host

   # En servidor institucional (usa certs propios o pregunta antes de generar autofirmados):
   bash scripts/deploy-server.sh deploy --profile institutional --db-mode host
   ```
   El script valida requisitos, genera `.env` y `Jwt__SecretKey`, prepara TLS, inicializa PostgreSQL 19 con `schema.sql` + `00_production_bootstrap.sql`, compila imágenes, verifica fuentes PDF (`--check-fonts`), importa plantillas oficiales y valida `/health` y `/api/health`.

2. **Promover al primer Administrador (`admin`):**
   Ingresa una primera vez vía `TecNM_LoginControl` (quedará en rol `default`) y luego ejecuta:
   ```bash
   bash scripts/db/grant-role.sh --email tu.correo@monclova.tecnm.mx --role admin
   ```
3. **Configurar primer periodo académico:** dentro de la app ve a **Catálogos Oficiales → Periodos Académicos** (`/catalogs/academic-periods`), crea el periodo vigente y márcalo como activo.

4. **Actualizaciones futuras sin perder datos:**
   ```bash
   bash scripts/deploy-server.sh update --profile institutional --db-mode host --non-interactive
   ```

### Opción B — Desarrollo Local (Windows / Linux)

> Requisitos: .NET 10 SDK, Node.js 22+, **`pnpm`** (estrictamente `pnpm`, nunca `npm`/`yarn`) y Docker Desktop (o PostgreSQL 19 local).

```bash
# 1. Preparar variables de entorno y certificados TLS locales
cp .env.example .env
# (Completa POSTGRES_PASSWORD y Jwt__SecretKey en .env)
bash scripts/generate-dev-certs.sh   # o pwsh scripts/generate-dev-certs.ps1 en Windows

# 2. Levantar PostgreSQL 19 local en Docker (con seeds de desarrollo)
docker compose -f docker-compose.yml -f docker-compose.local-db.yml -f docker-compose.dev.yml up -d db

# 3. Ejecutar Backend (.NET 10)
dotnet run --project backend/TecNM.Api.csproj

# 4. Ejecutar Frontend (Vue 3 + Vite con pnpm)
pnpm --prefix frontend install
pnpm --prefix frontend run dev
```

*(Para levantar el stack completo contenerizado con monitoreo opcional: `docker compose --profile monitoring up -d`.)*

---

## 🧰 Scripts Útiles

| Script | Entorno | Propósito |
| :--- | :---: | :--- |
| [scripts/sspp-ctl.sh](scripts/sspp-ctl.sh) | Linux | **Panel interactivo en terminal/SSH:** menú para desplegar, actualizar (todo, solo backend o solo frontend), detener, ver logs, alternar debug `APP_DEBUG_ERRORS`, asignar roles, respaldar y hacer rollback. |
| [scripts/deploy-server.sh](scripts/deploy-server.sh) | Linux | Orquestador integral: `deploy`, `update`, `rollback --ref <ref>` y `status` (`--profile personal\|institutional`, `--db-mode host\|docker`, `--dry-run`, `--non-interactive`, `--allow-self-signed`). |
| [scripts/db/init-host-db.sh](scripts/db/init-host-db.sh) / [.ps1](scripts/db/init-host-db.ps1) | Linux / Win | Inicialización segura con guardia anti-destrucción sobre PostgreSQL 19 nativo y aplicación de migraciones incrementales (`--apply-migrations`). |
| [scripts/db/grant-role.sh](scripts/db/grant-role.sh) / [.ps1](scripts/db/grant-role.ps1) | Linux / Win | Asignación y revocación auditada de roles (ej. promover al primer `admin` tras SSO). |
| [scripts/backup/backup-db.sh](scripts/backup/backup-db.sh) / [.ps1](scripts/backup/backup-db.ps1) | Linux / Win | Respaldo lógico verificado (`pg_dump -Fc -Z 6` + `.sha256`) + volumen documental `tecnm_storage_data` + retención automática. |
| [scripts/backup/restore-db.sh](scripts/backup/restore-db.sh) / [.ps1](scripts/backup/restore-db.ps1) | Linux / Win | Restauración aislada a `POSTGRES_DB` (con `--dry-run` y `--confirm-destructive`) sin detener el PostgreSQL 19 compartido. |
| [scripts/backup/verify-backup.sh](scripts/backup/verify-backup.sh) / [.ps1](scripts/backup/verify-backup.ps1) | Linux / Win | Simulacro mensual automatizado restaurando el respaldo en un contenedor efímero `postgres:19-alpine`. |
| [scripts/monitor-containers.sh](scripts/monitor-containers.sh) / [.ps1](scripts/monitor-containers.ps1) | Linux / Win | Inspección rápida de salud, CPU, RAM y PIDs de los contenedores activos. |
| [scripts/replication/setup-primary-replication.sh](scripts/replication/setup-primary-replication.sh) / [.ps1](scripts/replication/setup-primary-replication.ps1) | Linux / Win | Aprovisionamiento de replicación física Maestro-Esclavo en PostgreSQL 19. |
| [scripts/generate-dev-certs.sh](scripts/generate-dev-certs.sh) / [.ps1](scripts/generate-dev-certs.ps1) | Linux / Win | Generación de certificados TLS autofirmados con SAN para IP/dominio en pruebas. |
| [backend.Tests/run-isolated.ps1](backend.Tests/run-isolated.ps1) | Win / Linux | Suite de pruebas automatizadas contra un contenedor temporal aislado `postgres:19-alpine`. |

---

## 📚 Documentación Académica por Materia

Toda la evidencia técnica y arquitectónica por asignatura del plan de estudios se encuentra documentada en `docs/academic/`:

| Clave | Materia | Documento |
| :---: | :--- | :--- |
| **IFE-1014** | Fundamentos de Gestión de Servicios de TI | [IFE-1014_Gestion_Servicios_TI.md](docs/academic/IFE-1014_Gestion_Servicios_TI.md) |
| **IFF-1026** | Tópicos de Base de Datos | [IFF-1026_Topicos_Base_de_Datos.md](docs/academic/IFF-1026_Topicos_Base_de_Datos.md) |
| **IFF-1019** | Programación en Ambiente Cliente-Servidor | [IFF-1019_Programacion_Cliente_Servidor.md](docs/academic/IFF-1019_Programacion_Cliente_Servidor.md) |
| **IFH-1002** | Administración de Servidores | [IFH-1002_Administracion_de_Servidores.md](docs/academic/IFH-1002_Administracion_de_Servidores.md) |

---

## 🛠️ Stack Tecnológico

- **Backend:** .NET 10 / C# 13, ASP.NET Core Web API, Entity Framework Core 10 (`Npgsql`), SignalR, PdfSharp + fuentes SIL OFL, OpenAPI 3.1 / Swagger.
- **Frontend:** Vue 3 (`<script setup lang="ts">`), TypeScript estricto, Vite 7, Vue Router 4, Axios, Chart.js, ExcelJS / SheetJS, PDF.js, pnpm.
- **Base de Datos:** PostgreSQL 19 nativo (con réplica *Hot Standby* opcional y 17 triggers de auditoría `audit_logs`).
- **Infraestructura y Observabilidad:** Docker Multi-Stage, Docker Compose v2, Nginx Alpine (TLS 1.2/1.3 + Proxy Inverso + WebSockets), cAdvisor y Prometheus.

---

## 🏛️ Enlaces a Documentación Técnica y Operativa

- [Estándar de Autenticación y Sesiones (AUTH.md)](docs/architecture/AUTH.md) · [Contrato Auth SSO](docs/specs/auth.spec.md)
- [Arquitectura Backend (.NET 10)](docs/architecture/BACKEND_ARCHITECTURE.md) · [Arquitectura Frontend (Vue 3 + TS)](docs/architecture/FRONTEND_ARCHITECTURE.md)
- [Guía de Despliegue en Debian 13](docs/operations/DEPLOY_DEBIAN13.md) · [Plan de Recuperación ante Desastres (DR)](docs/operations/DISASTER_RECOVERY.md)
- [API de Integración Institucional (OpenAPI)](docs/specs/integration-api.spec.md) · [Identificadores Institucionales](docs/specs/institutional-identifiers.spec.md)
- [Resiliencia de BD y Auditoría](docs/specs/database-resilience-audit.spec.md) · [Seguridad, Recursos y Monitoreo](docs/specs/deployment-security-resources.spec.md)
- [Especificación SignalR en Tiempo Real](docs/specs/realtime.spec.md) · [Gestión de Plantillas PDF](docs/specs/document-templates.spec.md)

---

## 👥 Equipo de Desarrollo

Proyecto desarrollado para el **Instituto Tecnológico Superior de Monclova (TecNM Campus Monclova)** por:

| Desarrollador | GitHub |
| :--- | :--- |
| **Héctor Gabriel Torres Arzola** | [@Gabiel89zz](https://github.com/Gabiel89zz) |
| **Edwin Medrano Montemayor** | [@EdwinMonte](https://github.com/EdwinMonte) |


