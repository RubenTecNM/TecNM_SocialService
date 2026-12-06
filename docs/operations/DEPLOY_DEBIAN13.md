# Guía de Despliegue de Prueba en Servidor Personal (Debian 13)

Guía práctica paso a paso para levantar **TecNM SSPP** en un servidor personal con **Debian 13** usando el desplegador automatizado [scripts/deploy-server.sh](file:///c:/Dev/tecnm-sspp/scripts/deploy-server.sh).

---

## 1. Requisitos previos en Debian 13

- Acceso por SSH con un usuario estándar (con `sudo` únicamente si aún no tienes instalados `git`, `docker`, `docker compose`, `curl` u `openssl`).
- Al menos 2 GB de espacio libre en disco y el puerto HTTPS elegido libre (por defecto `6070/tcp`).
- **Qué datos tener a la mano:**
  - **IP LAN o dominio** de tu Debian 13 (el script la detecta automáticamente y la sugiere).
  - **Base de datos:**
    - Si eliges **`docker`** *(recomendado para pruebas rápidas)*: no necesitas preparar nada; el script levanta `postgres:19-alpine` y genera una contraseña segura automáticamente.
    - Si eliges **`host`** *(simulación idéntica al servidor institucional)*: tener creados `POSTGRES_DB`, `POSTGRES_USER` y `POSTGRES_PASSWORD` en tu PostgreSQL 19 local.
  - **`TecNM_LoginControl` (opcional en el primer arranque):** si vas a probar SSO de inmediato, ten a la mano la URL pública del portal, la URL backend `/api/modules/exchange`, el `MODULE_ID` (UUID) y el `API_KEY` (64 hex).

---

## 2. Despliegue desde cero (servidor sin repositorio clonado)

Conéctate por SSH a tu servidor Debian 13 y ejecuta:

```bash
curl -fsSL https://raw.githubusercontent.com/RubenTecNM/TecNM_SocialService/main/scripts/deploy-server.sh -o deploy-server.sh
chmod +x deploy-server.sh
./deploy-server.sh --profile personal
```

*(Si prefieres clonar primero manualmente: `git clone https://github.com/RubenTecNM/TecNM_SocialService.git && cd TecNM_SocialService && ./scripts/deploy-server.sh --profile personal`.)*

### Qué hará el script automáticamente
1. Verifica SO, disco y herramientas (`git`, `docker`, `docker compose`, `curl`, `openssl`, y `psql` si elegiste modo `host`). Si falta alguna, te pide confirmación antes de instalarla con `sudo apt-get`.
2. Clona el repositorio (o hace `git pull` si ya existe) y conserva cualquier `.env` previo.
3. Genera automáticamente secretos internos (`Jwt__SecretKey`, y `POSTGRES_PASSWORD` si elegiste `--db-mode docker`).
4. Genera automáticamente certificados TLS autofirmados con SAN para tu IP LAN (`scripts/generate-dev-certs.sh`) si aún no existen. En `--profile institutional`, si aún no hay `server.crt`/`server.key` institucionales, pregunta antes de generar autofirmados temporales (o permite `--allow-self-signed` en modo `--non-interactive`).
5. Si configuras `TecNM_LoginControl`, ofrece extraer y guardar automáticamente la huella SHA-256 del certificado TLS (Nivel 3).
6. Inicializa PostgreSQL 19 (`docker` o `init-host-db.sh`), compila `backend` y `frontend`, ejecuta **`--check-fonts`** (validando fuentes open-source embebidas dentro de Alpine Linux), importa plantillas PDF y branding (`--import-document-templates --import-document-branding`), levanta los contenedores y valida `/health` y `/api/health`.

### Simulación previa sin modificar nada (`--dry-run`)
```bash
./scripts/deploy-server.sh --profile personal --dry-run
```

---

## 3. Verificaciones posteriores al despliegue

### 3.1 Estado de contenedores, base de datos y salud HTTP
```bash
./scripts/deploy-server.sh status --profile personal --db-mode docker
```
*(O `--db-mode host` si usas PostgreSQL 19 nativo.)* Debe devolver `{"status":"ok"}`.

### 3.2 Verificación de fuentes tipográficas y prellenado PDF dentro de Docker
```bash
docker compose run --rm --no-deps backend --check-fonts
```
Salida esperada:
- `[OK] Fuente 'Arial' -> /usr/share/fonts/liberation/LiberationSans-Regular.ttf (bundled-ofl)`
- `[OK] Fuente 'Century Gothic' -> /app/Resources/Documents/fonts/bundled/Questrial-Regular.ttf (bundled-ofl)`
- `[OK] Prellenado verificado en memoria: ss-individual-act (... bytes), pp-evaluation (... bytes).`

### 3.3 Acceso desde otras computadoras en tu red local y primer `admin`
1. Desde otra PC en la misma red, abre `https://<IP_DEBIAN>:6070` y acepta la advertencia del certificado autofirmado de pruebas.
2. Inicia sesión desde `TecNM_LoginControl` (tu usuario se crea automáticamente con rol `default`).
3. En el servidor Debian 13, promueve tu cuenta a `admin`:
   ```bash
   ./scripts/db/grant-role.sh --email "<tu_correo_institucional>" --role admin
   ```
   *(Si usas `--db-mode docker`, pasa `--port 15432` o ejecuta el SQL dentro del contenedor `tecnm_postgres`.)*
4. Cierra sesión y vuelve a entrar: ya tendrás acceso completo, incluida la pestaña **Auditoría de Registros** en `/audit` y la generación/prellenado de PDFs.

---

## 4. Actualización, reinicio, logs y rollback

| Operación | Comando en el servidor Debian 13 |
| :--- | :--- |
| **Actualizar código sin perder datos ni `.env`** | `./scripts/deploy-server.sh update --profile personal` |
| **Reiniciar servicios** | `docker compose restart` *(o con `-f docker-compose.local-db.yml` si usas BD en Docker)* |
| **Detener sin borrar volúmenes** | `docker compose stop` *(nunca usar `down -v`)* |
| **Ver logs en vivo** | `docker compose logs -f --tail 100 backend frontend` |
| **Ver logs del desplegador** | `ls -lt logs/deploy_*.log && tail -n 80 logs/deploy_*.log` |
| **Rollback a commit o tag anterior** | `./scripts/deploy-server.sh rollback --profile personal --ref <commit_o_tag>` |
