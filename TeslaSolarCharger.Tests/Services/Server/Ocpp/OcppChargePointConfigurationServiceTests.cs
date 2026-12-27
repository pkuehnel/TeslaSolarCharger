using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Moq;
using TeslaSolarCharger.Server.Dtos.Ocpp;
using TeslaSolarCharger.Server.Services;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Server.Ocpp;

/// <summary>
/// Some charge points (e.g. Easee) reject a MeterValueSampleInterval of five seconds and only answer one key per
/// GetConfiguration. The interval is raised in five second steps, re-tested on every connect, and a charge point is only
/// configured once every key is accepted.
/// </summary>
public class OcppChargePointConfigurationServiceTests
{
    private const string ChargePointId = "CP1";
    private const string IntervalKey = "MeterValueSampleInterval";
    private const string ClockAlignedIntervalKey = "ClockAlignedDataInterval";
    private const string SampledDataKey = "MeterValuesSampledData";
    private const string AlignedDataKey = "MeterValuesAlignedData";

    private readonly Mock<IOcppWebSocketConnectionHandlingService> _connection = new();
    private readonly Mock<IConfigurationWrapper> _configurationWrapper = new();
    private readonly List<ChangeConfigurationRequest> _changeRequests = new();
    private readonly List<GetConfigurationRequest> _getRequests = new();

    /// <summary>What the fake charge point currently reports per key; a fully configured one by default.</summary>
    private readonly Dictionary<string, string?> _chargePointValues = new()
    {
        { IntervalKey, "5" },
        { ClockAlignedIntervalKey, "60" },
        { SampledDataKey, "Power.Active.Import,Current.Import,Voltage" },
        { AlignedDataKey, "Voltage,Power.Active.Import,Current.Import" },
    };

    public OcppChargePointConfigurationServiceTests()
    {
        _configurationWrapper.Setup(w => w.OcppMaxMeterValueIntervalSeconds()).Returns(60);
        ChargePointAnswersGetConfiguration();
        ChargePointAnswersChangeConfiguration(_ => ConfigurationStatus.Accepted);
    }

    private readonly Mock<ILogger<OcppChargePointConfigurationService>> _logger = new();

    private OcppChargePointConfigurationService NewService() => new(
        _logger.Object,
        _connection.Object,
        _configurationWrapper.Object);

