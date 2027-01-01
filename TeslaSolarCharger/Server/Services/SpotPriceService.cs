using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using TeslaSolarCharger.Model.Contracts;
using TeslaSolarCharger.Model.Entities.TeslaSolarCharger;
using TeslaSolarCharger.Server.Dtos.Solar4CarBackend;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Enums;
using TeslaSolarCharger.Shared.Resources.Contracts;

namespace TeslaSolarCharger.Server.Services;

public class SpotPriceService : ISpotPriceService
{
    /// <summary>
    /// The first request of a region loads all prices since 2020, which can take a while.
    /// </summary>
    private static readonly TimeSpan BackendRequestTimeout = TimeSpan.FromSeconds(100);

    private readonly ILogger<SpotPriceService> _logger;
    private readonly ITeslaSolarChargerContext _teslaSolarChargerContext;
    private readonly IDateTimeProvider _dateTimeProvider;
    private readonly IConstants _constants;
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IBackendApiService _backendApiService;
    private readonly ITscConfigurationService _tscConfigurationService;

    public SpotPriceService(ILogger<SpotPriceService> logger, ITeslaSolarChargerContext teslaSolarChargerContext,
        IDateTimeProvider dateTimeProvider, IConstants constants,
        IServiceScopeFactory serviceScopeFactory, IBackendApiService backendApiService,
        ITscConfigurationService tscConfigurationService)
    {
        _logger = logger;
        _teslaSolarChargerContext = teslaSolarChargerContext;
        _dateTimeProvider = dateTimeProvider;
        _constants = constants;
        _serviceScopeFactory = serviceScopeFactory;
        _backendApiService = backendApiService;
        _tscConfigurationService = tscConfigurationService;
    }

    public async Task UpdateSpotPrices()
    {
        _logger.LogTrace("{method}()", nameof(UpdateSpotPrices));
        var deletedRows = await _teslaSolarChargerContext.SpotPrices
            .Where(s => s.SpotPriceRegion == null)
            .ExecuteDeleteAsync();
        if (deletedRows > 0)
        {
            _logger.LogInformation("Deleted {deletedRows} spot prices from database.", deletedRows);
        }

        var regions = await _teslaSolarChargerContext.ChargePrices
            .Where(c => c.AddSpotPriceToGridPrice && c.SpotPriceRegion != null)
            .Select(c => c.SpotPriceRegion)
            .ToHashSetAsync();
        var latestKnownSpotPriceTimes = await LatestKnownSpotPriceStartTime(regions).ConfigureAwait(false);
        //Token (if logged in) and installation ID let the backend identify the installation, so anonymous access can be blocked later
        var token = await _teslaSolarChargerContext.BackendTokens.SingleOrDefaultAsync().ConfigureAwait(false);
        var installationId = await _tscConfigurationService.GetInstallationId().ConfigureAwait(false);
        foreach (var latestKnownSpotPriceTime in latestKnownSpotPriceTimes)
        {
            var region = latestKnownSpotPriceTime.Key;
            try
            {
                var getPricesFrom = latestKnownSpotPriceTime.Value ?? _constants.FirstChargePriceTimeStamp;
                var getPricesTo = _dateTimeProvider.DateTimeOffSetUtcNow().AddHours(48);
                var receivedPrices = await GetBackendPrices(getPricesFrom, getPricesTo, region, installationId, token?.AccessToken).ConfigureAwait(false);
                await AddSpotPricesToDatabase(getPricesFrom.AddTicks(1), receivedPrices, region);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Could not update spot prices for region {region}", region);
            }
        }
    }

    private async Task AddSpotPricesToDatabase(DateTimeOffset earliestStartDate, List<DtoSpotPrice> backendPrices,
        SpotPriceRegion region)
    {
        var newSpotPrices = backendPrices
            .Where(p => p.ValidFrom >= earliestStartDate)
            .Select(p => new SpotPrice
            {
                StartDate = p.ValidFrom.UtcDateTime,
                Price = p.Price,
                SpotPriceRegion = region,
            })
            .ToList();

        //Create batches as otherwise old raspis might crash
        foreach (var batch in newSpotPrices.Chunk(1000))
        {
            using var scope = _serviceScopeFactory.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<ITeslaSolarChargerContext>();
            context.SpotPrices.AddRange(batch);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }
    }

    private async Task<Dictionary<SpotPriceRegion, DateTimeOffset?>> LatestKnownSpotPriceStartTime(HashSet<SpotPriceRegion?> regions)
    {
        regions.Remove(null);
        
        var result = new Dictionary<SpotPriceRegion, DateTimeOffset?>();
        foreach (var spotPriceRegion in regions)
        {
            if (spotPriceRegion == default)
            {
                continue;
            }

            var lateststartDate = await _teslaSolarChargerContext.SpotPrices
                .Where(s => s.SpotPriceRegion == spotPriceRegion)
                .OrderByDescending(s => s.StartDate)
                .Select(s => new { s.StartDate })
                .FirstOrDefaultAsync().ConfigureAwait(false);
            result[spotPriceRegion.Value] = lateststartDate == default ? null : new DateTimeOffset(lateststartDate.StartDate, TimeSpan.Zero);
        }
        return result;
    }

    internal string GenerateBackendRequestUrlPart(DateTimeOffset fromDate, DateTimeOffset toDate, SpotPriceRegion region, Guid installationId)
    {
        const string dateFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";
        var query = new Dictionary<string, string?>
        {
            ["from"] = fromDate.ToUniversalTime().ToString(dateFormat, CultureInfo.InvariantCulture),
            ["to"] = toDate.ToUniversalTime().ToString(dateFormat, CultureInfo.InvariantCulture),
            ["region"] = region.ToString(),
            ["installationId"] = installationId.ToString(),
        };

        return QueryHelpers.AddQueryString("SpotPrice/GetPrices", query);
    }

    private async Task<List<DtoSpotPrice>> GetBackendPrices(DateTimeOffset fromDate, DateTimeOffset toDate, SpotPriceRegion region,
        Guid installationId, string? accessToken)
    {
        var url = GenerateBackendRequestUrlPart(fromDate, toDate, region, installationId);
        var result = await _backendApiService.SendRequestToBackend<List<DtoSpotPrice>>(HttpMethod.Get, accessToken, url, null, BackendRequestTimeout)
            .ConfigureAwait(false);
        if (result.HasError)
        {
            throw new InvalidOperationException($"Could not get spot prices from backend: {result.ErrorMessage}");
        }
        return result.Data ?? [];
    }
}
