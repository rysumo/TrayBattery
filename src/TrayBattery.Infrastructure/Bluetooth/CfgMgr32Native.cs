using System.Runtime.InteropServices;
using System.Text;

namespace TrayBattery.Infrastructure.Bluetooth;

internal static class CfgMgr32Native
{
    internal const uint CrSuccess = 0x00000000;
    internal const uint CrNoSuchDevNode = 0x0000000D;
    internal const uint CrBufferSmall = 0x0000001A;
    internal const uint CrNoSuchValue = 0x00000025;

    internal const uint CmGetIdListFilterEnumerator = 0x00000001;
    internal const uint CmLocateDevNodeNormal = 0x00000000;
    internal const uint CmLocateDevNodePhantom = 0x00000001;

    internal const uint DevPropTypeSByte = 0x00000002;
    internal const uint DevPropTypeByte = 0x00000003;
    internal const uint DevPropTypeInt16 = 0x00000004;
    internal const uint DevPropTypeUInt16 = 0x00000005;
    internal const uint DevPropTypeInt32 = 0x00000006;
    internal const uint DevPropTypeUInt32 = 0x00000007;
    internal const uint DevPropTypeGuid = 0x0000000D;
    internal const uint DevPropTypeBoolean = 0x00000011;
    internal const uint DevPropTypeString = 0x00000012;

    private const uint MaxPropertyBufferBytes = 65536;
    private const int MaxListSizeRetries = 3;

    // DEVPKEY_NAME: {B725F130-47EF-101A-A5F1-02608C9EEBAC}, 10
    internal static readonly DevPropKey DevPKeyName = new(
        new Guid(0xB725F130, 0x47EF, 0x101A, 0xA5, 0xF1, 0x02, 0x60, 0x8C, 0x9E, 0xEB, 0xAC), 10);

    // DEVPKEY_Device_DeviceDesc: {A45C254E-DF1C-4EFD-8020-67D146A850E0}, 2
    internal static readonly DevPropKey DevPKeyDeviceDesc = new(
        new Guid(0xA45C254E, 0xDF1C, 0x4EFD, 0x80, 0x20, 0x67, 0xD1, 0x46, 0xA8, 0x50, 0xE0), 2);

    // DEVPKEY_Device_Service: {A45C254E-DF1C-4EFD-8020-67D146A850E0}, 6
    internal static readonly DevPropKey DevPKeyDeviceService = new(
        new Guid(0xA45C254E, 0xDF1C, 0x4EFD, 0x80, 0x20, 0x67, 0xD1, 0x46, 0xA8, 0x50, 0xE0), 6);

    // DEVPKEY_Device_Class: {A45C254E-DF1C-4EFD-8020-67D146A850E0}, 9
    internal static readonly DevPropKey DevPKeyDeviceClass = new(
        new Guid(0xA45C254E, 0xDF1C, 0x4EFD, 0x80, 0x20, 0x67, 0xD1, 0x46, 0xA8, 0x50, 0xE0), 9);

    // DEVPKEY_Device_FriendlyName: {A45C254E-DF1C-4EFD-8020-67D146A850E0}, 14
    internal static readonly DevPropKey DevPKeyDeviceFriendlyName = new(
        new Guid(0xA45C254E, 0xDF1C, 0x4EFD, 0x80, 0x20, 0x67, 0xD1, 0x46, 0xA8, 0x50, 0xE0), 14);

    // DEVPKEY_Device_ContainerId: {8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C}, 2
    internal static readonly DevPropKey DevPKeyDeviceContainerId = new(
        new Guid(0x8C7ED206, 0x3F8A, 0x4827, 0xB3, 0xAB, 0xAE, 0x9E, 0x1F, 0xAE, 0xFC, 0x6C), 2);

    // DEVPKEY_Device_IsConnected: {83DA6326-97A6-4088-9453-A1923F573B29}, 15
    internal static readonly DevPropKey DevPKeyDeviceIsConnected = new(
        new Guid(0x83DA6326, 0x97A6, 0x4088, 0x94, 0x53, 0xA1, 0x92, 0x3F, 0x57, 0x3B, 0x29), 15);

