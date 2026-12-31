# Diagnóstico Fase 1 — Falsos negativos en descargas y rutas hermanas

- **Repositorio:** `RHcomunications/CazadorYTM`
- **Commit base:** `e0e56c3` (`main`)
- **Fecha:** 31 de diciembre de 2026
- **Versiones de binarios locales detectadas:** `yt-dlp 2026.08.19`, `ffmpeg N-127197-gf0c2c00a62-20261004`
- **Estado:** Fase 1 completa (solo lectura y diagnóstico; **sin cambios de código ni commits**).

---

## 1. Mapa del flujo de descargas (UI → subproceso)

1. **`DownloadViewModel`** (`src/CazadorYTM.Gui/ViewModels/DownloadViewModel.cs`)
   - Entrada manual / Radar / Reintento → `SearchAndAnalyze()` (`:350`) → `MetadataService.GetMetadataAsync(...)` (`:371`).
   - Descarga individual → `StartSingleDownloadAsync()` (`:497`) → `Task.Run(() => DownloadEngine.DownloadItem(...))` (`:520`).
   - Lote → `StartBatchDownloadAsync()` (`:660`) → `DownloadEngine.DownloadItem(...)` (`:749`), con concurrencia acotada (`1..5`) y `CleanupFailedDownloadArtifacts(...)` (`:912`).
   - Reintento desde Historial → `HistoryViewModel.RetryDownload()` (`HistoryViewModel.cs:535`) → `MainViewModel` (`MainViewModel.cs:82`) carga el texto en `DownloadVM.InputText` (no descarga automáticamente ni comprueba si ya existe el archivo válido).
   - Portapapeles → `OnClipboardLinkDetected()` (`:221`) pega la URL en `InputText`.
2. **`DownloadEngine`** (`src/CazadorYTM.Core/Services/DownloadEngine.cs`)
   - `DownloadItem()` (`:640`): construye `outputTemplate` (`%(title)s.%(ext)s` o `{idx:D2} - %(title)s.%(ext)s`), invoca `DownloadWithRetry()` (`:558`).
   - `DownloadWithRetry()` (`:558`): hasta `Constants.MaxRetries` (`3`), lanza/reintenta si `downloadFunc` devuelve `!= 0`. Si captura `NonRetryableDownloadError`, `FileNotFoundException`, `UnauthorizedAccessException` o `NoResultsFound`, retorna `false` sin reintentar.
   - `SearchAndDownloadCore()` (`:509`): busca metadatos con `MetadataService.GetMetadata(...)`, puntúa y elige el primero, y delega en `DownloadUrlCore(...)`.
   - `DownloadUrlCore()` (`:298`): construye argumentos con `YtDlpArgumentBuilder.Build(...)`, ejecuta `ProcessRunner.RunAsync(...)` (`:422`), captura líneas de stdout/stderr, busca ruta mediante `TryExtractFilePathFromLine()` (`:27`, usado en `:358`), marca `nonRetryableFound` (`:401-403`), llama `ResolveDownloadOutcome()` (`:461`) solo si `!runResult.TimedOut` (`:459`), y lanza `NonRetryableDownloadError` si `retCode != 0 && nonRetryableFound` (`:471`).
   - `ResolveDownloadOutcome()` (`:76`): valida `IsUsableOutputFile(candidate)` (`:98`). Si `exitCode == 0`, falla con `(1, "", false)` si `IsUsableOutputFile` es falso. Si `exitCode != 0`, **solo recupera si `!nonRetryableFound && IsUsableOutputFile(candidate)`** (`:126`) y pasa `FileVerifier.VerificarArchivo(..., deepVerify: false).Ok` (o `Length > 1024` si no hay `ffprobe`).
   - `CleanupTempFiles()` (`:152`): borra `*.part`, `*.vtt`, `*.meta`, `*.live_chat.json*`, `_ERRORES_DE_DESCARGA.txt` por prefijo.
