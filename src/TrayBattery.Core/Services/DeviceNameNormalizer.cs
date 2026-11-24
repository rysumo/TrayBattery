using System.Text;

namespace TrayBattery.Core.Services;

public static class DeviceNameNormalizer
{
    private const string DefaultFallbackName = "Dispositivo sem fio";

    private static readonly string[] EndpointPrefixes =
    [
        "Headphones (",
        "Headset (",
        "Speakers (",
        "Microphone (",
        "Headset Earphone (",
        "Fones de ouvido (",
        "Alto-falantes (",
        "Microfone ("
    ];

    private static readonly string[] TrailingNoiseSuffixes =
    [
        " Hands-Free AG Audio",
        " Hands-Free AG",
        " Hands-Free Audio",
        " Hands-Free",
        " HF Audio",
        " Headset Audio",
        " Avrcp Transport",
        " AVRCP Transport",
        " A2DP SNK",
        " Stereo",
        "-Hands-Free AG Audio",
        "-Hands-Free AG"
    ];

    public static string Normalize(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return DefaultFallbackName;
        }

        string cleaned = CollapseWhitespaceAndControlChars(rawName);
        if (cleaned.Length == 0)
        {
            return DefaultFallbackName;
        }

        cleaned = UnwrapAudioEndpointWrapper(cleaned);

        string beforeSuffixStrip = cleaned;
        bool strippedAny;
        do
        {
            strippedAny = false;
            foreach (string suffix in TrailingNoiseSuffixes)
            {
                if (cleaned.Length > suffix.Length &&
                    cleaned.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                {
                    cleaned = cleaned[..^suffix.Length].Trim();
                    strippedAny = true;
                }
            }
        } while (strippedAny);

        if (cleaned.Length == 0)
        {
            cleaned = beforeSuffixStrip.Trim();
        }

        return cleaned.Length == 0 ? DefaultFallbackName : cleaned;
    }

    private static string UnwrapAudioEndpointWrapper(string value)
    {
        if (!value.EndsWith(')'))
        {
            return value;
        }

        foreach (string prefix in EndpointPrefixes)
        {
            if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                value.Length > prefix.Length + 1)
            {
                string inner = value[prefix.Length..^1].Trim();
                if (inner.Length > 0)
                {
                    return inner;
                }
            }
        }

        return value;
    }

    private static string CollapseWhitespaceAndControlChars(string input)
    {
        StringBuilder sb = new(input.Length);
        bool previousWasSpace = true;

        foreach (char ch in input)
        {
            if (ch == '\0' || char.IsControl(ch) || char.IsWhiteSpace(ch))
            {
                if (!previousWasSpace && (char.IsWhiteSpace(ch) || ch is '\r' or '\n' or '\t'))
                {
                    sb.Append(' ');
                    previousWasSpace = true;
                }

                continue;
            }

            sb.Append(ch);
            previousWasSpace = false;
        }

        if (sb.Length > 0 && sb[^1] == ' ')
        {
            sb.Length -= 1;
        }

        return sb.ToString();
    }
}
