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
        configurationWrapper.Setup(x => x.IsBaseConfigurationJsonRelevant()).ReturnsAsync(true);
        configurationWrapper.Setup(x => x.GetBaseConfigurationAsync())
            .ReturnsAsync(() => new DtoBaseConfiguration
            {
                PersistFileLogLevel = persistFileLogLevel,
                PersistedFileLogLevel = persistedFileLogLevel,
                MqttClientIdPrefix = "Untouched-",
            });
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

    [Theory]
    [InlineData(true, "Debug", LogEventLevel.Debug, LogEventLevel.Debug)]
    [InlineData(null, "Debug", null, FileLogLevelService.DefaultFileLogLevel)]
    [InlineData(false, "Debug", null, FileLogLevelService.DefaultFileLogLevel)]
    [InlineData(true, "Loud", null, FileLogLevelService.DefaultFileLogLevel)]
    public async Task ApplyPersistedFileLogLevel_SetsTheKeptLevelOrTheDefault(bool? persistFileLogLevel, string? persistedFileLogLevel,
        LogEventLevel? expectedResult, LogEventLevel expectedLevel)
    {
        SetStoredConfiguration(persistFileLogLevel, persistedFileLogLevel);
        //E.g. the level kept before a backup restore replaced the configuration
        _fileLogLevelSwitch.MinimumLevel = LogEventLevel.Verbose;

        var result = await FileLogLevelService.ApplyPersistedFileLogLevel(Mock.Mock<IConfigurationWrapper>().Object, _fileLogLevelSwitch);

        Assert.Equal(expectedResult, result);
        Assert.Equal(expectedLevel, _fileLogLevelSwitch.MinimumLevel);
    }

    /// <summary>
    /// A first start has no base configuration yet; it must not be created before a pending restore is processed.
    /// </summary>
    [Fact]
    public async Task ApplyPersistedFileLogLevel_WithoutConfigurationFile_DoesNotReadIt()
    {
        var configurationWrapper = Mock.Mock<IConfigurationWrapper>();
        configurationWrapper.Setup(x => x.IsBaseConfigurationJsonRelevant()).ReturnsAsync(false);

        var result = await FileLogLevelService.ApplyPersistedFileLogLevel(configurationWrapper.Object, _fileLogLevelSwitch);

        Assert.Null(result);
        Assert.Equal(LogEventLevel.Fatal, _fileLogLevelSwitch.MinimumLevel);
        configurationWrapper.Verify(x => x.GetBaseConfigurationAsync(), Times.Never);
    }

    [Fact]
    public async Task ApplyPersistedFileLogLevel_WithUnreadableConfiguration_KeepsTheLevelAndDoesNotThrow()
    {
        var configurationWrapper = Mock.Mock<IConfigurationWrapper>();
        configurationWrapper.Setup(x => x.IsBaseConfigurationJsonRelevant()).ReturnsAsync(true);
        configurationWrapper.Setup(x => x.GetBaseConfigurationAsync()).ThrowsAsync(new InvalidOperationException("broken json"));
        _fileLogLevelSwitch.MinimumLevel = LogEventLevel.Error;

        var result = await FileLogLevelService.ApplyPersistedFileLogLevel(configurationWrapper.Object, _fileLogLevelSwitch);

        Assert.Null(result);
        Assert.Equal(LogEventLevel.Error, _fileLogLevelSwitch.MinimumLevel);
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
