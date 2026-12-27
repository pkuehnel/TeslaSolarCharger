using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using TeslaSolarCharger.Model.Contracts;
using TeslaSolarCharger.Model.EntityFramework;
using TeslaSolarCharger.Model.Entities.TeslaSolarCharger;
using TeslaSolarCharger.Server.Dtos;
using TeslaSolarCharger.Server.Dtos.Ocpp;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.Settings;
using TeslaSolarCharger.Shared.Resources.Contracts;
using Xunit;
using OcppService = TeslaSolarCharger.Server.Services.OcppWebSocketConnectionHandlingService;

namespace TeslaSolarCharger.Tests.Services.Server.Ocpp;

/// <summary>
/// How a charge point connection is set up and talked to. The delay before configuring is skipped in these tests.
///
/// A charging station that does not accept every required configuration key must not be controlled - also when it is
/// already known. It is disconnected, so no connector state exists and nothing is sent to it, and every reconnect tries
/// the configuration again.
///
/// A StatusNotification is answered at once, also while the charge point is still configured and no connector state
/// exists. Its status is kept on the connection it arrived on and applied once the connector state is created - never
/// on a connection that was refused, closed or replaced in the meantime.
///
/// Requests to the charge point wait for their answer as long as the caller allows, so slow configuration requests do
/// not cost the connection while everything else keeps its short timeout.
/// </summary>
public sealed class OcppConnectionHandlingTests : IAsyncDisposable
{
    private const string ChargePointId = "EH000001";
    private const int FirstConnectorId = 7;
    private const int SecondConnectorId = 8;
    private const string RefusalReason = "The charge point did not accept MeterValueSampleInterval";
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromSeconds(5);
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 9, 15, 0, TimeSpan.Zero);

    private readonly Mock<IOcppChargingStationConfigurationService> _chargingStationConfiguration = new();
    private readonly Mock<IOcppChargePointConfigurationService> _chargePointConfiguration = new();
    private readonly Mock<IManualCarHandlingService> _manualCarHandling = new();
    private readonly Mock<IDateTimeProvider> _dateTimeProvider = new();
    private readonly ConcurrentQueue<OcppChargingStationConnectorValueLog> _valueLogs = new();
    private readonly List<FakeOcppWebSocket> _webSockets = new();
    private readonly Settings _settings = new();
    private readonly OcppService _service;

    //Statuses are handled while the connection is configured, each with its own database context as in production. So
    //the database is shared between contexts, and kept alive by this connection.
    private readonly DbContextOptions<TeslaSolarChargerContext> _databaseOptions;
    private readonly SqliteConnection _databaseKeepAlive;

    public OcppConnectionHandlingTests()
    {
        _dateTimeProvider.Setup(d => d.DateTimeOffSetUtcNow()).Returns(Now);
        _manualCarHandling.Setup(m => m.UpdateStateFromConnectorAsync(It.IsAny<int>(), It.IsAny<DtoOcppConnectorState>()))
            .ReturnsAsync(new ManualCarOperationResult(false, false));
        var databaseValueBuffer = new Mock<IDatabaseValueBufferService>();
        databaseValueBuffer.Setup(b => b.Add(It.IsAny<OcppChargingStationConnectorValueLog>()))
            .Callback((OcppChargingStationConnectorValueLog log) => _valueLogs.Enqueue(log));
        var connectionString = $"DataSource=file:ocpp{Guid.NewGuid():N}?mode=memory&cache=shared";
        _databaseKeepAlive = new SqliteConnection(connectionString);
        _databaseKeepAlive.Open();
        _databaseOptions = new DbContextOptionsBuilder<TeslaSolarChargerContext>().UseSqlite(connectionString).Options;
        using (var context = NewContext())
        {
            context.Database.EnsureCreated();
        }
        var services = new ServiceCollection()
            .AddSingleton(_chargingStationConfiguration.Object)
            .AddSingleton(_chargePointConfiguration.Object)
            .AddSingleton(_manualCarHandling.Object)
            .AddSingleton(databaseValueBuffer.Object)
            .AddSingleton(Mock.Of<ILoadPointManagementService>())
            .AddScoped<ITeslaSolarChargerContext>(_ => NewContext())
            .BuildServiceProvider();
        _service = new(Mock.Of<ILogger<OcppService>>(), Mock.Of<IConstants>(), services, _settings, _dateTimeProvider.Object)
        {
            ListenDelay = TimeSpan.Zero,
        };
    }

    public ValueTask DisposeAsync()
    {
        //Ends the receive loops, which would otherwise wait for their heartbeat timeout.
        foreach (var webSocket in _webSockets)
        {
            webSocket.CloseByChargePoint();
        }
        _databaseKeepAlive.Dispose();
        return ValueTask.CompletedTask;
    }

    [Fact]
    public async Task AKnownStationThatRejectsItsConfigurationIsDisconnectedAndNotControlled()
    {
        await AddKnownStation();
        var lifetime = new TaskCompletionSource<object?>();
        var (webSocket, configuration, connection) = await ConnectWhileConfiguring(lifetime: lifetime);
        await SendStatusAndWaitForAnswer(webSocket, "sn1", 1, "Preparing", Now);

        configuration.Refuse();
        await connection.WaitAsync(AnswerTimeout);

        //Without a connector state nothing controls the connector, and the status reported meanwhile is not applied.
        Assert.Empty(_settings.OcppConnectorStates);
        Assert.Empty(_valueLogs);
        Assert.True(webSocket.WasClosedByServer);
        //Ends the request of the OCPP controller, which closes the connection.
        Assert.True(lifetime.Task.IsCompleted);
        //Shown to the user instead of "connection not established".
        Assert.Equal(RefusalReason, _settings.OcppChargePointConfigurationErrors[ChargePointId]);
    }

    [Fact]
    public async Task AStationThatAcceptsItsConfigurationStaysConnectedAndIsControlled()
    {
        await AddKnownStation();
        _settings.OcppChargePointConfigurationErrors[ChargePointId] = RefusalReason;
        var lifetime = new TaskCompletionSource<object?>();

        var webSocket = await ConnectConfiguredStation(lifetime: lifetime);

        Assert.True(_settings.OcppConnectorStates.ContainsKey(FirstConnectorId));
        Assert.False(webSocket.WasClosedByServer);
        Assert.False(lifetime.Task.IsCompleted);
        //The reason from an earlier connect is gone.
        Assert.False(_settings.OcppChargePointConfigurationErrors.ContainsKey(ChargePointId));
    }

    [Fact]
    public async Task AFailedConfigurationDoesNotCloseANewerConnection()
    {
        //The charge point reconnects while its previous configuration attempt is still running. When that attempt fails
        //it must only close its own connection, not the newer one that already replaced it.
        await AddKnownStation();
        var (firstWebSocket, firstConfiguration, firstConnection) = await ConnectWhileConfiguring();
        var secondLifetime = new TaskCompletionSource<object?>();
        var secondWebSocket = await ConnectConfiguredStation(lifetime: secondLifetime);

        firstConfiguration.Fail("A task was canceled.");
        await firstConnection.WaitAsync(AnswerTimeout);

        Assert.True(firstWebSocket.WasClosedByServer);
        Assert.False(secondWebSocket.WasClosedByServer);
        Assert.False(secondLifetime.Task.IsCompleted);
        Assert.True(_settings.OcppConnectorStates.ContainsKey(FirstConnectorId));
        //The failed requests of the replaced connection are no rejection by the charge point.
        Assert.False(_settings.OcppChargePointConfigurationErrors.ContainsKey(ChargePointId));
    }

    [Fact]
    public async Task ALateSuccessOfAReplacedConnectionDoesNotControlARefusedStation()
    {
        //The newer connection was refused. The older attempt then succeeds, but its requests went over the newer, now
        //closed connection - it must not bring back connector states for a station without a connection.
        await AddKnownStation();
        var (_, firstConfiguration, firstConnection) = await ConnectWhileConfiguring();
        _chargingStationConfiguration.Setup(c => c.AddChargingStationIfNotExisting(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(RefusalReason);
        var secondWebSocket = NewWebSocket();
        await _service.AddWebSocket(ChargePointId, secondWebSocket, new(), CancellationToken.None);

        firstConfiguration.Succeed();
        await firstConnection.WaitAsync(AnswerTimeout);

        Assert.True(secondWebSocket.WasClosedByServer);
        Assert.Empty(_settings.OcppConnectorStates);
        Assert.Equal(RefusalReason, _settings.OcppChargePointConfigurationErrors[ChargePointId]);
    }

    [Fact]
    public async Task AStatusDuringConfigurationIsAnsweredAtOnceAndAppliedAfterConfiguration()
    {
        await AddKnownStation();
        bool? chargingWhenAskedForStatus = null;
        _chargePointConfiguration.Setup(c => c.TriggerStatusNotification(ChargePointId, It.IsAny<CancellationToken>()))
            .Callback(() => chargingWhenAskedForStatus = _settings.OcppConnectorStates[FirstConnectorId].IsCharging.Value)
            .ReturnsAsync(new Result<object>(null, null, null));
        var (webSocket, configuration, connection) = await ConnectWhileConfiguring();

        await SendStatusAndWaitForAnswer(webSocket, "sn1", 1, "Charging", Now.AddSeconds(-30));

        //Answered with an empty result, not held back until the configuration ends or turned into an error.
        Assert.DoesNotContain(webSocket.SentFrames, f => f.StartsWith("[4,"));
        Assert.False(_settings.OcppConnectorStates.ContainsKey(FirstConnectorId));
        Assert.Empty(_valueLogs);

        configuration.Succeed();
        await connection.WaitAsync(AnswerTimeout);

        var state = _settings.OcppConnectorStates[FirstConnectorId];
        Assert.True(state.IsPluggedIn.Value);
        Assert.True(state.IsCharging.Value);
        Assert.Equal(Now.AddSeconds(-30), state.IsPluggedIn.Timestamp);
        var log = Assert.Single(_valueLogs);
        Assert.Equal(FirstConnectorId, log.OcppChargingStationConnectorId);
        Assert.True(log.BooleanValue);
        Assert.Equal(Now.AddSeconds(-30), log.Timestamp);
        //The status is applied before the charge point is asked for its status again.
        Assert.True(chargingWhenAskedForStatus);
    }

    [Fact]
    public async Task AnUnplugReportedDuringConfigurationClearsTheConfirmedCarCombination()
    {
        await AddKnownStation();
        _settings.ConfirmedLoadPointCarCombinations[FirstConnectorId] = (1, Now.AddHours(-1));
        var (webSocket, configuration, connection) = await ConnectWhileConfiguring();

        await SendStatusAndWaitForAnswer(webSocket, "sn1", 1, "Available", Now.AddSeconds(-30));
        Assert.True(_settings.ConfirmedLoadPointCarCombinations.ContainsKey(FirstConnectorId));
        configuration.Succeed();
        await connection.WaitAsync(AnswerTimeout);

        var state = _settings.OcppConnectorStates[FirstConnectorId];
        Assert.False(state.IsPluggedIn.Value);
        Assert.False(state.IsCharging.Value);
        Assert.False(_settings.ConfirmedLoadPointCarCombinations.ContainsKey(FirstConnectorId));
        var log = Assert.Single(_valueLogs);
        Assert.False(log.BooleanValue);
    }

    [Theory]
    [InlineData("Available", "Preparing")]
    [InlineData("Preparing", "Available")]
    public async Task AnOlderStatusArrivingSecondDoesNotReplaceTheNewerOne(string newerStatus, string olderStatus)
    {
        //Frames are handled concurrently, so an older status can arrive after a newer one.
        await AddKnownStation();
        var (webSocket, configuration, connection) = await ConnectWhileConfiguring();

        await SendStatusAndWaitForAnswer(webSocket, "sn1", 1, newerStatus, Now.AddSeconds(-10));
        await SendStatusAndWaitForAnswer(webSocket, "sn2", 1, olderStatus, Now.AddSeconds(-20));
        configuration.Succeed();
        await connection.WaitAsync(AnswerTimeout);

        var state = _settings.OcppConnectorStates[FirstConnectorId];
        Assert.Equal(newerStatus == "Preparing", state.IsPluggedIn.Value);
        Assert.Equal(Now.AddSeconds(-10), state.IsPluggedIn.Timestamp);
        var log = Assert.Single(_valueLogs);
        Assert.Equal(Now.AddSeconds(-10), log.Timestamp);
    }

    [Fact]
    public async Task ANewerStatusReplacesTheKeptOne()
    {
        await AddKnownStation();
        var (webSocket, configuration, connection) = await ConnectWhileConfiguring();

        await SendStatusAndWaitForAnswer(webSocket, "sn1", 1, "Preparing", Now.AddSeconds(-20));
        await SendStatusAndWaitForAnswer(webSocket, "sn2", 1, "Charging", Now.AddSeconds(-10));
        configuration.Succeed();
        await connection.WaitAsync(AnswerTimeout);

        var state = _settings.OcppConnectorStates[FirstConnectorId];
        Assert.True(state.IsCharging.Value);
        Assert.Equal(Now.AddSeconds(-10), state.IsCharging.Timestamp);
    }

    [Fact]
    public async Task AStatusWithoutTimestampKeepsTheTimeItArrived()
    {
        await AddKnownStation();
        var (webSocket, configuration, connection) = await ConnectWhileConfiguring();

        await SendStatusAndWaitForAnswer(webSocket, "sn1", 1, "Preparing", null);
        //The configuration takes a while; applying the status later must not make it look newer than it is.
        _dateTimeProvider.Setup(d => d.DateTimeOffSetUtcNow()).Returns(Now.AddMinutes(1));
        configuration.Succeed();
        await connection.WaitAsync(AnswerTimeout);

        var state = _settings.OcppConnectorStates[FirstConnectorId];
        Assert.True(state.IsPluggedIn.Value);
        Assert.Equal(Now, state.IsPluggedIn.Timestamp);
    }

    [Fact]
    public async Task AStatusArrivingWhileTheConnectorStatesAreAddedIsAppliedExactlyOnce()
    {
        //Whichever comes second - the status or the connector state - applies the status, so it is neither lost nor
        //applied twice. Repeated to give the two a chance to interleave in different orders.
        await AddKnownStation();
        for (var i = 0; i < 50; i++)
        {
            _valueLogs.Clear();
            var (webSocket, configuration, connection) = await ConnectWhileConfiguring();
            var timestamp = Now.AddSeconds(i);
            var uniqueId = $"race{i}";

            var succeed = Task.Run(configuration.Succeed);
            webSocket.Receive(StatusNotification(uniqueId, 1, "Preparing", timestamp));
            await succeed;
            await connection.WaitAsync(AnswerTimeout);
            await WaitForAnswer(webSocket, uniqueId);

            var state = _settings.OcppConnectorStates[FirstConnectorId];
            Assert.True(state.IsPluggedIn.Value, $"Status lost in iteration {i}");
            Assert.Equal(timestamp, state.IsPluggedIn.Timestamp);
            Assert.Single(_valueLogs, l => l.Timestamp == timestamp);
        }
    }

    [Fact]
    public async Task AConnectionClosedDuringConfigurationAppliesNothing()
    {
        await AddKnownStation();
        var lifetime = new TaskCompletionSource<object?>();
        var (webSocket, configuration, connection) = await ConnectWhileConfiguring(lifetime: lifetime);

        await SendStatusAndWaitForAnswer(webSocket, "sn1", 1, "Preparing", Now);
        webSocket.CloseByChargePoint();
        //Ends once the connection is gone.
        await lifetime.Task.WaitAsync(AnswerTimeout);
        configuration.Succeed();
        await connection.WaitAsync(AnswerTimeout);

        Assert.Empty(_settings.OcppConnectorStates);
        Assert.Empty(_valueLogs);
    }

    [Fact]
    public async Task AStatusKeptOnAReplacedConnectionNeverReachesTheNewerConnection()
    {
        await AddKnownStation();
        var (firstWebSocket, firstConfiguration, firstConnection) = await ConnectWhileConfiguring();
        await SendStatusAndWaitForAnswer(firstWebSocket, "old", 1, "Preparing", Now);

        //The charge point reconnects and the newer connection is configured right away.
        var secondWebSocket = await ConnectConfiguredStation();
        firstConfiguration.Succeed();
        await firstConnection.WaitAsync(AnswerTimeout);

        var state = _settings.OcppConnectorStates[FirstConnectorId];
        Assert.NotEqual(true, state.IsPluggedIn.Value);
        Assert.NotEqual(Now, state.IsPluggedIn.Timestamp);
        Assert.Empty(_valueLogs);

        //The newer connection still applies its own statuses.
        await SendStatusAndWaitForAnswer(secondWebSocket, "new", 1, "Charging", Now.AddSeconds(1));
        Assert.True(state.IsCharging.Value);
    }

    [Fact]
    public async Task AStatusArrivingOnAReplacedConnectionLeavesTheNewerConnectionAlone()
    {
        //The replaced connection is still delivering frames while the newer one is already configured.
        await AddKnownStation();
        var firstWebSocket = await ConnectConfiguredStation(NewWebSocket(ignoresCloseByServer: true));
        var secondWebSocket = await ConnectConfiguredStation();
        var state = _settings.OcppConnectorStates[FirstConnectorId];

        await SendStatusAndWaitForAnswer(firstWebSocket, "old", 1, "Charging", Now);

        Assert.NotEqual(true, state.IsCharging.Value);
        Assert.Empty(_valueLogs);
        //The answer went to the connection the status arrived on.
        Assert.DoesNotContain(secondWebSocket.SentFrames, f => f.Contains("\"old\""));
    }

    [Fact]
    public async Task EveryConnectorKeepsItsOwnNewestStatusAndTheStationStatusIsIgnored()
    {
        await AddKnownStation((FirstConnectorId, 1), (SecondConnectorId, 2));
        var (webSocket, configuration, connection) = await ConnectWhileConfiguring();

        await SendStatusAndWaitForAnswer(webSocket, "station", 0, "Available", Now);
        await SendStatusAndWaitForAnswer(webSocket, "first1", 1, "Preparing", Now.AddSeconds(-20));
        await SendStatusAndWaitForAnswer(webSocket, "first2", 1, "Charging", Now.AddSeconds(-10));
        await SendStatusAndWaitForAnswer(webSocket, "second", 2, "SuspendedEV", Now.AddSeconds(-15));
        configuration.Succeed();
        await connection.WaitAsync(AnswerTimeout);

        Assert.Equal(2, _settings.OcppConnectorStates.Count);
        var first = _settings.OcppConnectorStates[FirstConnectorId];
        Assert.True(first.IsCharging.Value);
        Assert.Equal(Now.AddSeconds(-10), first.IsCharging.Timestamp);
        var second = _settings.OcppConnectorStates[SecondConnectorId];
        Assert.True(second.IsPluggedIn.Value);
        Assert.False(second.IsCharging.Value);
        Assert.True(second.IsCarFullyCharged.Value);
        Assert.Equal(2, _valueLogs.Count);
    }

    [Fact]
    public async Task EveryDatabaseConnectorOfTheReportedConnectorGetsTheStatus()
    {
        //Nothing in the database prevents two connectors with the same OCPP connector id; both got every status before.
        await AddKnownStation((FirstConnectorId, 1), (SecondConnectorId, 1));
        var (webSocket, configuration, connection) = await ConnectWhileConfiguring();

        await SendStatusAndWaitForAnswer(webSocket, "sn1", 1, "Preparing", Now);
        configuration.Succeed();
        await connection.WaitAsync(AnswerTimeout);
        await SendStatusAndWaitForAnswer(webSocket, "sn2", 1, "Charging", Now.AddSeconds(1));

        Assert.True(_settings.OcppConnectorStates[FirstConnectorId].IsCharging.Value);
        Assert.True(_settings.OcppConnectorStates[SecondConnectorId].IsCharging.Value);
        Assert.Equal(4, _valueLogs.Count);
    }

    [Fact]
    public async Task AStatusForAnUnknownConnectorIsStillRejected()
    {
        await AddKnownStation();
        var (webSocket, configuration, connection) = await ConnectWhileConfiguring();

        webSocket.Receive(StatusNotification("unknown", 5, "Preparing", Now));
        var answer = await webSocket.WaitForSentFrame(f => f.Contains("\"unknown\""), AnswerTimeout);

        Assert.StartsWith("[4,", answer);
        Assert.Contains("PropertyConstraintViolation", answer);
        configuration.Succeed();
        await connection.WaitAsync(AnswerTimeout);
    }

    [Fact]
    public async Task AStatusAfterConfigurationIsAppliedAtOnce()
    {
        await AddKnownStation();
        var webSocket = await ConnectConfiguredStation();
        var state = _settings.OcppConnectorStates[FirstConnectorId];

        await SendStatusAndWaitForAnswer(webSocket, "sn1", 1, "Charging", Now);
        Assert.True(state.IsCharging.Value);
        Assert.Equal(Now, state.IsCharging.Timestamp);

        await SendStatusAndWaitForAnswer(webSocket, "sn2", 1, "Finishing", Now.AddSeconds(1));
        Assert.True(state.IsPluggedIn.Value);
        Assert.False(state.IsCharging.Value);
        Assert.Equal(2, _valueLogs.Count);
    }

    [Fact]
    public async Task AStatusThatCannotBeAppliedCostsNeitherTheConnectionNorTheAnswer()
    {
        await AddKnownStation();
        //Applying a status also updates the car on the connector, which may fail.
        _settings.ConfirmedLoadPointCarCombinations[FirstConnectorId] = (1, Now.AddHours(-1));
        _manualCarHandling.Setup(m => m.UpdateStateFromConnectorAsync(It.IsAny<int>(), It.IsAny<DtoOcppConnectorState>()))
            .ThrowsAsync(new InvalidOperationException("database unavailable"));
        var lifetime = new TaskCompletionSource<object?>();
        var (webSocket, configuration, connection) = await ConnectWhileConfiguring(lifetime: lifetime);
        await SendStatusAndWaitForAnswer(webSocket, "sn1", 1, "Preparing", Now);

        configuration.Succeed();
        await connection.WaitAsync(AnswerTimeout);

        Assert.True(_settings.OcppConnectorStates.ContainsKey(FirstConnectorId));
        Assert.False(webSocket.WasClosedByServer);
        Assert.False(lifetime.Task.IsCompleted);
        _chargePointConfiguration.Verify(c => c.TriggerStatusNotification(ChargePointId, It.IsAny<CancellationToken>()), Times.Once);
        _chargePointConfiguration.Verify(c => c.TriggerMeterValues(ChargePointId, It.IsAny<CancellationToken>()), Times.Once);
        //Also a status arriving later is answered normally.
        await SendStatusAndWaitForAnswer(webSocket, "sn2", 1, "Charging", Now.AddSeconds(1));
    }

    [Fact]
    public async Task AFailedStatusTriggerStillAsksForMeterValuesAndKeepsTheConnection()
    {
        //Charge points that do not implement TriggerMessage are still used.
        await AddKnownStation();
        _chargePointConfiguration.Setup(c => c.TriggerStatusNotification(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Result<object>(null, "The chargepoint responded with status NotImplemented", null));
        var lifetime = new TaskCompletionSource<object?>();

        var webSocket = await ConnectConfiguredStation(lifetime: lifetime);

        _chargePointConfiguration.Verify(c => c.TriggerMeterValues(ChargePointId, It.IsAny<CancellationToken>()), Times.Once);
        Assert.False(webSocket.WasClosedByServer);
        Assert.False(lifetime.Task.IsCompleted);
        Assert.True(_settings.OcppConnectorStates.ContainsKey(FirstConnectorId));
    }

    [Fact]
    public async Task AConfigurationRequestMayTakeLongerThanTheDefaultRoundTrip()
    {
        await AddKnownStation();
        var webSocket = await ConnectConfiguredStation();
        _service.RoundTripTimeout = TimeSpan.FromMilliseconds(300);

        var request = _service.SendRequestAsync<GetConfigurationResponse>(ChargePointId, "GetConfiguration",
            new GetConfigurationRequest { Key = ["MeterValueSampleInterval"], }, CancellationToken.None, TimeSpan.FromSeconds(10));
        var uniqueId = await SentRequestId(webSocket, "GetConfiguration");
        //Answered well after the default round trip has passed, as a slow charge point does.
        await Task.Delay(TimeSpan.FromSeconds(1));
        webSocket.Receive($"[3,\"{uniqueId}\",{{\"configurationKey\":[{{\"key\":\"MeterValueSampleInterval\",\"readonly\":false,\"value\":\"15\"}}]}}]");

        var response = await request.WaitAsync(AnswerTimeout);
        Assert.Equal("15", Assert.Single(response.ConfigurationKey!).Value);
    }

    [Fact]
    public async Task OtherRequestsStillGiveUpAfterTheDefaultRoundTrip()
    {
        await AddKnownStation();
        var webSocket = await ConnectConfiguredStation();
        _service.RoundTripTimeout = TimeSpan.FromMilliseconds(300);

        var request = _service.SendRequestAsync<TriggerMessageResponse>(ChargePointId, "TriggerMessage",
            new TriggerMessageRequest { RequestedMessage = RequestedMessage.StatusNotification, }, CancellationToken.None);
        await SentRequestId(webSocket, "TriggerMessage");

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request.WaitAsync(AnswerTimeout));
    }

    private TeslaSolarChargerContext NewContext() => new(_databaseOptions);

    /// <summary>A station that was configured before, by default with one managed connector.</summary>
    private async Task AddKnownStation(params (int Id, int OcppConnectorId)[] connectors)
    {
        if (connectors.Length == 0)
        {
            connectors = [(FirstConnectorId, 1),];
        }
        await using var context = NewContext();
        context.OcppChargingStations.Add(new OcppChargingStation(ChargePointId) { Id = 1, MeterValueSampleIntervalSeconds = 15, });
        foreach (var (id, ocppConnectorId) in connectors)
        {
            context.OcppChargingStationConnectors.Add(new OcppChargingStationConnector($"Connector {id}")
            {
                Id = id, OcppChargingStationId = 1, ConnectorId = ocppConnectorId, ShouldBeManaged = true,
            });
        }
        await context.SaveChangesAsync();
    }

    private FakeOcppWebSocket NewWebSocket(bool ignoresCloseByServer = false)
    {
        var webSocket = new FakeOcppWebSocket { IgnoresCloseByServer = ignoresCloseByServer, };
        _webSockets.Add(webSocket);
        return webSocket;
    }

    /// <summary>Connects a charge point whose configuration runs until the test lets it end.</summary>
    private async Task<(FakeOcppWebSocket WebSocket, PendingConfiguration Configuration, Task Connection)> ConnectWhileConfiguring(
        TaskCompletionSource<object?>? lifetime = null)
    {
        var configuration = new PendingConfiguration();
        _chargingStationConfiguration.Setup(c => c.AddChargingStationIfNotExisting(ChargePointId, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                configuration.Started.TrySetResult();
                return configuration.Result.Task;
            });
        var webSocket = NewWebSocket();
        var connection = _service.AddWebSocket(ChargePointId, webSocket, lifetime ?? new(), CancellationToken.None);
        await configuration.Started.Task.WaitAsync(AnswerTimeout);
        return (webSocket, configuration, connection);
    }

    /// <summary>Connects a charge point that accepts its configuration at once.</summary>
    private async Task<FakeOcppWebSocket> ConnectConfiguredStation(FakeOcppWebSocket? webSocket = null,
        TaskCompletionSource<object?>? lifetime = null)
    {
        _chargingStationConfiguration.Setup(c => c.AddChargingStationIfNotExisting(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        webSocket ??= NewWebSocket();
        await _service.AddWebSocket(ChargePointId, webSocket, lifetime ?? new(), CancellationToken.None);
        return webSocket;
    }

    private static string StatusNotification(string uniqueId, int connectorId, string status, DateTimeOffset? timestamp)
    {
        var timestampField = timestamp == null ? string.Empty : $",\"timestamp\":\"{timestamp.Value.UtcDateTime:yyyy-MM-ddTHH:mm:ss.fffZ}\"";
        return $"[2,\"{uniqueId}\",\"StatusNotification\",{{\"connectorId\":{connectorId},\"errorCode\":\"NoError\",\"status\":\"{status}\"{timestampField}}}]";
    }

    private static async Task SendStatusAndWaitForAnswer(FakeOcppWebSocket webSocket, string uniqueId, int connectorId, string status,
        DateTimeOffset? timestamp)
    {
        webSocket.Receive(StatusNotification(uniqueId, connectorId, status, timestamp));
        await WaitForAnswer(webSocket, uniqueId);
    }

    /// <summary>Waits for the empty answer a StatusNotification gets.</summary>
    private static async Task WaitForAnswer(FakeOcppWebSocket webSocket, string uniqueId)
    {
        var answer = await webSocket.WaitForSentFrame(f => f.Contains($"\"{uniqueId}\""), AnswerTimeout);
        Assert.Equal($"[3,\"{uniqueId}\",{{}}]", answer);
    }

    private static async Task<string> SentRequestId(FakeOcppWebSocket webSocket, string action)
    {
        var frame = await webSocket.WaitForSentFrame(f => f.StartsWith("[2,") && f.Contains($"\"{action}\""), AnswerTimeout);
        using var document = JsonDocument.Parse(frame);
        return document.RootElement[1].GetString()!;
    }

    private sealed class PendingConfiguration
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<string?> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Succeed() => Result.SetResult(null);

        public void Refuse() => Fail(RefusalReason);

        public void Fail(string error) => Result.SetResult(error);
    }
}
