using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Autofac;
using Moq;
using TeslaSolarCharger.Model.Entities.TeslaSolarCharger;
using TeslaSolarCharger.Server.Dtos.Ocpp;
using TeslaSolarCharger.Server.Helper;
using TeslaSolarCharger.Server.Helper.Contracts;
using TeslaSolarCharger.Server.Services;
using TeslaSolarCharger.Server.Services.ApiServices;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Server.Services.SolarValueGathering.Contracts;
using TeslaSolarCharger.Shared.Contracts;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Dtos.Settings;
using TeslaSolarCharger.Shared.Enums;
using Xunit;

namespace TeslaSolarCharger.Tests.Services.Server;

/// <summary>
/// Which car and connector powers count as charging at home (issue #2988: the last values of an unmanaged car were
/// counted forever; unmanaged cars never count, whatever the vehicle data source).
/// </summary>
public class LoadPointManagementServiceChargingDetailsTests : TestBase
{
    private const int CarId = 1;
    private const int ConnectorId = 2;
    //The last values of the car in the issue: 6 A * 226 V * 3 phases (2 reported phases count as 3).
    private const int ReportedChargingPower = 4068;

    private readonly Settings _settings = new();
    private static readonly DateTime LastLogTimestamp = new(2023, 1, 20, 10, 35, 0, DateTimeKind.Utc);

    public LoadPointManagementServiceChargingDetailsTests(ITestOutputHelper outputHelper) : base(outputHelper)
    {
        UseVehicleDataFromTesla(true);
        Mock.Mock<IConfigurationWrapper>().Setup(c => c.MaxPluggedInTimeDifferenceToMatchCarAndOcppConnector()).Returns(TimeSpan.FromSeconds(30));
        Mock.Mock<IGenericValueService>().Setup(s => s.GetSourceValues(It.IsAny<bool>())).Returns([]);
    }

