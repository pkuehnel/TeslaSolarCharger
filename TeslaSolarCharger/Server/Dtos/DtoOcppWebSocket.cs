using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using TeslaSolarCharger.Server.Dtos.Ocpp;

namespace TeslaSolarCharger.Server.Dtos;

public class DtoOcppWebSocket(
    string chargePointId,
    WebSocket webSocket,
    TaskCompletionSource<object?> lifetimeTsc)
{
    public string ChargePointId { get; set; } = chargePointId;
    public WebSocket WebSocket { get; set; } = webSocket;
    public bool FullyConfigured { get; set; }
    public TaskCompletionSource<object?> LifetimeTsc { get; set; } = lifetimeTsc;

    public ConcurrentDictionary<string, TaskCompletionSource<JsonElement>> Pending { get; } = new();

    /// <summary>
    /// Latest status by database id of the charging connector that this connection received and nobody applied yet.
    /// Statuses arrive before the connector states exist (they are only created once the charge point is configured), and
    /// the charge point must not wait for its answer until then. Bound to the connection, so a status can never reach a
    /// newer connection.
    /// </summary>
    public ConcurrentDictionary<int, DtoUnappliedConnectorStatus> UnappliedStatuses { get; } = new();
}
