using Serilog.Core;
using Serilog.Events;
using TeslaSolarCharger.Server.Helper;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.BaseConfiguration;
using TeslaSolarCharger.Shared.Resources;

namespace TeslaSolarCharger.Server.Services;

public class FileLogLevelService(
    ILogger<FileLogLevelService> logger,
    [FromKeyedServices(StaticConstants.FileLogDependencyInjectionKey)] LoggingLevelSwitch fileLogLevelSwitch,
    IConfigurationWrapper configurationWrapper) : IFileLogLevelService
{
    /// <summary>
    /// The file log level after a restart while the level is not kept.
    /// </summary>
    public const LogEventLevel DefaultFileLogLevel = LogEventLevel.Fatal;

    private static bool IsKept(BaseConfigurationBase baseConfiguration)
        => baseConfiguration.PersistFileLogLevel ?? ConfigurationDefaults.PersistFileLogLevel;

    /// <summary>
    /// The file log level to apply at startup, or null if the default level should be used: the level is not kept, or
    /// the stored value is not a known log level.
    /// </summary>
    public static LogEventLevel? GetFileLogLevelToRestore(BaseConfigurationBase baseConfiguration)
    {
        if (IsKept(baseConfiguration) && LogLevelParser.TryParse(baseConfiguration.PersistedFileLogLevel, out var level))
        {
            return level;
        }
        return null;
    }

    /// <summary>
    /// Sets <paramref name="fileLogLevelSwitch"/> to the kept file log level of the stored base configuration, or to
    /// <see cref="DefaultFileLogLevel"/> when no level is kept. Used at startup, before the logger exists, and again
    /// after a backup restore replaced the base configuration. Only reads an existing file, as a first base
    /// configuration must not be created before a pending restore is processed. Never throws: a broken base
    /// configuration is reported by the regular startup.
    /// </summary>
    /// <returns>The restored level, or null if the default level is used or the configuration could not be read.</returns>
    public static async Task<LogEventLevel?> ApplyPersistedFileLogLevel(IConfigurationWrapper configurationWrapper,
        LoggingLevelSwitch fileLogLevelSwitch)
    {
        try
        {
            if (!await configurationWrapper.IsBaseConfigurationJsonRelevant().ConfigureAwait(false))
            {
                return null;
            }
            var baseConfiguration = await configurationWrapper.GetBaseConfigurationAsync().ConfigureAwait(false);
            var level = GetFileLogLevelToRestore(baseConfiguration);
            fileLogLevelSwitch.MinimumLevel = level ?? DefaultFileLogLevel;
            return level;
        }
        catch (Exception ex)
        {
            //Console, as the logger may not exist yet
            Console.WriteLine($"Could not restore the persisted file log level: {ex.Message}");
            return null;
        }
    }

    public string GetFileLogLevel()
    {
        logger.LogTrace("{method}()", nameof(GetFileLogLevel));
        return fileLogLevelSwitch.MinimumLevel.ToString();
    }

    public async Task SetFileLogLevel(string level)
    {
        logger.LogTrace("{method}({level})", nameof(SetFileLogLevel), level);
        fileLogLevelSwitch.MinimumLevel = LogLevelParser.Parse(level, nameof(level));
        var baseConfiguration = await configurationWrapper.GetBaseConfigurationAsync().ConfigureAwait(false);
        if (!IsKept(baseConfiguration))
        {
            return;
        }
        SetPersistedFileLogLevel(baseConfiguration);
        await configurationWrapper.UpdateBaseConfigurationAsync(baseConfiguration).ConfigureAwait(false);
    }

    public void SetPersistedFileLogLevel(BaseConfigurationBase baseConfiguration)
    {
        logger.LogTrace("{method}(baseConfiguration)", nameof(SetPersistedFileLogLevel));
        baseConfiguration.PersistedFileLogLevel = IsKept(baseConfiguration) ? fileLogLevelSwitch.MinimumLevel.ToString() : null;
    }
}
