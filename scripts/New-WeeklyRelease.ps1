<#
.SYNOPSIS
    Automatiza el ciclo de lanzamiento dominical para Cazador YTM.
.DESCRIPTION
    1. Verifica binarios locales (yt-dlp, deno, ffmpeg suite).
    2. Sincroniza e incrementa la version en Constants.cs, archivos .csproj y README.html.
    3. Asegura la plantilla de notas de version en docs/releases/v<Version>.md.
    4. Ejecuta la suite de pruebas unitarias en modo Release.
    5. Realiza el commit y crea el tag Git.
    6. Opcionalmente empuja a GitHub para disparar el CI/CD que empaqueta los motores llave en mano.
.PARAMETER TargetVersion
    Version explicita (ej. 1.2.1). Si se omite, incrementa automaticamente la version de parche.
.PARAMETER Push
    Sube automaticamente los cambios y tags a GitHub.
.PARAMETER DryRun
    Ejecuta validaciones y pruebas sin realizar cambios en Git ni archivos.
#>
[CmdletBinding()]
param(
    [string]$TargetVersion,
    [switch]$Push,
    [switch]$DryRun
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = (Resolve-Path (Join-Path $scriptDir "..")).Path

Write-Host "==================================================" -ForegroundColor Cyan
Write-Host "   Cazador YTM - Automatizacion de Release Semanal" -ForegroundColor Cyan
Write-Host "==================================================" -ForegroundColor Cyan

# 1. Detectar version actual
$constantsFile = Join-Path $repoRoot "src\CazadorYTM.Core\Constants.cs"
$coreCsproj = Join-Path $repoRoot "src\CazadorYTM.Core\CazadorYTM.Core.csproj"
$guiCsproj = Join-Path $repoRoot "src\CazadorYTM.Gui\CazadorYTM.Gui.csproj"
$appManifest = Join-Path $repoRoot "src\CazadorYTM.Gui\app.manifest"

$constantsContent = [System.IO.File]::ReadAllText($constantsFile, [System.Text.Encoding]::UTF8)
$regexVer = [regex]'public const string AppVersion = "([0-9]+\.[0-9]+(?:\.[0-9]+){0,2})";'
$matchVer = $regexVer.Match($constantsContent)
if ($matchVer.Success) {
    $currentVersion = $matchVer.Groups[1].Value
} else {
    throw "No se pudo detectar AppVersion en $constantsFile"
}

Write-Host "[1/6] Version actual detectada: v$currentVersion" -ForegroundColor Yellow

# 2. Calcular version de destino
if ([string]::IsNullOrWhiteSpace($TargetVersion)) {
    # Comprobar si la version actual ya fue publicada como etiqueta Git
    Push-Location $repoRoot
    try {
        $existingTag = git tag -l "v$currentVersion"
    }
    finally {
        Pop-Location
    }

    if ([string]::IsNullOrWhiteSpace($existingTag)) {
        # Si la version actual en codigo no tiene tag aun, se publica esa version directamente (ej. v1.3.0)
        $defaultTarget = $currentVersion
    } else {
        # Si ya existe la etiqueta, se incrementa el parche para la siguiente release semanal (ej. 1.3.1, 1.3.2)
        $parts = $currentVersion.Split('.')
        if ($parts.Length -ge 3) {
            $patchNum = [int]$parts[2] + 1
            $defaultTarget = "$($parts[0]).$($parts[1]).$patchNum"
        } else {
            $defaultTarget = "$currentVersion.1"
        }
    }

    if ([Environment]::UserInteractive -and -not $DryRun) {
        Write-Host "Version sugerida para este lanzamiento: v$defaultTarget" -ForegroundColor Cyan
        $customInput = Read-Host "Presiona Enter para confirmar v$defaultTarget o escribe una version diferente (ej. 1.3.0)"
        if (-not [string]::IsNullOrWhiteSpace($customInput)) {
            $TargetVersion = $customInput.Trim().TrimStart('v', 'V')
        } else {
            $TargetVersion = $defaultTarget
        }
    } else {
        $TargetVersion = $defaultTarget
    }
}

if (-not [string]::IsNullOrWhiteSpace($TargetVersion)) {
    $TargetVersion = $TargetVersion.Trim().TrimStart('v', 'V')
}

Write-Host "[2/6] Preparando release para: v$TargetVersion" -ForegroundColor Green

# 3. Comprobar binarios locales
Write-Host "[3/6] Verificando componentes y motores locales..." -ForegroundColor Yellow
$binaries = @("yt-dlp.exe", "deno.exe", "ffmpeg.exe", "ffprobe.exe", "ffplay.exe")
foreach ($bin in $binaries) {
    $binPath = Join-Path $repoRoot $bin
    if (Test-Path $binPath) {
        $sizeMb = [math]::Round(((Get-Item $binPath).Length / 1048576), 1)
        Write-Host "  [OK] $bin presente ($sizeMb MB)" -ForegroundColor Gray
    } else {
        Write-Warning "  [FALTA] $bin no se encuentra en el directorio raiz."
    }
}

if ($DryRun) {
    Write-Host "`n[DryRun] Validando i18n y pruebas unitarias en Release..." -ForegroundColor Magenta
    Push-Location $repoRoot
    try {
        & (Join-Path $scriptDir "Verify-I18n.ps1")
        if ($LASTEXITCODE -ne 0) {
            throw "La verificacion i18n fallo en modo DryRun."
        }
        dotnet test CazadorYTM.slnx --configuration Release --nologo
        if ($LASTEXITCODE -ne 0) {
            throw "Las pruebas unitarias fallaron en modo DryRun."
        }
        Write-Host "  [OK] i18n y pruebas unitarias pasaron satisfactoriamente." -ForegroundColor Green
    }
    finally {
        Pop-Location
    }
    Write-Host "[DryRun] Completado. No se modificaron archivos ni Git." -ForegroundColor Magenta
    exit 0
}

# Verificar arbol de trabajo limpio y que el tag destino no exista
Push-Location $repoRoot
try {
    $dirtyStatus = git status --porcelain
    if (-not [string]::IsNullOrWhiteSpace($dirtyStatus)) {
        throw "El arbol de trabajo tiene cambios sin confirmar. Haz commit o stash antes de ejecutar New-WeeklyRelease.ps1."
    }
    $targetTagCheck = git tag -l "v$TargetVersion"
    if (-not [string]::IsNullOrWhiteSpace($targetTagCheck)) {
        throw "La etiqueta Git 'v$TargetVersion' ya existe. Elige una version diferente."
    }
}
finally {
    Pop-Location
}

# 4. Actualizar version en codigo fuente y proyectos
Write-Host "[4/6] Sincronizando numeros de version a $TargetVersion..." -ForegroundColor Yellow

# Actualizar Constants.cs
$newConstants = $constantsContent -replace 'public const string AppVersion = "[0-9]+\.[0-9]+(?:\.[0-9]+){0,2}";', "public const string AppVersion = `"$TargetVersion`";"
[System.IO.File]::WriteAllText($constantsFile, $newConstants, [System.Text.Encoding]::UTF8)

# Actualizar CazadorYTM.Core.csproj
$coreContent = [System.IO.File]::ReadAllText($coreCsproj, [System.Text.Encoding]::UTF8)
$newCoreContent = [System.Text.RegularExpressions.Regex]::Replace($coreContent, '<Version>[^<]+</Version>', "<Version>$TargetVersion</Version>")
[System.IO.File]::WriteAllText($coreCsproj, $newCoreContent, [System.Text.Encoding]::UTF8)

# Actualizar CazadorYTM.Gui.csproj
$guiContent = [System.IO.File]::ReadAllText($guiCsproj, [System.Text.Encoding]::UTF8)
$newGuiContent = [System.Text.RegularExpressions.Regex]::Replace($guiContent, '<Version>[^<]+</Version>', "<Version>$TargetVersion</Version>")
[System.IO.File]::WriteAllText($guiCsproj, $newGuiContent, [System.Text.Encoding]::UTF8)

# Actualizar app.manifest (formato Win32 de 4 segmentos)
if (Test-Path $appManifest) {
    $verParts = $TargetVersion.Split('.')
    $manifestVersion = if ($verParts.Length -eq 3) { "$TargetVersion.0" } else { $TargetVersion }
    $manifestContent = [System.IO.File]::ReadAllText($appManifest, [System.Text.Encoding]::UTF8)
    $newManifestContent = [System.Text.RegularExpressions.Regex]::Replace($manifestContent, '<assemblyIdentity\s+version="[^"]+"', "<assemblyIdentity version=`"$manifestVersion`"")
    $utf8NoBomManifest = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($appManifest, $newManifestContent, $utf8NoBomManifest)
    Write-Host "  [OK] app.manifest sincronizado a $manifestVersion" -ForegroundColor Gray
}

