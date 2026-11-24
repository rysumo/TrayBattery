namespace TrayBattery.Core.Contracts;

public interface IStartupService
{
    bool IsEnabled();
    void SetEnabled(bool enabled);
}
