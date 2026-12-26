using System;
using Autofac;
using Serilog.Core;
using Serilog.Events;
using TeslaSolarCharger.Server.Services;
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Server;

public class DebugServiceLogLevelTests(ITestOutputHelper outputHelper) : TestBase(outputHelper)
{
    private readonly LoggingLevelSwitch _inMemoryLogLevelSwitch = new(LogEventLevel.Verbose);

    private DebugService CreateService() =>
        Mock.Create<DebugService>(new TypedParameter(typeof(LoggingLevelSwitch), _inMemoryLogLevelSwitch));

    [Theory]
    [InlineData("debug", LogEventLevel.Debug)]
    [InlineData("Fatal", LogEventLevel.Fatal)]
    public void SetInMemoryLogLevel_ChangesTheInMemoryLevel(string level, LogEventLevel expected)
    {
        var service = CreateService();

        service.SetInMemoryLogLevel(level);

        Assert.Equal(expected, _inMemoryLogLevelSwitch.MinimumLevel);
        Assert.Equal(expected.ToString(), service.GetInMemoryLogLevel());
    }

    [Theory]
    [InlineData("Loud")]
    [InlineData("42")]
    [InlineData("")]
    public void SetInMemoryLogLevel_WithUnknownLevel_ThrowsAndKeepsTheLevel(string level)
    {
        Assert.Throws<ArgumentException>(() => CreateService().SetInMemoryLogLevel(level));

        Assert.Equal(LogEventLevel.Verbose, _inMemoryLogLevelSwitch.MinimumLevel);
    }
}
