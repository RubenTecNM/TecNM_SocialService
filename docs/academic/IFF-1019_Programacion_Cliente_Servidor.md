# Documentación Académica — Programación en Ambiente Cliente-Servidor (`IFF-1019`)

> **Proyecto:** TecNM SSPP — Servicio Institucional de Gestión de Servicio Social y Prácticas Profesionales  
> **Stack:** Vue 3 + TypeScript + Vite (Cliente SPA) · ASP.NET Core .NET 10 + SignalR + EF Core 10 (Servidor API) · PostgreSQL 19  
> **Autores:** Héctor Gabriel Torres Arzola ([@Gabiel89zz](https://github.com/Gabiel89zz)) · Edwin Medrano Montemayor ([@EdwinMonte](https://github.com/EdwinMonte))

---

## 1. Arquitectura de Software Multicapa

TecNM SSPP implementa una **arquitectura cliente-servidor desacoplada y multicapa estricta**, combinada en el backend con organización por **Vertical Slices** (`backend/Modules/*`) para mantener cohesión por dominio sin mezclar responsabilidades entre capas:

```mermaid
flowchart TB
    subgraph L1["Capa 1: Presentación (Cliente Web SPA — Vue 3 + TypeScript)"]
        UI["Vistas y Design System (frontend/src/modules/*/views + shared/components)"]
        API_CLI["Cliente HTTP Axios (withCredentials: true) + Cliente SignalR (useRealtime.ts)"]
    end

    subgraph L2["Capa 2: Transporte y Frontera HTTP (Nginx + ASP.NET Core Controllers / Hubs)"]
        NGINX["Nginx Proxy Inverso HTTPS (TLS 1.2/1.3, /api, /auth/remote-login, WebSocket)"]
        CTRL["Thin Controllers & SsppHub (Validación HTTP, Autorización RBAC/Policies, RFC 7807)"]
    end

    subgraph L3["Capa 3: Lógica de Negocio (Fat Services + Integraciones)"]
        SVC["Servicios de Dominio (AuthService, SocialServiceService, InternshipsService, TemplateManagement, ReportsService, IntegrationService)"]
        EXT["Clientes Externos (ILoginControlClient, PostalCodeLookupService) + RealtimeNotifier"]
    end

    subgraph L4["Capa 4: Persistencia y Almacenamiento"]
        EF_RW["TecNMDbContext (Escritura + AuditSessionInterceptor)"]
        EF_RO["TecNMReadOnlyDbContext (Lectura NoTracking + ReadReplicaHealthGuard)"]
        PG[("PostgreSQL 19")]
        FS[("Volumen Storage PDF (/app/storage)")]
    end

    UI --> API_CLI --> NGINX --> CTRL --> SVC
    SVC --> EXT
    SVC --> EF_RW --> PG
    SVC --> EF_RO --> PG
    SVC --> FS
```

### Separación Estricta de Responsabilidades
- **Presentación (`frontend/src/`):** interfaz reactiva SPA sin acceso directo a base de datos ni lógica de autorización confiable; toda regla de negocio se valida en el servidor. Comunicación centralizada vía `frontend/src/shared/api/http.ts` (`withCredentials: true`, interceptores de sesión `401`, parseo RFC 7807 en `problemDetails.ts`).
- **Controladores y Hubs (*Thin Controllers*):** únicamente mapean rutas, parámetros, políticas `[Authorize(Roles = ...)]` y códigos HTTP (`200`, `201`, `204`, `400`, `401`, `403`, `404`, `409`, `422`), delegando toda la lógica a los servicios.
- **Lógica de Negocio (*Fat Services*):** encapsulan reglas del TecNM (avance $\ge 70\%$, vigencia IMSS, 480 h, generación atómica de folios, versionado de plantillas PDF, emisión de eventos SignalR post-commit).
- **Persistencia (`backend/Data/` + `backend/Core/Entities/`):** mapeo Fluent API / entidades EF Core 10, transacciones explícitas, filtros globales de borrado lógico (`deleted_at IS NULL`) e interceptores de auditoría.

---

## 2. Consumo de Identidad Federada (`TecNM_LoginControl`)

El sistema delega la autenticación institucional (Google Workspace / Microsoft Entra ID del campus) al repositorio central **TecNM_LoginControl**, sin almacenar contraseñas institucionales en SSPP. El contrato completo se rige por [docs/specs/auth.spec.md](../specs/auth.spec.md) y [docs/architecture/AUTH.md](../architecture/AUTH.md).

```mermaid
sequenceDiagram
    autonumber
    actor U as Usuario Institucional
    participant LC as TecNM_LoginControl (Portal + API)
    participant N as Nginx (HTTPS :6070)
    participant B as TecNM.Api (/auth/remote-login)
    participant DB as PostgreSQL 19 (tecnm_sspp)

    U->>LC: Inicia sesión (Microsoft / Google institucional) y selecciona módulo SSPP
    LC-->>U: Redirige a GET /auth/remote-login?ticket=<hex64>
    U->>N: GET /auth/remote-login?ticket=<hex64>
    N->>B: Proxy interno HTTP (/auth/remote-login)
    B-->>U: Guarda cookie HttpOnly module_state (Path=/auth/remote-login) y redirige a LoginControl /authorize?ticket&moduleId&state
    LC-->>U: Valida ticket y redirige a GET /auth/remote-login?code=<hex64>&state=<hex64>
    U->>N: GET /auth/remote-login?code=...&state=... (con cookie module_state)
    N->>B: Proxy interno
    B->>B: Verifica state == cookie module_state (protección CSRF/replay)
    B->>LC: POST /api/modules/exchange (X-Module-Id, X-Api-Key, code) sobre HTTPS verificado (CA o SHA-256 pinning)
    LC-->>B: 200 OK { email, fullName, controlNumber, sessionToken, ... }
    B->>DB: Aprovisiona/actualiza usuario local y resuelve roles activos (user_roles)
    B-->>U: Emite JWT HMAC-SHA256 en cookie HttpOnly + Secure (auth_token) y redirige a SPA (/)
```

### Controles de Seguridad Implementados
- **Endpoint SSO dedicado:** `GET /auth/remote-login` en [AuthController.cs](../../backend/Modules/Auth/AuthController.cs) con `Cache-Control: no-store` y `Referrer-Policy: no-referrer`.
- **Protección CSRF / correlación:** estado criptográfico de 32 bytes (`module_state`) validado en tiempo constante y borrado inmediatamente tras el intercambio.
- **Validación TLS server-to-server hacia LoginControl:** soporta 3 niveles (CA pública del SO, CA institucional privada en `LOGIN_CONTROL_TRUSTED_CA_CERT_PATH`, o *certificate pinning* SHA-256 en `LOGIN_CONTROL_PINNED_CERT_SHA256`).
- **Sesión segura en cliente:** JWT firmado en cookie `HttpOnly`, `Secure`, `SameSite=Lax` (`auth_token`, vigencia 8 h) + revalidación de sesión activa contra `validate-session` sin exponer tokens al `localStorage` ni a JavaScript.

---

## 3. Servicios Web Interoperables

### 3.1 API RESTful Expuesta y Documentada con OpenAPI / Swagger
Documentada formalmente en [docs/specs/integration-api.spec.md](../specs/integration-api.spec.md) e implementada en [IntegrationController.cs](../../backend/Modules/Integration/IntegrationController.cs) e [IntegrationService.cs](../../backend/Modules/Integration/IntegrationService.cs):

- **Documentación OpenAPI 3.1 / Swagger UI:**
  - `GET /openapi/v1-institutional.json` (especificación pública de integración).
  - `GET /swagger` (interfaz interactiva Swagger UI con esquema de seguridad `ApiKey`).
- **Seguridad aislada:** header obligatorio `X-Api-Key` validado en tiempo constante (`CryptographicOperations.FixedTimeEquals` sobre SHA-256), separado totalmente de las cookies `auth_token` del SPA y con scopes granulares (`sspp.read` vs. `sspp.reconcile`).
- **Endpoints expuestos bajo `/api/v1/institutional`:**
  - `GET /api/v1/institutional/students/{controlNumber}/accreditation` — consulta el estatus integral de acreditación de SS y PP por número de control.
  - `GET /api/v1/institutional/releases` — listado paginado de liberaciones y actas para Servicios Escolares / Titulación.
  - `GET /api/v1/institutional/companies` — catálogo paginado de dependencias/empresas con convenios vigentes.
  - Endpoints de conciliación multibase protegidos con `Idempotency-Key` + `X-Correlation-Id` registrados en `distributed_transaction_logs`.

### 3.2 Consumo de Servicios Web Externos e Interdepartamentales
Como parte activa del flujo de negocio, el backend consume **dos servicios web externos vía `HttpClientFactory` tipado**:
1. **Servicio Interdepartamental — `TecNM_LoginControl`:** consumo HTTPS *server-to-server* de `POST /api/modules/exchange` y `POST /api/modules/validate-session` con headers `X-Module-Id` / `X-Api-Key` y validación TLS configurable.
2. **Servicio Web Externo — Consulta de Códigos Postales ([PostalCodeLookupService.cs](../../backend/Modules/Companies/PostalCodeLookupService.cs)):** consume la API externa REST `Zippopotam.us` (`ExternalServices:PostalCode:BaseUrl=https://api.zippopotam.us/`, timeout configurable de 5 s) al dar de alta o editar empresas/dependencias en `/api/companies/postal-codes/{zipCode}`, autocompletando ciudad, estado y colonias con degradación controlada si el servicio externo no responde.

---

## 4. Comunicación Bidireccional en Tiempo Real (SignalR)

Especificada en [docs/specs/realtime.spec.md](../specs/realtime.spec.md), implementada en [SsppHub.cs](../../backend/Modules/Realtime/SsppHub.cs), [RealtimeNotifier.cs](../../backend/Modules/Realtime/RealtimeNotifier.cs), [DocumentReviewPresenceRegistry.cs](../../backend/Modules/Realtime/DocumentReviewPresenceRegistry.cs) y consumida desde Vue 3 mediante `frontend/src/shared/composables/useRealtime.ts`:

```mermaid
sequenceDiagram
    participant E as Estudiante (Vue SPA)
    participant R1 as Revisor 1 (Bandeja Documental)
    participant R2 as Revisor 2 (Bandeja Documental)
    participant HUB as SsppHub (/api/hubs/sspp)
    participant SVC as ExpedientsService + PostgreSQL

    Note over E,HUB: Conexión WebSocket autenticada con cookie HttpOnly (auth_token)
    E->>SVC: POST /api/expedients/documents (sube Reporte R1 PDF)
    SVC-->>E: 201 Created (transacción confirmada en PostgreSQL)
    SVC->>HUB: Emite SsppEvent("document.uploaded") a grupo staff:social_service
    HUB-->>R1: Notificación instantánea + refresco automático de bandeja
    HUB-->>R2: Notificación instantánea + refresco automático de bandeja

    R1->>HUB: Invoca StartReviewing(documentId)
    HUB-->>R2: ReviewPresenceUpdated ("En revisión por Revisor 1")

    R1->>SVC: PATCH /api/expedients/documents/{id}/review (Aprobado / Rechazado)
    SVC->>HUB: Emite SsppEvent("document.reviewed") a user:{studentUserId} y staff:social_service
    HUB-->>E: Alerta en tiempo real con dictamen y observaciones
    HUB-->>R2: Libera presencia y actualiza estado del documento
```

### Características Clave del Canal en Tiempo Real
- **Ruta del Hub:** `/api/hubs/sspp` (proxied con `Upgrade` / `Connection: upgrade` desde [frontend/nginx.conf](../../frontend/nginx.conf)).
- **Aislamiento automático por grupos en `OnConnectedAsync`:** `user:{userId}`, `staff:social_service`, `staff:internship` y `staff:general`, calculados exclusivamente desde los *claims* verificados del JWT (el cliente nunca elige a qué grupo unirse).
- **Integridad post-commit:** `SsppEvent` (`document.uploaded`, `document.reviewed`, `document.deleted`, `tramite.updated`, `quality.pnc_updated`) se emite siempre **después** de confirmar la transacción en PostgreSQL; una desconexión de red nunca revierte datos guardados.
- **Presencia colaborativa bidireccional:** `StartReviewing(documentId)` / `StopReviewing(documentId)` con liberación automática en `OnDisconnectedAsync` y al emitir dictamen, evitando colisiones cuando dos revisores abren el mismo expediente.
