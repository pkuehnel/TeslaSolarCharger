using System;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using TeslaSolarCharger.Model.Contracts;
using TeslaSolarCharger.Model.Entities.TeslaSolarCharger;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Dtos.Settings;
using TeslaSolarCharger.Shared.Resources.Contracts;
using Xunit;
using OcppService = TeslaSolarCharger.Server.Services.OcppWebSocketConnectionHandlingService;

namespace TeslaSolarCharger.Tests.Services.Server.Ocpp;

/// <summary>
/// A charging station that does not accept every required configuration key must not be controlled - also when it is
/// already known. It is disconnected, so no connector state exists and nothing is sent to it, and every reconnect tries
/// the configuration again. The delay before configuring is skipped in these tests.
/// </summary>
public class RefusedChargingStationConnectionTests : TestBase
{
    private const string ChargePointId = "EH000001";
    private const int ConnectorId = 7;

    private readonly Mock<IOcppChargingStationConfigurationService> _chargingStationConfiguration = new();
    private readonly ConcurrentDictionary<int, DtoOcppConnectorState> _connectorStates = new();
    private readonly ConcurrentDictionary<string, string> _configurationErrors = new();
    private readonly OcppService _service;

    public RefusedChargingStationConnectionTests(ITestOutputHelper outputHelper)
        : base(outputHelper)
    {
        var settings = new Mock<ISettings>();
        settings.Setup(s => s.OcppConnectorStates).Returns(_connectorStates);
        settings.Setup(s => s.OcppChargePointConfigurationErrors).Returns(_configurationErrors);
        var services = new ServiceCollection()
            .AddSingleton(_chargingStationConfiguration.Object)
            .AddSingleton(Moq.Mock.Of<IOcppChargePointConfigurationService>())
            .AddSingleton(Moq.Mock.Of<ILoadPointManagementService>())
            .AddSingleton(Context)
            .BuildServiceProvider();
        _service = new(Moq.Mock.Of<ILogger<OcppService>>(), Moq.Mock.Of<IConstants>(), services, settings.Object,
            Moq.Mock.Of<IDateTimeProvider>())
        {
            ListenDelay = TimeSpan.Zero,
        };
    }

    private async Task AddKnownStation()
    {
        //A station that was configured before and whose connector is managed.
        Context.OcppChargingStations.Add(new OcppChargingStation(ChargePointId) { Id = 1, MeterValueSampleIntervalSeconds = 15, });
        Context.OcppChargingStationConnectors.Add(new OcppChargingStationConnector("Connector 1")
        {
            Id = ConnectorId, OcppChargingStationId = 1, ConnectorId = 1, ShouldBeManaged = true,
        });
        await Context.SaveChangesAsync();
        DetachAllEntities();
    }

