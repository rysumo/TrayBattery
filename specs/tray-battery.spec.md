# TrayBattery Formal Specification (SDD Layer 1)

- **Specification ID:** `SPEC-TRAYBATTERY-001`
- **Target Platform:** Windows 11 (`net10.0-windows10.0.22621.0` for adapters/UI, `net10.0` for pure domain)
- **Language & Runtime:** C# 13 / .NET SDK 10.0.402 (Nullable Reference Types enabled, Warnings-as-Errors enforced)

---

## 1. Technical Objective

Provide a lightweight, non-intrusive Windows 11 system tray utility that continuously monitors and displays real-time battery percentage, charging status, offline history, and hysteresis-guarded low-battery notifications for wireless peripherals across four hardware protocols:
1. Bluetooth Classic Hands-Free Profile (`BTHENUM` MAC-correlated PnP properties)
2. Bluetooth Low Energy GATT Battery Service (`0x180F` -> `0x2A19` Level & `0x2A1A` Power State, plus `BTHLEDevice` PnP fallback)
3. USB-IF HID Power Device / Battery System (`UsagePage 0x84` / `0x85`)
4. Attack Shark X11 Dual-Mode Mouse (`VID_1D57&PID_FA60` 2.4GHz wireless receiver and `VID_1D57&PID_FA55` USB wired charging mode)

---

## 2. Functional Requirements

- **FR-01 (Dynamic Per-Device Tray Icons & Standby Fallback):** Render one DPI-aware system tray icon (`16x16`..`32x32`) per connected, non-hidden wireless peripheral displaying a vector device glyph (`Mouse`, `Headset`, `Keyboard`, `Generic`), crisp battery percentage digits (`--` while awaiting initial telemetry), and semantic status bar. When zero non-hidden peripherals are connected, display exactly one Standby tray icon so the application remains accessible.
- **FR-02 (Semantic Visual State Classification):** Classify peripheral battery status strictly in precedence order:
  1. `ChargingBlue` (`#3B82F6`): `IsCharging == true` (overrides every percentage including `null`, `0%`, and `100%`).
  2. `CriticalRed` (`#EF4444`): `IsCharging == false` and `BatteryPercent` in `0..15` (clamped for `< 0`).
  3. `NormalNeutral` (`#94A3B8` dark / `#64748B` light): `IsCharging == false` and (`BatteryPercent` in `16..89` or `BatteryPercent is null`).
  4. `HighGreen` (`#22C55E`): `IsCharging == false` and `BatteryPercent >= 90` (clamped at `100`).
- **FR-03 (Bluetooth Classic MAC Correlation):** Enumerate `BTHENUM` device nodes via Win32 `CfgMgr32` and correlate `DEVPKEY_Device_IsConnected` on parent `BTHENUM\DEV_<12HEX>` nodes with `DEVPKEY_Device_BatteryPercentage` on child HFP service nodes sharing the same `<12HEX>` MAC address. Cached battery values on disconnected devices MUST emit `IsConnected = false`.
- **FR-04 (Bluetooth LE GATT & Power State):** Query paired BLE peripherals for GATT Service `0x180F`, reading `0x2A19` (`0..100%`) and `0x2A1A` (Battery Power State charging bits), falling back to PnP `BTHLEDevice` battery properties when HID-over-GATT locks GATT access.
- **FR-05 (USB-IF HID Power Devices):** Query wireless dongles exposing `UsagePage == 0x84` or `UsagePage == 0x85` for `RemainingCapacity` and `Charging` / `ACPresent` states.
- **FR-06 (Attack Shark X11 Unification & Packet Decoding):** Unify `VID_1D57&PID_FA60` (2.4GHz receiver) and `VID_1D57&PID_FA55` (USB wired cable) under canonical `DeviceId = "atk-x11:primary"`. Decode vendor battery reports (`03 55 40 01 <pct> [charge]`, headerless `55 40 01 <pct> [charge]`, and `08` vendor battery frames) clamping valid percentages to `0..100` and rejecting malformed frames. When both `FA60` and `FA55` are connected simultaneously, merge into a single active `UsbWired` device with `IsCharging = true` while preserving known battery percentage.
- **FR-07 (2.4GHz Deep Sleep Battery Preservation):** When a connected device (`IsConnected == true`, e.g., `FA60` receiver plugged in while mouse sleeps) reports `BatteryPercent == null`, `DeviceStateAggregator` MUST retain `LastBatteryPercent` from `AppPersistedState` and keep the device in `ActiveDevices`.
- **FR-08 (Purely Wired Peripheral Exclusion):** Exclude purely wired peripherals without battery telemetry, explicitly filtering `VID_258A&PID_0049`.
- **FR-09 (Device Name Normalization):** Strip Win32 null terminators, audio wrapper prefixes (`Headset (...)`, `Headphones (...)`), and Bluetooth profile suffixes (`Hands-Free AG Audio`, `Hands-Free AG`, `Hands-Free`, `Stereo`, `Avrcp Transport`), collapsing redundant whitespace and falling back to `"Dispositivo sem fio"` when empty.
- **FR-10 (Hysteresis Low-Battery Alert Engine):** Emit Windows 11 native Toast notifications at `<= 15%` (`LowBattery15`) and `<= 5%` (`CriticalBattery5`) for connected non-charging devices:
  - Direct connection at `<= 5%` from `Armed` transitions directly to `Notified5` and emits only `CriticalBattery5`.
  - Stages `Notified15` and `Notified5` re-arm to `Armed` ONLY when `IsCharging == true` or `BatteryPercent > 25` (`>= 26%`).
  - Disconnected devices (`IsConnected == false`) never emit notifications and preserve their current `AlertStage` unless `IsCharging == true`.
