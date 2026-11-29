using TeslaSolarCharger.Server.Dtos;
using TeslaSolarCharger.Server.Dtos.Ocpp;

namespace TeslaSolarCharger.Server.Services.Contracts;

public interface IOcppChargePointConfigurationService
{
    Task<Result<GetConfigurationResponse>> GetOcppConfigurations(string chargepointId, string configurationKey, CancellationToken cancellationToken);

    Task<Result<ChangeConfigurationResponse>> SetMeterValuesSampledDataConfiguration(string chargePointId,
        CancellationToken cancellationToken);

    Task<Result<DtoMeterValueSampleIntervalChange>> SetMeterValuesSampleIntervalConfiguration(string chargePointId,
        CancellationToken cancellationToken);

    Task<Result<object>> RebootCharger(string chargepointId, CancellationToken cancellationToken);
    Task<Result<bool?>> IsReconfigurationRequired(string chargepointId, int expectedMeterValueSampleIntervalSeconds, CancellationToken cancellationToken);
    Task<Result<int?>> NumberOfConnectors(string chargepointId, CancellationToken cancellationToken);
    Task<Result<bool?>> CanSwitchBetween1And3Phases(string chargepointId, CancellationToken cancellationToken);
    Task<Result<object>> TriggerStatusNotification(string chargePointId, CancellationToken cancellationToken);
    Task<Result<object>> TriggerMeterValues(string chargepointId, CancellationToken cancellationToken);

    Task<Result<ChangeConfigurationResponse>> SetMeterValuesClockAligedDataConfiguration(string chargePointId,
        CancellationToken cancellationToken);

    Task<Result<ChangeConfigurationResponse>> SetMeterValuesClockAlignedIntervalConfiguration(string chargePointId,
        CancellationToken cancellationToken);
}
