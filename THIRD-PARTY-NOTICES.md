# Third-party notices

PC Control Center is free software. It uses only the free/open-source components below. No component requires a license key, account, subscription or API key.

| Component | Version | License | Use |
|---|---|---|---|
| .NET 10 runtime + WPF + Windows Forms (Microsoft) | 10.x | MIT | App framework (bundled self-contained) |
| LibreHardwareMonitorLib | 0.9.6 | MPL-2.0 | CPU/GPU/fan/temperature sensors. https://github.com/LibreHardwareMonitor/LibreHardwareMonitor |
| PawnIO driver (used by LibreHardwareMonitorLib for CPU sensor access) | n/a | See https://pawnio.eu | Optional kernel driver; only needed for CPU temperature/power on some CPUs. Not bundled. |
| Microsoft.Data.Sqlite + SQLitePCLRaw | 9.0.x | MIT / Apache-2.0 | Local settings & history database |
| SQLite | 3.x | Public domain | Database engine |
| System.Management | 9.0.x | MIT | WMI queries |
| System.ServiceProcess.ServiceController | 9.0.x | MIT | Windows services |
| System.Diagnostics.EventLog | 9.0.x | MIT | Event log analysis |
| Microsoft.Diagnostics.Tracing.TraceEvent | 3.1.x | MIT | FPS / frame-time via Windows ETW events |

Windows features used (built in, free): Microsoft Defender, Windows PowerShell, Task Scheduler, DISM/SFC/CHKDSK, Windows Update, System Restore.

Network use (all optional, no keys): speed test against speed.cloudflare.com, ping/DNS tests to public resolvers, Defender signature update, Windows Update check. Everything else works offline.

MPL-2.0 text: https://www.mozilla.org/MPL/2.0/  ·  MIT text: https://opensource.org/license/mit
