namespace TrayBattery.Infrastructure.Hid;

/// <summary>
/// Pure protocol helpers for CompX / Nordic 2.4GHz wireless gaming mice (VXE, VGN, ATK, Attack Shark, Kysona, Darmoshark, Zaopin).
/// </summary>
public static class CompXMouseProtocol
{
    public const int PacketLength = 17;
    public const byte ReportId = 0x08;
    public const byte CommandBatteryStatus = 0x04;
    public const byte ChecksumSeed = 0x55;

    public const ushort UsagePagePreferred = 0xFF02;
    public const ushort UsagePreferred = 0x0002;

    private const ushort AttackSharkX11VendorId = 0x1D57;
    private const ushort AttackSharkX11ProductId = 0xFA60;
    private const ushort ExcludedKeyboardVendorId = 0x258A;
    private const ushort ExcludedKeyboardProductId = 0x0049;

    private static readonly ushort[] SupportedVendorIds = [0x3554, 0x373B];

    public static bool IsCandidateInterface(HidDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (!SupportedVendorIds.Contains(device.VendorId))
        {
            return false;
        }

        if ((device.VendorId == AttackSharkX11VendorId && device.ProductId == AttackSharkX11ProductId)
            || (device.VendorId == ExcludedKeyboardVendorId && device.ProductId == ExcludedKeyboardProductId))
        {
            return false;
        }

        return device.UsagePage >= HidSafetyFilter.UsagePageVendorDefinedStart
            && device.InputReportByteLength >= PacketLength
            && device.OutputReportByteLength >= PacketLength
            && HidSafetyFilter.IsSafeToOpenForIo(device);
    }

    public static int GetInterfacePriority(HidDeviceInfo device)
    {
        ArgumentNullException.ThrowIfNull(device);

        if (device.UsagePage == UsagePagePreferred && device.Usage == UsagePreferred)
        {
            return 2;
        }

        return device.UsagePage == UsagePagePreferred ? 1 : 0;
    }

    public static byte[] BuildBatteryQueryPacket()
    {
        byte[] packet = new byte[PacketLength];
        packet[0] = ReportId;
        packet[1] = CommandBatteryStatus;
        packet[PacketLength - 1] = ComputeChecksum(packet.AsSpan(0, PacketLength - 1));
        return packet;
    }

    public static byte ComputeChecksum(ReadOnlySpan<byte> payloadWithoutChecksum)
    {
        int sum = 0;
        foreach (byte value in payloadWithoutChecksum)
        {
            sum += value;
        }

        return (byte)((ChecksumSeed - sum) & 0xFF);
    }

    public static bool TryParseBatteryResponse(
        ReadOnlySpan<byte> packet,
        out int batteryPercent,
        out bool isCharging)
    {
        if (packet.Length < PacketLength
            || packet[0] != ReportId
            || packet[1] != CommandBatteryStatus)
        {
            batteryPercent = 0;
            isCharging = false;
            return false;
        }

        int total = 0;
        for (int i = 0; i < PacketLength; i++)
        {
            total += packet[i];
        }

        if ((total & 0xFF) != ChecksumSeed)
        {
            batteryPercent = 0;
            isCharging = false;
            return false;
        }

        byte percent = packet[6];
        if (percent > 100)
        {
            batteryPercent = 0;
            isCharging = false;
            return false;
        }

        batteryPercent = percent;
        isCharging = packet[7] == 0x01;
        return true;
    }
}
