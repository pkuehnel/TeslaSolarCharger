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
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Server.Ocpp;

/// <summary>
/// Some charge points (e.g. Easee) reject a MeterValueSampleInterval of five seconds and only answer one key per
/// GetConfiguration. The configuration has to cope with both without treating them as unconfigured forever.
/// </summary>
public class OcppChargePointConfigurationServiceTests
{
    private const string ChargePointId = "CP1";
    private const string IntervalKey = "MeterValueSampleInterval";

    private readonly Mock<IOcppWebSocketConnectionHandlingService> _connection = new();
    private readonly List<ChangeConfigurationRequest> _changeRequests = new();
    private readonly List<GetConfigurationRequest> _getRequests = new();

    /// <summary>What the fake charge point currently reports per key.</summary>
    private readonly Dictionary<string, string?> _chargePointValues = new()
    {
        { IntervalKey, "5" },
        { "ClockAlignedDataInterval", "60" },
        { "MeterValuesSampledData", "Power.Active.Import,Current.Import,Voltage" },
        { "MeterValuesAlignedData", "Voltage,Power.Active.Import,Current.Import" },
    };

    private OcppChargePointConfigurationService NewService() => new(
        Mock.Of<ILogger<OcppChargePointConfigurationService>>(),
        _connection.Object);

    private void ChargePointAnswersChangeConfiguration(Func<ChangeConfigurationRequest, ConfigurationStatus> answer)
    {
        _connection.Setup(c => c.SendRequestAsync<ChangeConfigurationResponse>(ChargePointId, "ChangeConfiguration",
                It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string _, object request, CancellationToken _) =>
            {
                var changeRequest = (ChangeConfigurationRequest)request;
                _changeRequests.Add(changeRequest);
                return new ChangeConfigurationResponse { Status = answer(changeRequest), };
            });
    }

    private void ChargePointAnswersGetConfiguration()
    {
        _connection.Setup(c => c.SendRequestAsync<GetConfigurationResponse>(ChargePointId, "GetConfiguration",
                It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string _, string _, object request, CancellationToken _) =>
            {
                var getRequest = (GetConfigurationRequest)request;
                _getRequests.Add(getRequest);
                //A charge point with GetConfigurationMaxKeys = 1 only answers the first requested key.
                var key = getRequest.Key!.First();
                return new GetConfigurationResponse
                {
                    ConfigurationKey = new List<KeyValue> { new() { Key = key, Value = _chargePointValues[key], }, },
                };
            });
    }

    private static ConfigurationStatus AcceptFrom(ChangeConfigurationRequest request, int minimumInterval)
        => int.Parse(request.Value) >= minimumInterval ? ConfigurationStatus.Accepted : ConfigurationStatus.Rejected;

