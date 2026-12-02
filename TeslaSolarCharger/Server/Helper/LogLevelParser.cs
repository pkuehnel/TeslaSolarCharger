using Serilog.Events;

namespace TeslaSolarCharger.Server.Helper;

public static class LogLevelParser
{
    public const string InvalidLogLevelMessage = "Invalid log level. Use one of: Verbose, Debug, Information, Warning, Error, Fatal";

    /// <summary>
    /// Parses a log level case insensitively. Values outside the defined levels (e.g. "42") are refused.
    /// </summary>
    public static bool TryParse(string? value, out LogEventLevel level)
        => Enum.TryParse(value, true, out level) && Enum.IsDefined(level);

    /// <inheritdoc cref="TryParse"/>
    /// <exception cref="ArgumentException">The level is not a known log level.</exception>
    public static LogEventLevel Parse(string? value, string parameterName)
    {
        if (!TryParse(value, out var level))
        {
            throw new ArgumentException(InvalidLogLevelMessage, parameterName);
        }
        return level;
    }
}
