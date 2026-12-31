# Contributing to Cazador YTM

> **Español:** También puedes leer esta guía en [CONTRIBUTING.es.md](CONTRIBUTING.es.md).

Thank you for helping improve **Cazador YTM**! Please read this short guide before opening a pull request so your changes fit the project's architecture, accessibility standards, and testing workflow.

---

## 1. Prerequisites

- **OS:** Windows 10/11 (WPF desktop app targeting `.NET 10`).
- **SDK:** [.NET 10 SDK](https://dotnet.microsoft.com/).
- **External engines (for running locally or manual download tests):** `yt-dlp.exe`, `ffmpeg.exe`, `ffprobe.exe`, `ffplay.exe`, and `deno.exe` in the repository root (not required for unit tests).

## 2. Build & Test

Run everything from the repository root:

```powershell
# Build solution in Release
dotnet build CazadorYTM.slnx -c Release

# Run full unit test suite (Core + GUI)
dotnet test CazadorYTM.slnx -c Release --nologo

# Verify strict 100% Spanish/English i18n parity
powershell -ExecutionPolicy Bypass -File scripts\Verify-I18n.ps1

# Launch the desktop application
dotnet run --project src\CazadorYTM.Gui -c Release
```

## 3. Repository Structure

| Path | Responsibility |
|---|---|
| `src/CazadorYTM.Core/` | Business logic, download engine, metadata, cookies, config, diagnostics, error classification, file verification, i18n service. |
| `src/CazadorYTM.Gui/` | WPF desktop UI (MVVM), ViewModels, Views (`.xaml`), keyboard/accessibility helpers, logging, notifications. |
| `tests/CazadorYTM.Tests/` | Core unit tests (no network, no GUI). |
| `tests/CazadorYTM.Gui.Tests/` | GUI/ViewModel unit tests using `WpfTestHost` (no network). |
| `lang/es.json` & `lang/en.json` | Localized UI strings (**100% parity required**). |
| `scripts/` | Verification and release automation scripts (`Verify-I18n.ps1`, `New-WeeklyRelease.ps1`). |
| `docs/releases/` | Release notes (`v<Version>.md`). |

## 4. Non-Negotiable Project Rules

1. **Strict Bilingual i18n Parity (`lang/es.json` ↔ `lang/en.json`)**
   - Never hardcode user-facing strings in C# or XAML.
   - Add every new key to **both** `lang/es.json` and `lang/en.json` in the same commit.
   - Always run `scripts/Verify-I18n.ps1` before committing.

2. **Accessibility First (WCAG 2.2 AA & NVDA)**
   - Every interactive control must be reachable and operable by keyboard with no focus traps.
   - Provide localized `AutomationProperties.Name` / `LabeledBy` and `HelpText` for screen readers (NVDA, JAWS, Windows Narrator).
   - Avoid duplicate screen-reader announcements (check `AccessibilityAnnouncer` and `LiveRegion` usage).
   - Standard Windows/WPF navigation keys (such as `PgUp`/`PgDn` jumping 5 items) are intentional — ask before changing them.

3. **Verify Real Disk Artifacts Before Failing**
   - Never report a download or conversion as failed based solely on a non-zero exit code without checking the real output artifact on disk.
   - Keep `DownloadEngine`'s `--print-to-file after_move:filepath` controlled by `YtDlpArgumentBuilder` — **do not** unblock `--print`, `--print-to-file`, or `--verbose` in user-supplied `rawArgs`.

4. **Security & Privacy**
   - Never log or commit cookies, tokens (`SAPISID`, `LOGIN_INFO`, `Bearer`), proxy credentials, or raw user profile paths.
   - Reuse `Helpers.SanitizeLogMessage` and `DiagnosticReportService.SanitizeText`.
   - Do **not** modify `AppUpdaterService` or `apply_update.bat` without explicit maintainer review and testing on paths with spaces and accents.

5. **Unit Tests & Minimal Diffs**
   - Keep changes surgical and focused on one issue or feature.
   - Add or update unit tests in `CazadorYTM.Tests` or `CazadorYTM.Gui.Tests` for every bug fix or behavior change.
   - All tests must pass in `Release` mode (`dotnet test CazadorYTM.slnx -c Release`) with zero failures or skipped tests.

6. **Dependencies**
   - Do not merge `Microsoft.Extensions.Logging` 11.x (or other incompatible major bumps) into the `.NET 10` target without explicit discussion.

## 5. Pull Request Workflow

1. Fork the repository and create a branch from `main` (e.g., `fix/my-issue` or `feat/my-feature`).
2. Make small, focused commits following Conventional Commits (e.g., `fix(downloads): ...`, `feat(a11y): ...`, `test(...): ...`).
3. Run:
   - `powershell -ExecutionPolicy Bypass -File scripts\Verify-I18n.ps1`
   - `dotnet test CazadorYTM.slnx -c Release --nologo`
4. In your PR description, clearly state:
   - **What changed and why**.
   - **What you tested** (automated tests and/or manual tests).
   - **What you could NOT test** (especially real network downloads or screen-reader checks with NVDA).
5. Do **not** create Git tags or modify release workflows in a PR.

## 6. Reporting Bugs

When reporting a download or accessibility bug, please include:
- App version, Windows version, and screen reader (if applicable).
- The sanitized `_DIAGNOSTICO_DESCARGA.txt` file (created automatically next to failed downloads, or in `%LOCALAPPDATA%\CazadorYTM\`) — **never share your `cookies.txt`**.
- Expected vs. actual behavior and steps to reproduce.

Thank you for contributing to accessible, reliable music tools!