    [Fact]
    public async Task AKnownStationThatRejectsItsConfigurationIsDisconnectedAndNotControlled()
    {
        await AddKnownStation();
        _chargingStationConfiguration.Setup(c => c.AddChargingStationIfNotExisting(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync("The charge point did not accept MeterValueSampleInterval");
        var webSocket = new FakeWebSocket();
        var lifetime = new TaskCompletionSource<object?>();

        await _service.AddWebSocket(ChargePointId, webSocket, lifetime, CancellationToken.None);

        //Without a connector state nothing controls the connector.
        Assert.False(_connectorStates.ContainsKey(ConnectorId));
        Assert.True(webSocket.WasClosedByServer);
        //Ends the request of the OCPP controller, which closes the connection.
        Assert.True(lifetime.Task.IsCompleted);
        //Shown to the user instead of "connection not established".
        Assert.Equal("The charge point did not accept MeterValueSampleInterval", _configurationErrors[ChargePointId]);
    }

    [Fact]
    public async Task AStationThatAcceptsItsConfigurationStaysConnectedAndIsControlled()
    {
        await AddKnownStation();
        _chargingStationConfiguration.Setup(c => c.AddChargingStationIfNotExisting(ChargePointId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((string?)null);
        _configurationErrors[ChargePointId] = "The charge point did not accept MeterValueSampleInterval";
        var webSocket = new FakeWebSocket();
        var lifetime = new TaskCompletionSource<object?>();

        await _service.AddWebSocket(ChargePointId, webSocket, lifetime, CancellationToken.None);

        Assert.True(_connectorStates.ContainsKey(ConnectorId));
        Assert.False(webSocket.WasClosedByServer);
        Assert.False(lifetime.Task.IsCompleted);
        //The reason from an earlier connect is gone.
        Assert.False(_configurationErrors.ContainsKey(ChargePointId));
    }

    [Fact]
    public async Task AFailedConfigurationDoesNotCloseANewerConnection()
    {
        //The charge point reconnects while its previous configuration attempt is still running. When that attempt fails
        //it must only close its own connection, not the newer one that already replaced it.
        await AddKnownStation();
        var firstAttempt = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstAttemptStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        _chargingStationConfiguration.Setup(c => c.AddChargingStationIfNotExisting(ChargePointId, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                {
                    firstAttemptStarted.SetResult();
                    return firstAttempt.Task;
                }
                return Task.FromResult<string?>(null);
            });
        var firstWebSocket = new FakeWebSocket();
        var firstConnection = _service.AddWebSocket(ChargePointId, firstWebSocket, new TaskCompletionSource<object?>(), CancellationToken.None);
        await firstAttemptStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));

        var secondWebSocket = new FakeWebSocket();
        var secondLifetime = new TaskCompletionSource<object?>();
        await _service.AddWebSocket(ChargePointId, secondWebSocket, secondLifetime, CancellationToken.None);
        firstAttempt.SetResult("A task was canceled.");
        await firstConnection.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(firstWebSocket.WasClosedByServer);
        Assert.False(secondWebSocket.WasClosedByServer);
        Assert.False(secondLifetime.Task.IsCompleted);
        Assert.True(_connectorStates.ContainsKey(ConnectorId));
        //The failed requests of the replaced connection are no rejection by the charge point.
        Assert.False(_configurationErrors.ContainsKey(ChargePointId));
    }

    [Fact]
    public async Task ALateSuccessOfAReplacedConnectionDoesNotControlARefusedStation()
    {
        //The newer connection was refused. The older attempt then succeeds, but its requests went over the newer, now
        //closed connection - it must not bring back connector states for a station without a connection.
        await AddKnownStation();
        var firstAttempt = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var firstAttemptStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        _chargingStationConfiguration.Setup(c => c.AddChargingStationIfNotExisting(ChargePointId, It.IsAny<CancellationToken>()))
            .Returns(() =>
            {
                if (Interlocked.Increment(ref attempts) == 1)
                {
                    firstAttemptStarted.SetResult();
                    return firstAttempt.Task;
                }
                return Task.FromResult<string?>("The charge point did not accept MeterValueSampleInterval");
            });
        var firstConnection = _service.AddWebSocket(ChargePointId, new FakeWebSocket(), new TaskCompletionSource<object?>(), CancellationToken.None);
        await firstAttemptStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var secondWebSocket = new FakeWebSocket();
        await _service.AddWebSocket(ChargePointId, secondWebSocket, new TaskCompletionSource<object?>(), CancellationToken.None);

        firstAttempt.SetResult(null);
        await firstConnection.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(secondWebSocket.WasClosedByServer);
        Assert.Empty(_connectorStates);
        Assert.Equal("The charge point did not accept MeterValueSampleInterval", _configurationErrors[ChargePointId]);
    }

    /// <summary>A connection that stays open without messages until the server closes it.</summary>
    private sealed class FakeWebSocket : WebSocket
    {
        private readonly TaskCompletionSource<WebSocketReceiveResult> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private WebSocketState _state = WebSocketState.Open;

        public bool WasClosedByServer { get; private set; }

        public override WebSocketCloseStatus? CloseStatus => null;
        public override string? CloseStatusDescription => null;
        public override WebSocketState State => _state;
        public override string? SubProtocol => null;

        public override void Abort() => Close();

        public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
        {
            WasClosedByServer = true;
            Close();
            return Task.CompletedTask;
        }

        public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
            => CloseAsync(closeStatus, statusDescription, cancellationToken);

        public override void Dispose()
        {
        }

        public override Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
            => _closed.Task.WaitAsync(cancellationToken);

        public override Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
            => Task.CompletedTask;

        private void Close()
        {
            _state = WebSocketState.Closed;
            _closed.TrySetResult(new WebSocketReceiveResult(0, WebSocketMessageType.Close, true));
        }
    }
}
