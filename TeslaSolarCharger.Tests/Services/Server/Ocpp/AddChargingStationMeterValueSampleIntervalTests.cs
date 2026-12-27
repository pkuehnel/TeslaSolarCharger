using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ThePhaseSwitchCapabilityIsStored(bool canSwitch)
    {
        //False is also what a charge point gets that does not report the optional key at all (e.g. Easee).
        _configuration.Setup(c => c.CanSwitchBetween1And3Phases(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<bool?>(canSwitch, null, null));

        Assert.Null(await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None));
        var station = await StoredStation();
        Assert.Equal(canSwitch, station!.CanSwitchBetween1And3Phases);
        Assert.Single(station.Connectors);
    }

    private async Task AddStationWithPhaseSwitching()
    {
        //Configured while the charge point still reported phase switching, with automatic phase switching turned on.
        Context.OcppChargingStations.Add(new OcppChargingStation(ChargePointId) { Id = 1, CanSwitchBetween1And3Phases = true, });
        Context.OcppChargingStationConnectors.Add(new OcppChargingStationConnector("Connector 1")
        {
            Id = 1, OcppChargingStationId = 1, ConnectorId = 1, AutoSwitchBetween1And3PhasesEnabled = true,
        });
        await Context.SaveChangesAsync();
        DetachAllEntities();
    }

    private void ReportsPhaseSwitching(bool? canSwitch, string? error = null)
        => _configuration.Setup(c => c.CanSwitchBetween1And3Phases(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<bool?>(canSwitch, error, null));

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task LostPhaseSwitchingTurnsAutomaticPhaseSwitchingOff(bool? reported)
    {
        //False is also what a charge point gets that stopped reporting the optional key. Otherwise TSC would keep switching
        //phases and the user could not turn it off, as the toggle is only allowed for charge points that can switch.
        await AddStationWithPhaseSwitching();
        ReportsPhaseSwitching(reported);

        Assert.Null(await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None));

        var station = await StoredStation();
        Assert.NotEqual(true, station!.CanSwitchBetween1And3Phases);
        Assert.False(Assert.Single(station.Connectors).AutoSwitchBetween1And3PhasesEnabled);
    }

    [Fact]
    public async Task OnlyTheFlagOfConnectorsWithAutomaticPhaseSwitchingIsChanged()
    {
        await AddStationWithPhaseSwitching();
        Context.OcppChargingStationConnectors.Add(new OcppChargingStationConnector("Connector 2")
        {
            Id = 2, OcppChargingStationId = 1, ConnectorId = 2, AutoSwitchBetween1And3PhasesEnabled = false, MaxCurrent = 16, ShouldBeManaged = true,
        });
        await Context.SaveChangesAsync();
        DetachAllEntities();
        _configuration.Setup(c => c.NumberOfConnectors(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<int?>(2, null, null));
        ReportsPhaseSwitching(false);

        Assert.Null(await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None));

        var connectors = (await StoredStation())!.Connectors.OrderBy(c => c.ConnectorId).ToList();
        Assert.Equal(2, connectors.Count);
        Assert.All(connectors, c => Assert.False(c.AutoSwitchBetween1And3PhasesEnabled));
        Assert.Equal(16, connectors[1].MaxCurrent);
        Assert.True(connectors[1].ShouldBeManaged);
    }

    [Fact]
    public async Task AutomaticPhaseSwitchingStaysOnWhileTheChargePointSupportsIt()
    {
        await AddStationWithPhaseSwitching();
        ReportsPhaseSwitching(true);

        Assert.Null(await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None));

        Assert.True(Assert.Single((await StoredStation())!.Connectors).AutoSwitchBetween1And3PhasesEnabled);
    }

    [Fact]
    public async Task NoAnswerDoesNotTurnAutomaticPhaseSwitchingOff()
    {
        //A charge point that does not answer is refused; nothing is changed or stored.
        await AddStationWithPhaseSwitching();
        ReportsPhaseSwitching(null, "no answer");

        Assert.NotNull(await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None));

        var station = await StoredStation();
        Assert.True(station!.CanSwitchBetween1And3Phases);
        Assert.True(Assert.Single(station.Connectors).AutoSwitchBetween1And3PhasesEnabled);
    }

    [Fact]
    public async Task NoAnswerToThePhaseSwitchKeyRefusesTheStation()
    {
        //Only a charge point that does not answer is refused; a missing key means "not supported".
        _configuration.Setup(c => c.CanSwitchBetween1And3Phases(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<bool?>(null, "no answer", null));

        Assert.Contains("ConnectorSwitch3to1PhaseSupported", await _service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None));
    }

    /// <summary>
    /// The real configuration services against a fake charge point that reports <paramref name="reported"/> (a key not in
    /// it is unknown) and answers every ChangeConfiguration with <paramref name="answer"/>.
    /// </summary>
    private (OcppChargingStationConfigurationService Service, List<string> SentActions) WithChargePoint(
        Dictionary<string, string> reported, Func<ChangeConfigurationRequest, ConfigurationStatus> answer)
    {
        var sentActions = new List<string>();
        var connection = new Mock<IOcppWebSocketConnectionHandlingService>();
        connection.Setup(c => c.SendRequestAsync<GetConfigurationResponse>(ChargePointId, "GetConfiguration", It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync((string _, string action, object request, CancellationToken _, TimeSpan? _) =>
            {
                sentActions.Add(action);
                var key = ((GetConfigurationRequest)request).Key!.Single();
                return reported.TryGetValue(key, out var value)
                    ? new GetConfigurationResponse { ConfigurationKey = new List<KeyValue> { new() { Key = key, Value = value, }, }, }
                    : new GetConfigurationResponse { ConfigurationKey = new List<KeyValue>(), UnknownKey = new List<string> { key, }, };
            });
        connection.Setup(c => c.SendRequestAsync<ChangeConfigurationResponse>(ChargePointId, "ChangeConfiguration", It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync((string _, string action, object request, CancellationToken _, TimeSpan? _) =>
            {
                sentActions.Add(action);
                return new ChangeConfigurationResponse { Status = answer((ChangeConfigurationRequest)request), };
            });
        connection.Setup(c => c.SendRequestAsync<ResetResponse>(ChargePointId, "Reset", It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync((string _, string action, object _, CancellationToken _, TimeSpan? _) =>
            {
                sentActions.Add(action);
                return new ResetResponse { Status = ResetStatus.Accepted, };
            });
        var configurationWrapper = new Mock<IConfigurationWrapper>();
        configurationWrapper.Setup(w => w.OcppMaxMeterValueIntervalSeconds()).Returns(60);
        configurationWrapper.Setup(w => w.IsFirstRun()).Returns(true);
        var chargePointConfiguration = new OcppChargePointConfigurationService(Moq.Mock.Of<ILogger<OcppChargePointConfigurationService>>(),
            connection.Object, configurationWrapper.Object);
        var settings = new Mock<ISettings>();
        settings.Setup(s => s.OcppConnectorStates).Returns(new ConcurrentDictionary<int, DtoOcppConnectorState>());
        var service = new OcppChargingStationConfigurationService(Moq.Mock.Of<ILogger<OcppChargingStationConfigurationService>>(), Context,
            chargePointConfiguration, configurationWrapper.Object, Moq.Mock.Of<ISetupStateService>(), settings.Object);
        return (service, sentActions);
    }

    [Fact]
    public async Task AnEaseeIsConfiguredAndAdded()
    {
        //Replays the log of issue #2970: the charge point reports interval 0, only accepts 30 s, accepts every other key
        //and does not know ConnectorSwitch3to1PhaseSupported.
        var reported = new Dictionary<string, string>
        {
            ["MeterValueSampleInterval"] = "0",
            ["ClockAlignedDataInterval"] = "0",
            ["MeterValuesSampledData"] = "Current.Import,Current.Offered,Energy.Active.Import.Register,Power.Active.Import,Temperature,Voltage",
            ["MeterValuesAlignedData"] = "Current.Import,Current.Offered,Energy.Active.Import.Register,Power.Active.Import,Temperature,Voltage",
            ["NumberOfConnectors"] = "1",
        };
        var (service, sentActions) = WithChargePoint(reported, change =>
            change.Key == "MeterValueSampleInterval" && int.Parse(change.Value) < 30 ? ConfigurationStatus.Rejected : ConfigurationStatus.Accepted);

        var error = await service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        Assert.Null(error);
        var station = await StoredStation();
        Assert.NotNull(station);
        Assert.Equal(30, station.MeterValueSampleIntervalSeconds);
        Assert.False(station.CanSwitchBetween1And3Phases);
        Assert.Single(station.Connectors);
        Assert.DoesNotContain("Reset", sentActions);
    }

    [Fact]
    public async Task AnEBoxProfessionalIsConfiguredWithoutReboot()
    {
        //Replays the log of a Compleo/innogy eBox professional on a reconnect: it lists the measurands with a space after
        //each comma (also after TSC wrote them without), only accepts 15 s and answers RebootRequired to list changes.
        //Comparing the lists without ignoring the spaces hard-reset it on every connect.
        var reported = new Dictionary<string, string>
        {
            ["MeterValueSampleInterval"] = "15",
            ["ClockAlignedDataInterval"] = "60",
            ["MeterValuesSampledData"] = "Power.Active.Import, Current.Import, Voltage",
            ["MeterValuesAlignedData"] = "Power.Active.Import, Current.Import, Voltage",
            ["NumberOfConnectors"] = "1",
            ["ConnectorSwitch3to1PhaseSupported"] = "false",
        };
        var (service, sentActions) = WithChargePoint(reported, change => change.Key == "MeterValueSampleInterval"
            ? int.Parse(change.Value) < 15 ? ConfigurationStatus.Rejected : ConfigurationStatus.Accepted
            : ConfigurationStatus.RebootRequired);

        var error = await service.AddChargingStationIfNotExisting(ChargePointId, CancellationToken.None);

        Assert.Null(error);
        var station = await StoredStation();
        Assert.NotNull(station);
        Assert.Equal(15, station.MeterValueSampleIntervalSeconds);
        Assert.Single(station.Connectors);
        Assert.DoesNotContain("Reset", sentActions);
        //Only the interval is re-tested (5 and 10 rejected, 15 accepted), the measurand lists are left alone.
        Assert.Equal(3, sentActions.Count(a => a == "ChangeConfiguration"));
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
