using TrayBattery.App.Rendering;
using TrayBattery.Core.Contracts;
using TrayBattery.Core.Models;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace TrayBattery.App.Tray;

public interface ITrayIconSlot : IDisposable
{
    string TooltipText { get; set; }
    bool Visible { get; set; }
    void SetIcon(Drawing.Icon icon);
    void UpdateMenuTheme(bool appsUseLightTheme);
    void ShowContextMenuAtCursor();
}

public interface ITrayIconSlotFactory
{
    ITrayIconSlot CreateSlot(TrayIconCallbacks callbacks, bool appsUseLightTheme);
}

public sealed record TrayIconCallbacks(
    Action OnToggleFlyout,
    Action OnOpenFlyout,
    Action OnRefreshNow,
    Func<bool> IsStartupEnabled,
    Action<bool> OnToggleStartup,
    Action OnExit);

public sealed class TrayIconOrchestrator : IDisposable
{
    public const string StandbyTooltip = "TrayBattery — Nenhum periférico conectado";

    private readonly ITrayIconSlotFactory _slotFactory;
    private readonly TrayIconCallbacks _callbacks;

    private ITrayIconSlot? _anchorSlot;
    private AnchorIconKey? _lastIconKey;
    private bool _appsUseLightTheme;
    private bool _isShowingStandby;
    private int _activeDeviceCount;
    private bool _disposed;

    public TrayIconOrchestrator(
        IStartupService startupService,
        Action onToggleFlyout,
        Action onOpenFlyout,
        Action onRefreshNow,
        Action onExit,
        bool appsUseLightTheme = false,
        ITrayIconSlotFactory? slotFactory = null)
    {
        ArgumentNullException.ThrowIfNull(startupService);
        ArgumentNullException.ThrowIfNull(onToggleFlyout);
        ArgumentNullException.ThrowIfNull(onOpenFlyout);
        ArgumentNullException.ThrowIfNull(onRefreshNow);
        ArgumentNullException.ThrowIfNull(onExit);

        _appsUseLightTheme = appsUseLightTheme;
        _slotFactory = slotFactory ?? new WinFormsTrayIconSlotFactory();
        _callbacks = new TrayIconCallbacks(
            onToggleFlyout,
            onOpenFlyout,
            onRefreshNow,
            startupService.IsEnabled,
            startupService.SetEnabled,
            onExit);
    }

    public int ActiveIconCount => _anchorSlot is not null ? 1 : 0;
    public int ActiveDeviceCount => _activeDeviceCount;
    public bool IsShowingStandby => _isShowingStandby;

    public void UpdateMenuTheme(bool appsUseLightTheme)
    {
        if (_disposed || _appsUseLightTheme == appsUseLightTheme)
        {
            return;
        }

        _appsUseLightTheme = appsUseLightTheme;
        _anchorSlot?.UpdateMenuTheme(appsUseLightTheme);
    }

    public void ShowContextMenuAtCursor()
    {
        if (_disposed)
        {
            return;
        }

        _anchorSlot?.ShowContextMenuAtCursor();
    }

    public void ApplySnapshot(
        IReadOnlyList<DeviceStatusView> activeDevices,
        bool lightTaskbar,
        double dpiScale)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(activeDevices);

        int iconSizePx = TrayIconRenderer.GetIconSizeForDpi(dpiScale);

        List<DeviceStatusView> visibleActive = [];
        HashSet<string> activeIds = new(StringComparer.OrdinalIgnoreCase);

        foreach (DeviceStatusView device in activeDevices)
        {
            if (device is null || !device.IsConnected || device.IsHidden)
            {
                continue;
            }

            if (activeIds.Add(device.DeviceId))
            {
                visibleActive.Add(device);
            }
        }

        _activeDeviceCount = visibleActive.Count;
        _isShowingStandby = visibleActive.Count == 0;

        AnchorIconKey nextKey;
        string tooltip;

        if (visibleActive.Count == 0)
        {
            nextKey = new AnchorIconKey(IsStandby: true, LowestPercent: null, AnyCharging: false, BatteryVisualState.NormalNeutral, iconSizePx, lightTaskbar);
            tooltip = StandbyTooltip;
        }
        else
        {
            (int? lowestPercent, bool anyCharging, BatteryVisualState urgentState) = SummarizeAnchorState(visibleActive);
            nextKey = new AnchorIconKey(IsStandby: false, lowestPercent, anyCharging, urgentState, iconSizePx, lightTaskbar);
            tooltip = FormatCombinedTooltip(visibleActive);
        }

        if (_anchorSlot is null)
        {
            _anchorSlot = _slotFactory.CreateSlot(_callbacks, _appsUseLightTheme);
            _anchorSlot.SetIcon(RenderForKey(nextKey));
            _anchorSlot.TooltipText = tooltip;
            _anchorSlot.Visible = true;
            _lastIconKey = nextKey;
            return;
        }

        if (_lastIconKey != nextKey)
        {
            _anchorSlot.SetIcon(RenderForKey(nextKey));
            _lastIconKey = nextKey;
        }