# Sincronizar la version visible en la guia incluida en el paquete (README.html)
$readmeHtmlFile = Join-Path $repoRoot "README.html"
if (Test-Path $readmeHtmlFile) {
    $readmeContent = [System.IO.File]::ReadAllText($readmeHtmlFile, [System.Text.Encoding]::UTF8)
    $newReadmeContent = [System.Text.RegularExpressions.Regex]::Replace($readmeContent, 'v[0-9]+\.[0-9]+(?:\.[0-9]+){0,2}', "v$TargetVersion")
    if ($newReadmeContent -notmatch [System.Text.RegularExpressions.Regex]::Escape("v$TargetVersion")) {
        throw "README.html no contiene la version v$TargetVersion tras la sincronizacion."
    }
    if ($newReadmeContent -ne $readmeContent) {
        $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($readmeHtmlFile, $newReadmeContent, $utf8NoBom)
        Write-Host "  [OK] README.html sincronizado a v$TargetVersion" -ForegroundColor Gray
    }
} else {
    Write-Warning "README.html no encontrado; se omite la sincronizacion de la guia."
}

# Asegurar notas de version en docs/releases/
$releasesDir = Join-Path $repoRoot "docs\releases"
if (-not (Test-Path $releasesDir)) {
    New-Item -ItemType Directory -Path $releasesDir -Force | Out-Null
}
$releaseNotesFile = Join-Path $releasesDir "v$TargetVersion.md"
if (-not (Test-Path $releaseNotesFile)) {
    $nl = [Environment]::NewLine
    $notes = "## Cazador YTM v$TargetVersion" + $nl + $nl
    $notes += "Lanzamiento semanal con actualizacion de motores y mejoras de estabilidad." + $nl + $nl
    $notes += "### Novedades y Componentes:" + $nl
    $notes += "- Motores actualizados: yt-dlp, Deno y suite completa de FFmpeg al dia." + $nl
    $notes += "- Mejoras continuas: Optimizaciones de rendimiento y estabilidad." + $nl
    [System.IO.File]::WriteAllText($releaseNotesFile, $notes, [System.Text.Encoding]::UTF8)
    Write-Host "  [OK] Creada plantilla de notas: docs/releases/v$TargetVersion.md" -ForegroundColor Gray
}

