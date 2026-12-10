> Contrato de autorización vigente: [Acceso por proceso](./process-access.spec.md). Prevalece sobre permisos anteriores incompatibles.

# Contrato de autenticación delegada (`TecNM_LoginControl`)

Fuente canónica para backend y frontend. Cambiar este archivo antes de cambiar código o specs locales.

## Alcance

- Autenticación institucional delegada mediante **`TecNM_LoginControl`** (doble redirección con correlación automática del navegador y canje backend-a-backend).
- Sesión JWT propia en cookies seguras (`auth_token` y `session_exp`).
- Consulta de usuario actual (`GET /api/auth/me`) y cierre de sesión idempotente (`POST /api/auth/logout`).
- **Sin login local por contraseña (`POST /api/auth/login` eliminado)**, sin refresh token ni recuperación de contraseñas.

## DTO

```text
UserResponse
  id: integer (BIGINT)
  username: string
  email: string
  name: string
  roles: string[]
```

Backend nunca devuelve la entidad EF Core ni secretos de `LoginControl`.

## API

| Método y ruta | Acceso | Entrada | Éxito | Error |
| :--- | :--- | :--- | :--- | :--- |
| `GET /auth/remote-login` | Público | Query `ticket` (64 hex) o `code` (64 hex) + `state` (32..128 ASCII) + cookie `module_state` (`Path=/auth/remote-login`) | Paso 1: `302` a `LoginControl /api/modules/authorize` con cookie `module_state`. Paso 2: `302` a `/` con cookies `auth_token` y `session_exp` | `503` si `LoginControl` no está configurado; `302` a `/login?error=<codigo>` ante parámetros inválidos, fallo de correlación, rechazo de canje o cuenta inactiva |
| `GET /api/auth/me` | Protegido | Ninguna | `200 UserResponse` desde claims revalidados | `401` token ausente, vencido, alterado o revocado |
| `GET /api/auth/onboarding-status` | Protegido (`default`) | Ninguna | `200 OnboardingStatusResponse` consultando `TecNM_LoginControl GET /api/modules/users/{id}` | `401`, `403` si no es rol `default` |
| `POST /api/auth/sync-student-access` | Protegido (`default`) | Ninguna | `200 SyncStudentAccessResponse` re-evaluando acceso estudiantil desde `TecNM_LoginControl` | `401`, `403` si no es rol `default` |
| `POST /api/auth/fallback-student-access` | Protegido (`default`) | `{ careerId, currentSemester }` | `200 SyncStudentAccessResponse` activando expediente local (`self_registered`) cuando `canUseLocalFallback=true` y `currentSemester >= 4` | `400`, `401`, `403`, `409`, `422` |
| `POST /api/auth/logout` | Público | Ninguna | Siempre `204`; expira `auth_token` y `session_exp` | Ninguno por sesión ausente |

Todas las respuestas de `/auth/remote-login` incluyen `Cache-Control: no-store` y `Referrer-Policy: no-referrer`. La ruta legada `/api/auth/sso` queda retirada (`404`). En `TecNM_LoginControl`, `entryUrl` se registra únicamente como origen base HTTPS (sin path distinto de `/`, con `adminOnly = false`).

### Confianza TLS hacia `TecNM_LoginControl` (3 niveles mutuamente excluyentes)

- **Nivel 1 (default):** validación TLS estándar del SO (certificados de CA pública confiable).
- **Nivel 2 (`LoginControl:TrustedCaCertPath`):** CA privada/institucional montada en solo lectura (`:ro`), validada con `X509ChainTrustMode.CustomRootTrust` y verificación estricta de hostname/SAN.
- **Nivel 3 (`LoginControl:PinnedCertificateSha256`):** 1 o 2 huellas SHA-256 (64 hex) del certificado hoja, limitada exclusivamente a `ILoginControlClient` (`AllowAutoRedirect = false`) y a los orígenes configurados en `ExchangeUrl`/`ValidateSessionUrl`, validando vigencia UTC (`NotBefore`/`NotAfter`) y comparación en tiempo constante (`FixedTimeEquals`).
- `LoginControl:AllowInvalidServerCertificate=true` está prohibido en producción y no puede combinarse con Nivel 2 ni Nivel 3. Ningún fallo TLS degrada a una conexión insegura.

## Aprovisionamiento y Rol `1 = default`

