using TeslaSolarCharger.Shared.Dtos.BaseConfiguration;

namespace TeslaSolarCharger.Server.Services.Contracts;

public interface IFileLogLevelService
{
    string GetFileLogLevel();

    /// <summary>
    /// Changes the running file log level and, while <see cref="BaseConfigurationBase.PersistFileLogLevel"/> is true,
    /// stores it so it is applied again after a restart.
    /// </summary>
    /// <exception cref="ArgumentException">The level is not a known log level.</exception>
    Task SetFileLogLevel(string level);

    /// <summary>
    /// Sets <see cref="BaseConfigurationBase.PersistedFileLogLevel"/> from the running file log level, or clears it
    /// when the level is not kept. Call before every save of a base configuration that may come from the client.
    /// </summary>
    void SetPersistedFileLogLevel(BaseConfigurationBase baseConfiguration);
}
