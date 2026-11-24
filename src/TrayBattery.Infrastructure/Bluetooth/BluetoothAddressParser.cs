using System.Text.RegularExpressions;

namespace TrayBattery.Infrastructure.Bluetooth;

public static partial class BluetoothAddressParser
{
    private const string BluetoothBaseUuidTail = "00805F9B34FB";
    private const string ZeroMac = "000000000000";

    [GeneratedRegex(@"^BTHENUM\\DEV_([0-9A-Fa-f]{12})(?:\\|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BthenumParentRegex();

    [GeneratedRegex(@"^BTHLE\\DEV_([0-9A-Fa-f]{12})(?:\\|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BthleParentRegex();

    [GeneratedRegex(@"(?:DEV_|BLUETOOTHDEVICE_|&|_)([0-9A-Fa-f]{12})(?:_|$|\\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InstanceSegmentMacRegex();

    [GeneratedRegex(@"\}_[^\r\n\\]*_([0-9A-Fa-f]{12})(?:\\|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BthleServiceSegmentMacRegex();

    public static bool IsBthenumParentDeviceNode(string? instanceId)
    {
        return !string.IsNullOrWhiteSpace(instanceId) &&
               BthenumParentRegex().IsMatch(instanceId.Trim());
    }

    public static bool IsBthleParentDeviceNode(string? instanceId)
    {
        return !string.IsNullOrWhiteSpace(instanceId) &&
               BthleParentRegex().IsMatch(instanceId.Trim());
    }

    public static bool TryExtractFromBthenumParent(string? instanceId, out string macUpper)
    {
        if (!string.IsNullOrWhiteSpace(instanceId))
        {
            Match match = BthenumParentRegex().Match(instanceId.Trim());
            if (match.Success && TryNormalizeAddress(match.Groups[1].Value, out macUpper))
            {
                return true;
            }
        }

        macUpper = string.Empty;
        return false;
    }

    public static bool TryExtractFromBthleParent(string? instanceId, out string macUpper)
    {
        if (!string.IsNullOrWhiteSpace(instanceId))
        {
            Match match = BthleParentRegex().Match(instanceId.Trim());
            if (match.Success && TryNormalizeAddress(match.Groups[1].Value, out macUpper))
            {
                return true;
            }
        }

        macUpper = string.Empty;
        return false;
    }

    public static bool TryExtractFromInstanceId(string? instanceId, out string macUpper)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            macUpper = string.Empty;
            return false;
        }

        string trimmed = instanceId.Trim();

        if (TryExtractFromBthenumParent(trimmed, out macUpper) ||
            TryExtractFromBthleParent(trimmed, out macUpper))
        {
            return true;
        }

        // Only inspect the third path segment (instance segment after second '\') so Bluetooth
        // service GUIDs like 0000111E-0000-1000-8000-00805F9B34FB in segment 2 are never matched.
        int firstSlash = trimmed.IndexOf('\\');
        if (firstSlash >= 0)
        {
            int secondSlash = trimmed.IndexOf('\\', firstSlash + 1);
            if (secondSlash >= 0 && secondSlash + 1 < trimmed.Length)
            {
                string instanceSegment = trimmed[(secondSlash + 1)..];
                MatchCollection matches = InstanceSegmentMacRegex().Matches(instanceSegment);
                for (int i = matches.Count - 1; i >= 0; i--)
                {
                    if (TryNormalizeAddress(matches[i].Groups[1].Value, out macUpper))
                    {
                        return true;
                    }
                }
            }

            // Fallback for BTHLEDEVICE\{0000180F-...}_DEV_VID&..._AABBCCDDEEFF\9&...
            // where the 12-hex MAC trails the closing '}' of the service GUID in segment 2.
            string afterEnumerator = trimmed[(firstSlash + 1)..];
            Match bleServiceMatch = BthleServiceSegmentMacRegex().Match(afterEnumerator);
            if (bleServiceMatch.Success &&
                TryNormalizeAddress(bleServiceMatch.Groups[1].Value, out macUpper))
            {
                return true;
            }
        }

        macUpper = string.Empty;
        return false;
    }

    public static bool TryResolveMac(PnpDeviceNodeSnapshot node, out string macUpper)
    {
        ArgumentNullException.ThrowIfNull(node);

        if (TryNormalizeAddress(node.BluetoothAddress, out macUpper))
        {
            return true;
        }

        return TryExtractFromInstanceId(node.InstanceId, out macUpper);
    }

    public static bool TryNormalizeAddress(string? rawAddress, out string macUpper)
    {
        if (string.IsNullOrWhiteSpace(rawAddress))
        {
            macUpper = string.Empty;
            return false;
        }

        Span<char> hex = stackalloc char[12];
        int count = 0;

        foreach (char ch in rawAddress)
        {
            if (ch is ':' or '-' or ' ' or '.')
            {
                continue;
            }

            if (!Uri.IsHexDigit(ch))
            {
                macUpper = string.Empty;
                return false;
            }

            if (count == 12)
            {
                macUpper = string.Empty;
                return false;
            }

            hex[count++] = char.ToUpperInvariant(ch);
        }

        if (count != 12)
        {
            macUpper = string.Empty;
            return false;
        }

        string candidate = new(hex);
        if (string.Equals(candidate, ZeroMac, StringComparison.Ordinal) ||
            string.Equals(candidate, BluetoothBaseUuidTail, StringComparison.Ordinal))
        {
            macUpper = string.Empty;
            return false;
        }

        macUpper = candidate;
        return true;
    }

    public static bool TryFormatFromUInt64(ulong bluetoothAddress, out string macUpper)
    {
        if (bluetoothAddress == 0 || bluetoothAddress > 0xFFFF_FFFF_FFFFUL)
        {
            macUpper = string.Empty;
            return false;
        }

        return TryNormalizeAddress(bluetoothAddress.ToString("X12"), out macUpper);
    }
}