3. **`ProcessRunner`** (`src/CazadorYTM.Core/Services/ProcessRunner.cs`)
   - Captura stdout y stderr en `StringBuilder` con tope de `4 MB` (`DefaultMaxCapturedChars = 4 * 1024 * 1024`, `:25`), usando `ArgumentList` (sin shell).
   - Timeout: `Kill(entireProcessTree: true)`, `TimedOut = true`, `ExitCode = -999` (`:154-155`).
   - Cancelación: `Canceled = true` (`:144`).
4. **`DownloadErrorClassifier`** (`src/CazadorYTM.Core/Services/DownloadErrorClassifier.cs`)
   - `DetectCategory()` (`:178`): si `exitCode == -999` devuelve `NetworkError` (`:180-183`). Luego evalúa patrones por orden fijo sobre todo `stderr` en minúsculas: `GeoBlocked` → `CookiesExpiredOrInvalid` → `AgeOrLoginRequired` → `VideoUnavailableOrPrivate` → `FfmpegMissingOrError` → `DiskFullOrInvalidPath` → `YtDlpOutdated` → `NetworkError` → `Unknown`.
   - `ExtractRelevantErrorExcerpt()` (`:301`): toma solo las **últimas 2 líneas** que contengan `error`/`failed`.
5. **`YtDlpArgumentBuilder`** (`src/CazadorYTM.Core/Services/YtDlpArgumentBuilder.cs`)
   - Siempre incluye `--ignore-config`, `--concurrent-fragments 5`, `--embed-metadata`, `--no-mtime`, `--no-warnings`, `--newline` (`:30-37`).
   - Si no es `wav`: `--embed-thumbnail --convert-thumbnails jpg` (`:40-44`).
   - Limpieza de títulos con `--parse-metadata title:<pattern>:` (`:46-49`).
   - Si `embedLyrics` y `SupportsEmbeddedSubtitles(formatType)` (`mp4`, `mkv`, `webm`, `m4a`): `--embed-subs --write-subs --sub-langs es.*,en.*,-live_chat` (`:51-54`).
   - Confirmado en `yt-dlp.exe 2026.08.19 --help`: existe `--print [WHEN:]TEMPLATE` y `--print-to-file [WHEN:]TEMPLATE FILE`, ambos con soporte para `after_move:filepath` (nota: `--print` implica `--quiet` y `--simulate` salvo `--no-simulate` o etapa `after_move`; `--print-to-file` permite escribir la ruta final a un archivo temporal sin romper el progreso de stdout).
6. **`LogService`** (`src/CazadorYTM.Gui/Services/LogService.cs`) y **`DiagnosticReportService`** (`src/CazadorYTM.Core/Services/DiagnosticReportService.cs`)
   - `LogService` escribe en `Path.Combine(Helpers.GetBaseDir(), "casador.log")` (`:26`), con `AutoFlush = false` (`:44`) y `_flushTimer` de 200 ms (`:83`).
   - **Todos** los `catch` en constructor (`:34`), `Flush()` (`:55`), `Log()` (`:85`), `RotateLogLocked()` (`:105, :108, :126, :132`), `GetAllLogsText()` (`:148, :158`) y `ExportLogs()` (`:176`) tragan la excepción en silencio. Si el directorio base no es escribible o el archivo está bloqueado, no hay ni log ni aviso.
   - `DiagnosticReportService.SanitizeText()` (`:105`) redacta líneas Netscape, credenciales de proxy, `Cookie`/`Set-Cookie`, tokens (`SAPISID`, `LOGIN_INFO`, etc.), `Bearer`, `SAPISIDHASH`, query params sensibles y `<USERPROFILE>`.

---

## 2. Inventario de TODAS las rutas de descarga

