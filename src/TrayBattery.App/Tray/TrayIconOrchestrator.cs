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
    private readonly Dictionary<string, ManagedDeviceSlot> _deviceSlots = new(StringComparer.OrdinalIgnoreCase);

    private ManagedStandbySlot? _standbySlot;
    private bool _appsUseLightTheme;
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

    public int ActiveIconCount => _deviceSlots.Count;
    public bool IsShowingStandby => _standbySlot is not null;

    public IReadOnlyCollection<string> ActiveDeviceIds => _deviceSlots.Keys;

    public void UpdateMenuTheme(bool appsUseLightTheme)
    {
        if (_disposed || _appsUseLightTheme == appsUseLightTheme)
        {
            return;
        }

        _appsUseLightTheme = appsUseLightTheme;

        foreach (ManagedDeviceSlot entry in _deviceSlots.Values)
        {
            entry.Slot.UpdateMenuTheme(appsUseLightTheme);
        }

        _standbySlot?.Slot.UpdateMenuTheme(appsUseLightTheme);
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

        if (visibleActive.Count == 0)
        {
            ClearAllDeviceSlots();
            EnsureStandbySlot(iconSizePx, lightTaskbar);
            return;
        }

        RemoveStandbySlot();

        // Remove disconnected or newly hidden devices immediately.
        List<string> staleIds = [];
        foreach (string existingId in _deviceSlots.Keys)
        {
            if (!activeIds.Contains(existingId))
            {
                staleIds.Add(existingId);
            }
        }

        foreach (string staleId in staleIds)
        {
            if (_deviceSlots.Remove(staleId, out ManagedDeviceSlot? staleEntry))
            {
                staleEntry.Dispose();
            }
        }

        // Add or update each active device slot.
        foreach (DeviceStatusView device in visibleActive)
        {
            DeviceIconKey iconKey = new(
                device.Kind,
                device.BatteryPercent,
                device.IsCharging,
                device.VisualState,
                iconSizePx,
                lightTaskbar);

            string tooltip = FormatTooltip(device);

            if (!_deviceSlots.TryGetValue(device.DeviceId, out ManagedDeviceSlot? entry))
            {
                ITrayIconSlot slot = _slotFactory.CreateSlot(_callbacks, _appsUseLightTheme);
                Drawing.Icon icon = TrayIconRenderer.RenderDeviceIcon(
                    device.Kind,
                    device.BatteryPercent,
                    device.IsCharging,
                    device.VisualState,
                    iconSizePx,
                    lightTaskbar);

                slot.SetIcon(icon);
                slot.TooltipText = tooltip;
                slot.Visible = true;

                _deviceSlots[device.DeviceId] = new ManagedDeviceSlot(slot, iconKey);
            }
            else
            {
                if (entry.LastKey != iconKey)
                {
                    Drawing.Icon icon = TrayIconRenderer.RenderDeviceIcon(
                        device.Kind,
                        device.BatteryPercent,
                        device.IsCharging,
                        device.VisualState,
                        iconSizePx,
                        lightTaskbar);

                    entry.Slot.SetIcon(icon);
                    entry.LastKey = iconKey;
                }

                if (!string.Equals(entry.Slot.TooltipText, tooltip, StringComparison.Ordinal))
                {
                    entry.Slot.TooltipText = tooltip;
                }

                if (!entry.Slot.Visible)
                {
                    entry.Slot.Visible = true;
                }
            }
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

    private static string TruncateNotifyIconText(string text)
    {
        // Win32 NOTIFYICONDATAW szTip supports up to 127 characters (excluding null terminator).
        const int MaxLength = 127;
        if (text.Length <= MaxLength)
        {
            return text;
        }

        return string.Concat(text.AsSpan(0, MaxLength - 1), "…");
    }

    private void EnsureStandbySlot(int iconSizePx, bool lightTaskbar)
    {
        StandbyIconKey key = new(iconSizePx, lightTaskbar);

        if (_standbySlot is null)
        {
            ITrayIconSlot slot = _slotFactory.CreateSlot(_callbacks, _appsUseLightTheme);
            Drawing.Icon icon = TrayIconRenderer.RenderStandbyIcon(iconSizePx, lightTaskbar);
            slot.SetIcon(icon);
            slot.TooltipText = StandbyTooltip;
            slot.Visible = true;
            _standbySlot = new ManagedStandbySlot(slot, key);
            return;
        }

        if (_standbySlot.LastKey != key)
        {
            Drawing.Icon icon = TrayIconRenderer.RenderStandbyIcon(iconSizePx, lightTaskbar);
            _standbySlot.Slot.SetIcon(icon);
            _standbySlot.LastKey = key;
        }

        if (!_standbySlot.Slot.Visible)
        {
            _standbySlot.Slot.Visible = true;
        }
    }

    private void RemoveStandbySlot()
    {
        if (_standbySlot is not null)
        {
            _standbySlot.Dispose();
            _standbySlot = null;
        }
    }

    private void ClearAllDeviceSlots()
    {
        foreach (ManagedDeviceSlot entry in _deviceSlots.Values)
        {
            entry.Dispose();
        }

        _deviceSlots.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ClearAllDeviceSlots();
        RemoveStandbySlot();
    }

    private readonly record struct DeviceIconKey(
        DeviceKind Kind,
        int? BatteryPercent,
        bool IsCharging,
        BatteryVisualState VisualState,
        int IconSizePx,
        bool LightTaskbar);

    private readonly record struct StandbyIconKey(int IconSizePx, bool LightTaskbar);

    private sealed class ManagedDeviceSlot(ITrayIconSlot slot, DeviceIconKey lastKey) : IDisposable
    {
        public ITrayIconSlot Slot { get; } = slot;
        public DeviceIconKey LastKey { get; set; } = lastKey;

        public void Dispose() => Slot.Dispose();
    }

    private sealed class ManagedStandbySlot(ITrayIconSlot slot, StandbyIconKey lastKey) : IDisposable
    {
        public ITrayIconSlot Slot { get; } = slot;
        public StandbyIconKey LastKey { get; set; } = lastKey;

        public void Dispose() => Slot.Dispose();
    }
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
