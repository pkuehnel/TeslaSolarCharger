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
using TeslaSolarCharger.Shared.Dtos.ChargingStation;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Dtos.Settings;
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Server.Ocpp;

/// <summary>
/// A charging station is only taken over once every configuration key is accepted. The MeterValueSampleInterval it
/// accepted is stored, as the slowest managed station determines the minimum time between power changes.
/// </summary>
public class AddChargingStationMeterValueSampleIntervalTests : TestBase
{
    private const string ChargePointId = "EH000001";

    private readonly Mock<IOcppChargePointConfigurationService> _configuration = new();
    private readonly OcppChargingStationConfigurationService _service;

    public AddChargingStationMeterValueSampleIntervalTests(ITestOutputHelper outputHelper)
        : base(outputHelper)
    {
        var settings = new Mock<ISettings>();
        settings.Setup(s => s.OcppConnectorStates).Returns(new ConcurrentDictionary<int, DtoOcppConnectorState>());
        var configurationWrapper = new Mock<IConfigurationWrapper>();
        configurationWrapper.Setup(w => w.IsFirstRun()).Returns(true);

        _service = new(Moq.Mock.Of<ILogger<OcppChargingStationConfigurationService>>(), Context, _configuration.Object,
            configurationWrapper.Object, Moq.Mock.Of<ISetupStateService>(), settings.Object);

        Configured(5, false);
        _configuration.Setup(c => c.NumberOfConnectors(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<int?>(1, null, null));
        _configuration.Setup(c => c.CanSwitchBetween1And3Phases(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<bool?>(false, null, null));
        _configuration.Setup(c => c.RebootCharger(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<object>(new object(), null, null));
    }

    private void Configured(int interval, bool rebootRequired)
        => _configuration.Setup(c => c.ConfigureMeterValues(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<DtoChargePointMeterValueConfiguration>(new(interval, rebootRequired), null, null));

    private void NotAccepted()
        => _configuration.Setup(c => c.ConfigureMeterValues(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<DtoChargePointMeterValueConfiguration>(null, "The charge point did not accept MeterValueSampleInterval", null));

    private async Task<OcppChargingStation?> StoredStation()
    {
        DetachAllEntities();
        return await Context.OcppChargingStations.Include(s => s.Connectors)
            .FirstOrDefaultAsync(s => s.ChargepointId == ChargePointId);
    }

    private async Task AddStoredStation(int? interval)
    {
        Context.OcppChargingStations.Add(new OcppChargingStation(ChargePointId) { MeterValueSampleIntervalSeconds = interval, });
        await Context.SaveChangesAsync();
        DetachAllEntities();
    }

    [Fact]
    public async Task AStationAcceptingFiveSecondsIsAddedWithFiveSeconds()
    {
        var error = await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        Assert.Null(error);
        var station = await StoredStation();
        Assert.NotNull(station);
        Assert.Equal(5, station.MeterValueSampleIntervalSeconds);
        Assert.Single(station.Connectors);
        _configuration.Verify(c => c.RebootCharger(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ALongerAcceptedIntervalIsStored()
    {
        Configured(15, false);

        await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        Assert.Equal(15, (await StoredStation())!.MeterValueSampleIntervalSeconds);
    }

    [Fact]
    public async Task AReconnectStoresTheIntervalAcceptedNow()
    {
        //The interval is re-tested on every connect, e.g. after a firmware update allows five seconds.
        await AddStoredStation(15);

        await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        Assert.Equal(5, (await StoredStation())!.MeterValueSampleIntervalSeconds);
    }

    [Fact]
    public async Task AStationWithANotAcceptedKeyIsNotAdded()
    {
        NotAccepted();

        var error = await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        Assert.Null(await StoredStation());
        //Shown to the user as the reason why the charging station is not controlled.
        Assert.Equal("The charge point did not accept MeterValueSampleInterval", error);
        _configuration.Verify(c => c.NumberOfConnectors(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _configuration.Verify(c => c.RebootCharger(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task AStoredIntervalIsKeptWhenAKeyIsNotAccepted()
    {
        await AddStoredStation(15);
        NotAccepted();

        //An existing station is refused as well.
        Assert.NotNull(await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None));

        Assert.Equal(15, (await StoredStation())!.MeterValueSampleIntervalSeconds);
    }

    [Fact]
    public async Task AnUnreadableNumberOfConnectorsRefusesTheStation()
    {
        _configuration.Setup(c => c.NumberOfConnectors(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<int?>(null, "no answer", null));

        Assert.Contains("NumberOfConnectors", await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None));
        Assert.Null(await StoredStation());
    }

    [Fact]
    public async Task AnUnreadablePhaseSwitchCapabilityRefusesTheStation()
    {
        _configuration.Setup(c => c.CanSwitchBetween1And3Phases(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<bool?>(null, "no answer", null));

        Assert.Contains("ConnectorSwitch3to1PhaseSupported", await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None));
    }

    [Fact]
    public async Task DeletingAStationForgetsWhyItWasRefused()
    {
        //A station added again under the same id must not show the reason of the deleted one.
        await AddStoredStation(15);
        var settings = new Settings();
        settings.OcppChargePointConfigurationErrors[ChargePointId] = "The charge point did not accept MeterValueSampleInterval";
        var service = new OcppChargingStationConfigurationService(Moq.Mock.Of<ILogger<OcppChargingStationConfigurationService>>(), Context,
            _configuration.Object, Moq.Mock.Of<IConfigurationWrapper>(), Moq.Mock.Of<ISetupStateService>(), settings);
        var stationId = (await StoredStation())!.Id;

        await service.DeleteChargingStation(stationId);

        Assert.False(settings.OcppChargePointConfigurationErrors.ContainsKey(ChargePointId));
        Assert.Null(await StoredStation());
    }

    [Fact]
    public async Task TheStationIsStoredBeforeTheChargePointReboots()
    {
        //A rebooting charge point answers nothing more, so everything has to be stored by then.
        Configured(10, true);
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
        Configured(10, true);
        _configuration.Setup(c => c.RebootCharger(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<object>(null, "no answer", null));

        await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        Assert.Equal(10, (await StoredStation())!.MeterValueSampleIntervalSeconds);
    }

    private async Task AddStation(int id, string chargepointId, int? interval, bool managed)
    {
        Context.OcppChargingStations.Add(new OcppChargingStation(chargepointId) { Id = id, MeterValueSampleIntervalSeconds = interval, });
        Context.OcppChargingStationConnectors.Add(new OcppChargingStationConnector(chargepointId + " 1")
        {
            Id = id, OcppChargingStationId = id, ConnectorId = 1, ShouldBeManaged = managed,
        });
        await Context.SaveChangesAsync();
        DetachAllEntities();
    }

    [Fact]
    public async Task TheSlowestManagedStationIsFound()
    {
        await AddStation(1, "FAST", 5, true);
        await AddStation(2, "SLOW", 20, true);
        await AddStation(3, "SLOWER", 15, true);
        //Not controlled, so it does not slow anything down.
        await AddStation(4, "UNMANAGED", 60, false);
        await AddStation(5, "UNKNOWN", null, true);

        var result = await _service.GetSlowestChargingStation();

        Assert.Equal(new DtoSlowestChargingStation("SLOW", 20), result);
    }

    [Fact]
    public async Task StationsWithTheDefaultIntervalCountAsWell()
    {
        //Also five seconds require a minimum time between power changes (3 x 5 s).
        await AddStation(1, "FAST", 5, true);

        Assert.Equal(new DtoSlowestChargingStation("FAST", 5), await _service.GetSlowestChargingStation());
    }

    [Fact]
    public async Task AStationNotConfiguredSinceTheUpdateCountsWithTheDefault()
    {
        await AddStation(1, "UNKNOWN", null, true);

        Assert.Equal(new DtoSlowestChargingStation("UNKNOWN", 5), await _service.GetSlowestChargingStation());
    }

    [Fact]
    public async Task WithoutManagedStationsThereIsNoSlowestStation()
    {
        await AddStation(1, "UNMANAGED", 60, false);

        Assert.Null(await _service.GetSlowestChargingStation());
    }
}
