# Packaging, installer and code signing

Status: **written, never executed** (the authoring sandbox has no Windows / SDK). Verify each step on Windows 11.

## Outputs
| Output | Script | Needs | Signed? |
|---|---|---|---|
| Portable ZIP + source ZIP | `Build-And-Package.ps1` / `Build.bat` / GitHub workflow | .NET 8 SDK (Windows) | n/a |
| Installer `PCDynamicIsland-Setup-<ver>.exe` | `Build-Installer.ps1` (+ `installer/PCDynamicIsland.iss`) | Inno Setup 6 | only if you pass `-SignCommand` |
| `PCDynamicIsland-<ver>-x64.msix` | `Build-Msix.ps1` (+ `packaging/msix/`) | Windows 10/11 SDK (`makeappx`, `signtool`) | only if you pass `-PfxPath` |

Order: `Build-And-Package.ps1` first (creates `artifacts\publish`), then installer and/or MSIX.

## Installer behaviour (Inno Setup)
Per-user install (no admin), Start-menu shortcut, fixed `AppId` so a newer installer upgrades in place, settings in `%AppData%\PCDynamicIsland` are never touched on upgrade, uninstall closes the app, removes the autostart Run value and asks whether to delete settings/logs.

## MSIX notes
* Full-trust packaged desktop app; capabilities: `runFullTrust`, `userNotificationListener` (lets the experimental Windows-toast listener work), `location` (weather via Windows location).
* Autostart in a packaged app uses the manifest `StartupTask` (`PCDynamicIslandStartup`), implemented in `StartupManager` (detects package identity). The user can disable it in Task Manager > Startup.
* `%AppData%` writes are redirected into the package's private store and removed on uninstall (clean uninstall).
* `AppxManifest.xml` capability names (`uap3:Capability userNotificationListener`) and the packaged `StartupTask` path are **unverified** - validate with `Add-AppxPackage` on a test PC.

## Code signing - what you must provide (nothing fake is generated)
1. A **code-signing certificate** from a public CA (OV/EV Authenticode; EV gives instant SmartScreen reputation) or, for Store distribution, the identity assigned by Partner Center. Self-signed certificates only work on machines that explicitly trust them (dev/testing).
2. For **MSIX** the manifest `Identity Publisher` must equal the certificate **Subject** exactly (e.g. `CN=Contoso Ltd, O=Contoso Ltd, L=City, S=State, C=US`). Pass it as `-Publisher`.
3. Keep the `.pfx` out of the repo. Provide its password through an environment variable (`PCDI_PFX_PASSWORD`) or a CI secret. Always timestamp (`/tr`) so signatures outlive the certificate.
4. **Installer**: `Build-Installer.ps1 -SignCommand "signtool.exe sign /fd SHA256 /f C:\certs\code.pfx /p <pw> /tr http://timestamp.digicert.com /td SHA256 $f"`, then uncomment `SignTool=mysign` in the `.iss`. Also sign `PCDynamicIsland.exe` before packaging if you want the EXE itself trusted.
5. GitHub Actions: store the PFX as a base64 secret + password secret, decode to a temp file in the job, call the scripts above.