    //Vehicle data from Tesla (Fleet API, Fleet Telemetry, BLE) stops updating an unmanaged car, TeslaMate keeps updating it.
    //Unmanaged cars must not count with either data source.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IgnoresTheChargingPowerOfAnUnmanagedCar(bool vehicleDataFromTesla)
    {
        UseVehicleDataFromTesla(vehicleDataFromTesla);
        _settings.Cars.Add(CreateCarWithReportedValues(shouldBeManaged: false));

        var loadPoints = await CreateService().GetLoadPointsWithChargingDetails();

        Assert.Empty(loadPoints);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CountsTheChargingPowerOfAManagedCar_AlsoWhenItDrawsPowerWithoutCharging(bool vehicleDataFromTesla)
    {
        UseVehicleDataFromTesla(vehicleDataFromTesla);
        //A car drawing power while plugged in, for example for heating, reports IsCharging false.
        _settings.Cars.Add(CreateCarWithReportedValues(shouldBeManaged: true));

        var loadPoint = Assert.Single(await CreateService().GetLoadPointsWithChargingDetails());

        Assert.Equal(CarId, loadPoint.CarId);
        Assert.Equal(ReportedChargingPower, loadPoint.ChargingPower);
        Assert.False(loadPoint.IsChargingAtHome);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TreatsAnUnknownManagedStateAsUnmanaged(bool vehicleDataFromTesla)
    {
        UseVehicleDataFromTesla(vehicleDataFromTesla);
        _settings.Cars.Add(CreateCarWithReportedValues(shouldBeManaged: null));

        Assert.Empty(await CreateService().GetLoadPointsWithChargingDetails());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyCountsTheManagedCar_WhenAManagedAndAnUnmanagedCarReportPower(bool vehicleDataFromTesla)
    {
        UseVehicleDataFromTesla(vehicleDataFromTesla);
        const int unmanagedCarId = CarId + 1;
        _settings.Cars.Add(CreateCarWithReportedValues(shouldBeManaged: true));
        _settings.Cars.Add(CreateCarWithReportedValues(shouldBeManaged: false, unmanagedCarId));

        var pvValues = await CreateIndexService().GetPvValues();
        var loadPoint = Assert.Single(await CreateService().GetLoadPointsWithChargingDetails());

        Assert.Equal(CarId, loadPoint.CarId);
        Assert.Equal(ReportedChargingPower, pvValues.CarCombinedChargingPowerAtHome);
    }

    [Fact]
    public async Task IgnoresAManagedCarThatIsNotAtHome()
    {
        var car = CreateCarWithReportedValues(shouldBeManaged: true);
        car.IsHomeGeofence.Update(CurrentFakeDate, false);
        _settings.Cars.Add(car);

        Assert.Empty(await CreateService().GetLoadPointsWithChargingDetails());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StillCountsAChargingConnector_NextToAnUnmanagedCar(bool vehicleDataFromTesla)
    {
        UseVehicleDataFromTesla(vehicleDataFromTesla);
        _settings.Cars.Add(CreateCarWithReportedValues(shouldBeManaged: false));
        var connectorState = new DtoOcppConnectorState();
        connectorState.ChargingPower.Update(CurrentFakeDate, 2500);
        _settings.OcppConnectorStates[ConnectorId] = connectorState;

        var loadPoint = Assert.Single(await CreateService().GetLoadPointsWithChargingDetails());

        Assert.Null(loadPoint.CarId);
        Assert.Equal(ConnectorId, loadPoint.ChargingConnectorId);
        Assert.Equal(2500, loadPoint.ChargingPower);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheHomePageDoesNotShowTheChargingPowerOfAnUnmanagedCar(bool vehicleDataFromTesla)
    {
        UseVehicleDataFromTesla(vehicleDataFromTesla);
        _settings.Cars.Add(CreateCarWithReportedValues(shouldBeManaged: false));

        var pvValues = await CreateIndexService().GetPvValues();

        Assert.Equal(0, pvValues.CarCombinedChargingPowerAtHome);
    }

    [Fact]
    public async Task TheHomePageShowsTheChargingPowerOfAManagedCar()
    {
        _settings.Cars.Add(CreateCarWithReportedValues(shouldBeManaged: true));

        var pvValues = await CreateIndexService().GetPvValues();

        Assert.Equal(ReportedChargingPower, pvValues.CarCombinedChargingPowerAtHome);
    }

    [Theory]
    [InlineData(false, true, 0)]
    [InlineData(false, false, 0)]
    [InlineData(true, true, ReportedChargingPower)]
    [InlineData(true, false, ReportedChargingPower)]
    public async Task AfterARestart_OnlyAManagedCarCountsWithTheValuesRestoredFromTheCarValueLogs(bool shouldBeManaged, bool vehicleDataFromTesla,
        int expectedChargingPower)
    {
        UseVehicleDataFromTesla(vehicleDataFromTesla);
        //The last values of the car in the issue, as stored in the car value logs.
        Context.Cars.Add(new Car
        {
            Id = CarId,
            Vin = "VIN1",
            CarType = CarType.Tesla,
            ShouldBeManaged = shouldBeManaged,
            UseBle = true,
            HomeDetectionVia = HomeDetectionVia.BlePresence,
        });
        Context.CarValueLogs.AddRange(
            CreateLog(CarValueType.ChargeAmps, intValue: 6),
            CreateLog(CarValueType.ChargeCurrentRequest, intValue: 16),
            CreateLog(CarValueType.ChargerVoltage, intValue: 226),
            CreateLog(CarValueType.ChargerPhases, intValue: 2),
            CreateLog(CarValueType.LocatedAtHome, booleanValue: true),
            CreateLog(CarValueType.IsCharging, booleanValue: false));
        await Context.SaveChangesAsync();
        DetachAllEntities();
        var configJsonService = Mock.Create<TeslaSolarCharger.Server.Services.ConfigJsonService>(
            new TypedParameter(typeof(ISettings), _settings),
            new TypedParameter(typeof(ICarPropertyUpdateHelper), Mock.Create<CarPropertyUpdateHelper>()));

        await configJsonService.AddCarsToSettings(null);
        var pvValues = await CreateIndexService().GetPvValues();

        //The restore itself must still bring back the last values, only counting them is wrong for an unmanaged car.
        Assert.Equal(ReportedChargingPower, Assert.Single(_settings.Cars).ChargingPowerAtHome);
        Assert.Equal(expectedChargingPower, pvValues.CarCombinedChargingPowerAtHome);
    }

    private void UseVehicleDataFromTesla(bool vehicleDataFromTesla)
    {
        Mock.Mock<IConfigurationWrapper>().Setup(c => c.GetVehicleDataFromTesla()).Returns(vehicleDataFromTesla);
    }

    private LoadPointManagementService CreateService()
    {
        return Mock.Create<LoadPointManagementService>(new TypedParameter(typeof(ISettings), _settings));
    }

    private IndexService CreateIndexService()
    {
        return Mock.Create<IndexService>(
            new TypedParameter(typeof(ISettings), _settings),
            new TypedParameter(typeof(ILoadPointManagementService), CreateService()));
    }

    private DtoCar CreateCarWithReportedValues(bool? shouldBeManaged, int carId = CarId)
    {
        var timestamp = new DateTimeOffset(LastLogTimestamp, TimeSpan.Zero);
        var car = new DtoCar { Id = carId, Vin = $"VIN{carId}", ShouldBeManaged = shouldBeManaged, };
        car.ChargerActualCurrent.Update(timestamp, 6);
        car.ChargerRequestedCurrent.Update(timestamp, 16);
        car.ChargerVoltage.Update(timestamp, 226);
        car.ChargerPhases.Update(timestamp, 2);
        car.IsHomeGeofence.Update(timestamp, true);
        car.IsCharging.Update(timestamp, false);
        return car;
    }

    private static CarValueLog CreateLog(CarValueType type, int? intValue = null, bool? booleanValue = null)
    {
        return new CarValueLog
        {
            CarId = CarId,
            Type = type,
            Source = CarValueSource.Ble,
            Timestamp = LastLogTimestamp,
            IntValue = intValue,
            BooleanValue = booleanValue,
        };
    }
}
