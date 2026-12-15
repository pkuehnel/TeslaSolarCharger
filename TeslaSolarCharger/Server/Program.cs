using FluentValidation;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using MudBlazor.Services;
using PkSoftwareService.Custom.Backend;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using SharpGrip.FluentValidation.AutoValidation.Mvc.Extensions;
using System.Reflection;
using TeslaSolarCharger.Client.Contracts;
using TeslaSolarCharger.Server;
using TeslaSolarCharger.Server.Components;
using TeslaSolarCharger.Server.Middlewares;
using TeslaSolarCharger.Server.ServerValidators;
using TeslaSolarCharger.Server.Services;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Server.Services.Https;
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

var fileLevelSwitch = new LoggingLevelSwitch(FileLogLevelService.DefaultFileLogLevel);
builder.Services.AddKeyedSingleton(StaticConstants.FileLogDependencyInjectionKey, fileLevelSwitch);
builder.Services.AddLocalization();

var app = builder.Build();

var configurationWrapper = app.Services.GetRequiredService<IConfigurationWrapper>();
//Before the logger is created, so the startup is logged with the kept level as well
var restoredFileLogLevel = await FileLogLevelService.ApplyPersistedFileLogLevel(configurationWrapper, fileLevelSwitch).ConfigureAwait(false);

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
_ = app.Services.GetRequiredService<IStartupService>().RunUntilSuccessful();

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
