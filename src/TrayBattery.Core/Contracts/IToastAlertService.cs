using TrayBattery.Core.Models;

namespace TrayBattery.Core.Contracts;

public interface IToastAlertService
{
    void ShowBatteryAlert(DeviceStatusView device, AlertNotificationKind kind);
}
