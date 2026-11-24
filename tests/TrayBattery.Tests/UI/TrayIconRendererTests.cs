using System.Runtime.InteropServices;
using TrayBattery.App.Rendering;
using TrayBattery.Core.Models;
using Drawing = System.Drawing;

namespace TrayBattery.Tests.UI;

public sealed partial class TrayIconRendererTests
{
    private const uint GrGdiObjects = 0;
    private const uint GrUserObjects = 1;

    [Theory]
    [InlineData(1.0, 16)]
    [InlineData(1.25, 20)]
    [InlineData(1.5, 24)]
    [InlineData(2.0, 32)]
    [InlineData(2.5, 32)]
    public void GetIconSizeForDpi_MapsStandardWindowsScalingCorrectly(double dpiScale, int expectedPx)
    {
        Assert.Equal(expectedPx, TrayIconRenderer.GetIconSizeForDpi(dpiScale));
    }

    [Theory]
    [InlineData(BatteryVisualState.ChargingBlue, 75, true, false, 0x3B, 0x82, 0xF6)]
    [InlineData(BatteryVisualState.HighGreen, 95, false, false, 0x22, 0xC5, 0x5E)]
    [InlineData(BatteryVisualState.NormalNeutral, 54, false, false, 0x94, 0xA3, 0xB8)]
    [InlineData(BatteryVisualState.NormalNeutral, 54, false, true, 0x64, 0x74, 0x8B)]
    [InlineData(BatteryVisualState.CriticalRed, 10, false, false, 0xEF, 0x44, 0x44)]
    public void RenderDeviceBitmap_ContainsExpectedSemanticBarColorAndDimensions(
        BatteryVisualState visualState,
        int percent,
        bool isCharging,
        bool lightTaskbar,
        byte expectedR,
        byte expectedG,
        byte expectedB)
    {
        foreach (int size in new[] { 16, 20, 24, 32 })
        {
            using Drawing.Bitmap bitmap = TrayIconRenderer.RenderDeviceBitmap(
                DeviceKind.Mouse,
                percent,
                isCharging,
                visualState,
                size,
                lightTaskbar);

            Assert.Equal(size, bitmap.Width);
            Assert.Equal(size, bitmap.Height);

            bool foundSemanticPixel = HasMatchingColorPixel(bitmap, expectedR, expectedG, expectedB, tolerance: 24);
            Assert.True(
                foundSemanticPixel,
                $"Expected semantic RGB({expectedR},{expectedG},{expectedB}) in rendered {size}x{size} bitmap for state {visualState}.");
        }
    }

