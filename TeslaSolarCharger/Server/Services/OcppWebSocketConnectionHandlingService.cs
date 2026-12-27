using Microsoft.EntityFrameworkCore;
using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TeslaSolarCharger.Model.Contracts;
using TeslaSolarCharger.Model.Entities.TeslaSolarCharger;
using TeslaSolarCharger.Server.Dtos;
using TeslaSolarCharger.Server.Dtos.Ocpp;
using TeslaSolarCharger.Server.Dtos.Ocpp.Generics;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Dtos.Settings;
using TeslaSolarCharger.Shared.Enums;
using TeslaSolarCharger.Shared.Resources.Contracts;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace TeslaSolarCharger.Server.Services;

public sealed class OcppWebSocketConnectionHandlingService(
        ILogger<OcppWebSocketConnectionHandlingService> logger,
        IConstants constants,
        IServiceProvider serviceProvider,
        ISettings settings,
        IDateTimeProvider dateTimeProvider) : IOcppWebSocketConnectionHandlingService
{
    private readonly TimeSpan _sendTimeout = TimeSpan.FromSeconds(5);
    private readonly TimeSpan _messageHandlingTimeout = TimeSpan.FromSeconds(20);
    /// <summary>How long a request to the charge point waits for its answer unless the caller asks for longer.</summary>
    internal TimeSpan RoundTripTimeout { get; set; } = TimeSpan.FromSeconds(10);
    private readonly TimeSpan _clientSideHeartbeatTimeout = TimeSpan.FromSeconds(120);
    private TimeSpan ClientSideHeartbeatConfigured => (_clientSideHeartbeatTimeout / 2) + _sendTimeout;

    /// <summary>
    /// Bounds one assembled message so a charge point that never sets the end of message flag cannot grow the buffer
    /// without limit. Far above any real OCPP 1.6 frame: the largest seen in the field is a MeterValues of a few kB.
    /// </summary>
    private const int MaxIncomingMessageBytes = 256 * 1024;

    /// <summary>
    /// How far a meter sample's own timestamp may lag before it is no longer taken as the present state. Charge points
    /// replay their offline queue after a reconnect, and one measured in the field was running about seven minutes
    /// behind while interleaving live samples, so the reported power jumped between now and minutes ago.
    /// </summary>
    private static readonly TimeSpan MaxMeterValueAge = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<string, DtoOcppWebSocket> _connections = new();

    /// <summary>How long a new connection waits before it is configured, so the charge point is surely listening.</summary>
    internal TimeSpan ListenDelay { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Trailing commas are tolerated deliberately. A charge point in the field replays a truncated MeterValues out of
    /// its offline queue whose sampled value array ends with one, and refusing the whole frame over that cost the
    /// connection every time (see <see cref="ProcessOneMessage"/>).
    /// </summary>
    private static readonly JsonDocumentOptions JsonDocumentOpts = new()
    {
        AllowTrailingCommas = true,
    };

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,

        Converters =
        {
            new JsonStringEnumConverter(),
            new OcppArrayConverter(),
        },
    };

    public async Task AddWebSocket(string chargePointId,
        WebSocket webSocket,
        TaskCompletionSource<object?> lifetimeTcs, CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}({chargePointId})", nameof(AddWebSocket), chargePointId);
        await RemoveWebSocket(chargePointId); // clear any stale entry first
        var dto = new DtoOcppWebSocket(chargePointId, webSocket, lifetimeTcs);

        if (_connections.TryAdd(chargePointId, dto))
        {
            logger.LogInformation("Added WebSocket connection for {chargePointId}", chargePointId);

            // TCS that signals when the receive loop has reached the first ReceiveAsync
            var receiveLoopReady =
                new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);

            // Start the loop (no Task.Run needed)
            _ = ReceiveLoopAsync(dto, receiveLoopReady);

            // Wait until the loop is ready (i.e., it reached the ReceiveAsync await)
            await receiveLoopReady.Task;
            //Wait five seconds, to WebSocket definatley listens to messages
            await Task.Delay(ListenDelay, cancellationToken);


            using var scope = serviceProvider.CreateScope();
            var chargingStationConfigurationService = scope.ServiceProvider
                .GetRequiredService<IOcppChargingStationConfigurationService>();
            var configurationError = await chargingStationConfigurationService.AddChargingStationIfNotExisting(chargePointId, cancellationToken);
            //The charge point reconnected (or dropped) while it was configured. Its requests went to whichever connection
            //was current, so the outcome says nothing about this connection: the current one decides on its own.
            if (cancellationToken.IsCancellationRequested || !IsCurrentConnection(dto))
            {
                logger.LogInformation("Connection of {chargePointId} was replaced or closed while it was configured", chargePointId);
                await RemoveWebSocket(chargePointId, dto).ConfigureAwait(false);
                return;
            }
            if (configurationError != null)
            {
                settings.OcppChargePointConfigurationErrors[chargePointId] = configurationError;
                //A charging station that did not accept every required key must not be controlled, also when it is already
                //known: without a connection no connector state exists, so nothing is sent to it. The charge point
                //reconnects by itself, and every connect tries the configuration again.
                await RemoveWebSocket(chargePointId, dto).ConfigureAwait(false);
                return;
            }
            settings.OcppChargePointConfigurationErrors.TryRemove(chargePointId, out _);
            var chargingConnectorIds = await GetChargingConnectorIds(chargePointId);
            foreach (var chargingConnectorId in chargingConnectorIds)
            {
                var connectorState = await GetDtoOcppConnectorStateWithCorrectPluggedInState(scope, chargingConnectorId, cancellationToken).ConfigureAwait(false);
                settings.OcppConnectorStates.TryAdd(chargingConnectorId, connectorState);
                logger.LogInformation("Added charging connector state for chargingconnectorId {chargingConnectorId}", chargingConnectorId);
                //The status the charge point reported while it was configured. A status arriving right now is applied by
                //its own handler instead, whichever of the two comes second.
                await TryApplyUnappliedStatus(dto, chargingConnectorId).ConfigureAwait(false);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await InvokeLoadPointManagementService(service => service.OcppStateChanged(chargingConnectorId));
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "An error occurred while handling OCPP state change for chargingConnectorId {chargingConnectorId}", chargingConnectorId);
                    }
                });
            }
            dto.FullyConfigured = true;
            var ocppChargePointConfigurationService = scope.ServiceProvider.GetRequiredService<IOcppChargePointConfigurationService>();
            await ocppChargePointConfigurationService.TriggerStatusNotification(chargePointId, cancellationToken);
            await ocppChargePointConfigurationService.TriggerMeterValues(chargePointId, cancellationToken);
        }
        else
        {
            logger.LogWarning("Failed to add WebSocket connection for {chargePointId}", chargePointId);
            //Otherwise the request of the OCPP controller would wait for this connection forever.
            lifetimeTcs.TrySetResult(null);
        }
    }

    private async Task<DtoOcppConnectorState> GetDtoOcppConnectorStateWithCorrectPluggedInState(
        IServiceScope scope, int chargingConnectorId, CancellationToken cancellationToken)
    {
        logger.LogTrace("{method}(scope, {connectorId})", nameof(GetDtoOcppConnectorStateWithCorrectPluggedInState), chargingConnectorId);
        var context = scope.ServiceProvider.GetRequiredService<ITeslaSolarChargerContext>();
        var latestPluggedInState = await context.OcppChargingStationConnectorValueLogs
            .Where(l => l.Type == OcppChargingStationConnectorValueType.IsPluggedIn
                        && l.OcppChargingStationConnectorId == chargingConnectorId)
            .OrderByDescending(l => l.Timestamp)
            .Select(l => new { l.BooleanValue, l.Timestamp })
            .FirstOrDefaultAsync(cancellationToken);
        logger.LogTrace("Latest plugged in state: {@state}", latestPluggedInState);
        var connectorState = new DtoOcppConnectorState();
        if (latestPluggedInState != default)
        {
            var latestOtherPluggedInStateBeforeLatestPluggedInState = await context.OcppChargingStationConnectorValueLogs
                .Where(l => l.Type == OcppChargingStationConnectorValueType.IsPluggedIn
                            && l.OcppChargingStationConnectorId == chargingConnectorId
                            && l.BooleanValue != latestPluggedInState.BooleanValue
                            && l.Timestamp < latestPluggedInState.Timestamp)
                .OrderByDescending(l => l.Timestamp)
                .Select(l => new { l.BooleanValue, l.Timestamp })
                .FirstOrDefaultAsync(cancellationToken);
            //Do not directly set the boolean value on DtoOcppConnectorState creation as this would result in LastChanged not being set and this would result in never find any matching charging connector for a car
            logger.LogTrace("Latest other plugged in state before: {@state}", latestOtherPluggedInStateBeforeLatestPluggedInState);
            if (latestOtherPluggedInStateBeforeLatestPluggedInState != default)
            {
                connectorState.IsPluggedIn.Update(latestOtherPluggedInStateBeforeLatestPluggedInState.Timestamp, latestOtherPluggedInStateBeforeLatestPluggedInState.BooleanValue == true);
                var firstPluggedInStateWithOtherThanLatestOtherPluggedInState = await context.OcppChargingStationConnectorValueLogs
                    .Where(l => l.Type == OcppChargingStationConnectorValueType.IsPluggedIn
                                && l.OcppChargingStationConnectorId == chargingConnectorId
                                && l.BooleanValue != latestOtherPluggedInStateBeforeLatestPluggedInState.BooleanValue
                                && l.Timestamp > latestOtherPluggedInStateBeforeLatestPluggedInState.Timestamp)
                    .OrderBy(l => l.Timestamp)
                    .Select(l => new { l.BooleanValue, l.Timestamp })
                    .FirstAsync(cancellationToken);
                connectorState.IsPluggedIn.Update(firstPluggedInStateWithOtherThanLatestOtherPluggedInState.Timestamp, firstPluggedInStateWithOtherThanLatestOtherPluggedInState.BooleanValue == true);
            }
            connectorState.IsPluggedIn.Update(latestPluggedInState.Timestamp, latestPluggedInState.BooleanValue == true);
        }

        return connectorState;
    }

    private async Task<HashSet<int>> GetChargingConnectorIds(string chargePointId)
    {
        logger.LogTrace("{method}({chargePointId})", nameof(GetChargingConnectorIds), chargePointId);
        using var scope = serviceProvider.CreateScope();
        var scopedContext = scope.ServiceProvider.GetRequiredService<ITeslaSolarChargerContext>();
        var connectorIds = await scopedContext.OcppChargingStationConnectors
            .Where(c => c.OcppChargingStation.ChargepointId == chargePointId)
            .Select(c => c.Id)
            .ToHashSetAsync().ConfigureAwait(false);
        return connectorIds;
    }

    private bool IsCurrentConnection(DtoOcppWebSocket dto)
    {
        return _connections.TryGetValue(dto.ChargePointId, out var currentConnection)
               && ReferenceEquals(currentConnection, dto);
    }


    private async Task ReceiveLoopAsync(DtoOcppWebSocket dto, TaskCompletionSource<object?> readyTcs)
    {
        logger.LogTrace("{method}({chargePointId})", nameof(ReceiveLoopAsync), dto.ChargePointId);
        var buffer = ArrayPool<byte>.Shared.Rent(4 * 1024);
        //A frame larger than the receive buffer arrives in several reads. Handing each read to the parser on its own
        //would present it with a fragment, and a fragment cannot be answered, which costs the connection.
        var messageBuffer = new MemoryStream();
        var discardingOversizedMessage = false;

        var watchdog = new CancellationTokenSource(_clientSideHeartbeatTimeout);
        var linked = CancellationTokenSource.CreateLinkedTokenSource(watchdog.Token);
        var firstRun = true;
        try
        {
            while (dto.WebSocket.State == WebSocketState.Open && !linked.IsCancellationRequested)
            {
                var receiveMessageTask = dto.WebSocket.ReceiveAsync(new(buffer), linked.Token);
                if (firstRun)
                {
                    readyTcs.TrySetResult(null);
                    firstRun = false;
                }

                var result = await receiveMessageTask;
                // reset heartbeat timer whenever something arrives
                watchdog.CancelAfter(_clientSideHeartbeatTimeout);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    logger.LogInformation("Received Message Type Close from chargepoint {chargePointId}", dto.ChargePointId);
                    break;
                }
                if (discardingOversizedMessage)
                {
                    discardingOversizedMessage = !result.EndOfMessage;
                    continue;
                }
                if ((messageBuffer.Length + result.Count) > MaxIncomingMessageBytes)
                {
                    logger.LogWarning("Discarding oversized message from {chargePointId}", dto.ChargePointId);
                    messageBuffer.SetLength(0);
                    discardingOversizedMessage = !result.EndOfMessage;
                    continue;
                }
                messageBuffer.Write(buffer, 0, result.Count);
                if (!result.EndOfMessage)
                {
                    continue;
                }
                var jsonMessage = Encoding.UTF8.GetString(messageBuffer.GetBuffer(), 0, (int)messageBuffer.Length);
                messageBuffer.SetLength(0);
                _ = Task.Run(async () =>
                {
                    try
                    {
                        await ProcessOneMessage(dto, jsonMessage);
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "Error processing message for {cp}", dto.ChargePointId);
                    }
                }, linked.Token);
            }
            if (firstRun)
            {
                readyTcs.TrySetResult(null);
                firstRun = false;
            }
        }
        catch (OperationCanceledException) when (watchdog.IsCancellationRequested)
        {
            logger.LogWarning("Heartbeat timeout for {chargePointId}", dto.ChargePointId);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Receive loop crashed for {chargePointId}", dto.ChargePointId);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            await messageBuffer.DisposeAsync();
            await RemoveWebSocket(dto.ChargePointId, dto);
            dto.LifetimeTsc.TrySetResult(null);
            watchdog.Dispose();
            linked.Dispose();
            if (firstRun)
            {
                readyTcs.TrySetResult(null);
                firstRun = false;
            }
        }
    }

    /// <summary>
    /// Handles one complete incoming frame.
    ///
    /// Every Call is answered, whatever is wrong with it. A charge point that gets no answer blocks until its own
    /// message timeout and then drops the connection without a close handshake: measured in the field against a
    /// charge point that replays a truncated MeterValues out of its offline queue, every session died about fifteen
    /// seconds after that frame arrived, reconnected, and ran into the same stored frame again.
    /// </summary>
    private async Task ProcessOneMessage(DtoOcppWebSocket dto, string jsonMessage)
    {
        //Recovered from the raw text rather than from the parsed frame, so it is available even when parsing is what
        //failed. A CallError the charge point cannot match to its request does not unblock it.
        var head = TryRecoverHead(jsonMessage);
        var recoveredUniqueId = head.UniqueId;
        //A frame nobody could classify is treated as a Call, because that is the one kind whose sender is blocked
        //until it hears back. Answers to our own requests carry our id and must never be answered in turn.
        var frameNeedsAnswer = true;
        try
        {
            logger.LogTrace("Received from {chargePointId}: {message}", dto.ChargePointId, jsonMessage);
            JsonDocument doc;
            try
            {
                doc = JsonDocument.Parse(jsonMessage, JsonDocumentOpts);
            }
            catch (JsonException ex)
            {
                logger.LogError(ex, "Could not parse message from {chargePointId}", dto.ChargePointId);
                await AnswerUnparseableFrame(dto, head).ConfigureAwait(false);
                return;
            }
            var root = doc.RootElement;
            // 1) Sanity checks -----------------------------------------------------
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() < 3)
            {
                await SendCallError(dto, "FormationViolation", "Frame is not a valid OCPP array", recoveredUniqueId).ConfigureAwait(false);
                return;
            }
            if (!root[0].TryGetInt32(out var messageTypeIdInt) || root[1].ValueKind != JsonValueKind.String)
            {
                await SendCallError(dto, "FormationViolation", "Frame head is not a message type and an ID", recoveredUniqueId).ConfigureAwait(false);
                return;
            }
            {
                var uniqueMessageId = root[1].GetString()!;
                recoveredUniqueId = uniqueMessageId;
                if (!TryGetMessageType(messageTypeIdInt, out var messageTypeId))
                {
                    await SendCallError(dto, "FormationViolation", "Message Type ID is undefined", uniqueMessageId).ConfigureAwait(false);
                    return;
                }
                {
                    switch (messageTypeId)
                    {
                        case MessageTypeId.Call:
                            var resp = await HandleIncomingCall(dto, uniqueMessageId, root,
                                new CancellationTokenSource(_messageHandlingTimeout).Token);
                            if (!string.IsNullOrEmpty(resp))
                            {
                                await SendTextAsync(dto,
                                    resp,
                                    new CancellationTokenSource(_sendTimeout).Token);
                            }
                            break;
                        case MessageTypeId.CallResult:
                            frameNeedsAnswer = false;
                            if (dto.Pending.TryRemove(uniqueMessageId, out var tcsOk))
                            {
                                // index 2 holds the payload for CALLRESULT
                                tcsOk.TrySetResult(root[2]);
                            }

                            break;
                        case MessageTypeId.CallError:
                            frameNeedsAnswer = false;
                            if (dto.Pending.TryRemove(uniqueMessageId, out var tcsErr))
                            {
                                var code = root[2].GetString();
                                var desc = root[3].GetString();
                                tcsErr.TrySetException(new OcppCallErrorException(code!, desc!));
                            }

                            break;
                        default:
                            throw new ArgumentOutOfRangeException();
                    }
                }


            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Swallowed error within receive loop to keep up WebSocketConnection for {chargePointId}", dto.ChargePointId);
            if (frameNeedsAnswer)
            {
                //Whatever went wrong in here, the charge point is still waiting for its answer. A handler that threw
                //anything other than an OcppCallErrorException used to leave it waiting until it hung up.
                await SendCallError(dto, "InternalError", "Message could not be processed", recoveredUniqueId).ConfigureAwait(false);
            }
        }
    }

    private async Task SendCallError(DtoOcppWebSocket dto, string code, string description, string? uniqueId)
    {
        try
        {
            await SendTextAsync(dto, BuildError(code, description, uniqueId, null),
                new CancellationTokenSource(_sendTimeout).Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Could not send CallError to {chargePointId}", dto.ChargePointId);
        }
    }

    /// <summary>The message id and action of a frame, as far as they could be read without parsing it.</summary>
    internal sealed record OcppFrameHead(string? UniqueId, string? Action);

    /// <summary>
    /// Pulls the message id and the action out of a frame that could not be parsed, so the charge point still gets an
    /// answer it can match to its request. Only the head of an OCPP frame is needed for that -
    /// [messageTypeId,"uniqueId","action", ... - and that head survives the truncation seen in the field, where the
    /// damage is at the end of the payload.
    ///
    /// The search is bounded to the head so a broken head cannot make some string out of the payload look like an id:
    /// answering with an id the charge point never sent is no better than not answering at all.
    /// </summary>
    internal static OcppFrameHead TryRecoverHead(string rawMessage)
    {
        const int headLength = 128;
        var head = rawMessage.Length <= headLength ? rawMessage : rawMessage[..headLength];
        var openingBracket = head.IndexOf('[');
        if (openingBracket < 0)
        {
            return new OcppFrameHead(null, null);
        }
        var comma = head.IndexOf(',', openingBracket);
        if (comma < 0)
        {
            return new OcppFrameHead(null, null);
        }
        var uniqueId = ReadQuoted(head, comma, out var afterUniqueId);
        if (uniqueId == null)
        {
            return new OcppFrameHead(null, null);
        }
        //Only a Call carries an action. On an answer the next quoted string is the first key of its payload, and
        //reading that as the action would eventually acknowledge a frame on the strength of a payload key.
        var messageTypeId = head[(openingBracket + 1)..comma].Trim();
        if (messageTypeId != ((int)MessageTypeId.Call).ToString(CultureInfo.InvariantCulture))
        {
            return new OcppFrameHead(uniqueId, null);
        }
        //The action is only present when the head reaches that far.
        var actionComma = head.IndexOf(',', afterUniqueId);
        var action = actionComma < 0 ? null : ReadQuoted(head, actionComma, out _);
        return new OcppFrameHead(uniqueId, action);
    }

    private static string? ReadQuoted(string head, int searchFrom, out int afterClosingQuote)
    {
        afterClosingQuote = searchFrom;
        var openingQuote = head.IndexOf('"', searchFrom);
        if (openingQuote < 0)
        {
            return null;
        }
        var closingQuote = head.IndexOf('"', openingQuote + 1);
        if (closingQuote <= (openingQuote + 1))
        {
            return null;
        }
        afterClosingQuote = closingQuote + 1;
        return head[(openingQuote + 1)..closingQuote];
    }

    /// <summary>
    /// Whether the response to this action is a bare acknowledgement, carrying no decision of ours that the charge
    /// point acts on. Only those may be answered without having understood the request.
    /// </summary>
    private static bool IsAcknowledgementOnly(string? action) =>
        action is "MeterValues" or "StatusNotification";

    /// <summary>
    /// Answers a frame that could not be parsed.
    ///
    /// A CallError is the correct answer and is what goes out for anything whose response carries a decision - a
    /// transaction id, an authorisation, a registration status - because inventing one of those would be a lie the
    /// charge point acts on.
    ///
    /// For MeterValues and StatusNotification the response is an empty object: it means "received" and nothing else.
    /// Those are acknowledged, because a CallError measurably does not get this charge point moving. It has replayed
    /// the same corrupt stored MeterValues, byte for byte and under the same message id, for hours across every
    /// session; answering it with a properly addressed CallError changed nothing, and it fell silent and hung up
    /// about fourteen seconds later exactly as it did when nothing was sent at all. The sample is unreadable either
    /// way, so acknowledging it costs a measurement that never existed and is the only answer that lets the charge
    /// point retire the record.
    /// </summary>
    private async Task AnswerUnparseableFrame(DtoOcppWebSocket dto, OcppFrameHead head)
    {
        if ((head.UniqueId is { } uniqueId) && IsAcknowledgementOnly(head.Action))
        {
            logger.LogWarning("Acknowledging an unreadable {action} of {chargePointId} so its queue can move past it",
                head.Action, dto.ChargePointId);
            var envelope = new CallResult<object>(uniqueId, new object());
            await SendTextAsync(dto, JsonSerializer.Serialize(envelope, JsonOpts),
                new CancellationTokenSource(_sendTimeout).Token).ConfigureAwait(false);
            return;
        }
        await SendCallError(dto, "FormationViolation", "Frame is not valid JSON", head.UniqueId).ConfigureAwait(false);
    }

    public async Task<TResp> SendRequestAsync<TResp>(string chargePointIdentifier,
        string action,
        object requestPayload,
        CancellationToken outerCt,
        TimeSpan? roundTripTimeout = null)
    {
        // 1) Build array frame [ 2, "<uid>", "Action", {…payload…} ]
        var uid = Guid.NewGuid().ToString("N");
        object envelope = new[] { (int)MessageTypeId.Call, uid, action, requestPayload };

        var json = JsonSerializer.Serialize(envelope, JsonOpts);

        // 2) Prepare a TCS that will complete when the CP answers
        var tcs = new TaskCompletionSource<JsonElement>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var dto = _connections[chargePointIdentifier];
        if (!dto.Pending.TryAdd(uid, tcs))
            throw new InvalidOperationException("UID collision—should never happen");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
        cts.CancelAfter(roundTripTimeout ?? RoundTripTimeout);           // response timeout

        try
        {
            await SendTextAsync(dto, json, cts.Token);

            // 3) Wait until ReceiveLoop completes the TCS
            await using (cts.Token.Register(() => tcs.TrySetCanceled(cts.Token),
                             useSynchronizationContext: false).ConfigureAwait(false))
            {
                var raw = await tcs.Task;             // ← suspends here
                return raw.Deserialize<TResp>(JsonOpts)!;     // typed payload back
            }
        }
        finally
        {
            dto.Pending.TryRemove(uid, out _);
        }
    }

    /// <summary>
    /// Sends over the given connection. An answer belongs to the connection its request arrived on, never to a newer one
    /// that replaced it: that connection never sent the request and cannot match the answer.
    /// </summary>
    private Task SendTextAsync(DtoOcppWebSocket dto, string message,
        CancellationToken ct = default)
    {
        logger.LogTrace("{method}({chargePointId}, {message})", nameof(SendTextAsync), dto.ChargePointId, message);
        var payload = Encoding.UTF8.GetBytes(message);
        return SendInternalAsync(dto, payload, WebSocketMessageType.Text, ct);
    }

    /// <summary>
    /// Inspects an incoming OCPP frame and returns the JSON to send back.
    /// </summary>
    private async Task<string> HandleIncomingCall(DtoOcppWebSocket dto, string uniqueMessageId, JsonElement root, CancellationToken cancellationToken)
    {
        var chargePointId = dto.ChargePointId;
        var action = root[2].GetString()!;
        var payload = root.GetArrayLength() >= 4 ? root[3] : default;

        try
        {
            if (action == "BootNotification")
            {
                return HandleBootNotification(chargePointId, uniqueMessageId, payload);
            }
            if (action == "Heartbeat")
            {
                return HandleHeartbeat(uniqueMessageId);
            }
            if (action == "StatusNotification")
            {
                return await HandleStatusNotification(dto, uniqueMessageId, payload, cancellationToken);
            }

            if (action == "StartTransaction")
            {
                return await HandleStartTransaction(chargePointId, uniqueMessageId, payload);
            }

            if (action == "StopTransaction")
            {
                return await HandleStopTransaction(uniqueMessageId, payload);
            }

            if (action == "MeterValues")
            {
                return await HandleMeterValues(chargePointId, uniqueMessageId, payload);
            }

            if (action == "Authorize")
            {
                return HandleAuthorize(uniqueMessageId, payload);
            }

            if (action == "DataTransfer")
            {
                return HandleDataTransfer(uniqueMessageId, payload);
            }

            return BuildError("NotImplemented", $"Action '{action}' not supported", uniqueMessageId, null);
        }
        catch (OcppCallErrorException ex)
        {
            //The id has to travel with the error, otherwise the charge point cannot tell which of its requests failed
            //and keeps waiting for it.
            return BuildError(ex.ToString(), ex.Description, uniqueMessageId, null);
        }
    }

    private string HandleBootNotification(string chargePointId, string uniqueId, JsonElement payload)
    {
        logger.LogTrace("{method}({chargePointId}, {uniqueId})", nameof(HandleBootNotification), chargePointId, uniqueId);
        // a) Deserialize the request payload
        var req = payload.Deserialize<BootNotificationRequest>(JsonOpts);

        var isConfigured = IsChargePointConfigured(chargePointId);

        // b) Build the response payload
        var respPayload = new BootNotificationResponse
        {
            Status = isConfigured ? RegistrationStatus.Accepted : RegistrationStatus.Pending,
            CurrentTimeUtc = DateTime.UtcNow,
            IntervalSeconds = (int)ClientSideHeartbeatConfigured.TotalSeconds,                      // tell CP to heartbeat every 5 min
        };

        // c) Wrap in an envelope and serialize
        var envelope = new CallResult<BootNotificationResponse>(uniqueId, respPayload);
        return JsonSerializer.Serialize(envelope, JsonOpts);
    }

    private bool IsChargePointConfigured(string chargePointId)
    {
        var isConfigured = true;
        var isConnected = _connections.TryGetValue(chargePointId, out var chargePoint);
        if (!isConnected)
        {
            logger.LogInformation("Chargepoint {chargepointId} is not connected.", chargePointId);
            isConfigured = false;
        }
        else
        {
            logger.LogInformation("Chargepoint {chargepointId} is not fully configured.", chargePointId);
            if (chargePoint?.FullyConfigured != true)
            {
                isConfigured = false;
            }
        }

        return isConfigured;
    }

    private string HandleHeartbeat(string uniqueId)
    {
        logger.LogTrace("{method}({uniqueId})", nameof(HandleHeartbeat), uniqueId);
        var respPayload = new HeartbeatResponse
        {
            CurrentTimeUtc = DateTime.UtcNow,
        };

        var envelope = new CallResult<HeartbeatResponse>(uniqueId, respPayload);
        return JsonSerializer.Serialize(envelope, JsonOpts);
    }

    /// <summary>
    /// Answers at once, also while the charge point is still configured. The answer carries nothing, and a charge point
    /// waiting for it sends nothing else in the meantime (OCPP-J 1.6, 4.1.1). Connector states only exist once the charge
    /// point is configured, so a status of a known connector that arrives before is kept on its connection and applied as
    /// soon as the state is created. A connector the database does not know yet - the first connect of a new charge point -
    /// is still rejected; its status is asked for again once it is configured.
    /// </summary>
    private async Task<string> HandleStatusNotification(DtoOcppWebSocket dto, string uniqueId, JsonElement payload,
        CancellationToken cancellationToken)
    {
        var chargePointId = dto.ChargePointId;
        logger.LogTrace("{method}({chargePointId}, {uniqueId})", nameof(HandleStatusNotification), chargePointId, uniqueId);
        // a) Deserialize the request payload
        var req = payload.Deserialize<StatusNotificationRequest>(JsonOpts);
        if (req == default)
        {
            logger.LogError("Error while handling status notification as req is null for chargepointID {chargepointId} and uniqueId {uniqueId}", chargePointId, uniqueId);
            throw new OcppCallErrorException(CallErrorCode.FormationViolation);
        }
        using var scope = serviceProvider.CreateScope();
        var scopedContext = scope.ServiceProvider.GetRequiredService<ITeslaSolarChargerContext>();
        var chargingConnectorQuery = scopedContext.OcppChargingStationConnectors.AsQueryable()
            .Where(c => c.OcppChargingStation.ChargepointId == chargePointId);
        chargingConnectorQuery = chargingConnectorQuery.Where(c => c.ConnectorId == req.ConnectorId);

        logger.LogTrace("Getting chargingConnectorIds");
        var chargingConnectorIds = await chargingConnectorQuery
            .Select(c => c.Id)
            .ToHashSetAsync(cancellationToken: cancellationToken);

        logger.LogTrace("Received chargingConnectorIds");
        if (chargingConnectorIds.Count < 1 && req.ConnectorId != 0)
        {
            throw new OcppCallErrorException(CallErrorCode.PropertyConstraintViolation,
                "The connector ID does not exist for charging station.");
        }

        if (chargingConnectorIds.Count > 0)
        {
            //Taken now, not when it is applied, so a status kept for a while does not look newer than it is.
            var timestamp = req.Timestamp == default
                ? dateTimeProvider.DateTimeOffSetUtcNow()
                : new(req.Timestamp.Value, TimeSpan.Zero);
            var status = new DtoUnappliedConnectorStatus(req.Status, timestamp);
            foreach (var chargingConnectorId in chargingConnectorIds)
            {
                //Every status passes through the connection first, also when its connector state exists. Kept first and
                //looked for the state second, while the connection setup creates the state first and looks for kept
                //statuses second, at least one of them sees the other and none is lost.
                //Frames are handled concurrently, so an older status may come second; it must not replace the newer one.
                dto.UnappliedStatuses.AddOrUpdate(chargingConnectorId, status,
                    (_, kept) => status.Timestamp < kept.Timestamp ? kept : status);
                await TryApplyUnappliedStatus(dto, chargingConnectorId).ConfigureAwait(false);
            }
        }

        // b) Build the response payload
        var respPayload = new StatusNotificationResponse()
        {
        };

        // c) Wrap in an envelope and serialize
        var envelope = new CallResult<StatusNotificationResponse>(uniqueId, respPayload);
        return JsonSerializer.Serialize(envelope, JsonOpts);
    }

    /// <summary>
    /// Applies the status the connection keeps for the connector, if the connector state exists and the connection is
    /// still the current one. Otherwise the status stays where it is: on a replaced or closed connection it is dropped
    /// with that connection, so it can never change the state of a newer one.
    /// </summary>
    private async Task TryApplyUnappliedStatus(DtoOcppWebSocket dto, int chargingConnectorId)
    {
        logger.LogTrace("{method}({chargePointId}, {chargingConnectorId})", nameof(TryApplyUnappliedStatus),
            dto.ChargePointId, chargingConnectorId);
        //Both sides write before they read (see HandleStatusNotification). Without a full fence the read of one side
        //could be moved before its own write, and on a weak memory model such as ARM both could miss the other.
        Interlocked.MemoryBarrier();
        //The state is looked up before the connection is checked: a newer connection only creates its states once it is
        //current, so a state found first can never belong to a connection that replaced this one.
        if (!settings.OcppConnectorStates.TryGetValue(chargingConnectorId, out var ocppConnectorState))
        {
            logger.LogDebug("Keeping status of charging connector {chargingConnectorId} of {chargePointId} until its connector state exists",
                chargingConnectorId, dto.ChargePointId);
            return;
        }
        if (!IsCurrentConnection(dto))
        {
            logger.LogDebug("Ignoring status of charging connector {chargingConnectorId} as the connection of {chargePointId} was replaced or closed",
                chargingConnectorId, dto.ChargePointId);
            return;
        }
        //Whoever takes it applies it, so every status is applied at most once.
        if (!dto.UnappliedStatuses.TryRemove(chargingConnectorId, out var status))
        {
            return;
        }
        try
        {
            await ApplyStatus(chargingConnectorId, status, ocppConnectorState).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            //A status that cannot be applied must not cost the connection setup that applies it, nor the answer the charge
            //point waits for.
            logger.LogError(ex, "Could not apply status {@status} of charging connector {chargingConnectorId} of {chargePointId}",
                status, chargingConnectorId, dto.ChargePointId);
        }
    }

    private async Task ApplyStatus(int chargingConnectorId, DtoUnappliedConnectorStatus status, DtoOcppConnectorState ocppConnectorState)
    {
        logger.LogTrace("{method}({chargingConnectorId}, {@status})", nameof(ApplyStatus), chargingConnectorId, status);
        await UpdateCacheBasedOnState(chargingConnectorId, status.Status, ocppConnectorState, status.Timestamp).ConfigureAwait(false);
        //Only add value if with this timestamp it was updated
        if (status.Timestamp == ocppConnectorState.IsPluggedIn.Timestamp)
        {
            var databaseValueBufferService = serviceProvider.GetRequiredService<IDatabaseValueBufferService>();
            databaseValueBufferService.Add(new OcppChargingStationConnectorValueLog()
            {
                Timestamp = ocppConnectorState.IsPluggedIn.Timestamp,
                Type = OcppChargingStationConnectorValueType.IsPluggedIn,
                BooleanValue = ocppConnectorState.IsPluggedIn.Value,
                OcppChargingStationConnectorId = chargingConnectorId,
            });
        }
        if (ocppConnectorState.IsPluggedIn.Value == false)
        {
            settings.ConfirmedLoadPointCarCombinations.Remove(chargingConnectorId, out _);
        }
    }

    /// <summary>
    /// Zeroes what the meter says is flowing, for a status that means nothing is.
    ///
    /// Power and current describe the same thing and have to agree: zeroing the power alone left the last measured
    /// current standing next to it, so a charge that was stopping got published as zero watts at 4.1 A. The phase
    /// count is deliberately left alone - it describes how the connector is wired rather than an instantaneous flow,
    /// which is also why <see cref="SetPhases"/> refuses to update it while the current is low.
    /// </summary>
    private static void ClearChargingMeasurements(DtoOcppConnectorState ocppConnectorState, DateTimeOffset timestamp)
    {
        ocppConnectorState.ChargingPower.Update(timestamp, 0);
        ocppConnectorState.ChargingCurrent.Update(timestamp, 0);
    }

    private async Task UpdateCacheBasedOnState(int databaseChargePointId, ChargePointStatus reqStatus,
        DtoOcppConnectorState ocppConnectorState, DateTimeOffset timestamp)
    {
        logger.LogTrace("{method}({id}, {status})", nameof(UpdateCacheBasedOnState), databaseChargePointId, reqStatus);
        logger.LogTrace("Cache value before update: {@cache}", ocppConnectorState);
        switch (reqStatus)
        {
            case ChargePointStatus.Available:
                ocppConnectorState.IsPluggedIn.Update(timestamp, false);
                ocppConnectorState.IsCharging.Update(timestamp, false);
                ocppConnectorState.IsCarFullyCharged.Update(timestamp, null);
                ClearChargingMeasurements(ocppConnectorState, timestamp);
                //Unplugging invalidates any pending remote start and any charging profile, so the values TSC believes it
                //has set are no longer true. Without this reset a last set current that never resulted in a transaction
                //(e.g. a remote start accepted while nothing was plugged in) would be kept forever, as only a stop
                //transaction resets it, and the connector would never be started again.
                //Forced as the last set values carry TSC's clock while the timestamp here comes from the charge point.
                ocppConnectorState.LastSetCurrent.Update(timestamp, 0, true);
                ocppConnectorState.LastSetPhases.Update(timestamp, null, true);
                break;
            case ChargePointStatus.Preparing:
                ocppConnectorState.IsPluggedIn.Update(timestamp, true);
                ocppConnectorState.IsCharging.Update(timestamp, false);
                ocppConnectorState.IsCarFullyCharged.Update(timestamp, null);
                ClearChargingMeasurements(ocppConnectorState, timestamp);
                break;
            case ChargePointStatus.Charging:
                ocppConnectorState.IsPluggedIn.Update(timestamp, true);
                ocppConnectorState.IsCharging.Update(timestamp, true);
                ocppConnectorState.IsCarFullyCharged.Update(timestamp, false);
                break;
            case ChargePointStatus.SuspendedEVSE:
                ocppConnectorState.IsPluggedIn.Update(timestamp, true);
                ocppConnectorState.IsCharging.Update(timestamp, false);
                ClearChargingMeasurements(ocppConnectorState, timestamp);
                break;
            case ChargePointStatus.SuspendedEV:
                ocppConnectorState.IsPluggedIn.Update(timestamp, true);
                ocppConnectorState.IsCharging.Update(timestamp, false);
                ocppConnectorState.IsCarFullyCharged.Update(timestamp, true);
                ClearChargingMeasurements(ocppConnectorState, timestamp);
                break;
            case ChargePointStatus.Finishing:
                ocppConnectorState.IsPluggedIn.Update(timestamp, true);
                ocppConnectorState.IsCharging.Update(timestamp, false);
                ClearChargingMeasurements(ocppConnectorState, timestamp);
                break;
            default:
                logger.LogWarning("Can not handle chargepoint status {state}", reqStatus);
                break;
        }
        await UpdateManualCarStateForConnector(databaseChargePointId, ocppConnectorState).ConfigureAwait(false);

        Task.Run(async () =>
        {
            try
            {
                await InvokeLoadPointManagementService(service => service.OcppStateChanged(databaseChargePointId));
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "An error occurred while updating OCPP state for connector ID {databaseChargePointId}.", databaseChargePointId);
            }
        });
        logger.LogTrace("Updated cache to {@cache}", ocppConnectorState);
    }

    private async Task<string> HandleStartTransaction(string chargePointId, string uniqueId, JsonElement payload)
    {
        logger.LogTrace("{method}({chargePointId}, {uniqueId})", nameof(HandleStartTransaction), chargePointId, uniqueId);
        // a) Deserialize the request payload
        var req = payload.Deserialize<StartTransactionRequest>(JsonOpts);

        if (req == default)
        {
            throw new OcppCallErrorException(CallErrorCode.FormationViolation);
        }

        using var scope = serviceProvider.CreateScope();
        var scopedContext = scope.ServiceProvider.GetRequiredService<ITeslaSolarChargerContext>();
        var openTransactions = await scopedContext.OcppTransactions
            .Where(t => t.ChargingStationConnector.OcppChargingStation.ChargepointId == chargePointId
                        && t.ChargingStationConnector.ConnectorId == req.ConnectorId
                        && t.EndDate == null)
            .ToListAsync().ConfigureAwait(false);
        var stopDate = new DateTimeOffset(req.TimestampUtc, TimeSpan.Zero).AddSeconds(-1);
        foreach (var openTransaction in openTransactions)
        {
            openTransaction.EndDate = stopDate;
        }
        await scopedContext.SaveChangesAsync();

        var chargingStationConnector = await scopedContext.OcppChargingStationConnectors
            .Where(c => c.OcppChargingStation.ChargepointId == chargePointId
                        && c.ConnectorId == req.ConnectorId)
            .FirstAsync().ConfigureAwait(false);
        var ocppTransaction = new OcppTransaction()
        {
            StartDate = new DateTimeOffset(req.TimestampUtc, TimeSpan.Zero),
            ChargingStationConnectorId = chargingStationConnector.Id,
        };
        scopedContext.OcppTransactions.Add(ocppTransaction);
        await scopedContext.SaveChangesAsync().ConfigureAwait(false);

        // b) Build the response payload
        var respPayload = new StartTransactionResponse()
        {
            TransactionId = ocppTransaction.Id,
            IdTagInfo = new IdTagInfo
            {
                Status = AuthorizationStatus.Accepted,
            },
        };

        // c) Wrap in an envelope and serialize
        var envelope = new CallResult<StartTransactionResponse>(uniqueId, respPayload);
        return JsonSerializer.Serialize(envelope, JsonOpts);
    }

    private async Task<string> HandleStopTransaction(string uniqueId, JsonElement payload)
    {
        // a) Deserialize the request payload
        var req = payload.Deserialize<StopTransactionRequest>(JsonOpts);

        if (req == default)
        {
            throw new OcppCallErrorException(CallErrorCode.FormationViolation);
        }

        using var scope = serviceProvider.CreateScope();
        var scopedContext = scope.ServiceProvider.GetRequiredService<ITeslaSolarChargerContext>();
        var ocppTransaction = await scopedContext.OcppTransactions
            .FirstAsync(t => t.Id == req.TransactionId);
        var ocppTransactionEndDate = new DateTimeOffset(req.TimestampUtc, TimeSpan.Zero);
        ocppTransaction.EndDate = ocppTransactionEndDate;
        await scopedContext.SaveChangesAsync().ConfigureAwait(false);
        if (settings.OcppConnectorStates.TryGetValue(ocppTransaction.ChargingStationConnectorId, out var connectorState))
        {
            connectorState.LastSetCurrent.Update(ocppTransactionEndDate, 0);
            connectorState.ChargingCurrent.Update(ocppTransactionEndDate, 0);
            connectorState.ChargingPower.Update(ocppTransactionEndDate, 0);
            connectorState.IsCharging.Update(ocppTransactionEndDate, false);
            connectorState.PhaseCount.Update(ocppTransactionEndDate, null);
            await UpdateManualCarStateForConnector(ocppTransaction.ChargingStationConnectorId, connectorState).ConfigureAwait(false);
            _ = Task.Run(async () =>
            {
                try
                {
                    await InvokeLoadPointManagementService(service => service.OcppStateChanged(ocppTransaction.ChargingStationConnectorId));
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "An error occurred while updating OCPP state for connector ID {chargepointId}.", ocppTransaction.ChargingStationConnectorId);
                }
            });
        }

        // b) Build the response payload
        var respPayload = new StopTransactionResponse()
        {
            IdTagInfo = new IdTagInfo
            {
                Status = AuthorizationStatus.Accepted,
            },
        };

        // c) Wrap in an envelope and serialize
        var envelope = new CallResult<StopTransactionResponse>(uniqueId, respPayload);
        return JsonSerializer.Serialize(envelope, JsonOpts);
    }

    private async Task UpdateManualCarStateForConnector(int chargingConnectorId, DtoOcppConnectorState connectorState)
    {
        logger.LogTrace("{method}({chargingConnectorId})", nameof(UpdateManualCarStateForConnector), chargingConnectorId);
        var loadpointCombination = settings.LatestLoadPointCombinations
            .FirstOrDefault(l => l.ChargingConnectorId == chargingConnectorId);
        var carId = loadpointCombination?.CarId;

        if (carId == default
            && settings.ConfirmedLoadPointCarCombinations.TryGetValue(chargingConnectorId, out var manualCombination))
        {
            carId = manualCombination.carId;
        }

        if (carId == null)
        {
            return;
        }

        using var scope = serviceProvider.CreateScope();
        var manualCarHandlingService = scope.ServiceProvider.GetRequiredService<IManualCarHandlingService>();
        var manualResult = await manualCarHandlingService
            .UpdateStateFromConnectorAsync(carId.Value, connectorState)
            .ConfigureAwait(false);

        if (manualResult.IsManualCar && manualResult.StateChanged)
        {
            await InvokeLoadPointManagementService(service => service.CarStateChanged(carId.Value)).ConfigureAwait(false);
        }
    }

    internal async Task<string> HandleMeterValues(string chargePointId, string uniqueId, JsonElement payload)
    {
        // a) Deserialize the request payload
        var req = payload.Deserialize<MeterValuesRequest>(JsonOpts);

        if (req == default)
        {
            throw new OcppCallErrorException(CallErrorCode.FormationViolation);
        }

        var latestMeterValue = req.MeterValue.OrderByDescending(m => m.Timestamp).First();
        //A charge point drains its offline queue after a reconnect, interleaved with live samples. One measured in
        //the field was about seven minutes behind, so the reported power alternated between now and minutes ago every
        //few seconds. The per value timestamp guard cannot catch that on its own: a reconnect installs a fresh
        //connector state whose timestamps start at their minimum, and the first replayed sample is then newer than
        //nothing and wins. Age is therefore judged against the clock, not against what is cached.
        //Checked before anything is looked up, because a replayed queue is a lot of samples to answer and discard.
        var meterValueAge = dateTimeProvider.DateTimeOffSetUtcNow() - new DateTimeOffset(latestMeterValue.Timestamp, TimeSpan.Zero);
        if (meterValueAge > MaxMeterValueAge)
        {
            logger.LogDebug("Ignoring meter value of {chargePointId} from {timestamp} for the current state as it is {age} old",
                chargePointId, latestMeterValue.Timestamp, meterValueAge);
            return BuildMeterValuesResponse(uniqueId);
        }

        using var scope = serviceProvider.CreateScope();
        var scopedContext = scope.ServiceProvider.GetRequiredService<ITeslaSolarChargerContext>();
        var chargingConnectorIds = await scopedContext.OcppChargingStationConnectors
            .Where(c => c.OcppChargingStation.ChargepointId == chargePointId
                           && c.ConnectorId == req.ConnectorId)
            .Select(c => c.Id)
            .ToHashSetAsync().ConfigureAwait(false);
        if (chargingConnectorIds.Count < 1)
        {
            if (req.ConnectorId != 0)
            {
                throw new OcppCallErrorException(CallErrorCode.PropertyConstraintViolation,
                    "The connector ID does not exist for charging station.");
            }
        }
        foreach (var chargingConnectorId in chargingConnectorIds)
        {
            if (!settings.OcppConnectorStates.TryGetValue(chargingConnectorId, out var ocppConnector))
            {
                logger.LogWarning("Can not find a cached OCPP connector with ID {chargingConnectorId}. Do not update values", chargingConnectorId);
                continue;
            }
            SetVoltage(latestMeterValue.SampledValue, latestMeterValue.Timestamp, ocppConnector);
            if (chargingConnectorIds.Count > 1)
            {
                logger.LogWarning("The charging station has more than one charge point, only setting voltage");
                continue;
            }
            SetPower(latestMeterValue.SampledValue, latestMeterValue.Timestamp, ocppConnector);
            SetCurrent(latestMeterValue.SampledValue, latestMeterValue.Timestamp, ocppConnector);
            SetPhases(latestMeterValue.SampledValue, latestMeterValue.Timestamp, ocppConnector);
            _ = Task.Run(async () =>
            {
                try
                {
                    await InvokeLoadPointManagementService(service => service.OcppStateChanged(chargingConnectorId)).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "An error occurred while updating OCPP state for connector ID {chargingConnectorId}.", chargingConnectorId);
                }
            });
        }

        return BuildMeterValuesResponse(uniqueId);
    }

    private string BuildMeterValuesResponse(string uniqueId)
    {
        var envelope = new CallResult<MeterValuesResponse>(uniqueId, new MeterValuesResponse());
        return JsonSerializer.Serialize(envelope, JsonOpts);
    }

    private void SetPhases(List<SampledValue> sampledValue, DateTime timestamp, DtoOcppConnectorState ocppConnector)
    {
        logger.LogTrace("{method}({@values}, {ocppConnector})", nameof(SetPhases), sampledValue, ocppConnector);
        var relevantValues = sampledValue
            .Where(v => v.Measurand == Measurand.CurrentImport && v.Phase != default)
            .GroupBy(v => v.Phase)
            .Select(g => g.First())
            .ToList();
        if (relevantValues.Count < 1)
        {
            logger.LogWarning("Can not set phases as no phases values are present");
            return;
        }
        var maxCurrent = relevantValues.Select(v => decimal.Parse(v.Value, CultureInfo.InvariantCulture)).Max();
        if (maxCurrent < 0.5m)
        {
            //Do not update value if not charging
            return;
        }
        var phaseCount = relevantValues
            .Count(v => decimal.Parse(v.Value, CultureInfo.InvariantCulture) > (maxCurrent * 0.8m));
        ocppConnector.PhaseCount.Update(new(timestamp, TimeSpan.Zero), phaseCount);
    }

    private void SetCurrent(List<SampledValue> sampledValue, DateTime timestamp, DtoOcppConnectorState ocppConnector)
    {
        logger.LogTrace("{method}({@values}, {ocppConnector})", nameof(SetCurrent), sampledValue, ocppConnector);
        var relevantValues = sampledValue.Where(v => v.Measurand == Measurand.CurrentImport).ToList();
        if (relevantValues.Count < 1)
        {
            logger.LogWarning("Can not set current as no current values are present");
            return;
        }
        var maxCurrent = relevantValues.Select(v => decimal.Parse(v.Value, CultureInfo.InvariantCulture)).Max();
        ocppConnector.ChargingCurrent.Update(new(timestamp, TimeSpan.Zero), maxCurrent);
    }

    private void SetPower(List<SampledValue> sampledValue, DateTime timestamp, DtoOcppConnectorState ocppConnector)
    {
        logger.LogTrace("{method}({@values}, {ocppConnector})", nameof(SetPower), sampledValue, ocppConnector);
        var relevantValues = sampledValue.Where(v => v.Measurand == Measurand.PowerActiveImport).ToList();
        if (relevantValues.Count < 1)
        {
            logger.LogWarning("Can not set power as not power values are present");
            return;
        }
        var combinedPower = relevantValues.Where(v => v.Phase == default).ToList();
        if (combinedPower.Count == 1)
        {
            logger.LogTrace("Using combined power as power");
            var element = combinedPower.First();
            var correctionFactor = element.Unit == UnitOfMeasure.KW ? 1000 : 1;
            ocppConnector.ChargingPower.Update(new(timestamp, TimeSpan.Zero), Convert.ToInt32(decimal.Parse(element.Value, CultureInfo.InvariantCulture) * correctionFactor));
            return;
        }
        var phaseBasedPowers = relevantValues.Where(v => v.Phase != default).ToList();
        logger.LogTrace("Using sum of phases as power");
        ocppConnector.ChargingPower.Update(new(timestamp, TimeSpan.Zero), Convert.ToInt32(phaseBasedPowers.Select(v => decimal.Parse(v.Value, CultureInfo.InvariantCulture) * (v.Unit == UnitOfMeasure.KW ? 1000 : 1)).Sum()));
    }

    private void SetVoltage(List<SampledValue> sampledValue, DateTime timestamp, DtoOcppConnectorState ocppConnector)
    {
        logger.LogTrace("{method}({@values}, {ocppConnector})", nameof(SetVoltage), sampledValue, ocppConnector);
        var voltageValues = sampledValue.Where(v => v.Measurand == Measurand.Voltage).ToList();
        if (voltageValues.Count < 1)
        {
            logger.LogWarning("Can not set voltage value as not present");
            return;
        }
        var decimalVoltageValues = voltageValues.Select(v => decimal.Parse(v.Value, CultureInfo.InvariantCulture)).ToList();
        var maxVoltage = decimalVoltageValues.Max();
        var maxVoltageDifference = 20;
        decimalVoltageValues.RemoveAll(v => v < (maxVoltage - maxVoltageDifference));
        ocppConnector.ChargingVoltage.Update(new(timestamp, TimeSpan.Zero), decimalVoltageValues.Average());
    }

    private string HandleAuthorize(string uniqueId, JsonElement payload)
    {
        // a) Deserialize the request payload
        var req = payload.Deserialize<AuthorizeRequest>(JsonOpts);

        // TODO: validate req & maybe persist CP information here … here at charge point level

        // b) Build the response payload
        var respPayload = new AuthorizeResponse()
        {
            IdTagInfo = new IdTagInfo
            {
                Status = (req != default && string.Equals(req.IdTag, constants.DefaultIdTag)) ? AuthorizationStatus.Accepted : AuthorizationStatus.Invalid,
            },
        };

        // c) Wrap in an envelope and serialize
        var envelope = new CallResult<AuthorizeResponse>(uniqueId, respPayload);
        return JsonSerializer.Serialize(envelope, JsonOpts);
    }

    private string HandleDataTransfer(string uniqueId, JsonElement payload)
    {
        // a) Deserialize the request payload
        var req = payload.Deserialize<DataTransferRequest>(JsonOpts);

        // TODO: validate req & maybe persist CP information here … here at charge point level

        // b) Build the response payload
        var respPayload = new DataTransferResponse()
        {
            Status = DataTransferStatus.Accepted,
        };

        // c) Wrap in an envelope and serialize
        var envelope = new CallResult<DataTransferResponse>(uniqueId, respPayload);
        return JsonSerializer.Serialize(envelope, JsonOpts);
    }

    private string BuildError(string code, string description,
        string? uniqueId, object? details)
    {
        //An invented id resolves nothing on the charge point: it keeps waiting for the request it actually sent and
        //eventually hangs up, which is the same outcome as never answering. The empty string is what OCPP-J
        //prescribes when the id of the offending frame cannot be determined.
        //The details field is an object in the spec, never null, and a charge point strict enough to reject our frame
        //over that would be left waiting by the very message meant to unblock it.
        var error = new CallError(uniqueId ?? string.Empty,
            code, description, details ?? new object());
        return JsonSerializer.Serialize(error, JsonOpts);
    }

    private async Task SendInternalAsync(DtoOcppWebSocket dto,
                                         byte[] payload,
                                         WebSocketMessageType type,
                                         CancellationToken outerCt)
    {
        if (dto.WebSocket.State != WebSocketState.Open)
        {
            await RemoveWebSocket(dto.ChargePointId, dto);
            return;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(outerCt);
        cts.CancelAfter(_sendTimeout);

        try
        {
            await dto.WebSocket.SendAsync(payload, type, true, cts.Token);
            logger.LogTrace("Sent {bytes} bytes to {chargePointId}", payload.Length, dto.ChargePointId);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error sending to {chargePointId}", dto.ChargePointId);
            await RemoveWebSocket(dto.ChargePointId, dto);
        }
    }

    /// <param name="chargePointId">The charge point whose connection is removed.</param>
    /// <param name="onlyThisConnection">If set, only this connection is removed. Should the charge point have reconnected
    /// in the meantime, the newer connection (which already closed this one) is left alone, including its connector
    /// states.</param>
    private async Task RemoveWebSocket(string chargePointId, DtoOcppWebSocket? onlyThisConnection = null)
    {
        logger.LogTrace("{method}({chargePointId})", nameof(RemoveWebSocket), chargePointId);
        DtoOcppWebSocket? dto;
        if (onlyThisConnection == null)
        {
            _connections.TryRemove(chargePointId, out dto);
        }
        else if (_connections.TryRemove(new KeyValuePair<string, DtoOcppWebSocket>(chargePointId, onlyThisConnection)))
        {
            dto = onlyThisConnection;
        }
        else
        {
            logger.LogDebug("Connection of {chargePointId} was already removed, leaving any newer one alone", chargePointId);
            return;
        }
        if (dto != null)
        {
            logger.LogInformation("Removed WS for {chargePointId}", chargePointId);
            dto.LifetimeTsc.TrySetResult(null);
            try
            {
                if (dto.WebSocket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                {
                    logger.LogInformation("Connection is not closed, yet. Trying to close it");
                    await dto.WebSocket.CloseAsync(WebSocketCloseStatus.NormalClosure,
                        "Server closing",
                        new CancellationTokenSource(_sendTimeout).Token);
                    logger.LogInformation("Connection closed.");
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error while trying to close WS for {chargepointId}", chargePointId);
            }
            finally
            {
                dto.WebSocket.Dispose();
            }
        }

        using var scope = serviceProvider.CreateScope();
        var scopedContext = scope.ServiceProvider.GetRequiredService<ITeslaSolarChargerContext>();
        var chargingConnectorIds = await scopedContext.OcppChargingStationConnectors
            .Where(c => c.OcppChargingStation.ChargepointId == chargePointId)
            .Select(c => c.Id)
            .ToHashSetAsync();
        foreach (var chargingConnectorId in chargingConnectorIds)
        {
            settings.OcppConnectorStates.Remove(chargingConnectorId, out _);
            Task.Run(async () =>
            {
                try
                {
                    await InvokeLoadPointManagementService(service => service.OcppStateChanged(chargingConnectorId));
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Error in OcppStateChanged for connector {chargingConnectorId}", chargingConnectorId);
                }
            });
        }
    }

    private async Task InvokeLoadPointManagementService(Func<ILoadPointManagementService, Task> action)
    {
        using var scope = serviceProvider.CreateScope();
        var loadPointManagementService = scope.ServiceProvider.GetRequiredService<ILoadPointManagementService>();
        await action(loadPointManagementService).ConfigureAwait(false);
    }

    private bool TryGetMessageType(int raw, out MessageTypeId result)
    {
        // passing ignoreCase: false is irrelevant for numbers,
        // but keeps the signature consistent for other enums
        return Enum.TryParse(raw.ToString(), ignoreCase: false, out result)
               && Enum.IsDefined(typeof(MessageTypeId), result);
    }
}


