namespace TrayBattery.Infrastructure.Bluetooth;

public enum BatteryPresenceState : byte
{
    Unknown = 0,
    NotSupported = 1,
    NotPresent = 2,
    Present = 3
}

public enum BatteryDischargingState : byte
{
    Unknown = 0,
    NotSupported = 1,
    NotDischarging = 2,
    Discharging = 3
}

public enum BatteryChargingState : byte
{
    Unknown = 0,
    NotChargeable = 1,
    NotCharging = 2,
    Charging = 3
}

public enum BatteryAggregateLevelState : byte
{
    Unknown = 0,
    NotSupported = 1,
    Good = 2,
    CriticallyLow = 3
}

public readonly record struct BatteryPowerStateReading(
    BatteryPresenceState Presence,
    BatteryDischargingState Discharging,
    BatteryChargingState Charging,
    BatteryAggregateLevelState Level,
    byte RawValue)
{
    public bool IsCharging => Charging == BatteryChargingState.Charging;
}

public static class BluetoothLeBatteryParser
{
    /// <summary>
    /// Bluetooth SIG GATT Battery Service UUID (0x180F).
    /// </summary>
    public static readonly Guid BatteryServiceUuid = new("0000180F-0000-1000-8000-00805F9B34FB");

    /// <summary>
    /// Bluetooth SIG GATT Battery Level Characteristic UUID (0x2A19).
    /// </summary>
    public static readonly Guid BatteryLevelCharacteristicUuid = new("00002A19-0000-1000-8000-00805F9B34FB");

    /// <summary>
    /// Bluetooth SIG GATT Battery Power State Characteristic UUID (0x2A1A).
    /// </summary>
    public static readonly Guid BatteryPowerStateCharacteristicUuid = new("00002A1A-0000-1000-8000-00805F9B34FB");

    /// <summary>
    /// Parses GATT Characteristic 0x2A19 (Battery Level): single uint8 in range 0..100.
    /// </summary>
    public static bool TryParseBatteryLevel(ReadOnlySpan<byte> payload, out int batteryPercent)
    {
        if (payload.Length == 0 || payload[0] > 100)
        {
            batteryPercent = 0;
            return false;
        }

        batteryPercent = payload[0];
        return true;
    }

    /// <summary>
    /// Parses GATT Characteristic 0x2A1A (Battery Power State) 1-byte bitfield per Bluetooth SIG specification:
    /// bits 0..1 = Presence, bits 2..3 = Discharging, bits 4..5 = Charging (0b11 == Charging), bits 6..7 = Level.
    /// </summary>
    public static bool TryParseBatteryPowerState(ReadOnlySpan<byte> payload, out BatteryPowerStateReading reading)
    {
        if (payload.Length == 0)
        {
            reading = default;
            return false;
        }

        byte raw = payload[0];
        BatteryPresenceState presence = (BatteryPresenceState)(raw & 0x03);
        BatteryDischargingState discharging = (BatteryDischargingState)((raw >> 2) & 0x03);
        BatteryChargingState charging = (BatteryChargingState)((raw >> 4) & 0x03);
        BatteryAggregateLevelState level = (BatteryAggregateLevelState)((raw >> 6) & 0x03);

        reading = new BatteryPowerStateReading(presence, discharging, charging, level, raw);
        return true;
    }
}
