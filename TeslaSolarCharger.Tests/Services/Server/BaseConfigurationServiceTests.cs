using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using Autofac;
using Moq;
using Serilog.Core;
using Serilog.Events;
using TeslaSolarCharger.Server.Services;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.BaseConfiguration;
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Server;

public class BaseConfigurationServiceTests(ITestOutputHelper outputHelper) : TestBase(outputHelper)
{
    /// <summary>
    /// The base configuration page sends back the persisted file log level it loaded, which is stale once the level was
    /// changed on the support page. Saving must store the running level instead.
    /// </summary>
    [Theory]
    [InlineData(null, null)]
    [InlineData(false, null)]
    [InlineData(true, "Debug")]
    public async Task UpdateBaseConfiguration_StoresTheRunningFileLogLevel_NotTheOneFromTheClient(bool? persistFileLogLevel, string? expected)
    {
        var fileLogLevelSwitch = new LoggingLevelSwitch(LogEventLevel.Debug);
        var fileLogLevelService = Mock.Create<FileLogLevelService>(new TypedParameter(typeof(LoggingLevelSwitch), fileLogLevelSwitch));
        var service = Mock.Create<BaseConfigurationService>(new TypedParameter(typeof(IFileLogLevelService), fileLogLevelService));
        var configuration = new DtoBaseConfiguration
        {
            PersistFileLogLevel = persistFileLogLevel,
            PersistedFileLogLevel = "Verbose",
        };

        await service.UpdateBaseConfigurationAsync(configuration);

        Mock.Mock<IConfigurationWrapper>().Verify(x => x.UpdateBaseConfigurationAsync(It.Is<DtoBaseConfiguration>(c =>
            c.PersistedFileLogLevel == expected && c.PersistFileLogLevel == persistFileLogLevel)), Times.Once);
    }

    [Fact]
    public void ProcessPendingRestore_WithoutPendingRestore_ReturnsFalse()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            Mock.Mock<IConfigurationWrapper>().Setup(x => x.PendingRestoreDirectory()).Returns(Path.Combine(root, "missing"));

            Assert.False(Mock.Create<BaseConfigurationService>().ProcessPendingRestore());
            Mock.Mock<IConfigurationWrapper>().Verify(x => x.InvalidateBaseConfigurationCache(), Times.Never);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// The startup applies the kept file log level of the restored configuration only when a restore happened, and
    /// the restored file must be read right away, not the cached content of the replaced one.
    /// </summary>
    [Fact]
    public void ProcessPendingRestore_WithPendingRestore_ReplacesTheConfigurationAndInvalidatesTheCache()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var pendingRestoreDirectory = Directory.CreateDirectory(Path.Combine(root, "pending")).FullName;
            var configDirectory = Directory.CreateDirectory(Path.Combine(root, "config")).FullName;
            File.WriteAllText(Path.Combine(configDirectory, "baseConfig.json"), "{\"old\":true}");
            var backupContent = Directory.CreateDirectory(Path.Combine(root, "backupContent")).FullName;
            File.WriteAllText(Path.Combine(backupContent, "baseConfig.json"), "{\"PersistFileLogLevel\":true}");
            ZipFile.CreateFromDirectory(backupContent, Path.Combine(pendingRestoreDirectory, "backup.zip"));
            var configurationWrapper = Mock.Mock<IConfigurationWrapper>();
            configurationWrapper.Setup(x => x.PendingRestoreDirectory()).Returns(pendingRestoreDirectory);
            configurationWrapper.Setup(x => x.RestoreTempDirectory()).Returns(Path.Combine(root, "restoreTemp"));
            configurationWrapper.Setup(x => x.ConfigFileDirectory()).Returns(configDirectory);

            Assert.True(Mock.Create<BaseConfigurationService>().ProcessPendingRestore());

            Assert.Equal("{\"PersistFileLogLevel\":true}", File.ReadAllText(Path.Combine(configDirectory, "baseConfig.json")));
            configurationWrapper.Verify(x => x.InvalidateBaseConfigurationCache(), Times.Once);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
