> Autorización vigente: [Acceso por proceso](../../../../../docs/specs/process-access.spec.md). Sus reglas prevalecen sobre permisos anteriores incompatibles.

# Auth frontend

Contrato compartido: [spec raíz de autenticación](../../../../../docs/specs/auth.spec.md).

## Responsabilidades

- `shared/api/http.ts`: configurar `baseURL`, `withCredentials: true` e interceptor `401` (limpiar `session_exp` y navegar a `/login`).
- `authApi.ts`: exponer `me` y `logout` tipados (sin función `login`).
- `routes.ts`: declarar `/login` pública y `/` protegida con lazy loading.
- `LoginView.vue`: pantalla puente institucional **sin formulario de usuario/contraseña**; muestra la marca institucional (`UiBrand` con isologo TecNM), botón primario hacia `VITE_LOGIN_CONTROL_URL` y mensajes claros en `es-MX` cuando recibe `?error=...` desde `/auth/remote-login`.
- `SessionView.vue`: mostrar vista dedicada para rol `default` (cuenta registrada en espera de asignación de perfil, sin ejecutar peticiones administrativas), portal del estudiante para `student`, y panel de control para personal de Vinculación (`department_head`, `social_service_officer`, `internship_coordinator`).
- `LogoutButton.vue`: invocar `POST /api/auth/logout`, limpiar marca local y redirigir a `VITE_LOGIN_CONTROL_URL` (o `/login` si no está configurada).

## Estado y seguridad

- No guardar JWT ni secretos en Web Storage ni estado global.
- Respetar tokens de `frontend/DESIGN.md`, temas claro/oscuro, foco visible de 2 px y diseño responsive desde 375 px.
