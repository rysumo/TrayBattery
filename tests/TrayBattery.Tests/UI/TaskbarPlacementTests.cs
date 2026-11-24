using TrayBattery.App.UI;

namespace TrayBattery.Tests.UI;

public sealed class TaskbarPlacementTests
{
    [Fact]
    public void Calculate_StandardBottomTaskbar100PercentDpi_AnchorsLeftOfTrayAndCentersVertically()
    {
        TaskbarEnvironmentSnapshot env = new(
            TaskbarRect: new PixelRect(0, 1032, 1920, 1080),
            TrayNotifyRect: new PixelRect(1680, 1032, 1920, 1080),
            MonitorRect: new PixelRect(0, 0, 1920, 1080),
            DpiScale: 1.0,
            IsTaskbarVisible: true,
            IsFullscreenActive: false);

        TaskbarPlacementResult result = TaskbarPlacementCalculator.Calculate(
            env,
            activeDeviceCount: 2,
            stripWidthDip: 120,
            stripHeightDip: 34);

        Assert.True(result.ShouldShow);
        Assert.Equal(1680 - 120 - 8, result.LeftDip, precision: 2);
        Assert.Equal(1032 + (48 - 34) / 2.0, result.TopDip, precision: 2);
    }

    [Fact]
    public void Calculate_HiDpi150Percent_ConvertsPhysicalPixelsToDipAccurately()
    {
        TaskbarEnvironmentSnapshot env = new(
            TaskbarRect: new PixelRect(0, 1368, 2560, 1440),
            TrayNotifyRect: new PixelRect(2200, 1368, 2560, 1440),
            MonitorRect: new PixelRect(0, 0, 2560, 1440),
            DpiScale: 1.5,
            IsTaskbarVisible: true,
            IsFullscreenActive: false);

        TaskbarPlacementResult result = TaskbarPlacementCalculator.Calculate(
            env,
            activeDeviceCount: 2,
            stripWidthDip: 120,
            stripHeightDip: 34);

        Assert.True(result.ShouldShow);
        double expectedLeftPx = 2200 - (120 * 1.5) - (8 * 1.5);
        double expectedTopPx = 1368 + ((72 - (34 * 1.5)) / 2.0);
        Assert.Equal(expectedLeftPx / 1.5, result.LeftDip, precision: 2);
        Assert.Equal(expectedTopPx / 1.5, result.TopDip, precision: 2);
    }

    [Fact]
    public void Calculate_ZeroActiveDevicesOrFullscreenOrHiddenTaskbar_ReturnsShouldShowFalse()
    {
        TaskbarEnvironmentSnapshot normalEnv = new(
            TaskbarRect: new PixelRect(0, 1032, 1920, 1080),
            TrayNotifyRect: new PixelRect(1680, 1032, 1920, 1080),
            MonitorRect: new PixelRect(0, 0, 1920, 1080),
            DpiScale: 1.0,
            IsTaskbarVisible: true,
            IsFullscreenActive: false);

        Assert.False(TaskbarPlacementCalculator.Calculate(normalEnv, 0, 120, 34).ShouldShow);
        Assert.False(TaskbarPlacementCalculator.Calculate(normalEnv with { IsFullscreenActive = true }, 2, 120, 34).ShouldShow);
        Assert.False(TaskbarPlacementCalculator.Calculate(normalEnv with { IsTaskbarVisible = false }, 2, 120, 34).ShouldShow);
        Assert.False(TaskbarPlacementCalculator.Calculate(normalEnv with { TaskbarRect = new PixelRect(0, 1079, 1920, 1080) }, 2, 120, 34).ShouldShow);
    }

    [Fact]
    public void IsRectCoveringMonitor_DistinguishesMaximizedWindowFromTrueFullscreen()
    {
        PixelRect monitor = new(0, 0, 1920, 1080);
        PixelRect maximizedWithTaskbar = new(-8, -8, 1928, 1040);
        PixelRect borderlessFullscreen = new(0, 0, 1920, 1080);

        Assert.False(Win32TaskbarProbe.IsRectCoveringMonitor(maximizedWithTaskbar, monitor));
        Assert.True(Win32TaskbarProbe.IsRectCoveringMonitor(borderlessFullscreen, monitor));
        Assert.False(Win32TaskbarProbe.IsWindowAbove(nint.Zero, nint.Zero));
        Assert.False(Win32TaskbarProbe.IsWindowAbove(new nint(123), new nint(123)));
    }
}
