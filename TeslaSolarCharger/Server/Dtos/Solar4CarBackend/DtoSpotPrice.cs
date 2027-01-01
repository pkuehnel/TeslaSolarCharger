namespace TeslaSolarCharger.Server.Dtos.Solar4CarBackend;

public class DtoSpotPrice
{
    public DateTimeOffset ValidFrom { get; set; }
    /// <summary>
    /// Euro per kWh
    /// </summary>
    public decimal Price { get; set; }
}