- **FR-11 (Offline History & Device Hiding):** Persist `PersistedDeviceRecord` and `HiddenDeviceIds` atomically to `%LOCALAPPDATA%\TrayBattery\state.json`. Disconnected devices retain their last seen timestamp when polled repeatedly while offline.
- **FR-12 (Fluent Windows 11 Flyout & Startup Control):** Provide a borderless rounded Windows 11 flyout adapting to system light/dark themes, displaying connected devices, offline devices (with hide/unhide controls), manual refresh, `HKCU\...\Run` startup toggle, clean exit, plus deterministic `--render-preview` and `--diagnose` CLI modes.

---

## 3. Non-Functional Requirements

- **NFR-01 (Zero Input Interference):** Never open primary HID Mouse (`UsagePage == 0x01, Usage == 0x02`) or primary HID Keyboard (`UsagePage == 0x01, Usage == 0x06`) collections. Every HID `CreateFileW` call MUST specify `FILE_SHARE_READ | FILE_SHARE_WRITE`.
- **NFR-02 (Zero GDI Handle Leaks):** Every Win32 `HICON` created during tray icon rendering MUST be released via `DestroyIcon` upon icon replacement or disposal.
- **NFR-03 (Resilient State Persistence):** Corrupt, truncated, or missing `state.json` files MUST fall back cleanly to `AppPersistedState.Empty` without unhandled exceptions, using atomic write-temp-and-move updates.
- **NFR-04 (Least Privilege & HiDPI):** Run strictly as `asInvoker` with `PerMonitorV2` DPI awareness.
- **NFR-05 (Visual Craftsmanship):** Zero Unicode emojis anywhere in source, XAML, tooltips, or notifications; use crisp vector geometry paths and accessible contrast (`>= 4.5:1`) over tinted surfaces.
- **NFR-06 (Deterministic Gatekeeper):** Solution builds with `-warnaserror` (`0` warnings, `0` errors) and passes 100% of `xUnit` unit tests via `scripts/verify.ps1`.

---

## 4. Formal State Machines

### 4.1 Low-Battery Hysteresis State Machine (`AlertStage`)

```mermaid
stateDiagram-v2
    [*] --> Armed
    Armed --> Notified15: Connected && !Charging && 6% <= pct <= 15% (emit LowBattery15)
    Armed --> Notified5: Connected && !Charging && pct <= 5% (emit CriticalBattery5)
    Notified15 --> Notified5: Connected && !Charging && pct <= 5% (emit CriticalBattery5)
    Notified15 --> Armed: Charging || (Connected && pct > 25%)
    Notified5 --> Armed: Charging || (Connected && pct > 25%)
```

### 4.2 Peripheral Presence & Battery Lifecycle

```mermaid
stateDiagram-v2
    [*] --> ActiveKnown: Connected && BatteryPercent != null
    [*] --> ActiveAwaiting: Connected && BatteryPercent == null (no history)
    ActiveAwaiting --> ActiveKnown: Packet received (0..100%)
    ActiveKnown --> ActiveSleeping: Connected && BatteryPercent == null (retains LastBatteryPercent)
    ActiveSleeping --> ActiveKnown: Packet received (updates BatteryPercent)
    ActiveKnown --> Offline: Disconnected (moves to OfflineDevices, preserves LastSeenUtc & LastBatteryPercent)
    ActiveSleeping --> Offline: Dongle removed / Disconnected
    Offline --> ActiveKnown: Reconnected
```

---

## 5. Boundary Conditions & Edge Cases

