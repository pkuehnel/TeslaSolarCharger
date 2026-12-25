using Microsoft.EntityFrameworkCore;
using PkSoftwareService.Custom.Backend;
using Serilog;
using Serilog.Context;
using Serilog.Core;
using Serilog.Events;
using TeslaSolarCharger.Model.Contracts;
using TeslaSolarCharger.Server.Contracts;
using TeslaSolarCharger.Server.Services.ApiServices.Contracts;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Resources;

namespace TeslaSolarCharger.Server.Services;

/// <summary>
/// Resolves its services only when they are needed, as none of them may touch the configuration or the database before
/// a pending restore is processed and the database is migrated.
/// </summary>
public class StartupRoutine(
    ILogger<StartupRoutine> logger,
    IServiceProvider serviceProvider,
    IConfigurationWrapper configurationWrapper,
    ISettings settings,
    IInMemorySink inMemorySink) : IStartupRoutine
{
    public async Task RestorePendingBackup()
    {
        logger.LogTrace("{method}()", nameof(RestorePendingBackup));
        var configFileDirectory = configurationWrapper.ConfigFileDirectory();
        if (!Directory.Exists(configFileDirectory))
        {
            Directory.CreateDirectory(configFileDirectory);
        }
        var baseConfigurationService = serviceProvider.GetRequiredService<IBaseConfigurationService>();
        if (baseConfigurationService.ProcessPendingRestore())
        {
            //The restored base configuration decides whether and which file log level is kept. Without this the
            //startup save below would overwrite the restored level with the one from before the restore.
            var fileLevelSwitch = serviceProvider.GetRequiredKeyedService<LoggingLevelSwitch>(StaticConstants.FileLogDependencyInjectionKey);
            await FileLogLevelService.ApplyPersistedFileLogLevel(configurationWrapper, fileLevelSwitch).ConfigureAwait(false);
            logger.LogInformation("File log level after restore: {fileLogLevel}", fileLevelSwitch.MinimumLevel);
        }
    }

    public async Task PrepareApplication()
    {
        logger.LogTrace("{method}()", nameof(PrepareApplication));
        var baseConfigurationService = serviceProvider.GetRequiredService<IBaseConfigurationService>();
        var teslaSolarChargerContext = serviceProvider.GetRequiredService<ITeslaSolarChargerContext>();
        // Before migration, temporarily enable detailed EF Core logging
        var migrationLogger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Debug) // More detailed EF logs
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Information) // SQL commands
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Infrastructure", LogEventLevel.Debug) // Infrastructure logs
            .WriteTo.Sink((ILogEventSink)inMemorySink)
            .CreateLogger();

        // Temporarily replace the logger
        var originalLogger = Log.Logger;
        Log.Logger = migrationLogger;

        logger.LogInformation("Checking for existing migration locks...");
        var providerName = teslaSolarChargerContext.Database.ProviderName;
        if (providerName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            // Check if the lock table exists and clear it
            var sql = @"
                DELETE FROM __EFMigrationsLock 
                WHERE EXISTS (
                    SELECT 1 FROM sqlite_master 
                    WHERE type='table' AND name='__EFMigrationsLock'
                )";

            try
            {
                var rowsAffected = await teslaSolarChargerContext.Database.ExecuteSqlRawAsync(sql).ConfigureAwait(false);
                if (rowsAffected > 0)
                {
                    logger.LogInformation("Cleared {RowCount} migration lock(s)", rowsAffected);
                }
                else
                {
                    logger.LogDebug("No migration locks to clear");
                }
            }
            catch (Exception ex)
            {
                logger.LogError("Failed to clear migratoin locks: {Message}", ex.Message);
            }
        }

        try
        {
            logger.LogInformation("Starting database migration with detailed logging...");
            await teslaSolarChargerContext.Database.MigrateAsync().ConfigureAwait(false);
            logger.LogInformation("Database migration completed");
        }
        finally
        {
            // Restore original logger
            Log.Logger = originalLogger;
            migrationLogger.Dispose();
        }

        var errorHandlingService = serviceProvider.GetRequiredService<IErrorHandlingService>();
        await errorHandlingService.RemoveInvalidLoggedErrorsAsync().ConfigureAwait(false);


        var teslaFleetApiService = serviceProvider.GetRequiredService<ITeslaFleetApiService>();
        await teslaFleetApiService.RefreshFleetApiRequestsAreAllowed();

        var shouldRetry = false;
        var baseConfiguration = await configurationWrapper.GetBaseConfigurationAsync();

        var teslaMateContextWrapper = serviceProvider.GetRequiredService<ITeslaMateDbContextWrapper>();
        var teslaMateContext = teslaMateContextWrapper.GetTeslaMateContextIfAvailable();
        if (teslaMateContext != default)
        {
            try
            {
                var unused = await teslaMateContext.Geofences.ToListAsync();
            }
            catch (Exception ex)
            {
                shouldRetry = true;
                logger.LogError(ex, "TeslaMate Database not ready yet. Waiting for 20 seconds.");
                await Task.Delay(20000);
            }

            if (shouldRetry)
            {
                try
                {
                    var unused = await teslaMateContext.Geofences.ToListAsync();
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "TeslaMate is not available. Use TSC without TeslaMate integration");
                    baseConfiguration.UseTeslaMateAsDataSource = false;
                    baseConfiguration.UseTeslaMateIntegration = false;
                    await baseConfigurationService.UpdateBaseConfigurationAsync(baseConfiguration);
                }
            }
        }

        var tscConfigurationService = serviceProvider.GetRequiredService<ITscConfigurationService>();
        var installationId = await tscConfigurationService.GetInstallationId().ConfigureAwait(false);
        var backendApiService = serviceProvider.GetRequiredService<IBackendApiService>();
        var version = await backendApiService.GetCurrentVersion().ConfigureAwait(false);
        if (version != default && version.Contains('-'))
        {
            settings.IsPreRelease = true;
        }
        LogContext.PushProperty("InstallationId", installationId);
        LogContext.PushProperty("Version", version);

        await backendApiService.PostInstallationInformation("Startup").ConfigureAwait(false);

        var coreService = serviceProvider.GetRequiredService<ICoreService>();
        await coreService.BackupDatabaseIfNeeded().ConfigureAwait(false);

        var chargingCostService = serviceProvider.GetRequiredService<IChargingCostService>();
        await chargingCostService.DeleteDuplicatedHandleCharges().ConfigureAwait(false);



        await configurationWrapper.TryAutoFillUrls().ConfigureAwait(false);

        var configJsonService = serviceProvider.GetRequiredService<IConfigJsonService>();
        await configJsonService.ConvertOldCarsToNewCar().ConfigureAwait(false);
        await configJsonService.SetCorrectHomeDetectionVia().ConfigureAwait(false);
        await configJsonService.AddBleBaseUrlToAllCars().ConfigureAwait(false);
        //This needs to be done after converting old cars to new cars as IDs might change
        await chargingCostService.ConvertToNewChargingProcessStructure().ConfigureAwait(false);
        await chargingCostService.FixConvertedChargingDetailSolarPower().ConfigureAwait(false);
        await chargingCostService.AddFirstChargePrice().ConfigureAwait(false);
        await chargingCostService.UpdateChargingProcessesAfterChargingDetailsFix().ConfigureAwait(false);
        await chargingCostService.ConvertChargePricesToSpotPriceRegion().ConfigureAwait(false);

        var spotPriceService = serviceProvider.GetRequiredService<ISpotPriceService>();
        try
        {
            await spotPriceService.UpdateSpotPrices().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error updating spot prices during startup");
        }

        var tscOnlyChargingCostService = serviceProvider.GetRequiredService<ITscOnlyChargingCostService>();
        await tscOnlyChargingCostService.AddNonZeroMeterValuesCarsAndChargingStationsToSettings().ConfigureAwait(false);


        var meterValueImportService = serviceProvider.GetRequiredService<IMeterValueImportService>();
        await meterValueImportService.ImportMeterValuesFromChargingDetailsAsync().ConfigureAwait(false);

        await backendApiService.RefreshBackendTokenIfNeeded().ConfigureAwait(false);
        var fleetApiService = serviceProvider.GetRequiredService<ITeslaFleetApiService>();
        await fleetApiService.RefreshFleetApiTokenIfRequired().ConfigureAwait(false);

        if (!configurationWrapper.ShouldUseFakeSolarValues())
        {
            await configJsonService.UpdateAverageGridVoltage().ConfigureAwait(false);
            // Cars are no longer auto-discovered from the Tesla account on startup. Users add cars
            // explicitly via the "Add" wizard on the Car Settings page (which calls
            // ICarConfigurationService.AddAllMissingCarsFromTeslaAccount for the Tesla path).
        }

        await configJsonService.AddAllTeslasToAllowedCars().ConfigureAwait(false);
        await configJsonService.AddCarsToSettings(null).ConfigureAwait(false);

        //Without this the planning would use the entered usable energies until the learning job ran after startup.
        var usableEnergyLearningService = serviceProvider.GetRequiredService<IUsableEnergyLearningService>();
        try
        {
            await usableEnergyLearningService.UpdateLearnedValuesAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error loading learned usable energies during startup");
        }


        var pvValueService = serviceProvider.GetRequiredService<IPvValueService>();
        await pvValueService.ConvertToNewConfiguration().ConfigureAwait(false);

        var homeGeofenceName = configurationWrapper.GeoFence();
        if (teslaMateContext != default && !string.IsNullOrEmpty(homeGeofenceName) && baseConfiguration is { HomeGeofenceLatitude: 52.5185238, HomeGeofenceLongitude: 13.3761736 })
        {
            logger.LogInformation("Convert home geofence from TeslaMate.");
            var homeGeofence = await teslaMateContext.Geofences.Where(g => g.Name == homeGeofenceName).FirstOrDefaultAsync();
            if (homeGeofence != null)
            {
                baseConfiguration.HomeGeofenceLatitude = Convert.ToDouble(homeGeofence.Latitude);
                baseConfiguration.HomeGeofenceLongitude = Convert.ToDouble(homeGeofence.Longitude);
                baseConfiguration.HomeGeofenceRadius = homeGeofence.Radius;
            }
        }
        await baseConfigurationService.UpdateBaseConfigurationAsync(baseConfiguration);

        var meterValueEstimationService = serviceProvider.GetRequiredService<IMeterValueEstimationService>();
        await meterValueEstimationService.FillMissingEstimatedMeterValuesInDatabase().ConfigureAwait(false);

        var genericValueService = serviceProvider.GetRequiredService<IGenericValueService>();
        await genericValueService.RecreateValues(null).ConfigureAwait(false);
    }
}