        if (!string.Equals(_anchorSlot.TooltipText, tooltip, StringComparison.Ordinal))
        {
            _anchorSlot.TooltipText = tooltip;
        }

        if (!_anchorSlot.Visible)
        {
            _anchorSlot.Visible = true;
        }
    }

    public static string FormatTooltip(DeviceStatusView device)
    {
        ArgumentNullException.ThrowIfNull(device);

        string pctText = device.BatteryPercent.HasValue
            ? $"{Math.Clamp(device.BatteryPercent.Value, 0, 100)}%"
            : "--";

        string statusLabel = device.VisualState switch
        {
            BatteryVisualState.ChargingBlue => "Carregando",
            BatteryVisualState.HighGreen => "Carga alta",
            BatteryVisualState.CriticalRed => device.BatteryPercent is <= 5 ? "Crítica" : "Bateria baixa",
            BatteryVisualState.NormalNeutral => device.BatteryPercent.HasValue ? "Normal" : "Aguardando leitura",
            _ => "Normal"
        };

        string full = $"{device.DisplayName} — {pctText} ({statusLabel})";
        return TruncateNotifyIconText(full);
    }

    public static string FormatCombinedTooltip(IReadOnlyList<DeviceStatusView> devices)
    {
        ArgumentNullException.ThrowIfNull(devices);
        if (devices.Count == 0)
        {
            return StandbyTooltip;
        }

        if (devices.Count == 1)
        {
            return FormatTooltip(devices[0]);
        }

        List<string> parts = [];
        foreach (DeviceStatusView d in devices)
        {
            string pct = d.BatteryPercent.HasValue ? $"{Math.Clamp(d.BatteryPercent.Value, 0, 100)}%" : "--";
            string suffix = d.IsCharging ? " (Carregando)" : string.Empty;
            parts.Add($"{d.DisplayName}: {pct}{suffix}");
        }

        return TruncateNotifyIconText(string.Join(" | ", parts));
    }

    private static (int? LowestPercent, bool AnyCharging, BatteryVisualState UrgentState) SummarizeAnchorState(
        IReadOnlyList<DeviceStatusView> devices)
    {
        int? lowest = null;
        bool anyCharging = false;
        BatteryVisualState urgent = BatteryVisualState.HighGreen;
        int bestPriority = -1;

        foreach (DeviceStatusView d in devices)
        {
            if (d.BatteryPercent is int pct)
            {
                int clamped = Math.Clamp(pct, 0, 100);
                lowest = lowest.HasValue ? Math.Min(lowest.Value, clamped) : clamped;
            }

            if (d.IsCharging)
            {
                anyCharging = true;
            }

            int priority = d.VisualState switch
            {
                BatteryVisualState.CriticalRed => 4,
                BatteryVisualState.ChargingBlue => 3,
                BatteryVisualState.NormalNeutral => 2,
                BatteryVisualState.HighGreen => 1,
                _ => 0
            };

            if (priority > bestPriority)
            {
                bestPriority = priority;
                urgent = d.VisualState;
            }
        }

        return (lowest, anyCharging, urgent);
    }

    private static Drawing.Icon RenderForKey(AnchorIconKey key)
    {
        if (key.IsStandby)
        {
            return TrayIconRenderer.RenderStandbyIcon(key.IconSizePx, key.LightTaskbar);
        }

        return TrayIconRenderer.RenderAnchorIcon(
            key.LowestPercent,
            key.AnyCharging,
            key.UrgentState,
            key.IconSizePx,
            key.LightTaskbar);
    }

    private static string TruncateNotifyIconText(string text)
    {
        const int MaxLength = 127;
        if (text.Length <= MaxLength)
        {
            return text;
        }

        return string.Concat(text.AsSpan(0, MaxLength - 1), "…");
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _anchorSlot?.Dispose();
        _anchorSlot = null;
        _lastIconKey = null;
    }

    private readonly record struct AnchorIconKey(
        bool IsStandby,
        int? LowestPercent,
        bool AnyCharging,
        BatteryVisualState UrgentState,
        int IconSizePx,
        bool LightTaskbar);
}

internal sealed class WinFormsTrayIconSlotFactory : ITrayIconSlotFactory
{
    public ITrayIconSlot CreateSlot(TrayIconCallbacks callbacks, bool appsUseLightTheme)
    {
        return new WinFormsTrayIconSlot(callbacks, appsUseLightTheme);
    }
}

internal sealed class WinFormsTrayIconSlot : ITrayIconSlot
{
    private readonly Forms.NotifyIcon _notifyIcon;
    private readonly Forms.ContextMenuStrip _menu;
    private readonly Forms.ToolStripMenuItem _startupItem;
    private readonly TrayIconCallbacks _callbacks;

    private Drawing.Icon? _ownedIcon;
    private bool _disposed;