1. Al recibir `{ user: { id, firstNames, paternalLastName, maternalLastName, googleEmail, microsoftEmail }, session: { id, expiresAt } }` desde `POST /api/modules/exchange`:
   - Exigir `session.id` válido y `session.expiresAt` futuro; de lo contrario rechazar el canje.
   - Buscar primero en `users` por `external_id == user.id`.
   - Si no existe `external_id`, buscar coincidencia case-insensitive por `microsoftEmail` o `googleEmail` contra `email`, `username`, `microsoft_email` o `google_email`. Si coincide (ej. alumno previamente importado por Excel en el padrón), vincular `external_id` y conservar sus roles actuales.
   - Si no existe cuenta previa, crear `users` activa (`password_hash = NULL`) y asignar inicialmente **`role_id = 1` (`default`)**.
   - Si la cuenta resultante tiene únicamente el rol `default` y no tiene expediente `students` vinculado, el backend consulta `GET /api/modules/users/{id}` en `TecNM_LoginControl` (`Authorization: Bearer <ApiKey>` + `X-Module-Id: <ModuleId>`, bajo la misma política TLS de 3 niveles), cuyo objeto `student` entrega `{ enrollmentNumber, careerId, careerName, semester }`:
     - Si `student` es `null` (personal/docente), o si `student.careerName` o `student.semester` son `null`, o si `student.semester < 4`, o si la carrera no empata con el catálogo activo o la matrícula está ligada a otra cuenta: conservar rol `default` sin bloquear el inicio de sesión.
     - Si `student` trae `enrollmentNumber`, `careerName` mapeable a una carrera activa y `semester >= 4`: dentro de una transacción, vincular un expediente `students` preexistente sin `user_id` (conservando su aptitud SS si ya existía) o crear uno nuevo con `is_social_service_eligible = false`, `social_service_eligible_period_id = NULL`, `registration_source = 'login_control'`, `completed_credits = 0`, `is_enrolled = true`, y promover el rol `default` → `student`.
     - **Respaldo local (`POST /api/auth/fallback-student-access`):** únicamente cuando la consulta a `TecNM_LoginControl` no esté disponible (`login_control_unavailable`) y el correo institucional cumpla el patrón oficial de matrícula estudiantil (`^[a-z]+[0-9]{8}@`), o cuando la carrera reportada no exista en el catálogo (`student_career_unmapped`), se habilita `canUseLocalFallback = true` para que el alumno capture `careerId` y `currentSemester >= 4` directamente en PostgreSQL de SSPP con `registration_source = 'self_registered'` e `is_social_service_eligible = false`. Nunca se habilita para docentes/personal ni cuando LoginControl confirmó semestre `< 4`.
2. Ninguna cuenta nueva obtiene `admin`, `department_head` ni roles de staff de forma automática.
3. Si la cuenta local tiene `is_active = false`, rechazar sin emitir cookies (`302` a `/login?error=inactive_account`).

## Sesión, JWT y Revocación Central

- Duración máxima local: `min(ahora + 8 horas, session.expiresAt)`. Sin renovación automática.
- `auth_token`: JWT HMAC-SHA256, `HttpOnly`, `Secure`, `SameSite=Lax`, `Path=/`.
- `session_exp`: timestamp Unix, no `HttpOnly`, `Secure`, `SameSite=Lax`, `Path=/`.
- Claims requeridos: `sub`, `username`, `email`, `name`, `sv`, `lc_uid`, `lc_sid`, `lc_exp` (ISO-8601 `"O"` exacto), `role`, `roles`, `exp`, `iss`, `aud`.
- Catálogo oficial de roles (IDs fijos):
  - `1`: `default` (acceso mínimo: pantalla de bienvenida de cuenta y cierre de sesión)
  - `2`: `student`
  - `3`: `social_service_officer`
  - `4`: `internship_coordinator`
  - `5`: `department_head`
  - `6`: `admin` (Administrador del Sistema)
- `OnTokenValidated` revalida en cada petición protegida:
  1. Cuenta activa, `sv == session_version` y roles vigentes desde PostgreSQL.
  2. Cuando `LoginControl` está configurado, consulta `POST /api/modules/validate-session` con `Authorization: Bearer <ApiKey>` y `{ moduleId, userId, sessionId, expiresAt }` (fail-closed: únicamente `204 No Content` permite continuar; `401`, sesión revocada, módulo/asignación deshabilitada o error de red rechazan con `401`).

## Casos de aceptación

1. `POST /api/auth/login` y `GET /api/auth/sso` no existen (`404` / `405`).
2. `GET /auth/remote-login?ticket=<64_hex>` emite cookie `module_state` (`Path=/auth/remote-login`), `Referrer-Policy: no-referrer` y `302` a `AuthorizeUrl` con `ticket` y `state`.
3. `GET /auth/remote-login?code=<64_hex>&state=<state>` con `module_state` distinto o ausente borra la cookie, no invoca `exchange` y redirige a `/login?error=invalid_state`.
4. Canje válido de usuario nuevo crea cuenta con `role_id = 1` (`default`), emite cookies `auth_token`/`session_exp` y redirige a `/`.
5. Canje válido de alumno previamente importado en el padrón enlaza `external_id` por correo y conserva su rol `student`.
6. Canje válido de cuenta inactiva no crea sesión y redirige a `/login?error=inactive_account`.
7. `/api/auth/me` devuelve `200 UserResponse` con sesión válida y `401` tras logout local, incremento de `session_version`, revocación central en `TecNM_LoginControl` o error de comunicación (fail-closed).
8. Frontend redirige a `/login` (sin formulario de credenciales) cuando falta o expira sesión.
