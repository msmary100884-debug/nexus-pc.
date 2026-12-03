# PC Control Center (Windows 11, free, native)

C# / .NET 10 / WPF / MVVM. No web UI, no Electron, no accounts, no ads, no API keys, no paid components. See THIRD-PARTY-NOTICES.md.

## Build
1. Install the free .NET 10 SDK (Windows) and optionally Visual Studio 2022+ (Community is free).
2. Open `PCControlCenter.sln` and press F5, or run `./Build.ps1`.
3. Output: `publish\PCControlCenter.exe` (self-contained, single file, no .NET install needed).
No Windows PC? Push this folder to GitHub: the included workflow builds the EXE on `windows-latest` and uploads it as an artifact.

## Status — read this
**This code was written without access to a Windows machine or .NET SDK. It has never been compiled or run.** Expect a handful of compile errors on first build and some runtime bugs. Send me the error list and I'll fix them.

## Admin rights
App starts as a normal user. These ask for elevation (UAC) only when used: CPU temp/power sensors, services, restore points, SFC/DISM, FPS monitor, DNS apply, adapter reset, Windows temp cleanup.
CPU sensors on LibreHardwareMonitor 0.9.x also need the free PawnIO driver (https://pawnio.eu); without it CPU temperature shows "n/a" (a WMI fallback is tried).

## Known limits
- GPU stress is a moderate WPF render load, not a full benchmark.
- FPS: DirectX 9–12 titles only, needs admin; overlay not shown over exclusive fullscreen.
- Speed test needs internet (Cloudflare public endpoint, no key).
- Startup "impact" and driver "age" are estimates; heuristic security warnings are not antivirus detections — detection is Microsoft Defender only.
- Disk performance counters assume English Windows; falls back gracefully.

## Safety
Restore point before risky changes, confirmation before deleting/changing, reversible journal (Maintenance → Change journal), Defender/Windows Update are never disabled, critical processes/services are locked.
