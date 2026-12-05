using System;
using Serilog.Events;
using TeslaSolarCharger.Server.Helper;
using Xunit;

namespace TeslaSolarCharger.Tests.Helper;

public class LogLevelParserTests
{
    [Theory]
    [InlineData("Verbose", LogEventLevel.Verbose)]
    [InlineData("debug", LogEventLevel.Debug)]
    [InlineData("INFORMATION", LogEventLevel.Information)]
    [InlineData("Warning", LogEventLevel.Warning)]
    [InlineData("Error", LogEventLevel.Error)]
    [InlineData("Fatal", LogEventLevel.Fatal)]
    [InlineData("1", LogEventLevel.Debug)]
    public void TryParse_AcceptsEveryDefinedLevel(string value, LogEventLevel expected)
    {
        Assert.True(LogLevelParser.TryParse(value, out var level));
        Assert.Equal(expected, level);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Trace")]
    [InlineData("42")]
    [InlineData("-1")]
    public void TryParse_RefusesUnknownLevels(string? value)
    {
        Assert.False(LogLevelParser.TryParse(value, out _));
    }

    [Fact]
    public void Parse_ReturnsTheLevel_OrThrowsForUnknownLevels()
    {
        Assert.Equal(LogEventLevel.Warning, LogLevelParser.Parse("warning", "level"));

        var exception = Assert.Throws<ArgumentException>(() => LogLevelParser.Parse("Loud", "level"));
        Assert.Equal("level", exception.ParamName);
        Assert.StartsWith(LogLevelParser.InvalidLogLevelMessage, exception.Message);
    }
}
