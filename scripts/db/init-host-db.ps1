[CmdletBinding()]
param(
    [string]$EnvFile = ".env",
    [string]$HostName = "",
    [int]$Port = 0,
    [string]$PostgresBin = "C:/Program Files/PostgreSQL/19/bin",
    [switch]$ApplyMigrations,
    [switch]$WithDemoSeed
)

$ErrorActionPreference = "Stop"
$projectRoot = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
$envPath = if ([System.IO.Path]::IsPathRooted($EnvFile)) { $EnvFile } else { Join-Path $projectRoot $EnvFile }

if (-not (Test-Path -LiteralPath $envPath)) {
    throw "No se encontró el archivo de entorno: $envPath"
}

$envVars = @{}
foreach ($rawLine in Get-Content -LiteralPath $envPath) {
    $line = $rawLine.Trim()
    if ([string]::IsNullOrWhiteSpace($line) -or $line.StartsWith('#')) { continue }
    $idx = $line.IndexOf('=')
    if ($idx -le 0) { continue }
    $k = $line.Substring(0, $idx).Trim()
    $v = $line.Substring($idx + 1).Trim().Trim('"', "'")
    $envVars[$k] = $v
}

foreach ($req in @("POSTGRES_DB", "POSTGRES_USER", "POSTGRES_PASSWORD")) {
    if (-not $envVars.ContainsKey($req) -or [string]::IsNullOrWhiteSpace($envVars[$req])) {
        throw "Defina $req en $envPath"
    }
}

$dbName = $envVars["POSTGRES_DB"]
$dbUser = $envVars["POSTGRES_USER"]
$dbPass = $envVars["POSTGRES_PASSWORD"]
if ($dbPass -match "CHANGE_ME|REPLACE_ME") {
    throw "POSTGRES_PASSWORD contiene un placeholder (CHANGE_ME/REPLACE_ME)."
}

if ($WithDemoSeed -and $env:APP_ENV -ne "development") {
    throw "-WithDemoSeed está bloqueado fuera de desarrollo. Defina `$env:APP_ENV = 'development' explícitamente."
}

$psqlCmd = Get-Command psql -ErrorAction SilentlyContinue
$psqlBin = if ($psqlCmd) { $psqlCmd.Source } elseif (Test-Path (Join-Path $PostgresBin "psql.exe")) { Join-Path $PostgresBin "psql.exe" } else { $null }
if (-not $psqlBin) {
    throw "No se encontró psql.exe en PATH ni en $PostgresBin."
}

$pgHost = if (-not [string]::IsNullOrWhiteSpace($HostName)) {
    $HostName
} elseif ($envVars.ContainsKey("POSTGRES_HOST_CLI") -and -not [string]::IsNullOrWhiteSpace($envVars["POSTGRES_HOST_CLI"])) {
    $envVars["POSTGRES_HOST_CLI"]
} elseif ($envVars["POSTGRES_HOST"] -and $envVars["POSTGRES_HOST"] -ne "host.docker.internal") {
    $envVars["POSTGRES_HOST"]
} else {
    "127.0.0.1"
}

$pgPort = if ($Port -gt 0) { $Port } elseif ($envVars.ContainsKey("POSTGRES_PORT") -and $envVars["POSTGRES_PORT"]) { [int]$envVars["POSTGRES_PORT"] } else { 5432 }
$maintDb = if ($envVars.ContainsKey("POSTGRES_MAINTENANCE_DB") -and $envVars["POSTGRES_MAINTENANCE_DB"]) { $envVars["POSTGRES_MAINTENANCE_DB"] } else { "postgres" }

