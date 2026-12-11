# Arquitectura e Implementación de Tiempo Real (SignalR)

Documentación técnica de cómo **TecNM SSPP** implementa notificaciones reactivas y presencia colaborativa en tiempo real usando **ASP.NET Core SignalR** (.NET 10) y **`@microsoft/signalr`** (Vue 3 + TypeScript).

> Contrato canónico de eventos y grupos: [docs/specs/realtime.spec.md](../specs/realtime.spec.md).

---

## 1. Arquitectura End-to-End

```mermaid
flowchart LR
    subgraph FE["Frontend Vue 3 (useRealtime.ts)"]
        ML["MainLayout.vue (ciclo de vida + toasts)"]
        VIEWS["Vistas suscritas (13 vistas + DocumentReviewDialog)"]
        HUBC["HubConnection (@microsoft/signalr, withCredentials: true)"]
    end

    subgraph PROXY["Nginx TLS (frontend/nginx.conf)"]
        LOC["location /api/ (Upgrade + Connection + timeout 3600s)"]
    end

    subgraph BE["Backend .NET 10 (Modules/Realtime)"]
        HUB["SsppHub (/api/hubs/sspp, [Authorize])"]
        PRES["DocumentReviewPresenceRegistry (Singleton ConcurrentDictionary)"]
        NOTIF["SignalRRealtimeNotifier (IRealtimeNotifier)"]
        SVCS["DocumentsService · SocialServiceService · InternshipsService · QualityService"]
        SYS["SystemMaintenanceService (/api/system/maintenance)"]
    end

    ML --> HUBC
    VIEWS --> HUBC
    HUBC <-- "WSS / SSE / Long Polling + Cookie auth_token" --> LOC
    LOC <-- "HTTP/1.1 Upgrade" --> HUB
    HUB <--> PRES
    SVCS -- "Post-commit DB" --> NOTIF
    NOTIF --> HUB
    NOTIF --> PRES
    SYS -- "Lectura locks activos" --> PRES
```

---

## 2. Backend (.NET 10 — `backend/Modules/Realtime/`)

### 2.1 Registro y Endpoint ([`Program.cs`](../../backend/Program.cs))
- `builder.Services.AddSignalR()` registra el motor SignalR.
- `DocumentReviewPresenceRegistry` se registra como **Singleton** en memoria para compartir el estado de bloqueos de revisión entre conexiones y la consola de administración (`/api/system/maintenance`).
- `IRealtimeNotifier` se registra como **Scoped** implementado por `SignalRRealtimeNotifier` (con `NullRealtimeNotifier` disponible para pruebas aisladas sin hub).
- El endpoint se mapea con autorización obligatoria: `app.MapHub<SsppHub>("/api/hubs/sspp").RequireAuthorization()`.

### 2.2 Autenticación y Grupos en [`SsppHub.cs`](../../backend/Modules/Realtime/SsppHub.cs)
- **Cookie `HttpOnly` (`auth_token`):** el cliente nunca pasa el JWT por query string; `JwtBearerEvents.OnMessageReceived` lee `auth_token` de la cookie enviada automáticamente en el handshake del mismo origen y `OnTokenValidated` valida `is_active`, `session_version` y sesión central en `TecNM_LoginControl`.
- **Suscripción calculada en el servidor (`OnConnectedAsync`):** los clientes no eligen grupos; `SsppHub` los inscribe exclusivamente según sus claims de rol:

| Grupo | Roles suscritos automáticamente |
| :--- | :--- |
| `user:{userId}` | Todo usuario autenticado (eventos personales del estudiante o actor). |
| `staff:social_service` | `admin`, `department_head`, `social_service_officer`. |
| `staff:internship` | `admin`, `department_head`, `internship_coordinator`. |
| `staff:general` | `admin`, `department_head`, `social_service_officer`, `internship_coordinator`. |

- Al conectarse personal de Vinculación (`staffTypes.Count > 0`), el servidor envía de inmediato `ReviewPresenceSnapshot` con los bloqueos de revisión vigentes.

### 2.3 Presencia Colaborativa ([`DocumentReviewPresenceRegistry.cs`](../../backend/Modules/Realtime/DocumentReviewPresenceRegistry.cs))
Evita que dos revisores dictaminen simultáneamente el mismo PDF pendiente:
- Almacenado en `ConcurrentDictionary<long, LockEntry>` con expiración de inactividad (`StaleThreshold = 30 min`).
- **Métodos Cliente → Servidor:**
  - `StartReviewing(long documentId)`: valida rol revisor, que el documento exista con `status == "pending"` y que el revisor tenga permiso sobre `tramiteType`; garantiza máximo 1 bloqueo simultáneo por `ConnectionId` (libera el anterior si abre otro modal) y difunde `ReviewPresenceUpdated`.
  - `StopReviewing(long documentId)`: libera el bloqueo si pertenece a esa conexión y difunde `ReviewPresenceUpdated`.
