using System;
using System.Threading.Tasks;
using Autofac;
using Moq;
using Serilog.Core;
using Serilog.Events;
using TeslaSolarCharger.Server.Services;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.BaseConfiguration;
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Server;

/// <summary>
/// The file log level is kept across restarts only while <see cref="BaseConfigurationBase.PersistFileLogLevel"/> is
/// true; undecided (null) keeps the old behaviour of starting with the default level after every restart.
/// </summary>
public class FileLogLevelServiceTests(ITestOutputHelper outputHelper) : TestBase(outputHelper)
{
    private readonly LoggingLevelSwitch _fileLogLevelSwitch = new(LogEventLevel.Fatal);

    //AutoMock ignores [FromKeyedServices], so the switch is handed in explicitly.
    private FileLogLevelService CreateService() =>
        Mock.Create<FileLogLevelService>(new TypedParameter(typeof(LoggingLevelSwitch), _fileLogLevelSwitch));

    private void SetStoredConfiguration(bool? persistFileLogLevel, string? persistedFileLogLevel = null)
    {
        var configurationWrapper = Mock.Mock<IConfigurationWrapper>();
        configurationWrapper.Setup(x => x.PersistFileLogLevel())
            .Returns(persistFileLogLevel ?? ConfigurationDefaults.PersistFileLogLevel);
        configurationWrapper.Setup(x => x.GetBaseConfigurationAsync())
            .ReturnsAsync(() => new DtoBaseConfiguration
            {
                PersistFileLogLevel = persistFileLogLevel,
                PersistedFileLogLevel = persistedFileLogLevel,
                MqttClientIdPrefix = "Untouched-",
            });
    }

    [Theory]
    [InlineData("Verbose", LogEventLevel.Verbose)]
    [InlineData("debug", LogEventLevel.Debug)]
    [InlineData("INFORMATION", LogEventLevel.Information)]
    [InlineData("Warning", LogEventLevel.Warning)]
    [InlineData("Error", LogEventLevel.Error)]
    [InlineData("Fatal", LogEventLevel.Fatal)]
    [InlineData("1", LogEventLevel.Debug)]
    public void TryParseLogLevel_AcceptsEveryDefinedLevel(string value, LogEventLevel expected)
    {
        Assert.True(FileLogLevelService.TryParseLogLevel(value, out var level));
        Assert.Equal(expected, level);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Trace")]
    [InlineData("42")]
    [InlineData("-1")]
    public void TryParseLogLevel_RefusesUnknownLevels(string? value)
    {
        Assert.False(FileLogLevelService.TryParseLogLevel(value, out _));
    }

    [Fact]
    public void ParseLogLevel_ThrowsForUnknownLevels()
    {
        var exception = Assert.Throws<ArgumentException>(() => FileLogLevelService.ParseLogLevel("Loud", "level"));
        Assert.Equal("level", exception.ParamName);
        Assert.Equal(LogEventLevel.Warning, FileLogLevelService.ParseLogLevel("warning", "level"));
    }

    [Theory]
    [InlineData(null, "Verbose", null)]
    [InlineData(false, "Verbose", null)]
    [InlineData(true, "Verbose", LogEventLevel.Verbose)]
    [InlineData(true, "debug", LogEventLevel.Debug)]
    [InlineData(true, null, null)]
    [InlineData(true, "", null)]
    [InlineData(true, "Loud", null)]
    [InlineData(true, "42", null)]
    public void GetFileLogLevelToRestore_OnlyRestoresAKnownLevelWhileTheFlagIsTrue(bool? persistFileLogLevel, string? persistedFileLogLevel,
        LogEventLevel? expected)
    {
        var configuration = new BaseConfigurationBase
        {
            PersistFileLogLevel = persistFileLogLevel,
            PersistedFileLogLevel = persistedFileLogLevel,
        };

        Assert.Equal(expected, FileLogLevelService.GetFileLogLevelToRestore(configuration));
    }

    [Fact]
    public void GetFileLogLevel_ReturnsTheRunningLevel()
    {
        _fileLogLevelSwitch.MinimumLevel = LogEventLevel.Warning;

        Assert.Equal("Warning", CreateService().GetFileLogLevel());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    public async Task SetFileLogLevel_ChangesOnlyTheRunningLevel_WhenTheLevelIsNotKept(bool? persistFileLogLevel)
    {
        SetStoredConfiguration(persistFileLogLevel);

        await CreateService().SetFileLogLevel("verbose");

        Assert.Equal(LogEventLevel.Verbose, _fileLogLevelSwitch.MinimumLevel);
        Mock.Mock<IConfigurationWrapper>().Verify(x => x.UpdateBaseConfigurationAsync(It.IsAny<DtoBaseConfiguration>()), Times.Never);
    }

    [Fact]
    public async Task SetFileLogLevel_StoresTheLevel_WhenTheLevelIsKept()
    {
        SetStoredConfiguration(true, "Fatal");

        await CreateService().SetFileLogLevel("debug");

        Assert.Equal(LogEventLevel.Debug, _fileLogLevelSwitch.MinimumLevel);
        Mock.Mock<IConfigurationWrapper>().Verify(x => x.UpdateBaseConfigurationAsync(It.Is<DtoBaseConfiguration>(c =>
            c.PersistedFileLogLevel == "Debug"
            && c.PersistFileLogLevel == true
            && c.MqttClientIdPrefix == "Untouched-")), Times.Once);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SetFileLogLevel_WithUnknownLevel_ThrowsAndChangesNothing(bool? persistFileLogLevel)
    {
        SetStoredConfiguration(persistFileLogLevel);
        _fileLogLevelSwitch.MinimumLevel = LogEventLevel.Error;

        await Assert.ThrowsAsync<ArgumentException>(() => CreateService().SetFileLogLevel("Loud"));

        Assert.Equal(LogEventLevel.Error, _fileLogLevelSwitch.MinimumLevel);
        Mock.Mock<IConfigurationWrapper>().Verify(x => x.UpdateBaseConfigurationAsync(It.IsAny<DtoBaseConfiguration>()), Times.Never);
    }

    [Theory]
    [InlineData(null, "Verbose", null)]
    [InlineData(false, "Verbose", null)]
    [InlineData(true, null, "Information")]
    [InlineData(true, "Verbose", "Information")]
    public void SetPersistedFileLogLevel_UsesTheRunningLevelInsteadOfTheClientValue(bool? persistFileLogLevel, string? valueFromClient,
        string? expected)
    {
        _fileLogLevelSwitch.MinimumLevel = LogEventLevel.Information;
        var configuration = new DtoBaseConfiguration
        {
            PersistFileLogLevel = persistFileLogLevel,
            PersistedFileLogLevel = valueFromClient,
        };

        CreateService().SetPersistedFileLogLevel(configuration);

        Assert.Equal(expected, configuration.PersistedFileLogLevel);
    }
}