$prevPass = $env:PGPASSWORD
$env:PGPASSWORD = $dbPass
try {
    Write-Host "[1/4] Verificando conexión a ${pgHost}:${pgPort}/${dbName}..."
    $probe = & $psqlBin -h $pgHost -p $pgPort -U $dbUser -d $dbName -tAc "SELECT 1;" 2>&1
    if ($LASTEXITCODE -ne 0) {
        if ("$probe" -match "does not exist|no existe la base de datos") {
            $canCreate = (& $psqlBin -h $pgHost -p $pgPort -U $dbUser -d $maintDb -tAc "SELECT rolcreatedb FROM pg_roles WHERE rolname = current_user;" 2>&1).Trim()
            if ($LASTEXITCODE -ne 0 -or $canCreate -ne "t") {
                throw "La BD '$dbName' no existe y el usuario '$dbUser' no tiene permiso CREATEDB."
            }
            & $psqlBin -v ON_ERROR_STOP=1 -h $pgHost -p $pgPort -U $dbUser -d $maintDb -c "CREATE DATABASE `"$dbName`" ENCODING 'UTF8';"
            if ($LASTEXITCODE -ne 0) { throw "Falló CREATE DATABASE $dbName." }
        } else {
            throw "No se pudo conectar a PostgreSQL: $probe"
        }
    }

    Write-Host "[2/4] Verificando permisos en SCHEMA public..."
    $hasPriv = (& $psqlBin -h $pgHost -p $pgPort -U $dbUser -d $dbName -tAc "SELECT has_schema_privilege(current_user, 'public', 'USAGE') AND has_schema_privilege(current_user, 'public', 'CREATE');").Trim()
    if ($hasPriv -ne "t") { throw "El usuario '$dbUser' no tiene permisos USAGE/CREATE en SCHEMA public." }

    Write-Host "[3/4] Evaluando estado del esquema..."
    $existing = [int](& $psqlBin -h $pgHost -p $pgPort -U $dbUser -d $dbName -tAc "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name IN ('roles', 'users', 'students');").Trim()

    if ($existing -eq 0) {
        & $psqlBin -v ON_ERROR_STOP=1 -h $pgHost -p $pgPort -U $dbUser -d $dbName -f (Join-Path $projectRoot "database/design/schema.sql")
        if ($LASTEXITCODE -ne 0) { throw "Falló schema.sql" }
        & $psqlBin -v ON_ERROR_STOP=1 -h $pgHost -p $pgPort -U $dbUser -d $dbName -f (Join-Path $projectRoot "database/bootstrap/00_production_bootstrap.sql")
        if ($LASTEXITCODE -ne 0) { throw "Falló 00_production_bootstrap.sql" }

        Get-ChildItem (Join-Path $projectRoot "database/migrations/*.sql") | Sort-Object Name | ForEach-Object {
            $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            & $psqlBin -v ON_ERROR_STOP=1 -h $pgHost -p $pgPort -U $dbUser -d $dbName -c "INSERT INTO schema_migrations (filename, checksum_sha256) VALUES ('$($_.Name)', '$hash') ON CONFLICT (filename) DO NOTHING;" | Out-Null
        }

        if ($WithDemoSeed) {
            Get-ChildItem (Join-Path $projectRoot "database/seed") -Filter "*_dev_*.sql" | Sort-Object Name | ForEach-Object {
                & $psqlBin -v ON_ERROR_STOP=1 -h $pgHost -p $pgPort -U $dbUser -d $dbName -f $_.FullName
                if ($LASTEXITCODE -ne 0) { throw "Falló seed $($_.Name)" }
            }
        }
    } else {
        Write-Host "  [OK] BD ya inicializada ($existing/3 tablas núcleo). Se omite schema.sql."
        if ($ApplyMigrations) {
            & $psqlBin -v ON_ERROR_STOP=1 -h $pgHost -p $pgPort -U $dbUser -d $dbName -c "CREATE TABLE IF NOT EXISTS schema_migrations (filename varchar(255) PRIMARY KEY, checksum_sha256 char(64) NOT NULL, applied_at timestamptz NOT NULL DEFAULT CURRENT_TIMESTAMP, applied_by varchar(128) NOT NULL DEFAULT session_user);" | Out-Null
            Get-ChildItem (Join-Path $projectRoot "database/migrations/*.sql") | Sort-Object Name | ForEach-Object {
                $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
                $prev = (& $psqlBin -h $pgHost -p $pgPort -U $dbUser -d $dbName -tAc "SELECT checksum_sha256 FROM schema_migrations WHERE filename = '$($_.Name)';").Trim()
                if (-not [string]::IsNullOrWhiteSpace($prev)) { return }
                Write-Host "  [MIGRACIÓN] Aplicando $($_.Name)..."
                & $psqlBin -v ON_ERROR_STOP=1 -h $pgHost -p $pgPort -U $dbUser -d $dbName -f $_.FullName
                if ($LASTEXITCODE -ne 0) { throw "Falló migración $($_.Name)" }
                & $psqlBin -v ON_ERROR_STOP=1 -h $pgHost -p $pgPort -U $dbUser -d $dbName -c "INSERT INTO schema_migrations (filename, checksum_sha256) VALUES ('$($_.Name)', '$hash');" | Out-Null
            }
        }
    }

    Write-Host "[4/4] OK: Base de datos '$dbName' verificada." -ForegroundColor Green
}
finally {
    $env:PGPASSWORD = $prevPass
}
