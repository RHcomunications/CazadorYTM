# Guía de Contribución para Cazador YTM

> **English:** You can also read this guide in [CONTRIBUTING.md](CONTRIBUTING.md).

¡Gracias por ayudar a mejorar **Cazador YTM**! Por favor lee esta guía breve antes de abrir un pull request para asegurarte de que tus cambios respeten la arquitectura, la accesibilidad y el flujo de pruebas del proyecto.

---

## 1. Requisitos previos

- **Sistema operativo:** Windows 10/11 (aplicación de escritorio WPF sobre `.NET 10`).
- **SDK:** [.NET 10 SDK](https://dotnet.microsoft.com/).
- **Motores externos (solo para ejecutar la app o probar descargas reales):** `yt-dlp.exe`, `ffmpeg.exe`, `ffprobe.exe`, `ffplay.exe` y `deno.exe` en la raíz del repositorio (no hacen falta para las pruebas unitarias).

## 2. Compilar y probar

Ejecuta estos comandos desde la raíz del repositorio:

```powershell
# Compilar la solución en Release
dotnet build CazadorYTM.slnx -c Release

# Ejecutar toda la suite de pruebas unitarias (Core + GUI)
dotnet test CazadorYTM.slnx -c Release --nologo

# Verificar paridad estricta 100% entre español e inglés
powershell -ExecutionPolicy Bypass -File scripts\Verify-I18n.ps1

# Ejecutar la aplicación de escritorio
dotnet run --project src\CazadorYTM.Gui -c Release
```

## 3. Estructura del repositorio

| Ruta | Responsabilidad |
|---|---|
| `src/CazadorYTM.Core/` | Lógica de negocio, motor de descargas, metadatos, cookies, configuración, diagnóstico, clasificación de errores, verificador de archivos e i18n. |
| `src/CazadorYTM.Gui/` | Interfaz WPF (MVVM), ViewModels, Views (`.xaml`), ayudantes de teclado/accesibilidad, logs y notificaciones. |
| `tests/CazadorYTM.Tests/` | Pruebas unitarias de Core (sin red ni GUI). |
| `tests/CazadorYTM.Gui.Tests/` | Pruebas unitarias de GUI/ViewModels con `WpfTestHost` (sin red). |
| `lang/es.json` y `lang/en.json` | Textos localizados (**paridad 100% obligatoria**). |
| `scripts/` | Scripts de verificación y automatización de releases (`Verify-I18n.ps1`, `New-WeeklyRelease.ps1`). |
| `docs/releases/` | Notas de versión (`v<Version>.md`). |

## 4. Reglas no negociables del proyecto

1. **Paridad bilingüe i18n estricta (`lang/es.json` ↔ `lang/en.json`)**
   - No dejes textos visibles para el usuario escritos en duro en C# o XAML.
   - Añade cada clave nueva simultáneamente en `lang/es.json` y `lang/en.json` en el mismo commit.
   - Ejecuta siempre `scripts/Verify-I18n.ps1` antes de hacer commit.

2. **Accesibilidad primero (WCAG 2.2 AA y NVDA)**
   - Todo control interactivo debe ser accesible y operable por teclado sin trampas de foco.
   - Usa `AutomationProperties.Name` / `LabeledBy` y `HelpText` localizados para lectores de pantalla (NVDA, JAWS y Narrador de Windows).
   - Evita anuncios duplicados (revisa cómo se usan `AccessibilityAnnouncer` y `LiveRegion`).
   - Los atajos estándar de Windows/WPF (como `PgUp`/`PgDn` saltando de 5 en 5) son intencionales: pregunta antes de cambiarlos.

3. **Comprobar el artefacto real en disco antes de declarar fallo**
   - Nunca reportes una descarga o conversión como fallida basándote solo en un código de salida distinto de 0 sin verificar antes el archivo real en disco.
   - `--print-to-file after_move:filepath` lo agrega exclusivamente `YtDlpArgumentBuilder`: **no** desbloquees `--print`, `--print-to-file` ni `--verbose` en `rawArgs`.

4. **Seguridad y privacidad**
   - Nunca guardes en logs ni subas al repositorio cookies, tokens (`SAPISID`, `LOGIN_INFO`, `Bearer`), credenciales de proxy ni rutas reales del perfil de usuario.
   - Reutiliza `Helpers.SanitizeLogMessage` y `DiagnosticReportService.SanitizeText`.
   - **No** modifiques `AppUpdaterService` ni `apply_update.bat` sin revisión explícita del mantenedor y pruebas en rutas con espacios y acentos.

5. **Pruebas unitarias y cambios quirúrgicos**
   - Mantén cada cambio pequeño y enfocado en una sola tarea o bug.
   - Agrega o actualiza pruebas en `CazadorYTM.Tests` o `CazadorYTM.Gui.Tests` por cada arreglo o nueva funcionalidad.
   - Toda la suite debe pasar en `Release` (`dotnet test CazadorYTM.slnx -c Release`) sin errores ni pruebas omitidas.

6. **Dependencias**
   - No mezcles actualizaciones mayores incompatibles (como `Microsoft.Extensions.Logging` 11.x sobre `.NET 10`) sin discusión previa.

## 5. Flujo para Pull Requests

1. Haz un fork del repositorio y crea una rama desde `main` (por ejemplo `fix/mi-arreglo` o `feat/mi-funcion`).
2. Usa commits pequeños y claros con estilo Conventional Commits (`fix(downloads): ...`, `feat(a11y): ...`, `test(...): ...`).
3. Ejecuta:
   - `powershell -ExecutionPolicy Bypass -File scripts\Verify-I18n.ps1`
   - `dotnet test CazadorYTM.slnx -c Release --nologo`
4. En la descripción del PR indica claramente:
   - **Qué cambiaste y por qué**.
   - **Qué probaste** (pruebas automáticas y/o manuales).
   - **Qué NO pudiste probar** (especialmente descargas reales por red o verificación auditiva con NVDA).
5. **No** crees etiquetas Git ni modifiques workflows de release dentro de un PR.

## 6. Cómo reportar errores

Al abrir un issue por un problema de descarga o accesibilidad, incluye:
- Versión de la app, versión de Windows y lector de pantalla (si aplica).
- El archivo sanitizado `_DIAGNOSTICO_DESCARGA.txt` (se genera automáticamente junto a las descargas fallidas o en `%LOCALAPPDATA%\CazadorYTM\`) — **nunca compartas tu `cookies.txt`**.
- Comportamiento esperado frente al real y pasos para reproducirlo.

¡Gracias por contribuir a herramientas musicales accesibles y fiables!
