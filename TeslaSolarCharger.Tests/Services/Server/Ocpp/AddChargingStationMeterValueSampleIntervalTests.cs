using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Moq;
using TeslaSolarCharger.Model.Entities.TeslaSolarCharger;
using TeslaSolarCharger.Server.Dtos;
using TeslaSolarCharger.Server.Dtos.Ocpp;
using TeslaSolarCharger.Server.Services;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Dtos.Settings;
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Server.Ocpp;

/// <summary>
/// A charging station is only taken over once every configuration key is set. The one tolerance is the
/// MeterValueSampleInterval: a longer interval the charge point accepted is stored, so reconnects do not loop.
/// </summary>
public class AddChargingStationMeterValueSampleIntervalTests : TestBase
{
    private const string ChargePointId = "EH000001";

    private readonly Mock<IOcppChargePointConfigurationService> _configuration = new();

    public AddChargingStationMeterValueSampleIntervalTests(ITestOutputHelper outputHelper)
        : base(outputHelper)
    {
        var settings = new Mock<ISettings>();
        settings.Setup(s => s.OcppConnectorStates).Returns(new ConcurrentDictionary<int, DtoOcppConnectorState>());
        var configurationWrapper = new Mock<IConfigurationWrapper>();
        configurationWrapper.Setup(w => w.IsFirstRun()).Returns(true);

        _service = new(Moq.Mock.Of<ILogger<OcppChargingStationConfigurationService>>(), Context, _configuration.Object,
            configurationWrapper.Object, Moq.Mock.Of<ISetupStateService>(), settings.Object);

        _configuration.Setup(c => c.IsReconfigurationRequired(ChargePointId, It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<bool?>(true, null, null));
        _configuration.Setup(c => c.SetMeterValuesSampledDataConfiguration(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Answer(ConfigurationStatus.Accepted));
        _configuration.Setup(c => c.SetMeterValuesClockAligedDataConfiguration(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Answer(ConfigurationStatus.Accepted));
        _configuration.Setup(c => c.SetMeterValuesClockAlignedIntervalConfiguration(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Answer(ConfigurationStatus.Accepted));
        IntervalAccepted(5, ConfigurationStatus.Accepted);
        _configuration.Setup(c => c.NumberOfConnectors(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<int?>(1, null, null));
        _configuration.Setup(c => c.CanSwitchBetween1And3Phases(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<bool?>(false, null, null));
        _configuration.Setup(c => c.RebootCharger(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<object>(new object(), null, null));
    }

    private readonly OcppChargingStationConfigurationService _service;

    private static Result<ChangeConfigurationResponse> Answer(ConfigurationStatus status)
        => status is ConfigurationStatus.Accepted or ConfigurationStatus.RebootRequired
            ? new(new() { Status = status, }, null, null)
            : new(new() { Status = status, }, $"The chargepoint responded with configuration status {status}", null);

    private void IntervalAccepted(int interval, ConfigurationStatus status)
        => _configuration.Setup(c => c.SetMeterValuesSampleIntervalConfiguration(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<DtoMeterValueSampleIntervalChange>(new(interval, status), null, null));

    private async Task<OcppChargingStation?> StoredStation()
    {
        DetachAllEntities();
        return await Context.OcppChargingStations.Include(s => s.Connectors)
            .FirstOrDefaultAsync(s => s.ChargepointId == ChargePointId);
    }

    [Fact]
    public async Task AStationAcceptingFiveSecondsIsAddedWithFiveSeconds()
    {
        await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        var station = await StoredStation();
        Assert.NotNull(station);
        Assert.Equal(5, station.MeterValueSampleIntervalSeconds);
        Assert.Single(station.Connectors);
        _configuration.Verify(c => c.RebootCharger(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ALongerAcceptedIntervalIsStored()
    {
        IntervalAccepted(15, ConfigurationStatus.Accepted);

        await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        var station = await StoredStation();
        Assert.NotNull(station);
        Assert.Equal(15, station.MeterValueSampleIntervalSeconds);
    }

    [Fact]
    public async Task AStationRejectingEveryIntervalIsNotAdded()
    {
        _configuration.Setup(c => c.SetMeterValuesSampleIntervalConfiguration(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<DtoMeterValueSampleIntervalChange>(null, "rejected every interval", null));

        await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        Assert.Null(await StoredStation());
        _configuration.Verify(c => c.SetMeterValuesClockAligedDataConfiguration(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AnyOtherRejectedKeyStillBlocksTheStation()
    {
        IntervalAccepted(15, ConfigurationStatus.Accepted);
        _configuration.Setup(c => c.SetMeterValuesClockAlignedIntervalConfiguration(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Answer(ConfigurationStatus.Rejected));

        await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        Assert.Null(await StoredStation());
    }

    [Fact]
    public async Task ARejectedSampledDataKeyStillBlocksTheStation()
    {
        _configuration.Setup(c => c.SetMeterValuesSampledDataConfiguration(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Answer(ConfigurationStatus.Rejected));

        await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        Assert.Null(await StoredStation());
        _configuration.Verify(c => c.SetMeterValuesSampleIntervalConfiguration(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task TheAcceptedIntervalIsStoredBeforeTheChargePointReboots()
    {
        //A rebooting charge point answers nothing more. Without the stored interval the next connect would expect five
        //seconds again, reconfigure and reboot again.
        IntervalAccepted(10, ConfigurationStatus.RebootRequired);
        int? storedIntervalAtReboot = null;
        _configuration.Setup(c => c.RebootCharger(ChargePointId, It.IsAny<CancellationToken>()))
            .Callback(() => storedIntervalAtReboot = Context.OcppChargingStations.AsNoTracking()
                .Single(s => s.ChargepointId == ChargePointId).MeterValueSampleIntervalSeconds)
            .ReturnsAsync(new Result<object>(new object(), null, null));

        await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        _configuration.Verify(c => c.RebootCharger(ChargePointId, It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(10, storedIntervalAtReboot);
    }

    [Fact]
    public async Task AFailedRebootStillLeavesTheStationStored()
    {
        IntervalAccepted(10, ConfigurationStatus.RebootRequired);
        _configuration.Setup(c => c.RebootCharger(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<object>(null, "no answer", null));

        await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        Assert.Equal(10, (await StoredStation())!.MeterValueSampleIntervalSeconds);
    }

    [Fact]
    public async Task ABlockedStationIsNotRebooted()
    {
        _configuration.Setup(c => c.SetMeterValuesSampledDataConfiguration(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Answer(ConfigurationStatus.RebootRequired));
        _configuration.Setup(c => c.SetMeterValuesClockAligedDataConfiguration(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Answer(ConfigurationStatus.Rejected));

        await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        Assert.Null(await StoredStation());
        _configuration.Verify(c => c.RebootCharger(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AStoredIntervalIsKeptWhenALaterKeyIsRejected()
    {
        Context.OcppChargingStations.Add(new OcppChargingStation(ChargePointId) { MeterValueSampleIntervalSeconds = 15, });
        await Context.SaveChangesAsync();
        DetachAllEntities();
        IntervalAccepted(20, ConfigurationStatus.Accepted);
        _configuration.Setup(c => c.SetMeterValuesClockAlignedIntervalConfiguration(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Answer(ConfigurationStatus.Rejected));

        await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        Assert.Equal(15, (await StoredStation())!.MeterValueSampleIntervalSeconds);
    }

    [Fact]
    public async Task AReconnectExpectsTheStoredInterval()
    {
        Context.OcppChargingStations.Add(new OcppChargingStation(ChargePointId) { MeterValueSampleIntervalSeconds = 15, });
        await Context.SaveChangesAsync();
        DetachAllEntities();
        _configuration.Setup(c => c.IsReconfigurationRequired(ChargePointId, 15, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<bool?>(false, null, null));

        await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        _configuration.Verify(c => c.SetMeterValuesSampleIntervalConfiguration(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        var station = await StoredStation();
        Assert.Equal(15, station!.MeterValueSampleIntervalSeconds);
        Assert.Single(station.Connectors);
    }

    [Fact]
    public async Task AStationFromBeforeTheIntervalWasStoredExpectsFiveSeconds()
    {
        Context.OcppChargingStations.Add(new OcppChargingStation(ChargePointId));
        await Context.SaveChangesAsync();
        DetachAllEntities();
        _configuration.Setup(c => c.IsReconfigurationRequired(ChargePointId, 5, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<bool?>(false, null, null));

        await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        _configuration.Verify(c => c.IsReconfigurationRequired(ChargePointId, 5, It.IsAny<CancellationToken>()), Times.Once);
        _configuration.Verify(c => c.SetMeterValuesSampleIntervalConfiguration(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        Assert.Null((await StoredStation())!.MeterValueSampleIntervalSeconds);
    }
}