# 5. Ejecutar verificacion i18n y suite de pruebas unitarias
Write-Host "[5/6] Verificando paridad i18n y ejecutando pruebas unitarias en modo Release..." -ForegroundColor Yellow
Push-Location $repoRoot
try {
    & (Join-Path $scriptDir "Verify-I18n.ps1")
    if ($LASTEXITCODE -ne 0) {
        throw "La verificacion i18n fallo. Abortando release."
    }
    dotnet test CazadorYTM.slnx --configuration Release --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Las pruebas unitarias fallaron. Abortando release para proteger la integridad del proyecto."
    }
    Write-Host "  [OK] i18n y pruebas unitarias pasaron satisfactoriamente." -ForegroundColor Green
}
finally {
    Pop-Location
}

# 6. Commit y creacion de tag en Git
Write-Host "[6/6] Creando commit y etiqueta Git v$TargetVersion..." -ForegroundColor Yellow
Push-Location $repoRoot
try {
    git add src/CazadorYTM.Core/Constants.cs src/CazadorYTM.Core/CazadorYTM.Core.csproj src/CazadorYTM.Gui/CazadorYTM.Gui.csproj src/CazadorYTM.Gui/app.manifest docs/releases/ README.html CHANGELOG.html
    if ($LASTEXITCODE -ne 0) { throw "git add fallo." }
    $stagedDiff = git diff --cached --name-only
    if (-not [string]::IsNullOrWhiteSpace($stagedDiff)) {
        git commit -m "chore: bump version to v$TargetVersion"
        if ($LASTEXITCODE -ne 0) { throw "git commit fallo." }
    } else {
        Write-Host "  [INFO] Las versiones ya estaban sincronizadas; no se requirio commit adicional." -ForegroundColor Gray
    }
    git tag "v$TargetVersion"
    if ($LASTEXITCODE -ne 0) { throw "git tag fallo." }
    Write-Host "  [OK] Commit y Tag v$TargetVersion creados localmente." -ForegroundColor Green

    $doPush = $Push
    if (-not $doPush -and [Environment]::UserInteractive) {
        $response = Read-Host "`n¿Deseas subir el release a GitHub (origin main y tags) ahora mismo? (S/n)"
        if ([string]::IsNullOrWhiteSpace($response) -or $response -match '^[sSyY]') {
            $doPush = $true
        }
    }

    if ($doPush) {
        Write-Host "Subiendo a GitHub (origin HEAD y tags)..." -ForegroundColor Cyan
        git push origin HEAD --tags
        if ($LASTEXITCODE -ne 0) { throw "git push fallo." }
        Write-Host "[EXITO] Push completado. GitHub Actions ha iniciado la compilacion del release." -ForegroundColor Green
    } else {
        Write-Host "`nPara publicar este release en GitHub posteriormente, ejecuta:" -ForegroundColor Cyan
        Write-Host "  git push origin HEAD --tags" -ForegroundColor White
    }
}
finally {
    Pop-Location
}

Write-Host "`nProceso de release finalizado exitosamente." -ForegroundColor Green
