using System;
using System.Collections.Concurrent;
using Moq;
using TeslaSolarCharger.Server.Dtos.ChargingServiceV2;
using TeslaSolarCharger.Server.Helper;
using TeslaSolarCharger.Server.Helper.Contracts;
using TeslaSolarCharger.Server.Services.Contracts;
using TeslaSolarCharger.Shared.Dtos;
using TeslaSolarCharger.Shared.Dtos.Contracts;
using TeslaSolarCharger.Shared.Dtos.Home;
using TeslaSolarCharger.Shared.Dtos.Settings;
using TeslaSolarCharger.Shared.Enums;
using TeslaSolarCharger.Shared.Localization;
using Xunit;


namespace TeslaSolarCharger.Tests.Services.Server.TargetChargingValueCalculationService;

public class GetTargetValueTests : TestBase
{
    public GetTargetValueTests(ITestOutputHelper outputHelper) : base(outputHelper)
    {
    }

    private void SetupOcppConnectorState(int connectorId, DtoOcppConnectorState state)
    {
        var settingsMock = Mock.Mock<ISettings>();
        var dictionary = new ConcurrentDictionary<int, DtoOcppConnectorState>();
        dictionary.TryAdd(connectorId, state);
        settingsMock.Setup(s => s.OcppConnectorStates).Returns(dictionary);
    }

    [Fact]
    public void GetTargetValue_NotPluggedIn_ReturnsNull()
    {
        // Arrange
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = new ConstraintValues();
        var loadPoint = new DtoLoadPointOverview { IsPluggedIn = false, IsHome = true };

        // Act
        var result = sut.GetTargetValue(constraintValues, loadPoint, 1000, false, CurrentFakeDate);

        // Assert
        Assert.Null(result);
    }

    [Fact]
    public void GetTargetValue_NotAtHome_ReturnsNull()
    {
        // Arrange
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = new ConstraintValues();
        var loadPoint = new DtoLoadPointOverview { IsPluggedIn = true, IsHome = false };

        // Act
        var result = sut.GetTargetValue(constraintValues, loadPoint, 1000, false, CurrentFakeDate);

        // Assert
        Assert.Null(result);
    }

    [Theory]
    [InlineData(5, 6, true, true)]   // Max < Min, IsCharging = true -> StopCharging = true
    [InlineData(5, 6, false, false)] // Max < Min, IsCharging = false -> Returns null
    public void GetTargetValue_MaxCurrentLessThanMinCurrent_HandlesCorrectly(int maxCurrent, int minCurrent, bool isCharging, bool expectedStopCharging)
    {
        // Arrange
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = new ConstraintValues
        {
            MaxCurrent = maxCurrent,
            MinCurrent = minCurrent,
            IsCharging = isCharging
        };
        var loadPoint = new DtoLoadPointOverview
        {
            IsPluggedIn = true,
            IsHome = true,
            CarId = 1,
            ChargingConnectorId = 1
        };

        SetupOcppConnectorState(1, new DtoOcppConnectorState());

        // Act
        var result = sut.GetTargetValue(constraintValues, loadPoint, 1000, false, CurrentFakeDate);

        // Assert
        if (expectedStopCharging)
        {
            Assert.NotNull(result);
            Assert.True(result.StopCharging);
        }
        else
        {
            Assert.Null(result);
        }
    }

    [Fact]
    public void GetTargetValue_ChargeModeManual_ReturnsNull()
    {
        // Arrange
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = new ConstraintValues
        {
            MaxCurrent = 16,
            MinCurrent = 6,
            ChargeMode = ChargeModeV2.Manual
        };
        var loadPoint = new DtoLoadPointOverview { IsPluggedIn = true, IsHome = true };

        // Act
        var result = sut.GetTargetValue(constraintValues, loadPoint, 1000, false, CurrentFakeDate);

        // Assert
        Assert.Null(result);
    }

