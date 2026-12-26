using Microsoft.EntityFrameworkCore;
using MQTTnet;
using MQTTnet.Adapter;
using MQTTnet.Diagnostics.Logger;
using MQTTnet.Implementations;
using Quartz;
using TeslaSolarCharger.Model.Contracts;
using TeslaSolarCharger.Model.EntityFramework;
using TeslaSolarCharger.Server.Contracts;
using TeslaSolarCharger.Server.Helper;
using TeslaSolarCharger.Server.Helper.Contracts;
using TeslaSolarCharger.Server.Middlewares;
using TeslaSolarCharger.Server.Resources.PossibleIssues;
using TeslaSolarCharger.Server.Resources.PossibleIssues.Contracts;
using TeslaSolarCharger.Server.Scheduling;
using TeslaSolarCharger.Server.Scheduling.Jobs;
using TeslaSolarCharger.Server.Services;
using TeslaSolarCharger.Server.Services.ApiServices;
using TeslaSolarCharger.Server.Services.ApiServices.Contracts;
using TeslaSolarCharger.Server.Services.ChargepointAction;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Server.Services.GridPrice;
using TeslaSolarCharger.Server.Services.GridPrice.Contracts;
using TeslaSolarCharger.Server.Services.HomeBatteryControl;
using TeslaSolarCharger.Server.Services.HomeBatteryControl.Contracts;
using TeslaSolarCharger.Server.Services.SolarValueGathering;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Contracts;
using TeslaSolarCharger.Server.Services.Https;
using TeslaSolarCharger.Server.Services.Https.Contracts;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Fake;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Fake.Contracts;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Modbus;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Modbus.Contracts;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Mqtt;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Mqtt.Contracts;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Rest;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Rest.Contracts;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Template;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Template.Contracts;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Template.GenericModbus;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Template.GenericRest;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Template.SunSpec;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Template.SunSpec.Contracts;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Template.Infrastructure;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Template.Infrastructure.Contracts;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Template.ValueSetupServices.Fronius;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Template.ValueSetupServices.Kostal;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Template.ValueSetupServices.Sma;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Template.ValueSetupServices.Solax;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Template.ValueSetupServices.TeslaPowerwall;
using TeslaSolarCharger.Server.Services.SolarValueGathering.ValueRefresh;
using TeslaSolarCharger.Server.Services.SolarValueGathering.ValueRefresh.Contracts;
using TeslaSolarCharger.Server.SignalR.Notifiers;
using TeslaSolarCharger.Server.SignalR.Notifiers.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Dtos.Settings;
using TeslaSolarCharger.Shared.Helper;
using TeslaSolarCharger.Shared.Helper.Contracts;
using TeslaSolarCharger.Shared.Resources;
using TeslaSolarCharger.Shared.TimeProviding;
using TeslaSolarCharger.Shared.Wrappers;
using TeslaSolarCharger.SharedBackend;

