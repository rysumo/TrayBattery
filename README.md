# TrayBattery

Lightweight native **Windows 11** taskbar & system tray monitor for wireless peripheral battery levels, charging state, offline device history, and low-battery alerts — built with **C# / .NET 10 (WPF + Win32 + WinRT)** without bloated vendor software.

![TrayBattery Flyout and Taskbar Strip Preview](assets/preview.png)

---

## Features

- **Clean Horizontal Windows 11 Taskbar Strip**
  - Docks neatly alongside the Windows 11 notification area (`TrayNotifyWnd`) showing crisp vector device icons (`Mouse`, `Headset`, `Keyboard`, `Generic`) next to clear percentages and a slim semantic color bar.
  - Adapts automatically to Windows 11 Light/Dark taskbar themes and Per-Monitor HiDPI scaling (`100%`–`200%+`).
  - Automatically hides when fullscreen games or fullscreen videos are active (`SHQueryUserNotificationState`), and stays non-activating (`WS_EX_NOACTIVATE`) so it never steals focus.
- **Fluent Windows 11 Flyout & Single Tray Anchor**
  - Click the taskbar strip (or the single clean anchor icon in the system tray) to open the Fluent flyout listing **Connected** devices, **Offline** device history (with relative timestamps and hide/unhide controls), manual refresh, and **Start with Windows** toggle (`HKCU\...\Run`).
- **Semantic Color System**
  - **Blue (`#3B82F6`):** Charging (overrides all percentages)
  - **Green (`#22C55E`):** `90%` – `100%`
  - **Neutral Gray:** `16%` – `89%`
  - **Red (`#EF4444`):** `0%` – `15%`
- **Hysteresis-Guarded Windows Toast Alerts**
  - Fires a native Windows 11 Toast notification at `<= 15%` (low battery) and `<= 5%` (critical), re-arming only when the peripheral starts charging or exceeds `25%` (eliminating `15% <-> 16%` notification spam).

---

## Supported Hardware Protocols

| Protocol | How It Works | Charging Support |
| :--- | :--- | :--- |
| **Bluetooth Classic (HFP)** | Native Win32 `CfgMgr32` PnP query correlating parent `BTHENUM\DEV_<MAC>` `IsConnected` with child HFP `DEVPKEY_Device_BatteryPercentage` so disconnected earbuds stay in Offline | Disconnected in case |
| **Bluetooth Low Energy (BLE GATT)** | WinRT GATT Battery Service `0x180F` (`0x2A19` Level + `0x2A1A` Battery Power State) with `BTHLEDevice` PnP fallback for HID-over-GATT locks | Yes (`0x2A1A` Power State) |
| **USB-IF HID Power Device** | Standard HID `UsagePage 0x84` / `0x85` (`RemainingCapacity`, `Charging`, `ACPresent`) for compatible wireless USB headsets & keyboards | Yes |
| **Attack Shark X11 (2.4GHz / USB)** | Shared (`FILE_SHARE_READ \| FILE_SHARE_WRITE`) non-intrusive listener on `1D57:FA60` telemetry interface (`MI_02&Col03`, `03 55 40 01 <pct>`) + unified `1D57:FA55` USB wired mode | Yes (USB wired + vendor status flags) |

> **HID Safety Invariant:** Primary HID Mouse (`0x01:0x02`) and Keyboard (`0x01:0x06`) input collections are strictly excluded, and all Win32 HID handles are opened with `FILE_SHARE_READ | FILE_SHARE_WRITE` so cursor and keyboard input are never blocked.

---

## Architecture (Spec-Driven Development)

```text
specs/tray-battery.spec.md        # Formal SDD Layer 1 requirements & state machines
src/
  TrayBattery.Core/               # Pure domain models, contracts, color/alert state machines, packet parser
  TrayBattery.Infrastructure/     # Win32 CfgMgr32, WinRT BLE GATT, SetupAPI/HID & JSON state store
  TrayBattery.App/                # WPF Fluent Flyout, horizontal TaskbarStripWindow, Tray orchestrator
tests/
  TrayBattery.Tests/              # xUnit suite (219 unit & hardware-safety tests)
scripts/
  verify.ps1                      # Strict build (-warnaserror) + test gatekeeper
```

---

## Build, Verify & Publish

### Prerequisites
- Windows 11 (build `22621` or newer)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (`net10.0-windows10.0.22621.0`)

### Run Strict Build & All Tests
```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\verify.ps1
```

### Publish Standalone Single-File Executable
```powershell
dotnet publish .\src\TrayBattery.App\TrayBattery.App.csproj `
  -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -o .\publish
```

### CLI Diagnostic & Preview Modes
```powershell
# Inspect live detected peripherals as structured JSON without launching the tray UI
.\publish\TrayBattery.App.exe --diagnose

# Render a composite HiDPI preview image of the Flyout and Taskbar Strip
.\publish\TrayBattery.App.exe --render-preview .\preview-out.png
```

---

## License

Licensed under the [MIT License](LICENSE).
