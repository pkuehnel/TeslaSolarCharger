using Microsoft.AspNetCore.Mvc;
using TeslaSolarCharger.Server.Contracts;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos;
using TeslaSolarCharger.Shared.Dtos.BaseConfiguration;
using TeslaSolarCharger.SharedBackend.Abstracts;

namespace TeslaSolarCharger.Server.Controllers
{
    public class BaseConfigurationController(
        IBaseConfigurationService service,
        IConfigurationWrapper configurationWrapper,
        IOcppChargingStationConfigurationService ocppChargingStationConfigurationService)
        : ApiBaseController
    {
        [HttpGet]
        public async Task<DtoBaseConfiguration> GetBaseConfiguration()
        {
            var baseConfiguration = await configurationWrapper.GetBaseConfigurationAsync().ConfigureAwait(false);
            //Lets the validation explain which charging station requires a longer time between power changes.
            baseConfiguration.SlowestChargingStation = await ocppChargingStationConfigurationService.GetSlowestChargingStation().ConfigureAwait(false);
            return baseConfiguration;
        }

        [HttpGet]
        public DtoDynamicMinSocSettings GetDynamicMinSocSettings()
        {
            var result = service.GetDynamicMinSocSettings();
            return result;
        }

        [HttpGet]
        public DtoValue<bool> AllowPowerBufferChangeOnHome() => new(configurationWrapper.AllowPowerBufferChangeOnHome());

        [HttpGet]
        public DtoValue<bool> IsPredictSolarPowerGenerationEnabled() => new(configurationWrapper.IsPredictSolarPowerGenerationEnabled());

        [HttpGet]
        public DtoValue<bool> ShowEnergyDataOnHome() => new(configurationWrapper.ShowEnergyDataOnHome());

        [HttpGet]
        public DtoValue<bool> GetVehicleDataViaBle() => new(configurationWrapper.GetVehicleDataViaBle());

        [HttpGet]
        public IActionResult HomeBatteryValuesAvailable()
        {
            return Ok(new DtoValue<bool>(service.HomeBatteryValuesAvailable()));
        }

        [HttpPost]
        public Task UpdateBaseConfiguration([FromBody] DtoBaseConfiguration baseConfiguration) =>
            service.UpdateBaseConfigurationAsync(baseConfiguration);

        [HttpGet]
        public Task UpdateMaxCombinedCurrent(int? maxCombinedCurrent) =>
            service.UpdateMaxCombinedCurrent(maxCombinedCurrent);

        [HttpGet]
        public DtoValue<int> PowerBuffer() => new(configurationWrapper.PowerBuffer());

        [HttpGet]
        public Task UpdatePowerBuffer(int powerBuffer) =>
            service.UpdatePowerBuffer(powerBuffer);

        [HttpGet]
        public async Task<IActionResult> DownloadBackup([FromQuery] string? cookieName = null)
        {
            var (stream, fileName) = await service.DownloadBackupStream(null).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(cookieName))
            {
                Response.Cookies.Append(cookieName, "true", new CookieOptions
                {
                    Path = "/",
                    HttpOnly = false, // Important: must be false so JavaScript can read it
                    SameSite = SameSiteMode.Lax,
                    Expires = DateTimeOffset.UtcNow.AddMinutes(1) // Auto-cleanup after 1 minute
                });
            }
            return File(stream, "application/zip", fileName);
        }

        [HttpPost]
        public async Task<IActionResult> RestoreBackup(
            IFormFile file,
            [FromForm] string fileName,
            [FromForm] int chunkNumber,
            [FromForm] int totalChunks)
        {
            await service.RestoreBackup(file, fileName, chunkNumber, totalChunks).ConfigureAwait(false);
            return Ok();
        }

        [HttpGet]
        public List<DtoBackupFileInformation> GetAutoBackupFileInformations() => service.GetAutoBackupFileInformations();

        [HttpGet]
        public async Task<FileContentResult> DownloadAutoBackup(string fileName)
        {
            var bytes = await service.DownloadAutoBackup(fileName).ConfigureAwait(false);
            return File(bytes, "application/zip", fileName);
        }
    }
}