    // DEVPKEY_Device_BatteryPercentage (HFP / BLE PnP): {104EA319-6EE2-4701-BD47-8DDBF425BBE5}, 2
    internal static readonly DevPropKey DevPKeyDeviceBatteryPercentage = new(
        new Guid(0x104EA319, 0x6EE2, 0x4701, 0xBD, 0x47, 0x8D, 0xDB, 0xF4, 0x25, 0xBB, 0xE5), 2);

    // DEVPKEY_Bluetooth_DeviceAddress: {2BD67D8B-8BEB-48D5-87E0-6CDA3428040A}, 1
    internal static readonly DevPropKey DevPKeyBluetoothDeviceAddress = new(
        new Guid(0x2BD67D8B, 0x8BEB, 0x48D5, 0x87, 0xE0, 0x6C, 0xDA, 0x34, 0x28, 0x04, 0x0A), 1);

    // DEVPKEY_Bluetooth_ClassOfDevice: {2BD67D8B-8BEB-48D5-87E0-6CDA3428040A}, 10
    internal static readonly DevPropKey DevPKeyBluetoothClassOfDevice = new(
        new Guid(0x2BD67D8B, 0x8BEB, 0x48D5, 0x87, 0xE0, 0x6C, 0xDA, 0x34, 0x28, 0x04, 0x0A), 10);

    [StructLayout(LayoutKind.Sequential)]
    internal readonly struct DevPropKey(Guid fmtId, uint pid)
    {
        public readonly Guid FmtId = fmtId;
        public readonly uint Pid = pid;
    }

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern uint CM_Get_Device_ID_List_SizeW(
        out uint pulLen,
        string? pszFilter,
        uint ulFlags);

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern uint CM_Get_Device_ID_ListW(
        string? pszFilter,
        [Out] char[] buffer,
        uint bufferLen,
        uint ulFlags);

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern uint CM_Locate_DevNodeW(
        out uint pdnDevInst,
        string pDeviceId,
        uint ulFlags);