    [Theory]
    [InlineData(ChargeModeV2.Off, 50, 80, false)] // Off -> null
    [InlineData(ChargeModeV2.Auto, 90, 80, false)] // Solar, Soc > MaxSoc, !ignoreTimers -> null
    [InlineData(ChargeModeV2.Auto, 90, 80, true)]  // Solar, Soc > MaxSoc, ignoreTimers -> Continue (Not null immediately)
    public void GetTargetValue_ChargeModeOffOrMaxSocReached(ChargeModeV2 chargeMode, int soc, int maxSoc, bool ignoreTimers)
    {
        // Arrange
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = new ConstraintValues
        {
            MaxCurrent = 16,
            MinCurrent = 6,
            ChargeMode = chargeMode,
            Soc = soc,
            MaxSoc = maxSoc,
            IsCharging = false, // Assuming not charging
            // Set other required values to avoid early exit if we expect to continue
            ChargeStartAllowed = true,
            MinPhases = 1,
            MaxPhases = 3
        };
        var loadPoint = new DtoLoadPointOverview
        {
            IsPluggedIn = true,
            IsHome = true,
            CarId = 1,
            ChargingConnectorId = 1,
            ActualPhases = 1,
            EstimatedVoltageWhileCharging = 230
        };

        SetupOcppConnectorState(1, new DtoOcppConnectorState());

        // Act
        var result = sut.GetTargetValue(constraintValues, loadPoint, 1000, ignoreTimers, CurrentFakeDate);

        // Assert
        if (chargeMode == ChargeModeV2.Off || (!ignoreTimers && soc > maxSoc))
        {
            Assert.Null(result);
        }
        else
        {
            // If it continues, it should return a value (calculated current)
            Assert.NotNull(result);
            Assert.False(result.StopCharging);
        }
    }

    [Fact]
    public void GetTargetValue_CalculatesCurrentCorrectly()
    {
        // Arrange
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = new ConstraintValues
        {
            MaxCurrent = 16,
            MinCurrent = 6,
            ChargeMode = ChargeModeV2.Auto,
            Soc = 50,
            MaxSoc = 80,
            IsCharging = true,
            MinPhases = 1,
            MaxPhases = 3,
            ChargeStartAllowed = true
        };
        var loadPoint = new DtoLoadPointOverview
        {
            IsPluggedIn = true,
            IsHome = true,
            CarId = 1,
            ChargingConnectorId = 1,
            ActualPhases = 3,
            EstimatedVoltageWhileCharging = 230,
            ManageChargingPowerByCar = false
        };

        SetupOcppConnectorState(1, new DtoOcppConnectorState());

        // Power to set: 6900W
        // Voltage: 230V, Phases: 3
        // Expected Current = 6900 / (230 * 3) = 10A

        int powerToSet = 6900;

        // Act
        var result = sut.GetTargetValue(constraintValues, loadPoint, powerToSet, false, CurrentFakeDate);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(10m, result.TargetCurrent.Value, 2);
    }

    [Fact]
    public void GetTargetValue_ClampsCurrentToMinMax()
    {
        // Arrange
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var minCurrent = 6;
        var maxCurrent = 16;

        var constraintValues = new ConstraintValues
        {
            MaxCurrent = maxCurrent,
            MinCurrent = minCurrent,
            ChargeMode = ChargeModeV2.Auto,
            Soc = 50,
            MaxSoc = 80,
            IsCharging = true,
            MinPhases = 1,
            MaxPhases = 3,
        };
        var loadPoint = new DtoLoadPointOverview
        {
            IsPluggedIn = true,
            IsHome = true,
            CarId = 1,
            ChargingConnectorId = 1,
            ActualPhases = 3,
            EstimatedVoltageWhileCharging = 230
        };

        SetupOcppConnectorState(1, new DtoOcppConnectorState());

        // Case 1: Too Low
        // 1000W / (230*3) = 1.45A -> Should clamp to 6A
        var resultLow = sut.GetTargetValue(constraintValues, loadPoint, 1000, false, CurrentFakeDate);
        Assert.NotNull(resultLow);
        Assert.Equal(minCurrent, resultLow.TargetCurrent);

        // Case 2: Too High
        // 20000W / (230*3) = 28.9A -> Should clamp to 16A
        var resultHigh = sut.GetTargetValue(constraintValues, loadPoint, 20000, false, CurrentFakeDate);
        Assert.NotNull(resultHigh);
        Assert.Equal(maxCurrent, resultHigh.TargetCurrent);
    }