    public WinFormsTrayIconSlot(TrayIconCallbacks callbacks, bool appsUseLightTheme)
    {
        _callbacks = callbacks;

        _menu = new Forms.ContextMenuStrip
        {
            ShowImageMargin = false,
            Font = new Drawing.Font("Segoe UI", 9.5f, Drawing.FontStyle.Regular, Drawing.GraphicsUnit.Point)
        };

        Forms.ToolStripMenuItem openItem = new("Abrir painel")
        {
            Font = new Drawing.Font("Segoe UI", 9.5f, Drawing.FontStyle.Bold, Drawing.GraphicsUnit.Point)
        };
        openItem.Click += (_, _) => _callbacks.OnOpenFlyout();

        Forms.ToolStripMenuItem refreshItem = new("Atualizar agora");
        refreshItem.Click += (_, _) => _callbacks.OnRefreshNow();

        _startupItem = new Forms.ToolStripMenuItem("Iniciar com o Windows")
        {
            CheckOnClick = false
        };
        _startupItem.Click += (_, _) =>
        {
            bool nextState = !_startupItem.Checked;
            _callbacks.OnToggleStartup(nextState);
            _startupItem.Checked = _callbacks.IsStartupEnabled();
        };

        Forms.ToolStripMenuItem exitItem = new("Sair");
        exitItem.Click += (_, _) => _callbacks.OnExit();

        _menu.Items.Add(openItem);
        _menu.Items.Add(refreshItem);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(_startupItem);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(exitItem);

        _menu.Opening += (_, _) =>
        {
            _startupItem.Checked = _callbacks.IsStartupEnabled();
        };

        UpdateMenuTheme(appsUseLightTheme);

        _notifyIcon = new Forms.NotifyIcon
        {
            ContextMenuStrip = _menu,
            Visible = false
        };
        _notifyIcon.MouseUp += OnNotifyIconMouseUp;
    }

    public string TooltipText
    {
        get => _notifyIcon.Text;
        set => _notifyIcon.Text = value;
    }

    public bool Visible
    {
        get => _notifyIcon.Visible;
        set => _notifyIcon.Visible = value;
    }

    public void SetIcon(Drawing.Icon icon)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(icon);

        Drawing.Icon? previous = _ownedIcon;
        _ownedIcon = icon;
        _notifyIcon.Icon = icon;
        previous?.Dispose();
    }

    public void UpdateMenuTheme(bool appsUseLightTheme)
    {
        TrayMenuColorTable table = new(appsUseLightTheme);
        _menu.Renderer = new Forms.ToolStripProfessionalRenderer(table)
        {
            RoundedEdges = true
        };
        _menu.BackColor = table.MenuBackColor;
        _menu.ForeColor = table.MenuForeColor;

        foreach (Forms.ToolStripItem item in _menu.Items)
        {
            item.ForeColor = table.MenuForeColor;
        }
    }

    public void ShowContextMenuAtCursor()
    {
        if (_disposed)
        {
            return;
        }

        _startupItem.Checked = _callbacks.IsStartupEnabled();
        _menu.Show(Forms.Control.MousePosition);
    }

    private void OnNotifyIconMouseUp(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Left)
        {
            _callbacks.OnToggleFlyout();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.MouseUp -= OnNotifyIconMouseUp;
        _notifyIcon.Visible = false;
        _notifyIcon.Icon = null;
        _notifyIcon.Dispose();
        _ownedIcon?.Dispose();
        _ownedIcon = null;
        _menu.Dispose();
    }

    private sealed class TrayMenuColorTable(bool lightTheme) : Forms.ProfessionalColorTable
    {
        public Drawing.Color MenuBackColor => lightTheme
            ? Drawing.Color.FromArgb(255, 0xF6, 0xF8, 0xFA)
            : Drawing.Color.FromArgb(255, 0x18, 0x1B, 0x20);

        public Drawing.Color MenuForeColor => lightTheme
            ? Drawing.Color.FromArgb(255, 0x0F, 0x17, 0x2A)
            : Drawing.Color.FromArgb(255, 0xF1, 0xF5, 0xF9);

        private Drawing.Color HoverBackColor => lightTheme
            ? Drawing.Color.FromArgb(255, 0xE2, 0xE8, 0xF0)
            : Drawing.Color.FromArgb(255, 0x2A, 0x31, 0x3C);

        private Drawing.Color BorderColor => lightTheme
            ? Drawing.Color.FromArgb(255, 0xD0, 0xD7, 0xDE)
            : Drawing.Color.FromArgb(255, 0x30, 0x36, 0x3D);

        public override Drawing.Color ToolStripDropDownBackground => MenuBackColor;
        public override Drawing.Color ImageMarginGradientBegin => MenuBackColor;
        public override Drawing.Color ImageMarginGradientMiddle => MenuBackColor;
        public override Drawing.Color ImageMarginGradientEnd => MenuBackColor;
        public override Drawing.Color MenuBorder => BorderColor;
        public override Drawing.Color MenuItemBorder => HoverBackColor;
        public override Drawing.Color MenuItemSelected => HoverBackColor;
        public override Drawing.Color MenuItemSelectedGradientBegin => HoverBackColor;
        public override Drawing.Color MenuItemSelectedGradientEnd => HoverBackColor;
        public override Drawing.Color SeparatorDark => BorderColor;
        public override Drawing.Color SeparatorLight => BorderColor;
    }
}
