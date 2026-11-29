using System.Windows;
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

    [Fact]
    public void Calculate_Windows10TopAndVerticalTaskbars_PositionsStripCorrectly()
    {
        TaskbarEnvironmentSnapshot topTaskbar = new(
            TaskbarRect: new PixelRect(0, 0, 1920, 40),
            TrayNotifyRect: new PixelRect(1700, 0, 1920, 40),
            MonitorRect: new PixelRect(0, 0, 1920, 1080),
            DpiScale: 1.0,
            IsTaskbarVisible: true,
            IsFullscreenActive: false);

        TaskbarPlacementResult topResult = TaskbarPlacementCalculator.Calculate(topTaskbar, 1, 80, 32);
        Assert.True(topResult.ShouldShow);
        Assert.Equal(1700 - 80 - 8, topResult.LeftDip, precision: 2);
        Assert.Equal(4.0, topResult.TopDip, precision: 2);

        TaskbarEnvironmentSnapshot leftTaskbar = new(
            TaskbarRect: new PixelRect(0, 0, 62, 1080),
            TrayNotifyRect: new PixelRect(0, 920, 62, 1080),
            MonitorRect: new PixelRect(0, 0, 1920, 1080),
            DpiScale: 1.0,
            IsTaskbarVisible: true,
            IsFullscreenActive: false);

        TaskbarPlacementResult leftResult = TaskbarPlacementCalculator.Calculate(leftTaskbar, 1, 52, 32);
        Assert.True(leftResult.ShouldShow);
        Assert.Equal(5.0, leftResult.LeftDip, precision: 2);
        Assert.Equal(920 - 32 - 8, leftResult.TopDip, precision: 2);
    }

    [Fact]
    public void FlyoutPositionCalculator_SupportsAllFourWindows10TaskbarEdges()
    {
        Rect screen = new(0, 0, 1920, 1080);
        Size flyout = new(396, 460);

        // Bottom taskbar centered above anchor strip.
        Point bottom = FlyoutPositionCalculator.Calculate(
            screen,
            new Rect(0, 0, 1920, 1040),
            flyout,
            new Rect(1550, 1043, 120, 34));
        Assert.Equal(1550 + 60 - 198, bottom.X, precision: 2);
        Assert.Equal(1040 - 460, bottom.Y, precision: 2);

        // Top taskbar (Windows 10).
        Point top = FlyoutPositionCalculator.Calculate(
            screen,
            new Rect(0, 40, 1920, 1040),
            flyout,
            new Rect(1550, 4, 120, 34));
        Assert.Equal(1550 + 60 - 198, top.X, precision: 2);
        Assert.Equal(40.0, top.Y, precision: 2);

        // Left taskbar (Windows 10).
        Point left = FlyoutPositionCalculator.Calculate(
            screen,
            new Rect(62, 0, 1858, 1080),
            flyout,
            new Rect(4, 900, 54, 34));
        Assert.Equal(62.0, left.X, precision: 2);
        Assert.Equal(934 - 460, left.Y, precision: 2);

        // Right taskbar (Windows 10).
        Point right = FlyoutPositionCalculator.Calculate(
            screen,
            new Rect(0, 0, 1858, 1080),
            flyout,
            new Rect(1862, 900, 54, 34));
        Assert.Equal(1858 - 396, right.X, precision: 2);
        Assert.Equal(934 - 460, right.Y, precision: 2);
    }
}