    [Theory]
    [InlineData(80, false)]
    [InlineData(79, false)]
    [InlineData(78, false)]
    // Exactly the restart hysteresis below the car side limit: the car starts again
    [InlineData(77, true)]
    public void GetTargetValue_CarSocLimitWithinRestartHysteresis_DoesNotStartCharging(int soc, bool shouldStart)
    {
         // Arrange
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = new ConstraintValues
        {
            MaxCurrent = 16,
            MinCurrent = 6,
            ChargeMode = ChargeModeV2.Auto,
            Soc = soc,
            CarSocLimit = 80,
            IsCharging = false,
            ChargeStartAllowed = true,
            MinPhases = 1,
            MaxPhases = 3
        };
        var loadPoint = new DtoLoadPointOverview
        {
            IsPluggedIn = true,
            IsHome = true,
            CarId = 1,
            ChargingConnectorId = 1,
            ActualPhases = 1,
            EstimatedVoltageWhileCharging = 230
        };

        SetupOcppConnectorState(1, new DtoOcppConnectorState());

        // Act
        var result = sut.GetTargetValue(constraintValues, loadPoint, 5000, false, CurrentFakeDate);

        // Assert
        if (shouldStart)
        {
            Assert.NotNull(result);
            Assert.True(result.StartCharging);
        }
        else
        {
            Assert.Null(result);
        }
        var hysteresisPercent = Mock.Create<ICarChargeRestartHysteresis>().Percent;
        Mock.Mock<INotChargingWithExpectedPowerReasonHelper>()
            .Verify(h => h.AddLoadPointSpecificReason(1, 1,
                    It.Is<NotChargingWithExpectedPowerReasonTemplate>(r =>
                        r.LocalizationKey == TranslationKeys.NotChargingReasonCarSideSocLimitReached
                        && r.FormatArguments != null && Equals(r.FormatArguments[0], hysteresisPercent))),
                shouldStart ? Times.Never() : Times.Once());
    }

    [Theory]
    [InlineData(true, 3)]
    // Connectors without automatic phase switching might reject a number of phases
    [InlineData(false, null)]
    // Load points without a connector have nothing to send phases to
    [InlineData(null, null)]
    public void GetTargetValue_MaxPower_SendsPhasesOnlyToConnectorsWithPhaseSwitching(bool? phaseSwitchingEnabled, int? expectedPhases)
    {
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = new ConstraintValues
        {
            MaxCurrent = 16,
            MinCurrent = 6,
            ChargeMode = ChargeModeV2.MaxPower,
            Soc = 50,
            MaxSoc = 80,
            IsCharging = false,
            MinPhases = 1,
            MaxPhases = 3,
            PhaseSwitchingEnabled = phaseSwitchingEnabled,
        };
        var loadPoint = new DtoLoadPointOverview
        {
            IsPluggedIn = true,
            IsHome = true,
            ChargingConnectorId = phaseSwitchingEnabled == null ? null : 1,
            EstimatedVoltageWhileCharging = 230,
        };
        SetupOcppConnectorState(1, new DtoOcppConnectorState());

        var result = sut.GetTargetValue(constraintValues, loadPoint, 1000, false, CurrentFakeDate);

        Assert.NotNull(result);
        Assert.True(result.StartCharging);
        Assert.Equal(16, result.TargetCurrent);
        Assert.Equal(expectedPhases, result.TargetPhases);
    }

    private static ConstraintValues CreateChargingAutoConstraintValues(int minPhases, int maxPhases, bool? phaseSwitchingEnabled)
    {
        return new ConstraintValues
        {
            MaxCurrent = 16,
            MinCurrent = 6,
            ChargeMode = ChargeModeV2.Auto,
            Soc = 50,
            MaxSoc = 80,
            IsCharging = true,
            MinPhases = minPhases,
            MaxPhases = maxPhases,
            PhaseSwitchingEnabled = phaseSwitchingEnabled,
            PhaseIncreaseAllowed = phaseSwitchingEnabled == true,
            PhaseReductionAllowed = phaseSwitchingEnabled == true,
        };
    }

    private static DtoLoadPointOverview CreateChargingLoadPoint(int? measuredPhases, bool manageChargingPowerByCar)
    {
        return new DtoLoadPointOverview
        {
            IsPluggedIn = true,
            IsHome = true,
            CarId = 1,
            ChargingConnectorId = 1,
            ActualPhases = measuredPhases,
            EstimatedVoltageWhileCharging = 230,
            ManageChargingPowerByCar = manageChargingPowerByCar,
        };
    }

    // Car managed Tesla on a fixed three phase connector measured during phase by phase ramp up (2 of 3 phases)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GetTargetValue_CarManagedLoadPointWithRampingPhases_DoesNotStopCharging(bool ignoreTimers)
    {
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = CreateChargingAutoConstraintValues(3, 3, false);
        var loadPoint = CreateChargingLoadPoint(2, true);
        SetupOcppConnectorState(1, new DtoOcppConnectorState());

        var result = sut.GetTargetValue(constraintValues, loadPoint, 11040, ignoreTimers, CurrentFakeDate);

        Assert.NotNull(result);
        Assert.False(result.StopCharging);
        Assert.Equal(16m, result.TargetCurrent);
        Assert.Null(result.TargetPhases);
    }

