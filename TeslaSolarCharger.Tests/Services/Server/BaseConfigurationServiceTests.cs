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
}
