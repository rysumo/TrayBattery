using TrayBattery.Core.Models;

namespace TrayBattery.Core.Contracts;

public interface IStateStore
{
    AppPersistedState Load();
    void Save(AppPersistedState state);
}