    [DllImport("CfgMgr32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    internal static extern uint CM_Get_DevNode_PropertyW(
        uint dnDevInst,
        in DevPropKey propertyKey,
        out uint propertyType,
        [Out] byte[]? propertyBuffer,
        ref uint propertyBufferSize,
        uint ulFlags);

    internal static IReadOnlyList<string> GetDeviceInstanceIds(string enumeratorName)
    {
        if (string.IsNullOrWhiteSpace(enumeratorName))
        {
            return [];
        }

        for (int attempt = 0; attempt < MaxListSizeRetries; attempt++)
        {
            uint sizeResult = CM_Get_Device_ID_List_SizeW(
                out uint requiredChars,
                enumeratorName,
                CmGetIdListFilterEnumerator);

            if (sizeResult != CrSuccess || requiredChars <= 1)
            {
                return [];
            }

            char[] buffer = new char[requiredChars];
            uint listResult = CM_Get_Device_ID_ListW(
                enumeratorName,
                buffer,
                requiredChars,
                CmGetIdListFilterEnumerator);

            if (listResult == CrBufferSmall)
            {
                continue;
            }

            if (listResult != CrSuccess)
            {
                return [];
            }

            return ParseMultiString(buffer);
        }

        return [];
    }

    internal static IReadOnlyList<string> ParseMultiString(ReadOnlySpan<char> multiSz)
    {
        List<string> result = [];
        int start = 0;

        for (int i = 0; i < multiSz.Length; i++)
        {
            if (multiSz[i] != '\0')
            {
                continue;
            }

            if (i == start)
            {
                break;
            }

            string entry = new(multiSz[start..i]);
            if (!string.IsNullOrWhiteSpace(entry))
            {
                result.Add(entry);
            }

            start = i + 1;
        }

        return result;
    }

    internal static bool TryLocateDevNode(string instanceId, out uint devInst, out bool isPresent)
    {
        uint normalResult = CM_Locate_DevNodeW(out devInst, instanceId, CmLocateDevNodeNormal);
        if (normalResult == CrSuccess)
        {
            isPresent = true;
            return true;
        }

        uint phantomResult = CM_Locate_DevNodeW(out devInst, instanceId, CmLocateDevNodePhantom);
        if (phantomResult == CrSuccess)
        {
            isPresent = false;
            return true;
        }

        devInst = 0;
        isPresent = false;
        return false;
    }

    internal static string? GetStringProperty(uint devInst, in DevPropKey key)
    {
        if (!TryReadPropertyBytes(devInst, in key, out uint propType, out byte[]? data) ||
            data is null ||
            data.Length < 2 ||
            propType != DevPropTypeString)
        {
            return null;
        }

        string raw = Encoding.Unicode.GetString(data);
        int nullIndex = raw.IndexOf('\0');
        string trimmed = (nullIndex >= 0 ? raw[..nullIndex] : raw).Trim();
        return trimmed.Length > 0 ? trimmed : null;
    }

    internal static bool? GetBooleanProperty(uint devInst, in DevPropKey key)
    {
        if (!TryReadPropertyBytes(devInst, in key, out uint propType, out byte[]? data) ||
            data is null ||
            data.Length < 1)
        {
            return null;
        }

        // Win32 DEVPROP_BOOLEAN is a 1-byte signed value: DEVPROP_TRUE == -1 (0xFF), DEVPROP_FALSE == 0.
        if (propType == DevPropTypeBoolean || propType == DevPropTypeByte || propType == DevPropTypeSByte)
        {
            return data[0] != 0;
        }

        if (propType == DevPropTypeUInt32 && data.Length >= 4)
        {
            return BitConverter.ToUInt32(data, 0) != 0;
        }

        return null;
    }

    internal static int? GetIntProperty(uint devInst, in DevPropKey key)
    {
        if (!TryReadPropertyBytes(devInst, in key, out uint propType, out byte[]? data) ||
            data is null ||
            data.Length == 0)
        {
            return null;
        }

        return propType switch
        {
            DevPropTypeByte when data.Length >= 1 => data[0],
            DevPropTypeSByte when data.Length >= 1 => unchecked((sbyte)data[0]),
            DevPropTypeUInt16 when data.Length >= 2 => BitConverter.ToUInt16(data, 0),
            DevPropTypeInt16 when data.Length >= 2 => BitConverter.ToInt16(data, 0),
            DevPropTypeUInt32 when data.Length >= 4 => BitConverter.ToUInt32(data, 0) <= int.MaxValue
                ? (int)BitConverter.ToUInt32(data, 0)
                : null,
            DevPropTypeInt32 when data.Length >= 4 => BitConverter.ToInt32(data, 0),
            _ => null
        };
    }

    internal static uint? GetUInt32Property(uint devInst, in DevPropKey key)
    {
        if (!TryReadPropertyBytes(devInst, in key, out uint propType, out byte[]? data) ||
            data is null ||
            data.Length < 4 ||
            propType != DevPropTypeUInt32)
        {
            return null;
        }

        return BitConverter.ToUInt32(data, 0);
    }

    internal static Guid? GetGuidProperty(uint devInst, in DevPropKey key)
    {
        if (!TryReadPropertyBytes(devInst, in key, out uint propType, out byte[]? data) ||
            data is null ||
            data.Length < 16 ||
            propType != DevPropTypeGuid)
        {
            return null;
        }

        return new Guid(data.AsSpan(0, 16));
    }

    private static bool TryReadPropertyBytes(
        uint devInst,
        in DevPropKey key,
        out uint propertyType,
        out byte[]? buffer)
    {
        uint bufferSize = 0;
        uint firstResult = CM_Get_DevNode_PropertyW(
            devInst,
            in key,
            out propertyType,
            null,
            ref bufferSize,
            0);

        if (firstResult == CrNoSuchValue ||
            (firstResult != CrBufferSmall && firstResult != CrSuccess) ||
            bufferSize == 0 ||
            bufferSize > MaxPropertyBufferBytes)
        {
            buffer = null;
            return false;
        }

        buffer = new byte[bufferSize];
        uint secondResult = CM_Get_DevNode_PropertyW(
            devInst,
            in key,
            out propertyType,
            buffer,
            ref bufferSize,
            0);

        if (secondResult != CrSuccess)
        {
            buffer = null;
            return false;
        }

        return true;
    }
}