    // One phase car on a three phase connector without phase switching: measured phases stay relevant for the current
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GetTargetValue_OnePhaseCarOnFixedThreePhaseConnector_UsesMeasuredPhasesWithoutStopping(bool ignoreTimers)
    {
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = CreateChargingAutoConstraintValues(3, 3, false);
        var loadPoint = CreateChargingLoadPoint(1, false);
        SetupOcppConnectorState(1, new DtoOcppConnectorState());

        var result = sut.GetTargetValue(constraintValues, loadPoint, 2300, ignoreTimers, CurrentFakeDate);

        Assert.NotNull(result);
        Assert.False(result.StopCharging);
        Assert.Equal(10m, result.TargetCurrent!.Value, 2);
        Assert.Null(result.TargetPhases);
    }

    // Phase switching connector set to three phases: measured 2 phases (ramp up or two phase car) must not stop charging
    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(null, false)]
    public void GetTargetValue_PhaseSwitchingConnectorSetToThreePhases_UsesLastSetPhasesInsteadOfMeasured(int? measuredPhases, bool ignoreTimers)
    {
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = CreateChargingAutoConstraintValues(1, 3, true);
        var loadPoint = CreateChargingLoadPoint(measuredPhases, false);
        SetupOcppConnectorState(1, new DtoOcppConnectorState { LastSetPhases = new(CurrentFakeDate, 3), });

        // 6900W on three phases are 10A, on two phases they would be 15A
        var result = sut.GetTargetValue(constraintValues, loadPoint, 6900, ignoreTimers, CurrentFakeDate);

        Assert.NotNull(result);
        Assert.False(result.StopCharging);
        Assert.Equal(10m, result.TargetCurrent!.Value, 2);
        Assert.Equal(3, result.TargetPhases);
    }

    [Theory]
    // Set to one phase with too much power for one phase: stop to switch to three phases
    [InlineData(1, 8000, true)]
    // Set to three phases with too little power for three phases: stop to switch to one phase
    [InlineData(3, 1000, true)]
    // Set to three phases with enough power: keep charging
    [InlineData(3, 8000, false)]
    public void GetTargetValue_PhaseSwitchingConnector_StillStopsToSwitchPhasesWhenNeeded(int lastSetPhases, int powerToSet, bool expectedStop)
    {
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = CreateChargingAutoConstraintValues(1, 3, true);
        var loadPoint = CreateChargingLoadPoint(lastSetPhases, false);
        SetupOcppConnectorState(1, new DtoOcppConnectorState { LastSetPhases = new(CurrentFakeDate, lastSetPhases), });

        var result = sut.GetTargetValue(constraintValues, loadPoint, powerToSet, false, CurrentFakeDate);

        Assert.NotNull(result);
        Assert.Equal(expectedStop, result.StopCharging);
    }

    [Fact]
    public void GetTargetValue_PhaseSwitchingConnectorWithUnknownLastSetPhases_StartsWithMaxPhases()
    {
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = CreateChargingAutoConstraintValues(1, 3, true);
        constraintValues.IsCharging = false;
        constraintValues.ChargeStartAllowed = true;
        var loadPoint = CreateChargingLoadPoint(null, false);
        SetupOcppConnectorState(1, new DtoOcppConnectorState());

        var result = sut.GetTargetValue(constraintValues, loadPoint, 6900, false, CurrentFakeDate);

        Assert.NotNull(result);
        Assert.True(result.StartCharging);
        Assert.Equal(3, result.TargetPhases);
        Assert.Equal(10m, result.TargetCurrent!.Value, 2);
    }

    // After a restart TSC does not know the phases it set: the measured phases are used instead of assuming the max phases
    [Theory]
    // Charging on one phase at low power: no stop to "reduce" to the phase it is already on and no switch to three phases
    [InlineData(1, 3000, true, 1, 13.04)]
    [InlineData(1, 3000, false, 1, 13.04)]
    [InlineData(3, 6900, false, 3, 10)]
    // Nothing measured: the max phases
    [InlineData(null, 6900, false, 3, 10)]
    public void GetTargetValue_PhaseSwitchingConnectorChargingWithUnknownLastSetPhases_UsesMeasuredPhases(int? measuredPhases, int powerToSet,
        bool ignoreTimers, int expectedPhases, double expectedCurrent)
    {
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = CreateChargingAutoConstraintValues(1, 3, true);
        var loadPoint = CreateChargingLoadPoint(measuredPhases, false);
        SetupOcppConnectorState(1, new DtoOcppConnectorState());

        var result = sut.GetTargetValue(constraintValues, loadPoint, powerToSet, ignoreTimers, CurrentFakeDate);

        Assert.NotNull(result);
        Assert.False(result.StopCharging);
        Assert.Equal(expectedPhases, result.TargetPhases);
        Assert.Equal((decimal)expectedCurrent, result.TargetCurrent!.Value, 2);
    }

    // A car managed load point never stops to switch phases, even if its connector has phase switching enabled
    [Theory]
    // Measured two phases with too much power for two phases
    [InlineData(2, 11040, true)]
    [InlineData(2, 11040, false)]
    // Measured three phases with too little power for three phases
    [InlineData(3, 1000, true)]
    [InlineData(3, 1000, false)]
    public void GetTargetValue_CarManagedLoadPointOnPhaseSwitchingConnector_DoesNotSwitchPhases(int measuredPhases, int powerToSet, bool ignoreTimers)
    {
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = CreateChargingAutoConstraintValues(1, 3, true);
        var loadPoint = CreateChargingLoadPoint(measuredPhases, true);
        SetupOcppConnectorState(1, new DtoOcppConnectorState { LastSetPhases = new(CurrentFakeDate, 3), });

        var result = sut.GetTargetValue(constraintValues, loadPoint, powerToSet, ignoreTimers, CurrentFakeDate);

        Assert.NotNull(result);
        Assert.False(result.StopCharging);
        Assert.Equal(measuredPhases, result.TargetPhases);
        var reasonHelper = Mock.Mock<INotChargingWithExpectedPowerReasonHelper>();
        foreach (var phaseSwitchReason in new[]
                 {
                     TranslationKeys.NotChargingReasonWaitingPhaseSwitchCooldown,
                     TranslationKeys.NotChargingReasonWaitingPhaseReduction,
                     TranslationKeys.NotChargingReasonWaitingPhaseIncrease,
                 })
        {
            reasonHelper.Verify(h => h.AddLoadPointSpecificReason(1, 1,
                    It.Is<NotChargingWithExpectedPowerReasonTemplate>(r => r.LocalizationKey == phaseSwitchReason)),
                Times.Never());
        }
    }

    [Theory]
    // Set to three phases with too little power for three phases, reduction not yet allowed
    [InlineData(3, 1000, nameof(TranslationKeys.NotChargingReasonWaitingPhaseReduction), 6)]
    // Set to one phase with too much power for one phase, increase not yet allowed
    [InlineData(1, 8000, nameof(TranslationKeys.NotChargingReasonWaitingPhaseIncrease), 16)]
    public void GetTargetValue_PhaseSwitchingConnectorWithPhaseSwitchNotAllowed_KeepsChargingAndAddsWaitingReason(int lastSetPhases, int powerToSet,
        string expectedReason, int expectedCurrent)
    {
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = CreateChargingAutoConstraintValues(1, 3, true);
        constraintValues.PhaseReductionAllowed = false;
        constraintValues.PhaseIncreaseAllowed = false;
        var loadPoint = CreateChargingLoadPoint(lastSetPhases, false);
        SetupOcppConnectorState(1, new DtoOcppConnectorState { LastSetPhases = new(CurrentFakeDate, lastSetPhases), });

        var result = sut.GetTargetValue(constraintValues, loadPoint, powerToSet, false, CurrentFakeDate);

        Assert.NotNull(result);
        Assert.False(result.StopCharging);
        Assert.Equal(lastSetPhases, result.TargetPhases);
        Assert.Equal(expectedCurrent, result.TargetCurrent);
        Mock.Mock<INotChargingWithExpectedPowerReasonHelper>()
            .Verify(h => h.AddLoadPointSpecificReason(1, 1,
                    It.Is<NotChargingWithExpectedPowerReasonTemplate>(r => r.LocalizationKey == expectedReason)),
                Times.Once());
    }

    // Two phase car on a three phase switching connector set to three phases: the car can never use more than two phases,
    // so TSC must not stop again and again to increase to the phases it already set
    [Theory]
    [InlineData(3, 6900, true, 15)]
    [InlineData(3, 6900, false, 15)]
    [InlineData(3, 11040, true, 16)]
    [InlineData(3, 11040, false, 16)]
    // Too much power for three phases: before the fix TSC stopped to increase to three phases, which it had already set
    [InlineData(3, 13000, true, 16)]
    [InlineData(3, 13000, false, 16)]
    [InlineData(2, 11040, true, 16)]
    // After a restart the last set phases are unknown
    [InlineData(null, 11040, true, 16)]
    public void GetTargetValue_LastSetPhasesAboveCarMaxPhases_UsesCarMaxPhasesWithoutStopping(int? lastSetPhases, int powerToSet, bool ignoreTimers,
        int expectedCurrent)
    {
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = CreateChargingAutoConstraintValues(1, 2, true);
        var loadPoint = CreateChargingLoadPoint(2, false);
        SetupOcppConnectorState(1, new DtoOcppConnectorState { LastSetPhases = new(CurrentFakeDate, lastSetPhases), });

        var result = sut.GetTargetValue(constraintValues, loadPoint, powerToSet, ignoreTimers, CurrentFakeDate);

        Assert.NotNull(result);
        Assert.False(result.StopCharging);
        Assert.Equal(2, result.TargetPhases);
        Assert.Equal(expectedCurrent, result.TargetCurrent!.Value, 2);
    }

    // Last set phases below the min phases are raised to the min phases
    [Fact]
    public void GetTargetValue_LastSetPhasesBelowMinPhases_UsesMinPhasesWithoutStopping()
    {
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = CreateChargingAutoConstraintValues(2, 3, true);
        var loadPoint = CreateChargingLoadPoint(1, false);
        SetupOcppConnectorState(1, new DtoOcppConnectorState { LastSetPhases = new(CurrentFakeDate, 1), });

        var result = sut.GetTargetValue(constraintValues, loadPoint, 6900, false, CurrentFakeDate);

        Assert.NotNull(result);
        Assert.False(result.StopCharging);
        Assert.Equal(2, result.TargetPhases);
        Assert.Equal(15m, result.TargetCurrent!.Value, 2);
    }

    // Phase switches on a charge start use the car's phase limits instead of hard coded one and three phases
    [Theory]
    // Too much power for one phase: increase to the car's max of two phases
    [InlineData(1, 1, 2, 8000, 2, 16)]
    // Too little power for three phases: reduce to the min phases
    [InlineData(3, 1, 3, 1000, 1, 6)]
    [InlineData(3, 2, 3, 1000, 2, 6)]
    public void GetTargetValue_PhaseSwitchOnChargeStart_UsesCarPhaseLimits(int lastSetPhases, int minPhases, int maxPhases, int powerToSet,
        int expectedPhases, int expectedCurrent)
    {
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = CreateChargingAutoConstraintValues(minPhases, maxPhases, true);
        constraintValues.IsCharging = false;
        constraintValues.ChargeStartAllowed = true;
        var loadPoint = CreateChargingLoadPoint(null, false);
        SetupOcppConnectorState(1, new DtoOcppConnectorState { LastSetPhases = new(CurrentFakeDate, lastSetPhases), });

        var result = sut.GetTargetValue(constraintValues, loadPoint, powerToSet, false, CurrentFakeDate);

        Assert.NotNull(result);
        Assert.True(result.StartCharging);
        Assert.Equal(expectedPhases, result.TargetPhases);
        Assert.Equal(expectedCurrent, result.TargetCurrent);
    }

    [Fact]
    public void GetTargetValue_UseCarToManageChargingSpeed_ReturnsValidResult()
    {
         // Arrange
        var sut = Mock.Create<TeslaSolarCharger.Server.Services.TargetChargingValueCalculationService>();
        var constraintValues = new ConstraintValues
        {
            MaxCurrent = 16,
            MinCurrent = 6,
            ChargeMode = ChargeModeV2.Auto,
            Soc = 50,
            IsCharging = true,
            MinPhases = 1,
            MaxPhases = 3
        };
        var loadPoint = new DtoLoadPointOverview
        {
            IsPluggedIn = true,
            IsHome = true,
            CarId = 1,
            ChargingConnectorId = 1,
            ActualPhases = 1,
            EstimatedVoltageWhileCharging = 230,
            ManageChargingPowerByCar = true
        };

        SetupOcppConnectorState(1, new DtoOcppConnectorState());

        // Act
        var result = sut.GetTargetValue(constraintValues, loadPoint, 1000, false, CurrentFakeDate);

        // Assert
        Assert.NotNull(result);
        // We just verify it returns a valid result.
        Assert.NotNull(result.TargetCurrent);
    }
}
