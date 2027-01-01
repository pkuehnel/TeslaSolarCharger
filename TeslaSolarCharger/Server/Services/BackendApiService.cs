using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Newtonsoft.Json;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using TeslaSolarCharger.Model.Contracts;
using TeslaSolarCharger.Model.Entities.TeslaSolarCharger;
using TeslaSolarCharger.Server.Contracts;
using TeslaSolarCharger.Server.Dtos;
using TeslaSolarCharger.Server.Dtos.Solar4CarBackend;
using TeslaSolarCharger.Server.Dtos.Solar4CarBackend.User;
using TeslaSolarCharger.Server.Enums.Solar4CarBackend;
using TeslaSolarCharger.Server.Resources.PossibleIssues.Contracts;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Enums;
using TeslaSolarCharger.Shared.Resources;
using TeslaSolarCharger.Shared.Resources.Contracts;

namespace TeslaSolarCharger.Server.Services;

public class BackendApiService(
    ILogger<BackendApiService> logger,
    ITscConfigurationService tscConfigurationService,
    IConfigurationWrapper configurationWrapper,
    ITeslaSolarChargerContext teslaSolarChargerContext,
    IConstants constants,
    IDateTimeProvider dateTimeProvider,
    IErrorHandlingService errorHandlingService,
    IIssueKeys issueKeys,
    IPasswordGenerationService passwordGenerationService,
    ITokenHelper tokenHelper,
    IMemoryCache memoryCache,
    ISettings settings,
    IHttpClientFactory httpClientFactory,
    IServiceScopeFactory serviceScopeFactory)
    : IBackendApiService
{
    public async Task<DtoValue<string>> GetTeslaOAuthRedeemUrlIncludingCookieAuthCode(string baseUrl)
    {
        logger.LogTrace("{method}()", nameof(GetTeslaOAuthRedeemUrlIncludingCookieAuthCode));
        var encryptionKey = await tscConfigurationService.GetConfigurationValueByKey(constants.TeslaTokenEncryptionKeyKey);
        if (string.IsNullOrEmpty(encryptionKey))
        {
            encryptionKey = passwordGenerationService.GeneratePassword(32);
            await tscConfigurationService.SetConfigurationValueByKey(constants.TeslaTokenEncryptionKeyKey, encryptionKey).ConfigureAwait(false);
        }
        var requestUri = $"Client/GenerateBackendCookieAuthCode?redeemTargetActionType={RedeemTargetActionType.TeslaFleetApiToken}";
        var teslaTargetActionPayload = new RedeemTargetActionPayloadTeslaAuthentication(encryptionKey, baseUrl);
        var token = await teslaSolarChargerContext.BackendTokens.SingleOrDefaultAsync().ConfigureAwait(false);
        if (token == default)
        {
            throw new InvalidOperationException("Can not start Tesla O Auth without backend token");
        }
        var result = await SendRequestToBackend<DtoValue<string>>(HttpMethod.Post, token.AccessToken, requestUri, teslaTargetActionPayload).ConfigureAwait(false);
        if (result.HasError)
        {
            throw new InvalidOperationException(result.ErrorMessage);
        }

        if (result.Data == default || string.IsNullOrEmpty(result.Data.Value))
        {
            throw new InvalidOperationException("Redeem code was null even though the backend returned no error");
        }
        var requestUrl = GenerateAuthUrl(result.Data.Value);
        await tscConfigurationService.SetConfigurationValueByKey(constants.FleetApiTokenMissingScopes, "false");
        await tscConfigurationService.SetConfigurationValueByKey(constants.FleetApiTokenUnauthorizedKey, "false");
        await errorHandlingService.HandleErrorResolved(issueKeys.FleetApiTokenUnauthorized, null);
        await errorHandlingService.HandleErrorResolved(issueKeys.FleetApiTokenMissingScopes, null);
        await errorHandlingService.HandleErrorResolved(issueKeys.FleetApiTokenRequestExpired, null);
        await errorHandlingService.HandleErrorResolved(issueKeys.FleetApiTokenRefreshNonSuccessStatusCode, null);
        return new(requestUrl);
    }

    public async Task<DtoValue<string>> GetSmartCarOAuthRedeemUrlIncludingCookieAuthCode(string baseUrl, string? vin)
    {
        logger.LogTrace("{method}({baseUrl}, {vin})", nameof(GetSmartCarOAuthRedeemUrlIncludingCookieAuthCode), baseUrl, vin);
        // vin == null means the user is adding a brand-new SmartCar via the wizard: there is no existing
        // car to link and the vehicle is selected in SmartCar's own panel. With a vin, this is the legacy
        // flow that connects an already-added car restricted to that single VIN.
        var requestUri = $"Client/GenerateBackendCookieAuthCode?redeemTargetActionType={RedeemTargetActionType.SmartCarToken}";
        var smartCarTargetActionPayload = new RedeemTargetActionPayloadSmartCarAuthentication(baseUrl, vin);
        var token = await teslaSolarChargerContext.BackendTokens.SingleOrDefaultAsync().ConfigureAwait(false);
        if (token == default)
        {
            throw new InvalidOperationException("Can not start SmartCar OAuth without backend token");
        }
        var result = await SendRequestToBackend<DtoValue<string>>(HttpMethod.Post, token.AccessToken, requestUri, smartCarTargetActionPayload).ConfigureAwait(false);
        if (result.HasError)
        {
            throw new InvalidOperationException(result.ErrorMessage);
        }

        if (result.Data == default || string.IsNullOrEmpty(result.Data.Value))
        {
            throw new InvalidOperationException("Redeem code was null even though the backend returned no error");
        }
        var requestUrl = GenerateAuthUrl(result.Data.Value);
        if (!string.IsNullOrEmpty(vin) && !baseUrl.Contains(constants.QueryParamVin + "="))
        {
            var carId = await teslaSolarChargerContext.Cars.Where(c => c.Vin == vin).Select(c => c.Id).SingleAsync().ConfigureAwait(false);
            using var scope = serviceScopeFactory.CreateScope();
            var configJsonService = scope.ServiceProvider.GetRequiredService<IConfigJsonService>();
            await configJsonService.ConnectCarToSmartCar(carId).ConfigureAwait(false);
        }
        return new(requestUrl);
    }

    public async Task<List<DtoSmartCarCompatibleVehicle>> GetSmartCarCompatibleVehicles()
    {
        logger.LogTrace("{method}()", nameof(GetSmartCarCompatibleVehicles));
        var token = await teslaSolarChargerContext.BackendTokens.SingleOrDefaultAsync().ConfigureAwait(false);
        if (token == default)
        {
            throw new InvalidOperationException("Can not get compatible vehicles without backend token");
        }
        var result = await SendRequestToBackend<List<DtoSmartCarCompatibleVehicle>>(HttpMethod.Get, token.AccessToken, "SmartCarRequests/GetCompatibleVehicles", null).ConfigureAwait(false);
        if (result.HasError)
        {
            throw new InvalidOperationException(result.ErrorMessage);
        }
        return result.Data ?? new List<DtoSmartCarCompatibleVehicle>();
    }

    public async Task ConnectCarToSmartCarByVin(string vin)
    {
        logger.LogTrace("{method}({vin})", nameof(ConnectCarToSmartCarByVin), vin);
        var carId = await teslaSolarChargerContext.Cars.Where(c => c.Vin == vin).Select(c => c.Id).SingleAsync().ConfigureAwait(false);
        using var scope = serviceScopeFactory.CreateScope();
        var configJsonService = scope.ServiceProvider.GetRequiredService<IConfigJsonService>();
        await configJsonService.ConnectCarToSmartCar(carId).ConfigureAwait(false);
    }

    public async Task<DtoCarLicenseInfo> GetFleetApiLicenseInfo()
    {
        logger.LogTrace("{method}()", nameof(GetFleetApiLicenseInfo));
        var token = await teslaSolarChargerContext.BackendTokens.SingleOrDefaultAsync().ConfigureAwait(false);
        if (token == default)
        {
            throw new InvalidOperationException("Can not get license info without backend token");
        }
        var result = await SendRequestToBackend<DtoCarLicenseInfo>(HttpMethod.Get, token.AccessToken, "Client/GetFleetApiLicenseInfo", null).ConfigureAwait(false);
        if (result.HasError)
        {
            throw new InvalidOperationException(result.ErrorMessage);
        }
        return result.Data ?? new DtoCarLicenseInfo();
    }

    public async Task GetToken(DtoBackendLogin login)
    {
        logger.LogTrace("{method}()", nameof(GetToken));

        if (string.IsNullOrEmpty(login.EMail))
        {
            throw new InvalidOperationException("Username is empty");
        }
        if (string.IsNullOrEmpty(login.Password))
        {
            throw new InvalidOperationException("Password is empty");
        }
        var token = await teslaSolarChargerContext.BackendTokens.SingleOrDefaultAsync();
        if (token != default)
        {
            teslaSolarChargerContext.BackendTokens.Remove(token);
            await teslaSolarChargerContext.SaveChangesAsync().ConfigureAwait(false);
        }
        var installationId = await tscConfigurationService.GetInstallationId().ConfigureAwait(false);
        var dtoLogin = new DtoLogin(login.EMail, login.Password, installationId.ToString());
        var result = await SendRequestToBackend<DtoAccessToken>(HttpMethod.Post, null, "User/Login", dtoLogin);
        if (result.HasError)
        {
            throw new InvalidOperationException(result.ErrorMessage);
        }
        var newToken = result.Data;
        if(newToken == default)
        {
            throw new InvalidOperationException("Could not parse token");
        }
        token = new(newToken.AccessToken, newToken.RefreshToken)
        {
            ExpiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(newToken.ExpiresAt),
        };
        teslaSolarChargerContext.BackendTokens.Add(token);
        await teslaSolarChargerContext.SaveChangesAsync().ConfigureAwait(false);
        await errorHandlingService.HandleErrorResolved(issueKeys.BackendTokenNotRefreshable, null);
        await errorHandlingService.HandleErrorResolved(issueKeys.NoBackendApiToken, null);
        await errorHandlingService.HandleErrorResolved(issueKeys.BaseAppNotLicensed, null);
        await errorHandlingService.HandleErrorResolved(issueKeys.FleetApiNotLicensed, null);
        memoryCache.Remove(constants.BackendTokenStateKey);
        memoryCache.Remove(constants.FleetApiTokenStateKey);
        memoryCache.Remove(constants.IsBaseAppLicensedKey);
        foreach (var settingsCar in settings.Cars)
        {
            memoryCache.Remove(constants.IsFleetApiLicensedKey+settingsCar.Vin);
        }
        
    }

    public async Task RefreshBackendTokenIfNeeded()
    {
        logger.LogTrace("{method}(token)", nameof(RefreshBackendTokenIfNeeded));
        var tokenExpriationDate = await tokenHelper.GetBackendTokenExpirationDate();
        if(tokenExpriationDate == default)
        {
            logger.LogError("Could not refresh backend token. No token found.");
            return;
        }
        var currentDate = dateTimeProvider.DateTimeOffSetUtcNow();
        if(tokenExpriationDate > currentDate.AddMinutes(1))
        {
            logger.LogTrace("Token is still valid");
            return;
        }
        //As expiration date is not null a token must exist.
        logger.LogTrace("Backend token not valid anymore, refreshing...");
        var token = await teslaSolarChargerContext.BackendTokens.SingleAsync();
        var dtoRefreshToken = new DtoTokenRefreshModel(token.AccessToken, token.RefreshToken);
        var result = await SendRequestToBackend<DtoAccessToken>(HttpMethod.Post, null, "User/RefreshToken", dtoRefreshToken);
        if (result.HasError)
        {
            await errorHandlingService.HandleError(nameof(BackendApiService), nameof(RefreshBackendTokenIfNeeded),
                "Could not refresh backend token", result.ErrorMessage ?? string.Empty, issueKeys.BackendTokenNotRefreshable, null, null);
            logger.LogError("Could not refresh backend token. {errorMessage}", result.ErrorMessage);
            memoryCache.Remove(constants.BackendTokenStateKey);
            logger.LogError("Could not refresh backend token. Error Message: {errorMessage}", result.ErrorMessage);
            return;
        }
        await errorHandlingService.HandleErrorResolved(issueKeys.BackendTokenNotRefreshable, null);
        await errorHandlingService.HandleErrorResolved(issueKeys.NoBackendApiToken, null);
        var newToken = result.Data ?? throw new InvalidDataException("Could not parse new token");
        token.AccessToken = newToken.AccessToken;
        token.RefreshToken = newToken.RefreshToken;
        token.ExpiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(newToken.ExpiresAt);
        await teslaSolarChargerContext.SaveChangesAsync().ConfigureAwait(false);
        logger.LogInformation("Backend token refreshed.");
        memoryCache.Remove(constants.BackendTokenStateKey);
    }

    internal string GenerateAuthUrl(string redeemCode)
    {
        logger.LogTrace("{method}({redeemCode})", nameof(GenerateAuthUrl), redeemCode);
        var requestUrlPart = $"AuthRedeem/Redeem?code={Uri.EscapeDataString(redeemCode)}";
        var url = GenerateBackendFullRequestUrl(requestUrlPart);
        return url;
    }

    public async Task<DtoVersionRecommendation> PostInstallationInformation(string reason)
    {
        try
        {
            var tokenState = await tokenHelper.GetBackendTokenState(true);
            var installationId = await tscConfigurationService.GetInstallationId().ConfigureAwait(false);
            var currentVersion = await GetCurrentVersion().ConfigureAwait(false);
            if (tokenState == TokenState.UpToDate)
            {
                var token = await teslaSolarChargerContext.BackendTokens.SingleAsync();
                var result = await SendRequestToBackend<DtoVersionRecommendation>(HttpMethod.Post, token.AccessToken,
                    $"Client/NotifyInstallation?version={Uri.EscapeDataString(currentVersion ?? string.Empty)}&infoReason={Uri.EscapeDataString(reason)}",
                    null);
                if (!result.HasError)
                {
                    logger.LogInformation("Sent installation information to Backend");
                    return result.Data ?? throw new InvalidOperationException("Could not deserialize Version recommendation");
                }

                logger.LogWarning("Error while sending installation information to backend. {errorMessage}", result.ErrorMessage);
                throw new InvalidOperationException(result.ErrorMessage);
            }
            var noTokenResult = await SendRequestToBackend<DtoVersionRecommendation>(HttpMethod.Post, null,
                $"Client/NotifyInstallationAnonymous?version={Uri.EscapeDataString(currentVersion ?? string.Empty)}&infoReason={Uri.EscapeDataString(reason)}&installationId={Uri.EscapeDataString(installationId.ToString())}",
                null);
            if (!noTokenResult.HasError)
            {
                logger.LogInformation("Sent installation information to Backend");
                return noTokenResult.Data ?? throw new InvalidOperationException("Could not deserialize Version recommendation");
            }
            logger.LogWarning("Error while sending installation information to backend. {errorMessage}", noTokenResult.ErrorMessage);
            throw new InvalidOperationException(noTokenResult.ErrorMessage);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Could not post installation information");
            throw;
        }
    }

    public Task<string?> GetCurrentVersion()
    {
        logger.LogTrace("{method}()", nameof(GetCurrentVersion));
        var assembly = Assembly.GetExecutingAssembly();
        var fileVersionInfo = FileVersionInfo.GetVersionInfo(assembly.Location);
        return Task.FromResult(fileVersionInfo.ProductVersion);
    }

    public async Task GetNewBackendNotifications()
    {
        logger.LogTrace("{method}()", nameof(GetNewBackendNotifications));
        var lastKnownNotificationId = await teslaSolarChargerContext.BackendNotifications
            .OrderByDescending(n => n.BackendIssueId)
            .Select(n => n.BackendIssueId)
            .FirstOrDefaultAsync().ConfigureAwait(false);
        //for notifications allow anonymous access but may be helpful to know the user, so add the token if available
        var token = await teslaSolarChargerContext.BackendTokens.SingleOrDefaultAsync();
        var result = await SendRequestToBackend<List<DtoBackendNotification>>(HttpMethod.Get, token?.AccessToken,
            $"Client/GetBackendNotifications?lastKnownNotificationId={lastKnownNotificationId}", null);
        if (result.HasError)
        {
            logger.LogError("Could not load new Backend Information. {errorMessage}", result.ErrorMessage);
        }
        var notifications = result.Data ?? throw new InvalidDataException("Could not parse notifications");
        foreach (var dtoBackendNotification in notifications)
        {
            teslaSolarChargerContext.BackendNotifications.Add(new BackendNotification
            {
                BackendIssueId = dtoBackendNotification.Id,
                Type = dtoBackendNotification.Type,
                Headline = dtoBackendNotification.Headline,
                DetailText = dtoBackendNotification.DetailText,
                ValidFromDate = dtoBackendNotification.ValidFromDate,
                ValidToDate = dtoBackendNotification.ValidToDate,
                ValidFromVersion = dtoBackendNotification.ValidFromVersion,
                ValidToVersion = dtoBackendNotification.ValidToVersion,
            });
        }
        await teslaSolarChargerContext.SaveChangesAsync().ConfigureAwait(false);
    }

    public async Task<Result<bool?>> IsBaseAppLicensed(bool useCache)
    {
        logger.LogTrace("{method}({useCache})", nameof(IsBaseAppLicensed), useCache);

        if (useCache && memoryCache.TryGetValue(constants.IsBaseAppLicensedKey, out bool cachedIsLicense))
        {
            logger.LogTrace("Returning is base app licensed from cache: {isLicensed}", cachedIsLicense);
            return new(cachedIsLicense, null, null);
        }

        var token = await teslaSolarChargerContext.BackendTokens.SingleOrDefaultAsync().ConfigureAwait(false);
        if (token == default)
        {
            logger.LogError("No backend token found. Cannot check if base app is licensed.");
            return new(null, "Login to Solar4car.com via Cloud connection is required.", null);
        }
        var isLicensed = await SendRequestToBackend<DtoValue<bool>>(HttpMethod.Get, token.AccessToken, "Client/IsBaseAppLicensed", null);
        if (isLicensed.HasError)
        {
            logger.LogError("Could not check if base app is licensed. {errorMessage}", isLicensed.ErrorMessage);
            return new(null, isLicensed.ErrorMessage, null);
        }
        var isBaseAppLicensed = isLicensed.Data?.Value ?? false;
        memoryCache.Set(constants.IsBaseAppLicensedKey, isBaseAppLicensed, GetLicenseCacheEntryOptions());
        return new(isBaseAppLicensed, null, null);
    }

    public async Task<bool> IsFleetApiLicensed(string vin, bool useCache)
    {
        logger.LogTrace("{method}({vin}, {useCache})", nameof(IsFleetApiLicensed), vin, useCache);
        var memoryCacheKey = $"{constants.IsFleetApiLicensedKey}{vin}";

        if (useCache && memoryCache.TryGetValue(memoryCacheKey, out bool cachedIsLicense))
        {
            logger.LogTrace("Returning is base app licensed from cache: {isLicensed}", cachedIsLicense);
            return cachedIsLicense;
        }

        var token = await teslaSolarChargerContext.BackendTokens.SingleAsync();
        var isLicensed = await SendRequestToBackend<DtoValue<bool>>(HttpMethod.Get, token.AccessToken, $"Client/IsFleetApiLicensed?vin={vin}", null);
        if (isLicensed.HasError)
        {
            logger.LogError("Could not check if fleet api is licensed for car {vin}. {errorMessage}", vin, isLicensed.ErrorMessage);
            return false;
        }
        var isFleetApiLicensed = isLicensed.Data?.Value ?? false;
        memoryCache.Set(memoryCacheKey, isFleetApiLicensed, GetLicenseCacheEntryOptions());

        return isFleetApiLicensed;
    }

    /// <summary>
    /// Send a request to the backend API
    /// </summary>
    /// <typeparam name="T"></typeparam>
    /// <param name="httpMethod">HTTP Method to use</param>
    /// <param name="accessToken">Backend API Token</param>
    /// <param name="requestUrlPart">Request URL, e.g. User/Login</param>
    /// <param name="content">Body to send to backend</param>
    /// <returns></returns>
    public Task<Result<T>> SendRequestToBackend<T>(HttpMethod httpMethod, string? accessToken, string requestUrlPart, object? content) =>
        SendRequestToBackend<T>(httpMethod, accessToken, requestUrlPart, content, null);

    public Task<Result<T>> SendRequestToBackend<T>(HttpMethod httpMethod, string? accessToken, string requestUrlPart, object? content, TimeSpan timeout) =>
        SendRequestToBackend<T>(httpMethod, accessToken, requestUrlPart, content, (TimeSpan?)timeout);

    public async Task<Result<DtoFleetApiCommandBudget>> GetFleetApiCommandBudget(string vin)
    {
        logger.LogTrace("{method}({vin})", nameof(GetFleetApiCommandBudget), vin);
        var token = await teslaSolarChargerContext.BackendTokens.SingleOrDefaultAsync().ConfigureAwait(false);
        if (token == default)
        {
            return new(null, "No backend token found.", null);
        }
        return await SendRequestToBackend<DtoFleetApiCommandBudget>(HttpMethod.Get, token.AccessToken,
            $"FleetApiRequests/CommandBudget?vin={Uri.EscapeDataString(vin)}", null).ConfigureAwait(false);
    }

    /// <param name="timeout">Null uses the default timeout of backend requests.</param>
    private async Task<Result<T>> SendRequestToBackend<T>(HttpMethod httpMethod, string? accessToken, string requestUrlPart, object? content, TimeSpan? timeout)
    {
        logger.LogTrace("{method}({httpMethod}, {accessToken}, {requestUrlPart}, {content}, {@serializedContent}, {timeout})", nameof(SendRequestToBackend), httpMethod, accessToken, requestUrlPart, content, content, timeout);
        var request = new HttpRequestMessage();
        var fallbackCulture = "en-US";
        var uiCultureName = CultureInfo.CurrentUICulture.Name;
        logger.LogTrace("UI culture: {uiCultureName}", uiCultureName);
        var cultureName = string.IsNullOrEmpty(uiCultureName) ? fallbackCulture : uiCultureName;
        request.Headers.AcceptLanguage.Add(new System.Net.Http.Headers.StringWithQualityHeaderValue(cultureName));
        if (cultureName != fallbackCulture)
        {
            request.Headers.AcceptLanguage.Add(new System.Net.Http.Headers.StringWithQualityHeaderValue(fallbackCulture, 0.9));
        }
        var finalUrl = GenerateBackendFullRequestUrl(requestUrlPart);
        request.RequestUri = new Uri(finalUrl);
        if (accessToken != default)
        {
            request.Headers.Authorization = new("Bearer", accessToken);
        }
        try
        {
            var httpClient = httpClientFactory.CreateClient(timeout == default
                ? StaticConstants.HttpClientNameShortTimeout
                : StaticConstants.HttpClientNameDefaultTimeout);
            using var cancellationTokenSource = new CancellationTokenSource(timeout ?? Timeout.InfiniteTimeSpan);
            if (httpMethod == HttpMethod.Get)
            {
                request.Method = HttpMethod.Get;
            }
            else if (httpMethod == HttpMethod.Post)
            {
                request.Method = HttpMethod.Post;
                if (content != default)
                {
                    var serializedContent = JsonConvert.SerializeObject(content);
                    var jsonContent = new StringContent(
                        serializedContent,
                        System.Text.Encoding.UTF8,
                        "application/json");
                    logger.LogTrace("Sending content: {serializedContent}", serializedContent);
                    request.Content = jsonContent;
                }
            }
            else if (httpMethod == HttpMethod.Delete)
            {
                request.Method = HttpMethod.Delete;
            }
            else
            {
                return new Dtos.Result<T>(
                    default,
                    $"Unsupported HTTP method: {httpMethod}",
                    null
                );
            }
            var response = await httpClient.SendAsync(request, cancellationTokenSource.Token).ConfigureAwait(false);
            var responseContentString = await response.Content.ReadAsStringAsync(cancellationTokenSource.Token).ConfigureAwait(false);
            logger.LogTrace("Response: {responseContent}", ShortenForLog(responseContentString));
            if (response.IsSuccessStatusCode)
            {
                if (typeof(T) != typeof(object))
                {
                    var deserializedObject = JsonConvert.DeserializeObject<T>(responseContentString);

                    if (deserializedObject == null)
                    {
                        return new Dtos.Result<T>(
                            default,
                            $"{finalUrl}: Could not deserialize response to {typeof(T).Name}.",
                            null
                        );
                    }

                    return new Dtos.Result<T>(deserializedObject, null, null);
                }
                else
                {
                    // If T=object, we don't do any deserialization
                    return new Dtos.Result<T>(
                        default,
                        null,
                        null
                    );
                }
            }
            else
            {
                var problemDetails = await response.Content.ReadFromJsonAsync<ProblemDetails>();
                var message = !string.IsNullOrEmpty(problemDetails?.Detail)
                    ? problemDetails.Detail
                    : "An error occurred while retrieving data from the backend server.";

                return new Dtos.Result<T>(default, message, problemDetails);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error while sending request to backend");
            return new Dtos.Result<T>(
                default,
                $"{finalUrl}: Unexpected error: {ex.Message}", null
            );
        }

    }

    /// <summary>
    /// Large responses (e.g. all spot prices since 2020) would otherwise stay in the in-memory log.
    /// </summary>
    internal static string ShortenForLog(string content)
    {
        const int maxLength = 1000;
        return content.Length <= maxLength ? content : $"{content[..maxLength]}... ({content.Length} characters)";
    }

    private string GenerateBackendFullRequestUrl(string requestUrlPart)
    {
        return configurationWrapper.BackendApiBaseUrl() + requestUrlPart;
    }


    private MemoryCacheEntryOptions GetLicenseCacheEntryOptions()
    {
        logger.LogTrace("{method}()", nameof(GetLicenseCacheEntryOptions));
        var validFor = TimeSpan.FromHours(6);
        return new()
        {
            AbsoluteExpirationRelativeToNow = validFor,
        };
    }
}
