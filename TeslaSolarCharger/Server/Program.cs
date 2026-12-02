using FluentValidation;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.EntityFrameworkCore;
using MudBlazor.Services;
using PkSoftwareService.Custom.Backend;
using Serilog;
using Serilog.Context;
using Serilog.Core;
using Serilog.Events;
using SharpGrip.FluentValidation.AutoValidation.Mvc.Extensions;
using System.Diagnostics;
using System.Reflection;
using TeslaSolarCharger.Client.Contracts;
using TeslaSolarCharger.Model.Contracts;
using TeslaSolarCharger.Server;
using TeslaSolarCharger.Server.Components;
using TeslaSolarCharger.Server.Contracts;
using TeslaSolarCharger.Server.Middlewares;
using TeslaSolarCharger.Server.Resources.PossibleIssues.Contracts;
using TeslaSolarCharger.Server.Scheduling;
using TeslaSolarCharger.Server.ServerValidators;
using TeslaSolarCharger.Server.Services;
using TeslaSolarCharger.Server.Services.ApiServices.Contracts;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Server.Services.Https;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Contracts;
using TeslaSolarCharger.Server.SignalR.Hubs;
using TeslaSolarCharger.Shared;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.BaseConfiguration;
using TeslaSolarCharger.Shared.Dtos.ChargingCost;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Resources;

var builder = WebApplication.CreateBuilder(args);

//To get valus from configuration before dependency injection is set up
var configurationManager = builder.Configuration;
// Add services to the container.

builder.Services.AddControllersWithViews();
builder.Services.AddControllers(options => options.Filters.Add<ApiExceptionFilterAttribute>())
    .AddNewtonsoftJson();
builder.Services.AddRazorComponents()
    .AddInteractiveWebAssemblyComponents();
builder.Services.AddSignalR();

// Learn more about configuring Swagger/OpenAPI at https://aka.ms/aspnetcore/swashbuckle
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
    var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
    c.IncludeXmlComments(xmlPath);
});

builder.Services.AddMyDependencies();
builder.Services.AddSharedDependencies();
builder.Services.AddMudServices();
builder.Services.AddScoped<IIsStartupCompleteChecker, IsStartupCompleteChecker>();

builder.Services.AddFluentValidationAutoValidation();
builder.Services.AddValidatorsFromAssemblyContaining<CarBasicConfigurationValidator>();
//Registered one by one rather than by scanning the shared assembly: that assembly also holds the base class of the
//server's own car validator, and registering it would let the weaker base rules win over the server's.
builder.Services.AddScoped<IValidator<DtoBaseConfiguration>, BaseConfigurationValidator>();
builder.Services.AddScoped<IValidator<DtoChargePrice>, DtoChargePriceValidator>();

var maxFileSize = (long)1024 * 1024 * 1024 * 50; // 50GB
builder.Services.Configure<KestrelServerOptions>(options =>
{
    options.Limits.MaxRequestBodySize = maxFileSize;
});

//Safari/WebKit 27 runs JavaScript and WebAssembly without JIT on plain HTTP sites, which makes the app about ten times
//slower (#2866), so TSC also listens for HTTPS with its own certificates. Without ASPNETCORE_URLS it uses port 7190.
var httpsUrlDecision = HttpsUrlConfigurator.Decide(configurationManager["urls"], configurationManager.GetValue<int>("HttpsPort"),
    HttpsUrlConfigurator.IsTcpPortAvailable);
builder.WebHost.UseUrls(httpsUrlDecision.Urls);
builder.WebHost.ConfigureKestrel(options => options.UseTscHttpsCertificates());

builder.Services.Configure<FormOptions>(options =>
{
    options.ValueLengthLimit = int.MaxValue;
    options.MultipartBodyLengthLimit = maxFileSize;
    options.MultipartHeadersLengthLimit = int.MaxValue;
});

builder.Host.UseSerilog();
const string outputTemplate = "[{Timestamp:dd-MMM-yyyy HH:mm:ss.fff} {Level:u3} {SourceContext}] {Message:lj}{NewLine}{Exception}";
var inMemorySink = new InMemorySink(outputTemplate, capacity: configurationManager.GetValue<int>("InMemoryLogDefaultCapacity"));

builder.Services.AddSingleton<IInMemorySink>(inMemorySink);

var inMemoryLevelSwitch = new LoggingLevelSwitch(LogEventLevel.Verbose);
builder.Services.AddKeyedSingleton(StaticConstants.InMemoryLogDependencyInjectionKey, inMemoryLevelSwitch);

