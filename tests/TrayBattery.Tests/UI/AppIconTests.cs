using System.Buffers.Binary;
using System.IO;

namespace TrayBattery.Tests.UI;

public sealed class AppIconTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Fact]
    public void TrayBatteryIco_ExistsAndContainsMultiResolutionValidPngFrames()
    {
        string icoPath = LocateRepoIconPath();
        Assert.True(File.Exists(icoPath), $"Application icon file not found at '{icoPath}'.");

        byte[] data = File.ReadAllBytes(icoPath);
        Assert.True(data.Length > 1024, "ICO file is unexpectedly small.");

        ushort reserved = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(0, 2));
        ushort type = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2, 2));
        ushort count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4, 2));

        Assert.Equal(0, reserved);
        Assert.Equal(1, type);
        Assert.True(count >= 6, $"Expected at least 6 icon frames, found {count}.");

        HashSet<int> sizes = [];
        for (int i = 0; i < count; i++)
        {
            int entryOffset = 6 + (i * 16);
            int width = data[entryOffset] == 0 ? 256 : data[entryOffset];
            int height = data[entryOffset + 1] == 0 ? 256 : data[entryOffset + 1];
            uint frameSize = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(entryOffset + 8, 4));
            uint frameOffset = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(entryOffset + 12, 4));

            Assert.Equal(width, height);
            Assert.True(frameSize > 64);
            Assert.True(frameOffset + frameSize <= (uint)data.Length);
            Assert.True(data.AsSpan((int)frameOffset, PngSignature.Length).SequenceEqual(PngSignature),
                $"Frame {width}x{height} does not start with a valid PNG signature.");

            sizes.Add(width);
        }

        Assert.Contains(16, sizes);
        Assert.Contains(32, sizes);
        Assert.Contains(48, sizes);
        Assert.Contains(256, sizes);
    }

    private static string LocateRepoIconPath()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);
        while (current is not null)
        {
            string candidate = Path.Combine(current.FullName, "src", "TrayBattery.App", "Assets", "TrayBattery.ico");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing src/TrayBattery.App/Assets/TrayBattery.ico.");
    }
}
