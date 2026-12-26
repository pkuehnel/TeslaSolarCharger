using TeslaSolarCharger.Shared.Dtos.BaseConfiguration;

namespace TeslaSolarCharger.Shared.Contracts;

public interface IConfigurationWrapper
{
    string CarConfigFileFullName();
    TimeSpan ChargingValueJobUpdateIntervall();
    TimeSpan PvValueJobUpdateIntervall();
    string MqttClientIdPrefix();
    string? MosquitoServer();
    string? CurrentPowerToGridUrl();
    string? CurrentInverterPowerUrl();
    string? CurrentPowerToGridJsonPattern();
    decimal CurrentPowerToGridCorrectionFactor();
    string GeoFence();
    TimeSpan TimespanUntilSwitchOn();
    TimeSpan TimespanUntilSwitchOff();
    int PowerBuffer();
    string? TelegramBotKey();
    string? TelegramChannelId();
    string? CurrentInverterPowerJsonPattern();
    string? CurrentPowerToGridXmlPattern();
    string? CurrentInverterPowerXmlPattern();
    string? CurrentPowerToGridXmlAttributeHeaderName();
    string? CurrentPowerToGridXmlAttributeHeaderValue();
    string? CurrentPowerToGridXmlAttributeValueName();
    string? CurrentInverterPowerXmlAttributeHeaderName();
    string? CurrentInverterPowerXmlAttributeHeaderValue();
    string? CurrentInverterPowerXmlAttributeValueName();
    string? TeslaMateDbServer();
    int? TeslaMateDbPort();
    string? TeslaMateDbDatabaseName();
    string? TeslaMateDbUser();
    string? TeslaMateDbPassword();
    string BaseConfigFileFullName();

    Task<DtoBaseConfiguration> GetBaseConfigurationAsync();
    Task SaveBaseConfiguration(DtoBaseConfiguration baseConfiguration);
    Task<bool> IsBaseConfigurationJsonRelevant();
    Task UpdateBaseConfigurationAsync(DtoBaseConfiguration dtoBaseConfiguration);

    /// <summary>
    /// Makes the next read load the base configuration file again. Needed after the file was replaced outside of
    /// <see cref="UpdateBaseConfigurationAsync"/>: the file watcher that invalidates the cache otherwise reports the
    /// change asynchronously, so a read right after the replacement could still return the old content.
    /// </summary>
    void InvalidateBaseConfigurationCache();
    Dictionary<string, string> CurrentPowerToGridHeaders();
    Dictionary<string, string> CurrentInverterPowerHeaders();
    decimal CurrentInverterPowerCorrectionFactor();
    string? HomeBatterySocJsonPattern();
    string? HomeBatterySocXmlPattern();
    string? HomeBatterySocXmlAttributeHeaderName();
    string? HomeBatterySocXmlAttributeHeaderValue();
    string? HomeBatterySocXmlAttributeValueName();
    decimal HomeBatterySocCorrectionFactor();
    string? HomeBatterySocUrl();
    Dictionary<string, string> HomeBatterySocHeaders();
    string? HomeBatteryPowerUrl();
    Dictionary<string, string> HomeBatteryPowerHeaders();
    string? HomeBatteryPowerJsonPattern();
    string? HomeBatteryPowerXmlPattern();
    string? HomeBatteryPowerXmlAttributeHeaderName();
    string? HomeBatteryPowerXmlAttributeHeaderValue();
    string? HomeBatteryPowerXmlAttributeValueName();
    decimal HomeBatteryPowerCorrectionFactor();
    int? HomeBatteryMinSoc();
    int HomeBatteryMaxChargeSoc();
    int? HomeBatteryChargingPower();
    string SqliteFileFullName();
    string? SolarMqttServer();
    string? CurrentPowerToGridMqttTopic();
    string? HomeBatterySocMqttTopic();
    string? CurrentInverterPowerMqttTopic();
    string? HomeBatteryPowerMqttTopic();
    Task TryAutoFillUrls();
    string? SolarMqttUsername();
    string? SolarMqttPassword();
    string? HomeBatteryPowerInversionUrl();
    Dictionary<string, string> HomeBatteryPowerInversionHeaders();

    /// <summary>
    /// Get max combined current from baseConfiguration
    /// </summary>
    /// <returns>Configured max combined current. If no value is configured int.MaxValue is returned.</returns>
    int MaxCombinedCurrent();

    FrontendConfiguration? FrontendConfiguration();
    bool AllowCors();
    bool ShouldIgnoreSslErrors();
    string BackupCopyDestinationDirectory();
    string GetSqliteFileNameWithoutPath();
    string BackupZipDirectory();
    string FleetApiClientId();
    string BackendApiBaseUrl();
    bool IsDevelopmentEnvironment();
    string GetAwattarBaseUrl();
    string RestoreTempDirectory();
    string ConfigFileDirectory();
    /// <summary>
    /// Where the HTTPS root and server certificates are kept. Inside the config directory, but not part of backups,
    /// as a backup must not contain the root's private key.
    /// </summary>
    string HttpsCertificateDirectory();
    /// <summary>
    /// The valid entries of <see cref="Dtos.BaseConfiguration.BaseConfigurationBase.HttpsAdditionalHostNames"/>,
    /// normalized.
    /// </summary>
    List<string> HttpsAdditionalHostNames();
    string AutoBackupsZipDirectory();
    bool LogLocationData();
    bool GetVehicleDataFromTesla();
    bool GetVehicleDataViaBle();