var fileLevelSwitch = new LoggingLevelSwitch(LogEventLevel.Fatal);
builder.Services.AddKeyedSingleton(StaticConstants.FileLogDependencyInjectionKey, fileLevelSwitch);
builder.Services.AddLocalization();

var app = builder.Build();

var configurationWrapper = app.Services.GetRequiredService<IConfigurationWrapper>();
var restoredFileLogLevel = await RestorePersistedFileLogLevel(configurationWrapper, fileLevelSwitch).ConfigureAwait(false);

Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Verbose()// overall minimum
    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
    .MinimumLevel.Override("System", LogEventLevel.Error)
    .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Warning)
    .MinimumLevel.Override("TeslaSolarCharger.Shared.Wrappers.ConfigurationWrapper", LogEventLevel.Information)
    .MinimumLevel.Override("TeslaSolarCharger.Model.EntityFramework.DbConnectionStringHelper", LogEventLevel.Information)
    .WriteTo.Console(outputTemplate: outputTemplate, restrictedToMinimumLevel: LogEventLevel.Information)
    // Send events to the in–memory sink using a sub–logger and the dynamic level switch.
    .WriteTo.Logger(lc => lc
        .MinimumLevel.ControlledBy(inMemoryLevelSwitch)
        .WriteTo.Sink(inMemorySink))
        .WriteTo.Logger(lc => lc
            .MinimumLevel.ControlledBy(fileLevelSwitch)
            .WriteTo.File(
                path: Path.Combine(configurationWrapper.LogFilesDirectory(), "teslasolarcharger-.log"),
                rollingInterval: RollingInterval.Hour,
                retainedFileTimeLimit: TimeSpan.FromDays(2),
                outputTemplate: outputTemplate))
    .CreateLogger();


var logger = app.Services.GetRequiredService<ILogger<Program>>();
logger.LogTrace("Logger created.");
if (restoredFileLogLevel != null)
{
    logger.LogInformation("Restored persisted file log level {fileLogLevel}", restoredFileLogLevel);
}
HttpsUrlConfigurator.LogDecision(logger, httpsUrlDecision);
_ = DoStartupStuff(app, logger, configurationWrapper);

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    app.UseExceptionHandler("/Error");
}

if (configurationWrapper.AllowCors())
{
    app.UseCors(x => x
        .AllowAnyMethod()
        .AllowAnyHeader()
        .SetIsOriginAllowed(_ => true) // allow any origin
        .AllowCredentials()); // allow credentials
}

app.UseAntiforgery();

app.UseMiddleware<StartupCheckMiddleware>();

app.MapStaticAssets();

var supportedCultures = new[] { "en", "de" };
var localizationOptions = new RequestLocalizationOptions()
    .SetDefaultCulture(supportedCultures[0])
    .AddSupportedCultures(supportedCultures)      // cultures for data (numbers/dates)
    .AddSupportedUICultures(supportedCultures);   // cultures for UI strings
localizationOptions.FallBackToParentCultures = true;
localizationOptions.FallBackToParentUICultures = true;
app.UseRequestLocalization(localizationOptions);

app.MapRazorComponents<App>()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(TeslaSolarCharger.Client._Imports).Assembly);

app.UseMiddleware<ErrorHandlingMiddleware>();

app.UseSwagger();
app.UseSwaggerUI();

app.UseWhen(
    ctx => ctx.Request.Path.StartsWithSegments("/api/ocpp"),
    branch => branch.Use(async (ctx, next) =>
    {
        var state = ctx.RequestServices.GetRequiredService<ISettings>();
        if (!state.IsStartupCompleted)
        {
            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await ctx.Response.WriteAsync("OCPP endpoint not ready");
            return;
        }
        await next();
    })
);

app.UseWebSockets();
app.MapControllers();
app.MapHub<AppStateHub>("/appStateHub");

app.Run();

//Runs before the logger is created so the startup is logged with the kept level. Reads only an existing file: the
//config directory and a first base configuration are created later in DoStartupStuff, after a pending restore.
async Task<LogEventLevel?> RestorePersistedFileLogLevel(IConfigurationWrapper wrapper, LoggingLevelSwitch levelSwitch)
{
    try
    {
        if (!File.Exists(wrapper.BaseConfigFileFullName()))
        {
            return null;
        }
        var level = FileLogLevelService.GetFileLogLevelToRestore(await wrapper.GetBaseConfigurationAsync().ConfigureAwait(false));
        if (level != null)
        {
            levelSwitch.MinimumLevel = level.Value;
        }
        return level;
    }
    catch (Exception ex)
    {
        //No logger exists yet, and a broken base configuration is reported by the regular startup.
        Console.WriteLine($"Could not restore the persisted file log level: {ex.Message}");
        return null;
    }
}