namespace TeslaSolarCharger.Server;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddMyDependencies(this IServiceCollection services)
    {
        services
            .AddSingleton<JobManager>()
            .AddTransient<ChargingValueJob>()
            .AddTransient<CarStateCachingJob>()
            .AddTransient<PvValueJob>()
            .AddTransient<ChargingDetailsAddJob>()
            .AddTransient<FinishedChargingProcessFinalizingJob>()
            .AddTransient<MqttReconnectionJob>()
            .AddTransient<NewVersionCheckJob>()
            .AddTransient<SpotPriceJob>()
            .AddTransient<TokenRefreshJob>()
            .AddTransient<VehicleDataRefreshJob>()
            .AddTransient<TeslaMateChargeCostUpdateJob>()
            .AddTransient<BackendNotificationRefreshJob>()
            .AddTransient<ErrorMessagingJob>()
            .AddTransient<ErrorDetectionJob>()
            .AddTransient<BleApiVersionDetectionJob>()
            .AddTransient<FleetTelemetryReconnectionJob>()
            .AddTransient<FleetTelemetryReconfigurationJob>()
            .AddTransient<WeatherDataRefreshJob>()
            .AddTransient<DatabaseBufferedValuesSaveJob>()
            .AddTransient<MeterValueMergeJob>()
            .AddTransient<UsableEnergyLearningJob>()
            .AddTransient<HomeBatteryMinSocRefreshJob>()
            .AddTransient<HomeBatteryModeJob>()
            .AddTransient<RefreshableValuesRefreshJob>()
            .AddTransient<ManualCarsDataClearingJob>()
            .AddTransient<BleDataRefreshJob>()
            .AddJobScheduler()
            .AddTransient<IConfigJsonService, ConfigJsonService>()
            .AddTransient<IDateTimeProvider, DateTimeProvider>()
            .AddTransient<ITelegramService, TelegramService>()
            .AddSingleton<ISettings, Settings>()
            .AddSingleton<IInMemoryValues, InMemoryValues>()
            .AddSingleton<IConfigurationWrapper, ConfigurationWrapper>()
            .AddSingleton<IHttpsCertificateService, HttpsCertificateService>()
            .AddSingleton<ILocalNetworkNameProvider, LocalNetworkNameProvider>()
            .AddTransient<IMqttNetLogger, MqttNetNullLogger>()
            .AddTransient<IMqttClientAdapterFactory, MqttClientAdapterFactory>()
            .AddTransient<IMqttClient, MqttClient>()
            .AddTransient<MqttClientFactory>()
            .AddSingleton<ITeslaMateMqttService, TeslaMateMqttService>()
            .AddSingleton<IMqttConnectionService, MqttConnectionService>()
            .AddTransient<IPvValueService, PvValueService>()
            .AddTransient<IBaseConfigurationService, BaseConfigurationService>()
            .AddTransient<IDbConnectionStringHelper, DbConnectionStringHelper>()
            .AddDbContext<ITeslamateContext, TeslamateContext>((provider, options) =>
            {
                options.UseNpgsql(provider.GetRequiredService<IDbConnectionStringHelper>().GetTeslaMateConnectionString());
                options.EnableSensitiveDataLogging();
                options.EnableDetailedErrors();
            }, ServiceLifetime.Transient, ServiceLifetime.Transient)
            .AddDbContext<ITeslaSolarChargerContext, TeslaSolarChargerContext>((provider, options) =>
            {
                options.UseSqlite(provider.GetRequiredService<IDbConnectionStringHelper>().GetTeslaSolarChargerDbPath())
                    .AddInterceptors(new SqliteBusyTimeoutInterceptor(5000));
                options.EnableSensitiveDataLogging();
                options.EnableDetailedErrors();
            }, ServiceLifetime.Transient, ServiceLifetime.Transient)
            .AddTransient<IPossibleIssues, PossibleIssues>()
            .AddTransient<IChargingCostService, ChargingCostService>()
            .AddTransient<ICoreService, CoreService>()
            .AddSingleton<IStartupService, StartupService>()
            .AddTransient<IStartupRoutine, StartupRoutine>()
            .AddTransient<INewVersionCheckService, NewVersionCheckService>()
            .AddTransient<INodePatternTypeHelper, NodePatternTypeHelper>()
            .AddSingleton<IIssueKeys, IssueKeys>()
            .AddSingleton<ToolTipTextKeys>()
            .AddTransient<IIndexService, IndexService>()
            .AddTransient<ISpotPriceService, SpotPriceService>()
            .AddTransient<ITeslaFleetApiService, TeslaFleetApiService>()
            .AddTransient<IFleetApiRateLimitService, FleetApiRateLimitService>()
            .AddTransient<ITokenHelper, TokenHelper>()
            .AddTransient<ITscConfigurationService, TscConfigurationService>()
            .AddTransient<ISetupStateService, SetupStateService>()
            .AddTransient<ISetupStateMigrator, SetupStateMigrator>()
            .AddTransient<ISetupCapabilityProbe, SetupCapabilityProbe>()
            .AddTransient<ISetupDecisionService, SetupDecisionService>()
            .AddTransient<ISetupApplicationService, SetupApplicationService>()
            .AddTransient<IBackendApiService, BackendApiService>()
            .AddTransient<ITscOnlyChargingCostService, TscOnlyChargingCostService>()
            .AddTransient<IFixedPriceService, FixedPriceService>()
            .AddTransient<ITeslaMateChargeCostUpdateService, TeslaMateChargeCostUpdateService>()
            .AddTransient<IBleService, TeslaBleService>()
            .AddTransient<IBleVehicleDataService, BleVehicleDataService>()
            .AddSingleton<IBleReadCoordinator, BleReadCoordinator>()
            .AddSingleton<IBleSleepWindowService, BleSleepWindowService>()
            .AddSingleton<IBlePresenceStateService, BlePresenceStateService>()
            .AddSingleton<IBleAccessGateService, BleAccessGateService>()
            .AddTransient<IBackendNotificationService, BackendNotificationService>()
            .AddTransient<ICarConfigurationService, CarConfigurationService>()
            .AddTransient<IErrorHandlingService, ErrorHandlingService>()
            .AddTransient<IErrorDetectionService, ErrorDetectionService>()
            .AddTransient<ITeslaMateDbContextWrapper, TeslaMateDbContextWrapper>()
            .AddTransient<ITeslaService, TeslaFleetApiService>()
            .AddTransient<IPasswordGenerationService, PasswordGenerationService>()
            .AddTransient<IDebugService, DebugService>()
            .AddTransient<IFileLogLevelService, FileLogLevelService>()
            .AddTransient<IFleetTelemetryConfigurationService, FleetTelemetryConfigurationService>()
            .AddTransient<IMeterValueLogService, MeterValueLogService>()
            .AddTransient<IWeatherDataService, WeatherDataService>()
            .AddTransient<IEnergyDataService, EnergyDataService>()
            .AddTransient<IMeterValueEstimationService, MeterValueEstimationService>()
            .AddTransient<IMeterValueMergeService, MeterValueMergeService>()
            .AddTransient<IUsableEnergyLearningService, UsableEnergyLearningService>()
            .AddTransient<IOcppChargePointActionService, OcppChargePointActionService>()
            .AddTransient<IOcppChargePointConfigurationService, OcppChargePointConfigurationService>()
            .AddTransient<IOcppChargingStationConfigurationService, OcppChargingStationConfigurationService>()
            .AddTransient<ILoadPointManagementService, LoadPointManagementService>()
            .AddTransient<IPilotCurrentProbeService, PilotCurrentProbeService>()
            .AddScoped<IManualCarHandlingService, ManualCarHandlingService>()
            .AddTransient<IChargingServiceV2, ChargingServiceV2>()
            .AddTransient<IChargingScheduleService, ChargingScheduleService>()
            .AddTransient<IHomeService, HomeService>()
            .AddTransient<ISunCalculator, SunCalculator>()
            .AddTransient<IHomeBatteryEnergyCalculator, HomeBatteryEnergyCalculator>()
            .AddTransient<IShouldStartStopChargingCalculator, ShouldStartStopChargingCalculator>()
            .AddTransient<IValidFromToSplitter, ValidFromToSplitter>()
            .AddTransient<ITargetChargingValueCalculationService, TargetChargingValueCalculationService>()
            .AddTransient<IPowerToControlCalculationService, PowerToControlCalculationService>()
            .AddTransient<IEntityKeyGenerationHelper, EntityKeyGenerationHelper>()
            .AddTransient<ICarPropertyUpdateHelper, CarPropertyUpdateHelper>()
            .AddTransient<IMeterValueImportService, MeterValueImportService>()
            .AddTransient<ITimestampHelper, TimestampHelper>()
            .AddTransient<IChargerValueLogService, ChargerValueLogService>()
            .AddTransient<ICarValueEstimationService, CarValueEstimationService>()
            .AddTransient<IMqttClientSetupService, MqttClientSetupService>()
            .AddTransient<ISmartCarApiService, SmartCarApiService>()
            .AddTransient<ICarChargeRestartHysteresis, CarChargeRestartHysteresis>()
            .AddScoped<INotChargingWithExpectedPowerReasonHelper, NotChargingWithExpectedPowerReasonHelper>()
            //Needs to be Singleton due to WebSocketConnections and property updated dictionary
            .AddSingleton<IFleetTelemetryWebSocketService, FleetTelemetryWebSocketService>()
            .AddSingleton<ITimeSeriesDataService, TimeSeriesDataService>()
            .AddSingleton<IDatabaseValueBufferService, DatabaseValueBufferService>()
            .AddSingleton<IOcppWebSocketConnectionHandlingService, OcppWebSocketConnectionHandlingService>()
            .AddSingleton<IChangeTrackingService, ChangeTrackingService>()
            .AddScoped<IStateSnapshotService, StateSnapshotService>()
            .AddSingleton<IAppStateNotifier, AppStateNotifier>()
            .AddScoped<ErrorHandlingMiddleware>()


            .AddTransient<IRestValueConfigurationService, RestValueConfigurationService>()
            .AddTransient<IRestValueExecutionService, RestValueExecutionService>()
            .AddTransient<IValueOverviewService, ValueOverviewService>()
            .AddSingleton<IModbusClientHandlingService, ModbusClientHandlingService>()
            .AddTransient<IModbusTcpClient, CustomModbusTcpClient>()
            .AddTransient<IModbusValueConfigurationService, ModbusValueConfigurationService>()
            .AddTransient<IModbusValueExecutionService, ModbusValueExecutionService>()
            .AddTransient<IResultValueCalculationService, ResultValueCalculationService>()
            .AddTransient<IMqttConfigurationService, MqttConfigurationService>()
            .AddTransient<IGenericValueService, GenericValueService>()
            .AddSingleton<RefreshableValueHandlingService>()
            .AddSingleton<AutoRefreshingValueHandlingService>()
            .AddSingleton<FakeSolarValueHandlingService>()
            .AddSingleton<IFakeSolarValueHandlingService>(sp => sp.GetRequiredService<FakeSolarValueHandlingService>())

            .AddTransient<ITemplateValueConfigurationService, TemplateValueConfigurationService>()
            .AddTransient<ITemplateValueConfigurationFactory, TemplateValueConfigurationFactory>()
            .AddSingleton<IRefreshableValueHandlingService>(sp => sp.GetRequiredService<RefreshableValueHandlingService>())

            .AddTransient<IRefreshableValueSetupService, RestValueConfigurationService>()
            .AddTransient<IRefreshableValueSetupService, ModbusValueConfigurationService>()
            .AddTransient<IRefreshableValueSetupService, SmaInverterSetupService>()
            .AddTransient<IRefreshableValueSetupService, SmaHybridInverterSetupService>()
            .AddTransient<IRefreshableValueSetupService, SolaxSetupService>()
            .AddTransient<IRefreshableValueSetupService, TeslaPowerwallSetupService>()
            .AddTransient<IRefreshableValueSetupService, KostalHybridInverterSetupService>()
            .AddTransient<IRefreshableValueSetupService, GenericModbusTemplateValueSetupService>()
            .AddTransient<IRefreshableValueSetupService, GenericJsonRestTemplateValueSetupService>()
            .AddTransient<IRefreshableValueSetupService, GenericSunSpecTemplateValueSetupService>()
            .AddTransient<IRefreshableValueSetupService, FroniusSolarApiSetupService>()
            //Needs to be singleton so the discovered SunSpec model layout is cached across refreshes
            .AddSingleton<ISunSpecClient, SunSpecClient>()

            //Needs to be singleton as it tracks the mode currently applied to the home battery devices
            .AddSingleton<IHomeBatteryModeService, HomeBatteryModeService>()
            .AddTransient<IHomeBatteryScheduleService, HomeBatteryScheduleService>()
            .AddTransient<IHomeBatteryModeSetupService, SmaHybridInverterHomeBatteryModeService>()
            .AddTransient<IHomeBatteryModeSetupService, KostalHybridInverterHomeBatteryModeService>()
            .AddTransient<IHomeBatteryModeSetupService, TeslaPowerwallHomeBatteryModeService>()
            .AddTransient<IHomeBatteryModeSetupService, GenericModbusHomeBatteryModeService>()
            .AddTransient<IHomeBatteryModeSetupService, GenericJsonRestHomeBatteryModeService>()
            .AddTransient<IHomeBatteryModeSetupService, GenericSunSpecHomeBatteryModeService>()
            .AddTransient<IHomeBatteryModeSetupService, FroniusSolarApiHomeBatteryModeService>()

            .AddTransient<IAutoRefreshingValueSetupService, MqttClientSetupService>()
            .AddTransient<IAutoRefreshingValueSetupService, SmaEnergyMeterSetupService>()

            .AddTransient<IDecimalValueHandlingService>(sp => sp.GetRequiredService<AutoRefreshingValueHandlingService>())
            .AddTransient<IDecimalValueHandlingService>(sp => sp.GetRequiredService<RefreshableValueHandlingService>())
            .AddTransient<IDecimalValueHandlingService>(sp => sp.GetRequiredService<FakeSolarValueHandlingService>())

            .AddHostedService<DatabaseValueBufferFlushService>()
            .AddSharedBackendDependencies();
        services.AddHttpClient(StaticConstants.HttpClientNameShortTimeout, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
        });
        services.AddHttpClient(StaticConstants.HttpClientNameDefaultTimeout, client =>
        {
        });
        //Per call timeouts are set via CancellationTokenSource, this is only a backstop.
        services.AddHttpClient(StaticConstants.HttpClientNameBle, client =>
            {
                client.Timeout = TimeSpan.FromSeconds(120);
            })
            //A BLE container that dropped off the network - a Raspberry Pi whose WiFi de-associated is the usual case -
            //answers no SYN at all, and .NET waits for a connection without a limit by default. Every call to that
            //container would then burn its full per call budget in the connection pool instead of failing while the
            //next scheduled poll can still succeed. A handshake on a LAN takes milliseconds, so five seconds is
            //generous even for a busy Raspberry Pi Zero.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
            {
                ConnectTimeout = TimeSpan.FromSeconds(5),
            });
        services.AddHttpClient();
        return services;
    }

    /// <summary>
    /// Quartz's default job factory resolves every job execution from its own dependency injection scope.
    /// </summary>
    public static IServiceCollection AddJobScheduler(this IServiceCollection services) =>
        services.AddQuartz(JobManager.SchedulerName, _ => { });
}