    /// <summary>
    /// Whether the BLE container should log its detailed communication with the cars. Only for troubleshooting.
    /// </summary>
    bool UseBleDebug();

    /// <summary>
    /// Seconds between two BLE data refresh runs. Resolves the nullable base configuration value to
    /// <see cref="Dtos.BaseConfiguration.ConfigurationDefaults.BleDataRefreshIntervalSeconds"/> when the user never
    /// set it.
    /// </summary>
    int BleDataRefreshIntervalSeconds();
    /// <summary>
    /// Longest OCPP meter value interval in seconds (upper bound for a rejected MeterValueSampleInterval and the
    /// ClockAlignedDataInterval); <see cref="Dtos.BaseConfiguration.ConfigurationDefaults.OcppMaxMeterValueIntervalSeconds"/>
    /// when the user never set it.
    /// </summary>
    int OcppMaxMeterValueIntervalSeconds();

    /// <summary>
    /// Minutes an idle BLE car is not polled via the infotainment system so it can fall asleep. Resolves the nullable
    /// base configuration value to <see cref="Dtos.BaseConfiguration.ConfigurationDefaults.BleSleepWindowMinutes"/>
    /// when the user never set it. 0 disables the BLE sleep window feature.
    /// </summary>
    int BleSleepWindowMinutes();

    /// <summary>
    /// Minutes of unchanged BLE polls before a BLE sleep window starts. Resolves the nullable base configuration value
    /// to <see cref="Dtos.BaseConfiguration.ConfigurationDefaults.BleSleepStabilityMinutes"/> when never set.
    /// </summary>
    int BleSleepStabilityMinutes();

    /// <summary>
    /// How long ago a car may last have been heard - by BLE advertisement or by a command it answered - and still
    /// count as being at home. Resolves the nullable base configuration value to
    /// <see cref="Dtos.BaseConfiguration.ConfigurationDefaults.BlePresenceMaxAgeSeconds"/> when never set.
    /// </summary>
    int BlePresenceMaxAgeSeconds();
    int? MaxInverterAcPower();
    string? BleBaseUrl();
    bool SendTeslaApiStatsToBackend();
    double HomeGeofenceLongitude();
    double HomeGeofenceLatitude();
    int HomeGeofenceRadius();
    bool ShouldUseFakeSolarValues();
    int MaxTravelSpeedMetersPerSecond();
    int CarRefreshAfterCommandSeconds();
    bool SendStackTraceToTelegram();
    bool UseTeslaMateIntegration();
    string FleetTelemetryApiUrl();
    bool AllowPowerBufferChangeOnHome();
    TimeSpan FleetApiRefreshInterval();
    int BackendPasswordDefaultLength();
    bool IsPredictSolarPowerGenerationEnabled();
    bool ShowEnergyDataOnHome();
    bool UseFakeEnergyPredictions();
    bool UseFakeEnergyHistory();
    TimeSpan MaxPluggedInTimeDifferenceToMatchCarAndOcppConnector();
    /// <summary>Metered Wh to charge the home battery from 0 to 100 %, learned or entered.</summary>
    int? HomeBatteryChargingEnergy();
    /// <summary>Metered Wh the home battery delivers from 100 to 0 %, learned or entered.</summary>
    int? HomeBatteryDischargingEnergy();
    bool DynamicHomeBatteryMinSoc();

    /// <summary>
    /// True while the setup assistant has not been finished. Equipment that reports in during setup must not start
    /// being managed on its own: the assistant promises nothing is switched on until the user finishes.
    /// </summary>
    bool IsFirstRun();
    bool UsePredictedSolarPowerGenerationForChargingSchedules();
    TimeSpan SkipPowerChangesOnLastAdjustmentNewerThan();
    string LogFilesDirectory();
    string PendingRestoreDirectory();
    TimeSpan MaxModbusErrorBackoffDuration();
    int HomeBatteryMinDynamicMinSoc();
    int HomeBatteryMaxDynamicMinSoc();
    bool ForceFullHomeBatteryBySunset();
    int CarChargeLoss();
    bool UseLearnedUsableEnergy();
    int? HomeBatteryDischargingPower();
    int DynamicMinSocCalculationBufferInPercent();
    bool DischargeHomeBatteryToMinSocDuringDay();
    decimal ChargingSwitchCosts();

    int ChargeHomeBatterySocBufferInPercent();
    bool GridPriceBasedHomeBatteryControl();
    decimal HomeBatteryUsageCostsPerKwh();
}
