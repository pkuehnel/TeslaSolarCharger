using TeslaSolarCharger.Shared.Localization;

namespace TeslaSolarCharger.Shared.Localization.Registries.Server;

public class NotChargingWithExpectedPowerReasonLocalizationRegistry : TextLocalizationRegistry<NotChargingWithExpectedPowerReasonLocalizationRegistry>
{
    protected override void Configure()
    {
        Register(TranslationKeys.NotChargingReasonOcppConnectionNotEstablished,
            new TextLocalizationTranslation(LanguageCodes.English, "OCPP connection not established. After a Solar4Car or charger reboot it can take up to 5 minutes until the charger is connected again."),
            new TextLocalizationTranslation(LanguageCodes.German, "OCPP-Verbindung nicht hergestellt. Nach einem Neustart von Solar4Car oder der Ladestation kann es bis zu 5 Minuten dauern, bis die Ladestation wieder verbunden ist."));

        Register(TranslationKeys.NotChargingReasonOcppConfigurationNotAccepted,
            new TextLocalizationTranslation(LanguageCodes.English, "Charging station {0} did not accept the required OCPP configuration ({1}), so it is disconnected and not controlled. It is checked again whenever it reconnects; the logs show the value of every configuration key."),
            new TextLocalizationTranslation(LanguageCodes.German, "Ladestation {0} hat die benötigte OCPP-Konfiguration nicht akzeptiert ({1}), deshalb wird sie getrennt und nicht gesteuert. Bei jeder neuen Verbindung wird erneut geprüft; die Logs zeigen den Wert jedes Konfigurationsschlüssels."));

        Register(TranslationKeys.NotChargingReasonCarNotAtHome,
            new TextLocalizationTranslation(LanguageCodes.English, "Car is not at home"),
            new TextLocalizationTranslation(LanguageCodes.German, "Fahrzeug befindet sich nicht zu Hause"));

        Register(TranslationKeys.NotChargingReasonCarNotPluggedIn,
            new TextLocalizationTranslation(LanguageCodes.English, "Car is not plugged in"),
            new TextLocalizationTranslation(LanguageCodes.German, "Fahrzeug ist nicht eingesteckt"));

        Register(TranslationKeys.NotChargingReasonConnectorNotPluggedIn,
            new TextLocalizationTranslation(LanguageCodes.English, "Charging connector is not plugged in"),
            new TextLocalizationTranslation(LanguageCodes.German, "Ladeanschluss ist nicht eingesteckt"));

        Register(TranslationKeys.NotChargingReasonCarNotAllowing,
            new TextLocalizationTranslation(LanguageCodes.English, "Charging can't start because the car isn't allowing it. This may happen if the battery is already full, charging was stopped in the car or the app, the car is in standby or sleep mode, or has a delayed charging schedule."),
            new TextLocalizationTranslation(LanguageCodes.German, "Das Laden kann nicht gestartet werden, da das Fahrzeug es nicht zulässt. Mögliche Gründe sind, dass die Batterie bereits voll ist, das Laden im Fahrzeug oder in der App gestoppt wurde, das Fahrzeug im Standby- oder Ruhemodus ist oder eine Ladezeit geplant wurde."));

        Register(TranslationKeys.NotChargingReasonChargerNotSupplyingPower,
            new TextLocalizationTranslation(LanguageCodes.English, "The car wants to charge but the charging station does not supply power, so Solar4Car does not send further start commands. Check whether the charging station needs an authorization or has a charging schedule. Solar4Car tries again once the charging station offers a different current or the car is plugged in again."),
            new TextLocalizationTranslation(LanguageCodes.German, "Das Fahrzeug möchte laden, aber die Ladestation liefert keinen Strom, daher sendet Solar4Car keine weiteren Startbefehle. Prüfe, ob die Ladestation eine Freigabe benötigt oder einen Ladezeitplan hat. Solar4Car versucht es erneut, sobald die Ladestation einen anderen Strom anbietet oder das Fahrzeug neu eingesteckt wird."));

        Register(TranslationKeys.NotChargingReasonWaitingPhaseSwitchCooldown,
            new TextLocalizationTranslation(LanguageCodes.English, "Waiting phase switch cooldown time before starting to charge"),
            new TextLocalizationTranslation(LanguageCodes.German, "Warten auf Abkühlzeit für Phasenumschaltung, bevor mit dem Laden begonnen wird"));

        Register(TranslationKeys.NotChargingReasonWaitingPhaseIncrease,
            new TextLocalizationTranslation(LanguageCodes.English, "Waiting for phase increase"),
            new TextLocalizationTranslation(LanguageCodes.German, "Warten auf Erhöhung der Phasen"));

        Register(TranslationKeys.NotChargingReasonWaitingPhaseReduction,
            new TextLocalizationTranslation(LanguageCodes.English, "Waiting for phase reduction"),
            new TextLocalizationTranslation(LanguageCodes.German, "Warten auf Reduzierung der Phasen"));

        Register(TranslationKeys.NotChargingReasonWaitingChargeStop,
            new TextLocalizationTranslation(LanguageCodes.English, "Waiting for charge stop"),
            new TextLocalizationTranslation(LanguageCodes.German, "Warten auf Ladestopp"));

        Register(TranslationKeys.NotChargingReasonMaxSocReached,
            new TextLocalizationTranslation(LanguageCodes.English, "Configured max SoC is reached"),
            new TextLocalizationTranslation(LanguageCodes.German, "Konfigurierter maximaler Ladestand ist erreicht"));

        Register(TranslationKeys.NotChargingReasonCarSideSocLimitReached,
            new TextLocalizationTranslation(LanguageCodes.English, "Car side SoC limit is reached. To start charging, the car side SoC limit needs to be at least {0}% higher than the actual SoC."),
            new TextLocalizationTranslation(LanguageCodes.German, "Fahrzeugseitiges Ladelimit ist erreicht. Um mit dem Laden zu beginnen, muss das Fahrzeuglimit mindestens {0}% höher als der aktuelle Ladestand sein."));

        Register(TranslationKeys.NotChargingReasonTargetSocWithinRestartHysteresis,
            new TextLocalizationTranslation(LanguageCodes.English, "Charging target of {0}% counts as reached at {1}%, because a car that is not charging only starts charging again when its SoC is at least {2}% below the target."),
            new TextLocalizationTranslation(LanguageCodes.German, "Das Ladeziel von {0}% gilt bei {1}% als erreicht, da ein Fahrzeug, das nicht lädt, erst wieder mit dem Laden beginnt, wenn sein Ladestand mindestens {2}% unter dem Ziel liegt."));

        Register(TranslationKeys.NotChargingReasonStoppedByCar,
            new TextLocalizationTranslation(LanguageCodes.English, "Charging stopped by car, e.g. it is full or its charge limit is reached."),
            new TextLocalizationTranslation(LanguageCodes.German, "Laden wurde vom Fahrzeug gestoppt, z. B. weil es voll ist oder das Ladeziel erreicht wurde."));

        Register(TranslationKeys.NotChargingReasonWaitingChargeStart,
            new TextLocalizationTranslation(LanguageCodes.English, "Waiting for charge start"),
            new TextLocalizationTranslation(LanguageCodes.German, "Warten auf Ladestart"));

        Register(TranslationKeys.NotChargingReasonNotEnoughCombinedCurrent,
            new TextLocalizationTranslation(LanguageCodes.English, "Charging stopped because of not enough max combined current."),
            new TextLocalizationTranslation(LanguageCodes.German, "Laden gestoppt, da nicht genug maximale kombinierte Stromstärke verfügbar ist."));

        Register(TranslationKeys.NotChargingReasonChargeModeOffOrMaxSocReached,
            new TextLocalizationTranslation(LanguageCodes.English, "Charge mode is off or max SoC is reached."),
            new TextLocalizationTranslation(LanguageCodes.German, "Lademodus ist aus oder der maximale Ladestand ist erreicht."));

        Register(TranslationKeys.NotChargingReasonUnknownPhases,
            new TextLocalizationTranslation(LanguageCodes.English, "Min Phases or Max Phases is unknown. Check the logs for further details."),
            new TextLocalizationTranslation(LanguageCodes.German, "Minimale oder maximale Phasenanzahl ist unbekannt. Weitere Details stehen im Log."));

        Register(TranslationKeys.NotChargingReasonUnknownEstimatedVoltage,
            new TextLocalizationTranslation(LanguageCodes.English, "Estimated voltage while charging is unknown. Check the logs for further details."),
            new TextLocalizationTranslation(LanguageCodes.German, "Geschätzte Spannung während des Ladens ist unbekannt. Weitere Details stehen im Log."));

        Register(TranslationKeys.NotChargingReasonReservedForHomeBattery,
            new TextLocalizationTranslation(LanguageCodes.English, "Reserved {0}W for Home battery charging as its SOC ({1}%) is below minimum SOC ({2}%)"),
            new TextLocalizationTranslation(LanguageCodes.German, "{0}W zum Laden der Heimbatterie reserviert, da ihr Ladestand ({1}%) unter dem Mindest-Ladestand ({2}%) liegt."));

        Register(TranslationKeys.NotChargingReasonSolarValuesTooOld,
            new TextLocalizationTranslation(LanguageCodes.English, "Solar values are too old"),
            new TextLocalizationTranslation(LanguageCodes.German, "Solarwerte sind zu alt"));

        Register(TranslationKeys.NotChargingReasonPowerBufferDecreased,
            new TextLocalizationTranslation(LanguageCodes.English, "Charging speed is decreased due to power buffer being set to {0}W"),
            new TextLocalizationTranslation(LanguageCodes.German, "Ladegeschwindigkeit wird verringert, da ein Leistungspuffer von {0}W eingestellt ist"));

        Register(TranslationKeys.NotChargingReasonPowerBufferIncreased,
            new TextLocalizationTranslation(LanguageCodes.English, "Charging speed is increased due to power buffer being set to {0}W"),
            new TextLocalizationTranslation(LanguageCodes.German, "Ladegeschwindigkeit wird erhöht, da ein Leistungspuffer von {0}W eingestellt ist"));
    }
}