    [Theory]
    [InlineData(DeviceKind.Mouse)]
    [InlineData(DeviceKind.Headset)]
    [InlineData(DeviceKind.Keyboard)]
    [InlineData(DeviceKind.Generic)]
    public void RenderDeviceBitmap_AllDeviceKindsAndNullBattery_RenderVisiblePixels(DeviceKind kind)
    {
        using Drawing.Bitmap bitmap = TrayIconRenderer.RenderDeviceBitmap(
            kind,
            batteryPercent: null,
            isCharging: false,
            BatteryVisualState.NormalNeutral,
            sizePx: 32,
            lightTaskbar: false);

        Assert.Equal(32, bitmap.Width);
        Assert.Equal(32, bitmap.Height);
        Assert.True(CountOpaquePixels(bitmap) > 40);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RenderStandbyBitmap_RendersCrispNonEmptyIconForDarkAndLightTaskbar(bool lightTaskbar)
    {
        using Drawing.Bitmap bitmap = TrayIconRenderer.RenderStandbyBitmap(32, lightTaskbar);

        Assert.Equal(32, bitmap.Width);
        Assert.Equal(32, bitmap.Height);
        Assert.True(CountOpaquePixels(bitmap) > 50);
    }

    [Theory]
    [InlineData(BatteryVisualState.ChargingBlue, 75, true, false, 0x3B, 0x82, 0xF6)]
    [InlineData(BatteryVisualState.HighGreen, 95, false, false, 0x22, 0xC5, 0x5E)]
    [InlineData(BatteryVisualState.CriticalRed, 10, false, true, 0xEF, 0x44, 0x44)]
    public void RenderAnchorBitmap_RendersCleanBatteryOutlineWithSemanticFill(
        BatteryVisualState state,
        int percent,
        bool isCharging,
        bool lightTaskbar,
        byte r,
        byte g,
        byte b)
    {
        using Drawing.Bitmap bitmap = TrayIconRenderer.RenderAnchorBitmap(percent, isCharging, state, 32, lightTaskbar);

        Assert.Equal(32, bitmap.Width);
        Assert.Equal(32, bitmap.Height);
        Assert.True(HasMatchingColorPixel(bitmap, r, g, b, tolerance: 24));
    }

    [Fact]
    public void RenderDeviceAndStandbyIcon_RepeatedRenderAndDispose_DoesNotLeakGdiOrUserHandles()
    {
        // Warm up GDI+ caches before measuring baseline handle counts.
        using (Drawing.Icon warm1 = TrayIconRenderer.RenderDeviceIcon(DeviceKind.Mouse, 80, false, BatteryVisualState.NormalNeutral, 32, false))
        using (Drawing.Icon warm2 = TrayIconRenderer.RenderStandbyIcon(32, false))
        {
            Assert.NotEqual(nint.Zero, warm1.Handle);
            Assert.NotEqual(nint.Zero, warm2.Handle);
        }

        nint process = GetCurrentProcess();
        uint gdiBefore = GetGuiResources(process, GrGdiObjects);
        uint userBefore = GetGuiResources(process, GrUserObjects);

        BatteryVisualState[] states =
        [
            BatteryVisualState.ChargingBlue,
            BatteryVisualState.HighGreen,
            BatteryVisualState.NormalNeutral,
            BatteryVisualState.CriticalRed
        ];

        for (int i = 0; i < 240; i++)
        {
            BatteryVisualState state = states[i % states.Length];
            using Drawing.Icon icon = TrayIconRenderer.RenderDeviceIcon(
                (DeviceKind)(i % 4),
                batteryPercent: i % 101,
                isCharging: state == BatteryVisualState.ChargingBlue,
                state,
                sizePx: 24,
                lightTaskbar: (i % 2) == 0);

            Assert.NotEqual(nint.Zero, icon.Handle);
        }

        for (int i = 0; i < 60; i++)
        {
            using Drawing.Icon standby = TrayIconRenderer.RenderStandbyIcon(24, lightTaskbar: (i % 2) == 0);
            Assert.NotEqual(nint.Zero, standby.Handle);
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();

        uint gdiAfter = GetGuiResources(process, GrGdiObjects);
        uint userAfter = GetGuiResources(process, GrUserObjects);

        long gdiDelta = (long)gdiAfter - gdiBefore;
        long userDelta = (long)userAfter - userBefore;

        Assert.True(gdiDelta <= 25, $"Detected potential GDI handle leak: before={gdiBefore}, after={gdiAfter}, delta={gdiDelta}");
        Assert.True(userDelta <= 25, $"Detected potential USER/HICON handle leak: before={userBefore}, after={userAfter}, delta={userDelta}");
    }

    private static bool HasMatchingColorPixel(Drawing.Bitmap bitmap, byte r, byte g, byte b, int tolerance)
    {
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                Drawing.Color px = bitmap.GetPixel(x, y);
                if (px.A >= 160 &&
                    Math.Abs(px.R - r) <= tolerance &&
                    Math.Abs(px.G - g) <= tolerance &&
                    Math.Abs(px.B - b) <= tolerance)
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static int CountOpaquePixels(Drawing.Bitmap bitmap)
    {
        int count = 0;
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y).A >= 80)
                {
                    count++;
                }
            }
        }

        return count;
    }

    [LibraryImport("kernel32.dll")]
    private static partial nint GetCurrentProcess();

    [LibraryImport("user32.dll")]
    private static partial uint GetGuiResources(nint hProcess, uint uiFlags);
}
