using Serilog.Core;
using Serilog.Events;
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
    public const string InvalidLogLevelMessage = "Invalid log level. Use one of: Verbose, Debug, Information, Warning, Error, Fatal";

    /// <summary>
    /// Parses a log level case insensitively. Values outside the defined levels (e.g. "42") are refused.
    /// </summary>
    public static bool TryParseLogLevel(string? value, out LogEventLevel level)
        => Enum.TryParse(value, true, out level) && Enum.IsDefined(level);

    /// <inheritdoc cref="TryParseLogLevel"/>
    /// <exception cref="ArgumentException">The level is not a known log level.</exception>
    public static LogEventLevel ParseLogLevel(string? value, string parameterName)
    {
        if (!TryParseLogLevel(value, out var level))
        {
            throw new ArgumentException(InvalidLogLevelMessage, parameterName);
        }
        return level;
    }

    /// <summary>
    /// The file log level to apply at startup, or null if the default level should be used: the level is not kept, or
    /// the stored value is not a known log level.
    /// </summary>
    public static LogEventLevel? GetFileLogLevelToRestore(BaseConfigurationBase baseConfiguration)
    {
        if ((baseConfiguration.PersistFileLogLevel ?? ConfigurationDefaults.PersistFileLogLevel)
            && TryParseLogLevel(baseConfiguration.PersistedFileLogLevel, out var level))
        {
            return level;
        }
        return null;
    }

    public string GetFileLogLevel()
    {
        logger.LogTrace("{method}()", nameof(GetFileLogLevel));
        return fileLogLevelSwitch.MinimumLevel.ToString();
    }

    public async Task SetFileLogLevel(string level)
    {
        logger.LogTrace("{method}({level})", nameof(SetFileLogLevel), level);
        fileLogLevelSwitch.MinimumLevel = ParseLogLevel(level, nameof(level));
        if (!configurationWrapper.PersistFileLogLevel())
        {
            return;
        }
        var baseConfiguration = await configurationWrapper.GetBaseConfigurationAsync().ConfigureAwait(false);
        SetPersistedFileLogLevel(baseConfiguration);
        await configurationWrapper.UpdateBaseConfigurationAsync(baseConfiguration).ConfigureAwait(false);
    }

    public void SetPersistedFileLogLevel(BaseConfigurationBase baseConfiguration)
    {
        logger.LogTrace("{method}(baseConfiguration)", nameof(SetPersistedFileLogLevel));
        baseConfiguration.PersistedFileLogLevel = (baseConfiguration.PersistFileLogLevel ?? ConfigurationDefaults.PersistFileLogLevel)
            ? fileLogLevelSwitch.MinimumLevel.ToString()
            : null;
    }
}