| # | Ruta / Fuente | Punto de entrada (`archivo:línea`) | Pasa por `DownloadItem` | Formatos | Carpeta destino | Cómo decide éxito hoy | ¿Verifica artefacto real en disco antes de declarar fallo? |
|---|---|---|---|---|---|---|---|
| 1 | Entrada manual (URL o búsqueda, 1 pista) | `DownloadViewModel.cs:497` (`StartSingleDownloadAsync`) | Sí (`:520`) | `mp3, flac, m4a, wav, opus, mp4` | `DestinationFolder` | `ok && exitCode == 0 && File.Exists(resolvedPath)` (`DownloadEngine.cs:726-727`) | **Parcial/Rota**: bloqueada por `nonRetryableFound`, `.part` hermano, fallo de regex y timeout |
| 2 | Selección múltiple de búsqueda (lote sin carpeta propia) | `DownloadViewModel.cs:433` → `:660` (`StartBatchDownloadAsync`) | Sí (`:749`) | `mp3, flac, m4a, wav, opus, mp4` | `DestinationFolder` | Igual que #1; contador `successCount` sin reconciliar contra disco | **No** (no reconcilia al final del lote) |
| 3 | Lista de reproducción / álbum YT o YTM (lote en subcarpeta) | `DownloadViewModel.cs:416` → `:660` | Sí (`:749`) | `mp3, flac, m4a, wav, opus, mp4` | `DestinationFolder\<playlistTitle>` | Igual que #2 | **No** |
| 4 | Archivo de lista `.txt`/`.csv` desde disco | `DownloadViewModel.cs:303` (`LoadListFileFromPath`) → `:660` | Sí (`:749`) | `mp3, flac, m4a, wav, opus, mp4` | `DestinationFolder\<nombreArchivo>` | Igual que #2 | **No** (además títulos repetidos comparten el mismo `%(title)s.%(ext)s`) |
| 5 | Radar YTM → "Enviar a descarga" (`Ctrl+Shift+D`) | `RadarViewModel.cs:884` → `MainViewModel.cs:91` → `DownloadViewModel.cs:229` → `SubmitInput` | Sí (vía #1 o #2/#3) | Elegido en diálogo de formato | `DestinationFolder` (o subcarpeta si lista) | Igual que #1 / #2 | **Parcial/Rota** (hereda `DownloadEngine`) |
| 6 | Reintento desde Biblioteca / Historial | `HistoryViewModel.cs:535` → `MainViewModel.cs:82` | Sí, solo cuando el usuario pulsa descargar | El seleccionado | `DestinationFolder` | Igual que #1; no comprueba si el archivo ya existe y es válido | **No** |
| 7 | Enlace detectado en portapapeles | `DownloadViewModel.cs:221` (`OnClipboardLinkDetected`) | Sí, al pulsar descargar | El seleccionado | `DestinationFolder` | Igual que #1 | **Parcial/Rota** (hereda `DownloadEngine`) |

> No existen otras llamadas a `DownloadEngine.DownloadUrl`, `DownloadEngine.SearchAndDownload` ni `DownloadEngine.DownloadItem` fuera de `DownloadViewModel.cs:520` y `:749`.

---

## 3. Inventario de "declaraciones de fracaso" (dentro y fuera de descargas)

| Componente | Ubicación (`archivo:línea`) | Qué comprueba antes de declarar fracaso | Problema encontrado |
|---|---|---|---|
| `DownloadEngine.ResolveDownloadOutcome` | `DownloadEngine.cs:76-147` | `exitCode`, `!nonRetryableFound`, `IsUsableOutputFile(candidate)`, `FileVerifier` | **H1**: `nonRetryableFound` bloquea la recuperación aunque el archivo sea válido. **H2**: `File.Exists(path + ".part")` invalida archivos completos si hay un `.part` huérfano o concurrente. **H3**: depende de regex sobre texto humano; si falta, cae en plantilla con `%(`. |
| `DownloadEngine.DownloadUrlCore` | `DownloadEngine.cs:459-473` | `!runResult.TimedOut` y `nonRetryableFound` | **H4**: si `TimedOut`, salta `ResolveDownloadOutcome` y deja `exitCode = -999`. Además lanza `NonRetryableDownloadError` sin mirar si el archivo ya está válido en disco. |
| `DownloadEngine.DownloadItem` | `DownloadEngine.cs:726-749` | `ok && exitCode == 0 && File.Exists(resolvedPath)` | **H5**: sin búsqueda de respaldo en la carpeta de destino ni validación de archivo real antes de devolver fallo. |
| `DownloadViewModel` (lote) | `DownloadViewModel.cs:798-880` | Solo `res.Success` por cada tarea | Sin reconciliación final contra disco; un falso negativo no entra al Historial y llama a `CleanupFailedDownloadArtifacts`. |
| `DownloadErrorClassifier.DetectCategory` | `DownloadErrorClassifier.cs:178-219` | Primer match por orden fijo en todo `stderr` | `exitCode == -999` → siempre `NetworkError`. Un `ERROR` secundario con `http error 404` (miniatura) → `VideoUnavailableOrPrivate`. `unauthorized` → `CookiesExpiredOrInvalid`. `no such file or directory` → `DiskFullOrInvalidPath`. |
| `RadarService.FetchRadarItemsFromYtDlpAsync` | `RadarService.cs:135-149` | Exige `runResult.Success` | Lanza excepción aunque `stdout` tuviera JSON válido parcial/completo. |
| `RadarService.FetchPlaylistTracksFromYtDlpAsync` | `RadarService.cs:288-299` | Exige `runResult.Success` | Igual que arriba. |
| `RadarService.GetStreamUrlAsync` | `RadarService.cs:418-429` | Exige `runResult.Success` | Si `yt-dlp` imprimió una URL válida pero salió con código `1` por advertencia/error secundario, la descarta y devuelve `null`. |
| `MetadataService.GetMetadataFromYtdlp` | `MetadataService.cs:375-383` | **Patrón de referencia**: registra aviso si `ExitCode != 0` y **parsea `StandardOutput` igualmente**. | Correcto; sirve de modelo para `RadarService`. |
| `FileVerifier.VerificarArchivo` | `FileVerifier.cs:126-182` | `RunFfprobe` (`null` si `TimedOut` o `OutputTruncated`), luego exige `audioStream` | `ResultadoArchivo.Ok` es `Errores.Count == 0` (`ResultadoArchivo.cs:20`). Un video válido sin stream de audio se marca como error/corrupto; si `ffprobe` se trunca o tarda >10s devuelve `null` y dice "posible corrupción total". |
| `AudioTranscodeCache.TryTranscodeToTempWavAsync` | `AudioTranscodeCache.cs:76` | Exige `runResult.Success && File.Exists(tempWav) && Length > 0` | Si `ffmpeg` devolvió código != 0 tras generar un WAV utilizable, borra el WAV y devuelve `null`. |
| `BinaryUpdater` (`GetLocalYtdlpVersion`, `GetLocalDenoVersion`, `GetLocalFfmpegVersion`) | `BinaryUpdater.cs:173, :190, :218` | Exige `result.Success` | Si el binario imprime versión pero devuelve código != 0, reporta `null` (no instalado / versión desconocida). |
| `LogService` | `LogService.cs:26, :34, :44, :55, :83, :85` | Ninguna (traga excepciones en silencio) | Si el directorio base no es escribible o `casador.log` está bloqueado, el log desaparece sin avisar al usuario. `AutoFlush = false` con timer de 200 ms puede perder líneas si el proceso cierra abruptamente. |
| `AppUpdaterService` | `src/CazadorYTM.Core/Services/AppUpdaterService.cs` | **Solo documentado** (no se toca en esta tanda por regla del proyecto) | No se encontraron llamadas directas a `ProcessRunner.RunAsync` en `AppUpdaterService.cs`. |

---

## 4. Evaluación de hipótesis (H1–H5)

| Hipótesis | Estado | Evidencia exacta en el código (`e0e56c3`) |
|---|---|---|
| **H1 (crítica)**: `nonRetryableFound` bloquea la recuperación y lanza error aunque el archivo sea válido | **CONFIRMADA** | `DownloadEngine.cs:401-403` marca `nonRetryableFound = true` para cualquier línea que no empiece por `[download]` y contenga un patrón de `NonRetryablePatterns` (`:67-74`, ej. `http error 404`, `video unavailable`). Luego `:126` exige `!nonRetryableFound` para recuperar el archivo, y `:471` lanza `NonRetryableDownloadError` sin comprobar si el archivo final existe y decodifica. |
| **H2 (crítica)**: Un `.part` hermano invalida un archivo completo | **CONFIRMADA** | `DownloadEngine.cs:108`: `if (!File.Exists(path) || File.Exists(path + ".part")) return false;` se ejecuta tanto para `exitCode == 0` (`:121`) como para la recuperación (`:126`). No distingue si el `.part` es huérfano/viejo o de otra descarga concurrente. |
| **H3 (alta)**: Dependencia de regex sobre texto humano para hallar la ruta | **CONFIRMADA** | `TryExtractFilePathFromLine` (`DownloadEngine.cs:27-64`, llamado en `:358`) es la única forma de obtener `finalFilepath`. Si la línea falta o cambia, `candidate` queda en `outputTemplate` (`%(title)s.%(ext)s`), rechazado por `:101` (`Contains("%(")`), terminando en `"Archivo no encontrado tras la descarga."` (`:749`). |
| **H4 (alta)**: El timeout no comprueba el disco y se clasifica como error de red | **CONFIRMADA** | `DownloadEngine.cs:459` salta `ResolveDownloadOutcome` cuando `runResult.TimedOut` es `true`. `ProcessRunner.cs:155` fija `ExitCode = -999`. `DownloadErrorClassifier.cs:180-183` devuelve siempre `NetworkError` ("No se pudo conectar con YouTube"). |
| **H5 (media)**: `DownloadItem` no tiene verificación de respaldo en carpeta destino | **CONFIRMADA** | `DownloadEngine.cs:726-727` exige `ok && exitCode == 0 && File.Exists(resolvedPath)` y nunca inspecciona la carpeta destino en busca del archivo recién creado/modificado. |
| **Log silencioso** | **CONFIRMADA** | `LogService.cs:26` abre `casador.log` en `Helpers.GetBaseDir()` y `:34, :55, :85, :105, :108, :126, :132, :148, :158, :176` tragan toda excepción sin avisar. |

---

## 5. Qué se pudo reproducir y qué NO

### Confirmado localmente en esta máquina
- Lectura completa del código relevante en el commit `e0e56c3`.
- Confirmación de binarios empaquetados locales: `yt-dlp 2026.08.19` y `ffmpeg N-127197-gf0c2c00a62-20261004`.
- Confirmación en `yt-dlp.exe --help` de que `--print` y `--print-to-file` soportan `after_move:filepath`.
- Confirmación por análisis estático exacto de H1, H2, H3, H4, H5, el silenciamiento de `LogService` y los casos hermanos en `RadarService`, `FileVerifier`, `AudioTranscodeCache` y `BinaryUpdater`.

### **NO reproducido en esta Fase 1** (motivo explícito)
- Descargas reales por red contra **YouTube Music, YouTube (General), SoundCloud, Universal (yt-dlp) y URL directa de terceros** en la matriz de 6 formatos (`mp3, m4a, opus, flac, wav, mp4`): no hay acceso a red en el entorno de ejecución de comandos sandboxed y no se ejecutaron descargas en vivo con cookies reales de Rodrigo.
- Casos límite en vivo con descargas concurrentes reales (5 hilos), cancelación a mitad, emojis/comillas/corchetes en títulos reales y rutas largas: pendientes de la matriz de pruebas unitarias sin red en Fase 2 + prueba real de Rodrigo con su conexión/cookies.
- Verificación auditiva con **NVDA**: solo Rodrigo puede confirmarla de oído.

---

## 6. Propuesta de arreglo (Fase 2) — orden y riesgo

| Orden | Tarea (1 commit por tarea) | Archivos principales | Riesgo |
|---|---|---|---|
| 1 | **Instrumentación y diagnóstico visible**: bloque diagnóstico por descarga, `_DIAGNOSTICO_DESCARGA.txt` (sanitizado), bandera de modo diagnóstico (`--verbose` sin `--no-warnings`, apagada por defecto), y **aviso + fallback de `LogService`** cuando `GetBaseDir()` no sea escribible + flush en errores. Pruebas de redacción de cookies. | `LogService.cs`, `DownloadEngine.cs`, `DiagnosticReportService.cs`, `es.json`/`en.json` | Bajo |
| 2 | **Regla única de verificación de artefacto en `DownloadEngine`**: usar `--print-to-file after_move:filepath <tmp>` (con fallback a instantánea de carpeta antes/después); comprobar existencia, tamaño > 0, `.part` activo vs huérfano, `ffprobe` (o tamaño si no hay `ffprobe`). Permitir recuperación incluso con `nonRetryableFound` o `TimedOut` si el archivo real es válido. Evitar reintentos cuando el archivo ya es válido. | `DownloadEngine.cs`, `YtDlpArgumentBuilder.cs` | Medio |
| 3 | **Mensajes honestos en `DownloadErrorClassifier`**: distinguir fallo de motor con archivo válido vs sin archivo, timeout con/sin archivo, y evitar atribuir `http error 404` de miniatura a "video no disponible". Paridad `es.json`/`en.json` + botón localizado para abrir `_DIAGNOSTICO_DESCARGA.txt` con `AutomationProperties.Name`/`HelpText`. | `DownloadErrorClassifier.cs`, `DownloadViewModel.cs`, `DownloadView.xaml`, `es.json`/`en.json` | Bajo |
| 4 | **Reconciliación de lote, historial y limpieza segura en `DownloadViewModel`**: reconciliar al final contra disco, registrar siempre en Historial si el archivo es válido, no limpiar artefactos en falso negativo, y no re-descargar en reintento si ya existe archivo válido (o advertir). | `DownloadViewModel.cs`, `HistoryViewModel.cs` | Medio |
| 5 | **Rutas hermanas fuera de descargas**: `RadarService.GetStreamUrlAsync` (aceptar URL válida aunque `ExitCode != 0`), `FileVerifier` (no marcar video sin audio como corrupto total y distinguir timeout/truncado de corrupción), `AudioTranscodeCache` (validar WAV generado con `ffprobe`/tamaño si `ExitCode != 0`), `BinaryUpdater` (parsear versión impresa aunque `ExitCode != 0`). No tocar `AppUpdaterService` ni `apply_update.bat`. | `RadarService.cs`, `FileVerifier.cs`, `AudioTranscodeCache.cs`, `BinaryUpdater.cs` | Bajo-Medio |
| 6 | **Pruebas unitarias sin red ni GUI**: cubrir exit 1 + archivo válido, `.part` viejo vs activo, exit 0 sin archivo, timeout + archivo válido, `nonRetryableFound` + archivo válido, lote mixto con contador real, redacción de cookies en diagnóstico, `LogService` no escribible, y rutas hermanas. | `tests/CazadorYTM.Tests/*`, `tests/CazadorYTM.Gui.Tests/*` | Bajo |

---

## 7. Qué necesito de Rodrigo para seguir

1. **Aprobación** de este informe y del orden de los 6 commits propuestos para la Fase 2.
2. Si tienes una **URL o fuente concreta** donde viste el falso negativo (y el formato elegido), pásamela o dime si prefieres activar primero el commit 1 (diagnóstico + `_DIAGNOSTICO_DESCARGA.txt`) para capturarlo con tu conexión real.
3. Confirmación de si `FileVerifier` debe aceptar videos sin audio como **aviso** (`Advertencias`) en lugar de **error** (`Errores`).
4. Confirmación de que al terminar la Fase 2 harás la pasada de oído con **NVDA** sobre el botón y los anuncios nuevos antes de hacer push o tag.
