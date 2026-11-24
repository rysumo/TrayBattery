namespace TrayBattery.Core.Models;

public enum DeviceKind
{
    Mouse,
    Headset,
    Keyboard,
    Generic
}

public enum ConnectionProtocol
{
    BluetoothClassic,
    BluetoothLe,
    UsbHid24Ghz,
    UsbWired,
    HidPowerDevice
}

public enum BatteryVisualState
{
    ChargingBlue,
    HighGreen,
    NormalNeutral,
    CriticalRed
}

public enum AlertStage
{
    Armed,
    Notified15,
    Notified5
}

public enum AlertNotificationKind
{
    None,
    LowBattery15,
    CriticalBattery5
}