    private void ChargePointAnswersChangeConfiguration(Func<ChangeConfigurationRequest, ConfigurationStatus> answer)
    {
        _connection.Setup(c => c.SendRequestAsync<ChangeConfigurationResponse>(ChargePointId, "ChangeConfiguration",
                It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync((string _, string _, object request, CancellationToken _, TimeSpan? _) =>
            {
                var changeRequest = (ChangeConfigurationRequest)request;
                _changeRequests.Add(changeRequest);
                return new ChangeConfigurationResponse { Status = answer(changeRequest), };
            });
    }

    private void ChargePointAnswersGetConfiguration()
    {
        _connection.Setup(c => c.SendRequestAsync<GetConfigurationResponse>(ChargePointId, "GetConfiguration",
                It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync((string _, string _, object request, CancellationToken _, TimeSpan? _) =>
            {
                var getRequest = (GetConfigurationRequest)request;
                _getRequests.Add(getRequest);
                //A charge point with GetConfigurationMaxKeys = 1 only answers the first requested key.
                var key = getRequest.Key!.First();
                //A key the charge point does not know is listed as unknown instead of being answered (OCPP 1.6).
                if (!_chargePointValues.TryGetValue(key, out var value))
                {
                    return new GetConfigurationResponse { ConfigurationKey = new List<KeyValue>(), UnknownKey = new List<string> { key, }, };
                }
                return new GetConfigurationResponse
                {
                    ConfigurationKey = new List<KeyValue> { new() { Key = key, Value = value, }, },
                };
            });
    }

    /// <summary>Like an Easee: rejects intervals below <paramref name="minimumInterval"/>, accepts everything else.</summary>
    private static ConfigurationStatus IntervalsFrom(ChangeConfigurationRequest request, int minimumInterval,
        ConfigurationStatus acceptedStatus = ConfigurationStatus.Accepted)
        => request.Key == IntervalKey && int.Parse(request.Value) < minimumInterval ? ConfigurationStatus.Rejected : acceptedStatus;

    private IEnumerable<string> IntervalRequests() => _changeRequests.Where(r => r.Key == IntervalKey).Select(r => r.Value);

    [Fact]
    public async Task AChargePointAcceptingFiveSecondsIsAskedOnlyOnce()
    {
        var result = await NewService().SetMeterValuesSampleIntervalConfiguration(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.Equal(new DtoMeterValueSampleIntervalChange(5, ConfigurationStatus.Accepted), result.Data);
        Assert.Equal(new[] { "5", }, IntervalRequests());
    }

    [Fact]
    public async Task ARejectedIntervalIsRaisedInFiveSecondSteps()
    {
        ChargePointAnswersChangeConfiguration(r => IntervalsFrom(r, 15, ConfigurationStatus.RebootRequired));

        var result = await NewService().SetMeterValuesSampleIntervalConfiguration(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.Equal(new DtoMeterValueSampleIntervalChange(15, ConfigurationStatus.RebootRequired), result.Data);
        Assert.Equal(new[] { "5", "10", "15", }, IntervalRequests());
    }

    [Theory]
    [InlineData(60, 12)]
    [InlineData(120, 24)]
    public async Task NothingLongerThanTheConfiguredMaximumIsOffered(int maximum, int expectedAttempts)
    {
        _configurationWrapper.Setup(w => w.OcppMaxMeterValueIntervalSeconds()).Returns(maximum);
        ChargePointAnswersChangeConfiguration(_ => ConfigurationStatus.Rejected);

        var result = await NewService().SetMeterValuesSampleIntervalConfiguration(ChargePointId, CancellationToken.None);

        Assert.True(result.HasError);
        Assert.Equal(ConfigurationStatus.Rejected, result.Data!.Status);
        Assert.Equal(Enumerable.Range(1, expectedAttempts).Select(i => (i * 5).ToString()), IntervalRequests());
    }

    [Fact]
    public async Task TheConfiguredMaximumIsStillOffered()
    {
        _configurationWrapper.Setup(w => w.OcppMaxMeterValueIntervalSeconds()).Returns(120);
        ChargePointAnswersChangeConfiguration(r => IntervalsFrom(r, 120));

        var result = await NewService().SetMeterValuesSampleIntervalConfiguration(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.Equal(120, result.Data!.IntervalSeconds);
    }

    [Fact]
    public async Task NotSupportedEndsTheSteps()
    {
        //A longer interval does not make an unsupported key supported.
        ChargePointAnswersChangeConfiguration(_ => ConfigurationStatus.NotSupported);

        var result = await NewService().SetMeterValuesSampleIntervalConfiguration(ChargePointId, CancellationToken.None);

        Assert.True(result.HasError);
        Assert.Equal(ConfigurationStatus.NotSupported, result.Data!.Status);
        Assert.Single(_changeRequests);
    }

    [Fact]
    public async Task NoAnswerEndsTheStepsWithoutData()
    {
        _connection.Setup(c => c.SendRequestAsync<ChangeConfigurationResponse>(ChargePointId, "ChangeConfiguration",
                It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ThrowsAsync(new TimeoutException("no answer"));

        var result = await NewService().SetMeterValuesSampleIntervalConfiguration(ChargePointId, CancellationToken.None);

        Assert.True(result.HasError);
        Assert.Null(result.Data);
        _connection.Verify(c => c.SendRequestAsync<ChangeConfigurationResponse>(ChargePointId, "ChangeConfiguration",
            It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }

    [Fact]
    public async Task AFullyConfiguredChargePointIsNotChanged()
    {
        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.Equal(new DtoChargePointMeterValueConfiguration(5, false), result.Data);
        Assert.Empty(_changeRequests);
    }

    [Fact]
    public async Task EveryKeyIsRequestedOnItsOwn()
    {
        //Easee reports GetConfigurationMaxKeys = 1.
        await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.Equal(4, _getRequests.Count);
        Assert.All(_getRequests, r => Assert.Single(r.Key!));
    }

    [Fact]
    public async Task OnlyKeysWithADifferentValueAreChanged()
    {
        _chargePointValues[SampledDataKey] = "Current.Import,Current.Offered,Energy.Active.Import.Register,Power.Active.Import,Temperature,Voltage";

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        var change = Assert.Single(_changeRequests);
        Assert.Equal(SampledDataKey, change.Key);
        Assert.Equal("Power.Active.Import,Current.Import,Voltage", change.Value);
    }

    [Fact]
    public async Task AnUnreportedMeterValueDataKeyIsLeftAlone()
    {
        //A charge point that does not report the measurands is not asked to change them (before, they were only written
        //when another key needed a change).
        _chargePointValues[AlignedDataKey] = null;

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.Empty(_changeRequests);
    }

    [Theory]
    //Compleo/innogy eBox professional: reports and stores the list with a space after each comma.
    [InlineData("Power.Active.Import, Current.Import, Voltage")]
    [InlineData(" Voltage ,Power.Active.Import,Current.Import ")]
    [InlineData("Power.Active.Import,Current.Import,Voltage,")]
    [InlineData("Power.Active.Import,Current.Import,Voltage")]
    [InlineData("Voltage,Power.Active.Import,Current.Import")]
    public async Task TheExpectedMeterValueDataIsNotChangedWhateverTheFormatting(string reported)
    {
        //Changed values answered with RebootRequired rebooted the eBox on every connect, as it stores the list with
        //spaces again.
        _chargePointValues[SampledDataKey] = reported;
        _chargePointValues[AlignedDataKey] = reported;
        ChargePointAnswersChangeConfiguration(_ => ConfigurationStatus.RebootRequired);

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.Equal(new DtoChargePointMeterValueConfiguration(5, false), result.Data);
        Assert.Empty(_changeRequests);
    }

    [Theory]
    [InlineData("Power.Active.Import, Voltage")]
    [InlineData("Power.Active.Import, Current.Import, Voltage, Temperature")]
    [InlineData("Power.Active.Import Current.Import Voltage")]
    [InlineData("")]
    [InlineData(" , ")]
    public async Task DifferentMeterValueDataIsStillChanged(string reported)
    {
        _chargePointValues[SampledDataKey] = reported;
        _chargePointValues[AlignedDataKey] = reported;
        ChargePointAnswersChangeConfiguration(_ => ConfigurationStatus.RebootRequired);

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.Equal(new DtoChargePointMeterValueConfiguration(5, true), result.Data);
        Assert.Equal(new[] { SampledDataKey, AlignedDataKey, }, _changeRequests.Select(r => r.Key));
        Assert.All(_changeRequests, r => Assert.Equal("Power.Active.Import,Current.Import,Voltage", r.Value));
    }

    [Fact]
    public async Task TheClockAlignedIntervalUsesTheConfiguredMaximum()
    {
        _configurationWrapper.Setup(w => w.OcppMaxMeterValueIntervalSeconds()).Returns(120);

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        var change = Assert.Single(_changeRequests);
        Assert.Equal(ClockAlignedIntervalKey, change.Key);
        Assert.Equal("120", change.Value);
    }

    [Fact]
    public async Task TheIntervalIsReTestedFromFiveSecondsOnEveryConnect()
    {
        //A firmware update may allow five seconds again.
        _chargePointValues[IntervalKey] = "15";

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.Equal(5, result.Data!.MeterValueSampleIntervalSeconds);
        Assert.Equal(new[] { "5", }, IntervalRequests());
    }

    [Fact]
    public async Task AnEaseeEndsUpWithTheShortestAcceptedInterval()
    {
        _chargePointValues[IntervalKey] = "0";
        ChargePointAnswersChangeConfiguration(r => IntervalsFrom(r, 15));

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.Equal(new DtoChargePointMeterValueConfiguration(15, false), result.Data);
        Assert.Equal(new[] { "5", "10", "15", }, IntervalRequests());
    }

    [Fact]
    public async Task KeepingTheSameIntervalDoesNotRebootTheChargePoint()
    {
        //Re-tested on every connect: a charge point that answers RebootRequired for the interval it already has would
        //otherwise be rebooted on every connect.
        _chargePointValues[IntervalKey] = "15";
        ChargePointAnswersChangeConfiguration(r => IntervalsFrom(r, 15, ConfigurationStatus.RebootRequired));

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.Equal(new DtoChargePointMeterValueConfiguration(15, false), result.Data);
    }

    [Fact]
    public async Task ChangingTheIntervalCanRequireAReboot()
    {
        _chargePointValues[IntervalKey] = "30";
        ChargePointAnswersChangeConfiguration(r => IntervalsFrom(r, 15, ConfigurationStatus.RebootRequired));

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.Equal(new DtoChargePointMeterValueConfiguration(15, true), result.Data);
    }

    [Fact]
    public async Task ChangingAnotherKeyCanRequireAReboot()
    {
        _chargePointValues[ClockAlignedIntervalKey] = "900";
        ChargePointAnswersChangeConfiguration(_ => ConfigurationStatus.RebootRequired);

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.Equal(new DtoChargePointMeterValueConfiguration(5, true), result.Data);
    }

    [Fact]
    public async Task AllKeysAreAttemptedAndEveryRejectedKeyIsNamed()
    {
        _chargePointValues[IntervalKey] = "0";
        _chargePointValues[ClockAlignedIntervalKey] = "0";
        _chargePointValues[AlignedDataKey] = "Power.Active.Import";
        ChargePointAnswersChangeConfiguration(r => r.Key == SampledDataKey ? ConfigurationStatus.Accepted : ConfigurationStatus.Rejected);
        _chargePointValues[SampledDataKey] = "Voltage";

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.True(result.HasError);
        Assert.Null(result.Data);
        Assert.Contains(IntervalKey, result.ErrorMessage);
        Assert.Contains(ClockAlignedIntervalKey, result.ErrorMessage);
        Assert.Contains(AlignedDataKey, result.ErrorMessage);
        Assert.DoesNotContain(SampledDataKey, result.ErrorMessage);
        Assert.Contains(_changeRequests, r => r.Key == SampledDataKey);
        Assert.Contains(_changeRequests, r => r.Key == AlignedDataKey);
    }

    [Fact]
    public async Task ANotSupportedKeyIsRejected()
    {
        _chargePointValues[ClockAlignedIntervalKey] = "0";
        ChargePointAnswersChangeConfiguration(r => r.Key == ClockAlignedIntervalKey ? ConfigurationStatus.NotSupported : ConfigurationStatus.Accepted);

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.True(result.HasError);
        Assert.Contains(ClockAlignedIntervalKey, result.ErrorMessage);
    }

    [Fact]
    public async Task NoAnswerStopsAllFurtherRequests()
    {
        //Every further request would only wait for its timeout as well.
        _chargePointValues[IntervalKey] = "0";
        _chargePointValues[ClockAlignedIntervalKey] = "0";
        _connection.Setup(c => c.SendRequestAsync<ChangeConfigurationResponse>(ChargePointId, "ChangeConfiguration",
                It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ThrowsAsync(new TimeoutException("no answer"));

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.True(result.HasError);
        _connection.Verify(c => c.SendRequestAsync<ChangeConfigurationResponse>(ChargePointId, "ChangeConfiguration",
            It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
        Assert.Single(_getRequests);
    }

    [Fact]
    public async Task NoAnswerToAnotherKeyStopsAllFurtherRequests()
    {
        _chargePointValues[ClockAlignedIntervalKey] = "0";
        _chargePointValues[SampledDataKey] = "Voltage";
        _connection.Setup(c => c.SendRequestAsync<ChangeConfigurationResponse>(ChargePointId, "ChangeConfiguration",
                It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ThrowsAsync(new TimeoutException("no answer"));

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.True(result.HasError);
        //Interval and clock aligned interval were read, nothing after the unanswered change.
        Assert.Equal(new[] { IntervalKey, ClockAlignedIntervalKey, }, _getRequests.Select(r => r.Key!.Single()));
        _connection.Verify(c => c.SendRequestAsync<ChangeConfigurationResponse>(ChargePointId, "ChangeConfiguration",
            It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()), Times.Once);
    }

    [Fact]
    public async Task AnUnreadableLaterKeyIsAnError()
    {
        _connection.Setup(c => c.SendRequestAsync<GetConfigurationResponse>(ChargePointId, "GetConfiguration",
                It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ReturnsAsync((string _, string _, object request, CancellationToken _, TimeSpan? _) =>
            {
                var key = ((GetConfigurationRequest)request).Key!.Single();
                _getRequests.Add((GetConfigurationRequest)request);
                if (key == ClockAlignedIntervalKey)
                {
                    throw new TimeoutException("no answer");
                }
                return new GetConfigurationResponse { ConfigurationKey = new List<KeyValue> { new() { Key = key, Value = _chargePointValues[key], }, }, };
            });

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.True(result.HasError);
        Assert.Null(result.Data);
        Assert.Equal(2, _getRequests.Count);
        Assert.Empty(_changeRequests);
    }

    private const string PhaseSwitchKey = "ConnectorSwitch3to1PhaseSupported";

    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    public async Task AReportedPhaseSwitchCapabilityIsUsedAsIs(string reported, bool expected)
    {
        _chargePointValues[PhaseSwitchKey] = reported;

        var result = await NewService().CanSwitchBetween1And3Phases(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.Equal(expected, result.Data);
    }

    [Fact]
    public async Task AnUnknownPhaseSwitchKeyMeansNotSupported()
    {
        //Easee does not know ConnectorSwitch3to1PhaseSupported, an optional OCPP 1.6 key. Refusing the charge point for
        //that disconnected it on every connect. Being valid OCPP, it is no warning on every connect either.
        var result = await NewService().CanSwitchBetween1And3Phases(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.False(result.Data);
        Assert.Equal(0, LoggedPhaseSwitchMessages(LogLevel.Warning));
        Assert.Equal(1, LoggedPhaseSwitchMessages(LogLevel.Information));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    //No boolean is not valid OCPP, so that one is worth a warning.
    [InlineData("yes", true)]
    public async Task AnEmptyOrUnreadablePhaseSwitchValueMeansNotSupported(string? reported, bool expectWarning)
    {
        _chargePointValues[PhaseSwitchKey] = reported;

        var result = await NewService().CanSwitchBetween1And3Phases(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.False(result.Data);
        Assert.Equal(expectWarning ? 1 : 0, LoggedPhaseSwitchMessages(LogLevel.Warning));
        Assert.Equal(expectWarning ? 0 : 1, LoggedPhaseSwitchMessages(LogLevel.Information));
    }

    private int LoggedPhaseSwitchMessages(LogLevel level)
        => _logger.Invocations.Count(i => i.Method.Name == nameof(ILogger.Log)
                                          && (LogLevel)i.Arguments[0] == level
                                          && i.Arguments[2].ToString()!.Contains(PhaseSwitchKey));

    [Fact]
    public async Task NoAnswerToThePhaseSwitchKeyIsAnError()
    {
        //A charge point that does not answer at all is still not used.
        _connection.Setup(c => c.SendRequestAsync<GetConfigurationResponse>(ChargePointId, "GetConfiguration",
                It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ThrowsAsync(new TimeoutException("no answer"));

        var result = await NewService().CanSwitchBetween1And3Phases(ChargePointId, CancellationToken.None);

        Assert.True(result.HasError);
        Assert.Null(result.Data);
    }

    [Fact]
    public async Task AnUnreadableConfigurationIsAnError()
    {
        _connection.Setup(c => c.SendRequestAsync<GetConfigurationResponse>(ChargePointId, "GetConfiguration",
                It.IsAny<object>(), It.IsAny<CancellationToken>(), It.IsAny<TimeSpan?>()))
            .ThrowsAsync(new TimeoutException("no answer"));

        var result = await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.True(result.HasError);
        Assert.Null(result.Data);
        Assert.Empty(_changeRequests);
    }

    [Fact]
    public async Task ReadingAndChangingTheConfigurationWaitsLongerForTheAnswer()
    {
        //A charge point that takes 5 to 9 seconds per GetConfiguration must not be refused over the 10 second default.
        _chargePointValues[IntervalKey] = "15";

        await NewService().ConfigureMeterValues(ChargePointId, CancellationToken.None);

        Assert.NotEmpty(_getRequests);
        Assert.NotEmpty(_changeRequests);
        _connection.Verify(c => c.SendRequestAsync<GetConfigurationResponse>(ChargePointId, "GetConfiguration",
            It.IsAny<object>(), It.IsAny<CancellationToken>(), It.Is<TimeSpan?>(t => t != OcppChargePointConfigurationService.ConfigurationRoundTripTimeout)), Times.Never);
        _connection.Verify(c => c.SendRequestAsync<ChangeConfigurationResponse>(ChargePointId, "ChangeConfiguration",
            It.IsAny<object>(), It.IsAny<CancellationToken>(), It.Is<TimeSpan?>(t => t != OcppChargePointConfigurationService.ConfigurationRoundTripTimeout)), Times.Never);
    }

    [Fact]
    public async Task TriggerAndResetKeepTheDefaultTimeout()
    {
        var service = NewService();

        await service.TriggerStatusNotification(ChargePointId, CancellationToken.None);
        await service.TriggerMeterValues(ChargePointId, CancellationToken.None);
        await service.RebootCharger(ChargePointId, CancellationToken.None);

        _connection.Verify(c => c.SendRequestAsync<TriggerMessageResponse>(ChargePointId, "TriggerMessage",
            It.IsAny<object>(), It.IsAny<CancellationToken>(), null), Times.Exactly(2));
        _connection.Verify(c => c.SendRequestAsync<ResetResponse>(ChargePointId, "Reset",
            It.IsAny<object>(), It.IsAny<CancellationToken>(), null), Times.Once);
    }
}