    [Fact]
    public async Task AChargePointAcceptingFiveSecondsIsAskedOnlyOnce()
    {
        ChargePointAnswersChangeConfiguration(_ => ConfigurationStatus.Accepted);

        var result = await NewService().SetMeterValuesSampleIntervalConfiguration(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.Equal(new DtoMeterValueSampleIntervalChange(5, ConfigurationStatus.Accepted), result.Data);
        Assert.Equal(new[] { "5", }, _changeRequests.Select(r => r.Value));
        Assert.All(_changeRequests, r => Assert.Equal(IntervalKey, r.Key));
    }

    [Fact]
    public async Task ARejectedIntervalIsRaisedInFiveSecondSteps()
    {
        ChargePointAnswersChangeConfiguration(r => int.Parse(r.Value) >= 15 ? ConfigurationStatus.RebootRequired : ConfigurationStatus.Rejected);

        var result = await NewService().SetMeterValuesSampleIntervalConfiguration(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.Equal(new DtoMeterValueSampleIntervalChange(15, ConfigurationStatus.RebootRequired), result.Data);
        Assert.Equal(new[] { "5", "10", "15", }, _changeRequests.Select(r => r.Value));
    }

    [Fact]
    public async Task TheLongestIntervalIsStillOffered()
    {
        ChargePointAnswersChangeConfiguration(r => AcceptFrom(r, 60));

        var result = await NewService().SetMeterValuesSampleIntervalConfiguration(ChargePointId, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.Equal(60, result.Data!.IntervalSeconds);
        Assert.Equal(12, _changeRequests.Count);
    }

    [Fact]
    public async Task NothingLongerThanTheUpperBoundIsOffered()
    {
        ChargePointAnswersChangeConfiguration(_ => ConfigurationStatus.Rejected);

        var result = await NewService().SetMeterValuesSampleIntervalConfiguration(ChargePointId, CancellationToken.None);

        Assert.True(result.HasError);
        Assert.Null(result.Data);
        Assert.Equal(Enumerable.Range(1, 12).Select(i => (i * 5).ToString()), _changeRequests.Select(r => r.Value));
    }

    [Fact]
    public async Task NotSupportedEndsTheAttempts()
    {
        //A longer interval does not make an unsupported key supported.
        ChargePointAnswersChangeConfiguration(_ => ConfigurationStatus.NotSupported);

        var result = await NewService().SetMeterValuesSampleIntervalConfiguration(ChargePointId, CancellationToken.None);

        Assert.True(result.HasError);
        Assert.Single(_changeRequests);
    }

    [Fact]
    public async Task ACommunicationErrorEndsTheAttempts()
    {
        _connection.Setup(c => c.SendRequestAsync<ChangeConfigurationResponse>(ChargePointId, "ChangeConfiguration",
                It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("no answer"));

        var result = await NewService().SetMeterValuesSampleIntervalConfiguration(ChargePointId, CancellationToken.None);

        Assert.True(result.HasError);
        _connection.Verify(c => c.SendRequestAsync<ChangeConfigurationResponse>(ChargePointId, "ChangeConfiguration",
            It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task AFullyConfiguredChargePointNeedsNoReconfiguration()
    {
        ChargePointAnswersGetConfiguration();

        var result = await NewService().IsReconfigurationRequired(ChargePointId, 5, CancellationToken.None);

        Assert.False(result.HasError);
        Assert.False(result.Data);
    }

    [Fact]
    public async Task EveryKeyIsRequestedOnItsOwn()
    {
        //Easee reports GetConfigurationMaxKeys = 1.
        ChargePointAnswersGetConfiguration();

        await NewService().IsReconfigurationRequired(ChargePointId, 5, CancellationToken.None);

        Assert.Equal(4, _getRequests.Count);
        Assert.All(_getRequests, r => Assert.Single(r.Key!));
    }

    [Fact]
    public async Task TheStoredAcceptedIntervalCountsAsConfigured()
    {
        //Otherwise a charge point that only accepted 15 s would be reconfigured on every connect.
        _chargePointValues[IntervalKey] = "15";
        ChargePointAnswersGetConfiguration();

        var result = await NewService().IsReconfigurationRequired(ChargePointId, 15, CancellationToken.None);

        Assert.False(result.Data);
    }

    [Theory]
    [InlineData("10")]
    [InlineData("0")]
    [InlineData(null)]
    [InlineData("abc")]
    public async Task ADifferentIntervalRequiresReconfiguration(string? reportedInterval)
    {
        _chargePointValues[IntervalKey] = reportedInterval;
        ChargePointAnswersGetConfiguration();

        var result = await NewService().IsReconfigurationRequired(ChargePointId, 5, CancellationToken.None);

        Assert.True(result.Data);
    }

    [Theory]
    [InlineData("ClockAlignedDataInterval", "0")]
    [InlineData("MeterValuesSampledData", "Current.Import,Current.Offered,Energy.Active.Import.Register,Power.Active.Import,Temperature,Voltage")]
    [InlineData("MeterValuesAlignedData", "Power.Active.Import")]
    public async Task ADifferentValueOfAnyOtherKeyRequiresReconfiguration(string key, string reportedValue)
    {
        _chargePointValues[key] = reportedValue;
        ChargePointAnswersGetConfiguration();

        var result = await NewService().IsReconfigurationRequired(ChargePointId, 5, CancellationToken.None);

        Assert.True(result.Data);
    }

    [Fact]
    public async Task AllKeysAreReadEvenAfterTheFirstMismatch()
    {
        //So one log shows the value of every key.
        _chargePointValues[IntervalKey] = "0";
        ChargePointAnswersGetConfiguration();

        var result = await NewService().IsReconfigurationRequired(ChargePointId, 5, CancellationToken.None);

        Assert.True(result.Data);
        Assert.Equal(4, _getRequests.Count);
    }

    [Fact]
    public async Task AnUnreadableConfigurationIsAnError()
    {
        _connection.Setup(c => c.SendRequestAsync<GetConfigurationResponse>(ChargePointId, "GetConfiguration",
                It.IsAny<object>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new TimeoutException("no answer"));

        var result = await NewService().IsReconfigurationRequired(ChargePointId, 5, CancellationToken.None);

        Assert.True(result.HasError);
        Assert.Null(result.Data);
    }
}