- **Liberación automática:** en `SsppHub.OnDisconnectedAsync` (todas las conexiones cerradas) y en `SignalRRealtimeNotifier` al aprobar, rechazar o eliminar el documento.

### 2.4 Emisión de Eventos Post-Commit ([`RealtimeNotifier.cs`](../../backend/Modules/Realtime/RealtimeNotifier.cs))
Los servicios de dominio invocan `IRealtimeNotifier` **siempre después** de confirmar la transacción en PostgreSQL, encapsulados en `try/catch` para que un fallo de transporte jamás revierta una operación de negocio:

| Evento (`SsppEvent`) | Emisor Backend | Destinatarios |
| :--- | :--- | :--- |
| `document.uploaded` | `DocumentsService` | `staff:{tramiteType}` (+ `user:{studentUserId}` cuando Vinculación sube `CA` de Prácticas). |
| `document.reviewed` | `DocumentsService` | `staff:{tramiteType}` y `user:{studentUserId}` (incluye motivo de rechazo truncado a 120 caracteres); libera presencia. |
| `document.deleted` | `DocumentsService` | `staff:{tramiteType}` (`silent: true`); libera presencia. |
| `tramite.updated` | `SocialServiceService`, `InternshipsService` | `staff:{tramiteType}` y `user:{studentUserId}` en cambios de etapa, folio, liberación o acta. |
| `quality.pnc_updated` | `QualityService` | `staff:{tramiteType}` en alta o cambio de estado de PNC (ISO 9001). |

---

## 3. Proxy Inverso y Transporte ([`frontend/nginx.conf`](../../frontend/nginx.conf))

Nginx reenvía `/api/` (incluyendo `/api/hubs/sspp`) hacia `http://backend:8080/api/` con soporte completo de WebSockets sobre TLS 1.2/1.3:
- `proxy_http_version 1.1`
- `proxy_set_header Upgrade $http_upgrade` y `proxy_set_header Connection $connection_upgrade` (mapeado vía `map $http_upgrade $connection_upgrade`)
- `proxy_cache_bypass $http_upgrade`
- `proxy_read_timeout 3600s` y `proxy_send_timeout 3600s` para evitar cortes prematuros de conexiones WebSocket inactivas.

---

## 4. Frontend (Vue 3 — [`useRealtime.ts`](../../frontend/src/shared/composables/useRealtime.ts))

### 4.1 Conexión Singleton y Reconexión
- `HubConnectionBuilder` apunta a `/api/hubs/sspp` con `{ withCredentials: true }` y reconexión automática escalonada `[0, 2000, 5000, 10000]` ms.
- Estado reactivo global compartido:
  - `realtimeConnected`: indicador booleano del estado de conexión.
  - `activeReviewers`: mapa reactivo `Record<documentId, DocumentReviewLock>` alimentado por `ReviewPresenceSnapshot` y `ReviewPresenceUpdated`.
- Al reconectar (`onreconnected`), si el usuario tenía un modal de revisión abierto (`activeLocalReviewDocId`), re-invoca automáticamente `StartReviewing`.
- Al cerrar (`onclose` / logout), limpia `activeReviewers` y cierra la conexión sin fugas.

### 4.2 Ciclo de Vida y Consumidores en la UI
- **[`MainLayout.vue`](../../frontend/src/app/layouts/MainLayout.vue):** inicia la conexión (`startRealtime`) al autenticar la sesión, la detiene al cerrar sesión y despliega notificaciones *toast* para eventos con `silent === false`.
- **[`DocumentReviewDialog.vue`](../../frontend/src/modules/expedients/components/DocumentReviewDialog.vue) y [`ExpedientsReviewView.vue`](../../frontend/src/modules/expedients/views/ExpedientsReviewView.vue):** invocan `startReviewingDocument` / `stopReviewingDocument` y muestran qué revisor está inspeccionando cada PDF en tiempo real.
- **Vistas con refresco reactivo vía `onRealtimeEvent`:** `DashboardView`, `StatisticsView`, `TrackingSheetView`, `SocialServiceListView`, `StudentSocialServiceView`, `InternshipsListView`, `StudentInternshipsView`, `StudentsListView`, `StudentProfileView`, `NonConformancesView` y `SessionView`.
- **Observabilidad administrativa:** [`SystemAdminView.vue`](../../frontend/src/modules/system/views/SystemAdminView.vue) consulta `GET /api/system/maintenance` para listar los bloqueos de revisión activos en memoria.

---

## 5. Escalabilidad y Consideraciones Operativas

- **Topología actual (instancia única de `tecnm_backend`):** el backplane en memoria y `DocumentReviewPresenceRegistry` operan con latencia mínima y cero dependencias externas adicionales.
- **Escalamiento horizontal futuro:** si se despliegan múltiples réplicas de `tecnm_backend` detrás de un balanceador, se deberá activar *sticky sessions* en Nginx y conectar un backplane distribuido (por ejemplo, Redis con `Microsoft.AspNetCore.SignalR.StackExchangeRedis`) y mover `DocumentReviewPresenceRegistry` a almacenamiento compartido.