async Task DoStartupStuff(WebApplication webApplication, ILogger<Program> logger1, IConfigurationWrapper configurationWrapper1)
{
    using var startupScope = webApplication.Services.CreateScope();
    var settings = startupScope.ServiceProvider.GetRequiredService<ISettings>();
    try
    {
        logger1.LogInformation("Starting application startup tasks...");
        if (!Debugger.IsAttached)//Do not wait on debugging to improve startup time, while debugging UI behaviour is not important
        {
            await Task.Delay(10000).ConfigureAwait(false); // Wait 10seconds to allow kestrel to start properly
        }
        //Do nothing before these lines as database is restored or created here.
        var stratupScopedConfigurationWrapper = startupScope.ServiceProvider.GetRequiredService<IConfigurationWrapper>();
        var configFileDirectory = stratupScopedConfigurationWrapper.ConfigFileDirectory();
        if (!Directory.Exists(configFileDirectory))
        {
            Directory.CreateDirectory(configFileDirectory);
        }
        var baseConfigurationService = startupScope.ServiceProvider.GetRequiredService<IBaseConfigurationService>();
        baseConfigurationService.ProcessPendingRestore();
        var teslaSolarChargerContext = startupScope.ServiceProvider.GetRequiredService<ITeslaSolarChargerContext>();
        // Before migration, temporarily enable detailed EF Core logging
        var migrationLogger = new LoggerConfiguration()
            .MinimumLevel.Verbose()
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Debug) // More detailed EF logs
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Information) // SQL commands
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Infrastructure", LogEventLevel.Debug) // Infrastructure logs
            .WriteTo.Sink(inMemorySink)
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

        var errorHandlingService = startupScope.ServiceProvider.GetRequiredService<IErrorHandlingService>();
        await errorHandlingService.RemoveInvalidLoggedErrorsAsync().ConfigureAwait(false);


        var teslaFleetApiService = startupScope.ServiceProvider.GetRequiredService<ITeslaFleetApiService>();
        await teslaFleetApiService.RefreshFleetApiRequestsAreAllowed();

        var shouldRetry = false;
        var baseConfiguration = await configurationWrapper.GetBaseConfigurationAsync();

        var teslaMateContextWrapper = startupScope.ServiceProvider.GetRequiredService<ITeslaMateDbContextWrapper>();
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
                logger1.LogError(ex, "TeslaMate Database not ready yet. Waiting for 20 seconds.");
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
                    logger1.LogError(ex, "TeslaMate is not available. Use TSC without TeslaMate integration");
                    baseConfiguration.UseTeslaMateAsDataSource = false;
                    baseConfiguration.UseTeslaMateIntegration = false;
                    await baseConfigurationService.UpdateBaseConfigurationAsync(baseConfiguration);
                }
            }
        }

        var tscConfigurationService = startupScope.ServiceProvider.GetRequiredService<ITscConfigurationService>();
        var installationId = await tscConfigurationService.GetInstallationId().ConfigureAwait(false);
        var backendApiService = startupScope.ServiceProvider.GetRequiredService<IBackendApiService>();
        var version = await backendApiService.GetCurrentVersion().ConfigureAwait(false);
        if (version != default && version.Contains('-'))
        {
            settings.IsPreRelease = true;
        }
        LogContext.PushProperty("InstallationId", installationId);
        LogContext.PushProperty("Version", version);

        await backendApiService.PostInstallationInformation("Startup").ConfigureAwait(false);

        var coreService = startupScope.ServiceProvider.GetRequiredService<ICoreService>();
        await coreService.BackupDatabaseIfNeeded().ConfigureAwait(false);

        var life = startupScope.ServiceProvider.GetRequiredService<IHostApplicationLifetime>();
        life.ApplicationStopped.Register(() =>
        {
            coreService.KillAllServices().GetAwaiter().GetResult();
        });

        var chargingCostService = startupScope.ServiceProvider.GetRequiredService<IChargingCostService>();
        await chargingCostService.DeleteDuplicatedHandleCharges().ConfigureAwait(false);



        await configurationWrapper1.TryAutoFillUrls().ConfigureAwait(false);

        var telegramService = startupScope.ServiceProvider.GetRequiredService<ITelegramService>();
        await telegramService.SendMessage("Error messages via Telegram enabled. Note: Error and error resolved messages are only sent every five minutes.").ConfigureAwait(false);

        var configJsonService = startupScope.ServiceProvider.GetRequiredService<IConfigJsonService>();
        await configJsonService.ConvertOldCarsToNewCar().ConfigureAwait(false);
        await configJsonService.SetCorrectHomeDetectionVia().ConfigureAwait(false);
        await configJsonService.AddBleBaseUrlToAllCars().ConfigureAwait(false);
        //This needs to be done after converting old cars to new cars as IDs might change
        await chargingCostService.ConvertToNewChargingProcessStructure().ConfigureAwait(false);
        await chargingCostService.FixConvertedChargingDetailSolarPower().ConfigureAwait(false);
        await chargingCostService.AddFirstChargePrice().ConfigureAwait(false);
        await chargingCostService.UpdateChargingProcessesAfterChargingDetailsFix().ConfigureAwait(false);
        await chargingCostService.ConvertChargePricesToSpotPriceRegion().ConfigureAwait(false);

        var spotPriceService = startupScope.ServiceProvider.GetRequiredService<ISpotPriceService>();
        try
        {
            await spotPriceService.UpdateSpotPrices().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger1.LogError(ex, "Error updating spot prices during startup");
        }

        var tscOnlyChargingCostService = startupScope.ServiceProvider.GetRequiredService<ITscOnlyChargingCostService>();
        await tscOnlyChargingCostService.AddNonZeroMeterValuesCarsAndChargingStationsToSettings().ConfigureAwait(false);


        var meterValueImportService = startupScope.ServiceProvider.GetRequiredService<IMeterValueImportService>();
        await meterValueImportService.ImportMeterValuesFromChargingDetailsAsync().ConfigureAwait(false);

        await backendApiService.RefreshBackendTokenIfNeeded().ConfigureAwait(false);
        var fleetApiService = startupScope.ServiceProvider.GetRequiredService<ITeslaFleetApiService>();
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
        var usableEnergyLearningService = startupScope.ServiceProvider.GetRequiredService<IUsableEnergyLearningService>();
        try
        {
            await usableEnergyLearningService.UpdateLearnedValuesAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger1.LogError(ex, "Error loading learned usable energies during startup");
        }


        var pvValueService = startupScope.ServiceProvider.GetRequiredService<IPvValueService>();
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

        var meterValueEstimationService = startupScope.ServiceProvider.GetRequiredService<IMeterValueEstimationService>();
        await meterValueEstimationService.FillMissingEstimatedMeterValuesInDatabase().ConfigureAwait(false);

        var genericValueService = startupScope.ServiceProvider.GetRequiredService<IGenericValueService>();
        await genericValueService.RecreateValues(null).ConfigureAwait(false);

        var jobManager = startupScope.ServiceProvider.GetRequiredService<JobManager>();
        //if (!Debugger.IsAttached)
        {
            await jobManager.StartJobs().ConfigureAwait(false);
        }

        var issueKeys = startupScope.ServiceProvider.GetRequiredService<IIssueKeys>();
        await errorHandlingService.HandleErrorResolved(issueKeys.CrashedOnStartup, null)
            .ConfigureAwait(false);
    }
    catch (Exception ex)
    {
        logger1.LogCritical(ex, "Crashed on startup");
        settings.CrashedOnStartup = true;
        settings.StartupCrashMessage = ex.Message;
        var errorHandlingService = startupScope.ServiceProvider.GetRequiredService<IErrorHandlingService>();
        var issueKeys = startupScope.ServiceProvider.GetRequiredService<IIssueKeys>();
        await errorHandlingService.HandleError(nameof(Program), "Startup", "Solar4Car crashed on startup",
                $"Exception Message: {ex.Message}", issueKeys.CrashedOnStartup, null, ex.StackTrace)
            .ConfigureAwait(false);
    }
    finally
    {
        settings.IsStartupCompleted = true;
        var dateTimeProvider = startupScope.ServiceProvider.GetRequiredService<IDateTimeProvider>();
        settings.StartupTime = dateTimeProvider.DateTimeOffSetUtcNow();
    }
}