| Case ID | Scenario | Input Condition | Expected Deterministic Outcome |
| :--- | :--- | :--- | :--- |
| **EC-01** | Cached offline BT earbuds | `BTHENUM\DEV_<MAC>` `IsConnected=false`, HFP child `Battery=80%` | Appears strictly in `OfflineDevices` (`80%`), zero tray icons, zero alerts |
| **EC-02** | Dual X11 connection (`FA60` + `FA55`) | Two readings for `atk-x11:primary`: `UsbHid24Ghz (72%, !charging)` + `UsbWired (null, charging)` | Single `ActiveDevices` entry: `Protocol=UsbWired`, `IsCharging=true`, `BatteryPercent=72`, `VisualState=ChargingBlue` |
| **EC-03** | 2.4GHz mouse idle sleep | Previously `78%`; next poll `IsConnected=true, BatteryPercent=null` | Remains in `ActiveDevices` with `BatteryPercent=78` |
| **EC-04** | Direct boot at critical `4%` | `AlertStage.Armed`, `IsConnected=true`, `BatteryPercent=4`, `IsCharging=false` | Single `CriticalBattery5` alert, `NextStage=Notified5` |
| **EC-05** | Hysteresis bounce `15% -> 25% -> 14%` | `Notified15` rises to `25%` then drops to `14%` | Remains `Notified15`, `Notification=None` (`26%` required to re-arm) |
| **EC-06** | Malformed HID report | Truncated frame or `<pct> > 100` (`03 55 40 01 65`) | `TryParseBatteryReport` returns `false`, `batteryPercent=0`, `isCharging=null` |
| **EC-07** | Repeated offline polls | Device already in `AppPersistedState` polled again with `IsConnected=false` | `LastSeenUtc` remains original disconnect/seen timestamp, not current poll time |

### Expanded 2.4GHz Wireless Providers (v1.1.0)

- **FR-13 (Logitech HID++ 2.0):** Enumerate Logitech receivers and wireless peripherals (`VID 0x046D`) on vendor-defined HID++ collections (`UsagePage 0xFF00` or `0xFF43`, `InputReportByteLength >= 20`, `OutputReportByteLength >= 20`). Resolve root feature `0x0000` -> `0x1004` (Unified Battery), `0x1000` (Battery Level Status), or `0x1001` (Battery Voltage) and `0x0005` (Device Type / Name) across direct (`0xFF`) and receiver slots (`0x01..0x06`).
- **FR-14 (Razer HyperSpeed 2.4GHz):** Enumerate Razer wireless dongles/devices (`VID 0x1532`) exposing >=90-byte Feature Reports (`FeatureReportByteLength >= 90`). Query `0x07/0x80` (battery `0..255` scaled to `0..100%`) and `0x07/0x84` (charging status) with XOR CRC validation. Suppress false `0%` readings when `rawLevel == 0 && !isCharging` by reporting offline (`IsConnected = false`).
- **FR-15 (CompX / Nordic 2.4GHz Mice):** Enumerate CompX/Nordic wireless mice (`VID 0x3554`, `0x373B`, excluding `1D57:FA60` and `258A:0049`) on vendor-defined collections (`UsagePage >= 0xFF00`, prioritizing `0xFF02:0x0002`, `In >= 17 && Out >= 17`). Send 17-byte Report `0x08` Cmd `0x04` with `0x55` additive checksum, validate responses, and retain last valid reading per device while asleep.
- **FR-16 (Wireless 2.4GHz Headsets):** Enumerate wireless headset dongles for SteelSeries (`VID 0x1038`: Arctis 7 legacy, Arctis 7+, Arctis Nova 7/7X/Gen 2), HyperX (`VID 0x03F0`: Cloud II Wireless HP, Cloud Alpha Wireless; `VID 0x0951`: Cloud Flight Kingston), and Corsair (`VID 0x1B1C`: Void / Void Pro / Void Elite / HS70 Wireless). Handle offline dongle sentinel responses cleanly (`IsConnected = false`) and normalize discrete/percentage/voltage levels.

| Case | Scenario | Input / Condition | Expected Result |
| :--- | :--- | :--- | :--- |
| **EC-08** | Razer dongle offline/asleep | `rawLevel == 0 && !isCharging` | Emit `IsConnected=false, BatteryPercent=null` (no false `0%` critical alert) |
| **EC-09** | HID++ multi-slot Unifying/Bolt | Slot `0xFF` no reply; slots `0x01..0x06` queried | Returns valid readings per paired slot; ignores `0x8F`/`0xFF` error packets |
| **EC-10** | Safe HID interface exclusion | Any HID interface with `0x01:0x02`, `0x01:0x06`, or `258A:0049` | `HidDeviceExchange` refuses to open handle (`IsSafeToOpenForIo == false`) |
