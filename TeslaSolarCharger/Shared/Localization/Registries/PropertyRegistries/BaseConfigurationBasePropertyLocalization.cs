using TeslaSolarCharger.Shared.Dtos.BaseConfiguration;

namespace TeslaSolarCharger.Shared.Localization.Registries.PropertyRegistries;

public class BaseConfigurationBasePropertyLocalization : PropertyLocalizationRegistry<BaseConfigurationBase>
{
    protected override void Configure()
    {
        Register(x => x.HomeBatteryPowerInversionUrl,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "HomeBatteryPowerInversion Url",
                "Use this if you have to dynamically invert the home battery power. Note: Only 0 and 1 are allowed as response. As far as I know this is only needed with Sungrow Inverters."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "HomeBatteryPowerInversion-URL",
                "Verwenden Sie diese Option, wenn Sie die Leistung der Heimbatterie dynamisch invertieren müssen. Hinweis: Als Antwort sind nur 0 und 1 erlaubt. Nach aktuellem Stand ist dies nur bei Sungrow-Wechselrichtern erforderlich."));

        Register(x => x.UpdateIntervalSeconds,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Power Change Interval",
                "Every x seconds it is checked if any power changes are required."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Intervall für Leistungsänderungen",
                "Alle x Sekunden wird geprüft, ob Leistungsänderungen erforderlich sind."));

        Register(x => x.SkipPowerChangesOnLastAdjustmentNewerThanSeconds,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Skip Power Changes On Last Adjustment Newer Than Seconds",
                "Be cautious when setting values below 25 seconds as this might result in unexpected behaviour as cars or charging stations might take some time to update the power."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Leistungsänderungen überspringen, wenn die letzte Anpassung neuer als Sekunden ist",
                "Seien Sie vorsichtig bei Werten unter 25 Sekunden, da Fahrzeuge oder Ladestationen möglicherweise Zeit benötigen, um die Leistung anzupassen."));

        Register(x => x.OcppMaxMeterValueIntervalSeconds,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Max. OCPP meter value interval",
                "OCPP charging stations are asked to send meter values every 5 seconds. If a charging station rejects that, the interval is raised in 5 second steps up to this value. This is also the interval of the clock aligned meter values. Power changes wait at least 3 times the interval of the slowest charging station (at least 15 s with managed OCPP charging stations). Changes take effect when the charging stations reconnect. Leave empty for the default (60 s)."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Max. OCPP-Messwertintervall",
                "OCPP-Ladestationen werden gebeten, alle 5 Sekunden Messwerte zu senden. Lehnt eine Ladestation das ab, wird das Intervall in 5-Sekunden-Schritten bis zu diesem Wert erhöht. Dies ist auch das Intervall der uhrzeitbasierten Messwerte. Leistungsänderungen warten mindestens das 3-Fache des Intervalls der langsamsten Ladestation (mit gesteuerten OCPP-Ladestationen mindestens 15 s). Änderungen wirken, sobald sich die Ladestationen neu verbinden. Leer lassen für den Standardwert (60 s)."));

        Register(x => x.PvValueUpdateIntervalSeconds,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Solar power refresh interval",
                null),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Aktualisierungsintervall für Solarleistung",
                null));

        Register(x => x.MinutesUntilSwitchOn,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Time with enough solar power until charging starts",
                null),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Zeit mit ausreichender Solarleistung bis zum Ladebeginn",
                null));

        Register(x => x.MinutesUntilSwitchOff,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Time without enough solar power until charging stops",
                null),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Zeit ohne ausreichende Solarleistung bis zum Ladeende",
                null));

        Register(x => x.PowerBuffer,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Power Buffer",
                "Set values higher than 0 to always have some overage (power to grid). Set values lower than 0 to always consume some power from the grid."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Leistungspuffer",
                "Werte über 0 sorgen für eine Einspeise-Reserve. Werte unter 0 führen dazu, dass immer etwas Netzleistung bezogen wird."));

        Register(x => x.AllowPowerBufferChangeOnHome,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Allow Power Buffer Change On Home",
                "If enabled, the configured power buffer is displayed on the home screen, including the option to directly change it."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Änderung des Leistungspuffers auf der Startseite erlauben",
                "Wenn aktiviert, wird der konfigurierte Leistungspuffer auf der Startseite angezeigt und kann dort direkt angepasst werden."));

        Register(x => x.PredictSolarPowerGeneration,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Predict Solar Power Generation",
                "If enabled, your home geofence location is transferred to the Solar4Car.com servers as well as to the servers of www.visualcrossing.com. At no point will your location data be linked with other data."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Solarenergieerzeugung vorhersagen",
                "Wenn aktiviert, wird Ihr Home-Geofence an die Server von Solar4Car.com sowie an www.visualcrossing.com übertragen. Ihre Positionsdaten werden dabei nie mit anderen Daten verknüpft."));

        Register(x => x.UsePredictedSolarPowerGenerationForChargingSchedules,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Use Predicted Solar Power Generation For Charging Schedules",
                "If enabled, when a target Soc is set not only grid prices but also estimated solar power generation is used to schedule charging."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Vorhergesagte Solarleistung für Ladepläne verwenden",
                "Wenn aktiviert und ein Ziel-Ladestand gesetzt ist, werden für die Ladeplanung neben den Netzpreisen auch die prognostizierte Solarleistung berücksichtigt."));

        Register(x => x.ShowEnergyDataOnHome,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Show Energy Data On Home",
                "This is in an early beta and might not behave like expected. Loading might take longer than 30 seconds or never load on low performance devices like Raspberry Pi 3. This will be fixed in a future update."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Energiedaten auf der Startseite anzeigen",
                "Diese Funktion befindet sich in einer frühen Beta-Phase und verhält sich eventuell nicht wie erwartet. Auf Geräten mit geringer Leistung (z. B. Raspberry Pi 3) kann das Laden länger als 30 Sekunden dauern oder fehlschlagen. Dies wird in einem zukünftigen Update behoben."));

        Register(x => x.TelegramBotKey,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Telegram Bot Key",
                null),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Telegram-Bot-Schlüssel",
                null));

        Register(x => x.TelegramChannelId,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Telegram Channel Id",
                null),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Telegram-Kanal-ID",
                null));

        Register(x => x.SendStackTraceToTelegram,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Send Stack Trace To Telegram",
                "If enabled detailed error information are sent via Telegram so developers can find the root cause. This is not needed for normal usage."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Stacktrace an Telegram senden",
                "Wenn aktiviert, werden detaillierte Fehlerinformationen per Telegram versendet, damit Entwickler die Ursache finden können. Für den normalen Betrieb ist das nicht erforderlich."));

        Register(x => x.TeslaMateDbServer,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "TeslaMate Database Host",
                null),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "TeslaMate-Datenbank-Host",
                null));

        Register(x => x.TeslaMateDbPort,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "TeslaMate Database Server Port",
                "You can use the internal port of the TeslaMate database container"),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "TeslaMate-Datenbankserver-Port",
                "Sie können den internen Port des TeslaMate-Datenbankcontainers verwenden."));

        Register(x => x.TeslaMateDbDatabaseName,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "TeslaMate Database Name",
                null),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "TeslaMate-Datenbankname",
                null));

        Register(x => x.TeslaMateDbUser,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "TeslaMate Database Username",
                null),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "TeslaMate-Datenbank-Benutzername",
                null));

        Register(x => x.TeslaMateDbPassword,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "TeslaMate Database Server Password",
                null),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "TeslaMate-Datenbank-Passwort",
                null));

        Register(x => x.MosquitoServer,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Mosquito servername",
                null),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Mosquitto-Servername",
                null));

        Register(x => x.HttpsAdditionalHostNames,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Additional host names and IP addresses",
                "One per line. Solar4Car adds the names and addresses it is opened with to its certificate automatically. Only add names it cannot see itself, e.g. the host's IP address when Solar4Car runs in a Docker bridge network."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Zusätzliche Hostnamen und IP-Adressen",
                "Einer pro Zeile. Solar4Car nimmt die Namen und Adressen, unter denen es geöffnet wird, automatisch in sein Zertifikat auf. Tragen Sie nur Namen ein, die es nicht selbst sieht, z. B. die IP-Adresse des Hosts, wenn Solar4Car in einem Docker-Bridge-Netzwerk läuft."));

        Register(x => x.MqttClientIdPrefix,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "MQTT Client ID Prefix",
                "For each MQTT client connection this is used as prefix for a randomized client ID"),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "MQTT-Client-ID Präfix",
                "Wird als Präfix einer zufälligen Client ID für jede MQTT Client Verbindung verwendet"));

        Register(x => x.DynamicHomeBatteryMinSoc,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Dynamic Home Battery Min Soc",
                "If enabled the Home Battery Min Soc is automatically set based on solar predictions to make sure the home battery is fully charged at the end of the day. This setting is only recommended after having solar predictions enabled for at least two weeks."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Dynamischer Mindest-Ladestand der Heimbatterie",
                "Wenn aktiviert, wird der minimale Ladestand der Heimbatterie automatisch anhand der Solarprognosen festgelegt, damit sie zum Tagesende voll ist. Diese Einstellung wird erst empfohlen, wenn die Solarprognosen mindestens zwei Wochen aktiv waren."));

        Register(x => x.HomeBatteryMinSoc,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Home Battery Minimum SoC",
                "Set the SoC your home battery should get charged to before cars start to use full power. Leave empty if you do not have a home battery"),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Minimaler Ladestand der Heimbatterie",
                "Legen Sie fest, bis zu welchem Ladestand die Heimbatterie geladen wird, bevor Fahrzeuge mit voller Leistung laden. Leer lassen, wenn keine Heimbatterie vorhanden ist."));

        Register(x => x.HomeBatteryMaxChargeSoc,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Home Battery Max Charge SoC",
                "When Solar4Car actively forces the home battery to charge, charging stops at this SoC to protect the battery from being overcharged."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Maximaler Lade-Ladestand der Heimbatterie",
                "Wenn Solar4Car das Laden der Heimbatterie aktiv erzwingt, wird das Laden bei diesem Ladestand gestoppt, um die Batterie vor Überladung zu schützen."));

        Register(x => x.HomeBatteryMinDynamicMinSoc,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Home Battery Min Dynamic Min Soc",
                "Lowest value the dynamic min SoC is ever set to. Grid price based home battery control also plans down to this SoC instead of the current dynamic min SoC."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Minimaler dynamischer Mindest-Ladestand der Heimbatterie",
                "Niedrigster Wert, auf den der dynamische Mindest-Ladestand gesetzt wird. Die netzpreisbasierte Heimbatteriesteuerung plant außerdem bis hinunter zu diesem Ladestand statt bis zum aktuellen dynamischen Mindest-Ladestand."));

        Register(x => x.HomeBatteryMaxDynamicMinSoc,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Home Battery Max Dynamic Min Soc",
                "Min SoC is never set higher than this value."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Maximaler dynamischer Mindest-Ladestand der Heimbatterie",
                "Der minimale Ladestand wird nie höher als dieser Wert gesetzt."));

        Register(x => x.DynamicMinSocCalculationBuffer,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Dynamic Min Soc Calculation Buffer",
                "Used to make sure your home battery does not run out of power even if weather predictions are not correct or your house uses more energy than anticipated."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Berechnungspuffer für dynamischen Mindest-Ladestand",
                "Sorgt dafür, dass die Heimbatterie nicht leer wird, selbst wenn Wetterprognosen falsch liegen oder der Energiebedarf höher als erwartet ist."));

        Register(x => x.ChargeHomeBatterySocBuffer,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Home Battery Grid Charge Buffer",
                "Share of the home battery capacity added to the predicted house consumption until solar power can supply the house again. Limits how much energy is charged from the grid into the home battery for the house; negative values charge less. Charging for planned car charging is not limited by this. If left empty, a well-tested default value is used. Leaving it empty is recommended."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Netzlade-Puffer der Heimbatterie",
                "Anteil der Heimbatteriekapazität, der zum prognostizierten Hausverbrauch addiert wird, bis Solarstrom das Haus wieder versorgen kann. Begrenzt, wie viel Energie für das Haus aus dem Netz in die Heimbatterie geladen wird; negative Werte laden weniger. Laden für geplantes Fahrzeugladen wird dadurch nicht begrenzt. Wenn leer, wird ein gut getesteter Standardwert verwendet. Es wird empfohlen, das Feld leer zu lassen."));

        Register(x => x.GridPriceBasedHomeBatteryControl,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Grid Price Based Home Battery Control",
                "Plans the home battery with grid prices until solar power can supply the house again: battery energy is saved for the most expensive hours, and in cheap hours the battery holds its charge or is charged from the grid if that is cheaper than buying grid power later (including the home battery usage costs). This covers the house as well as planned car charging from the grid. Requires a configured home battery control and grid prices."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Netzpreisbasierte Heimbatteriesteuerung",
                "Plant die Heimbatterie anhand der Netzpreise, bis Solarstrom das Haus wieder versorgen kann: Batterieenergie wird für die teuersten Stunden aufgespart, und in günstigen Stunden hält die Batterie ihren Ladestand oder wird aus dem Netz geladen, wenn das günstiger ist, als später Netzstrom zu kaufen (inklusive Nutzungskosten der Heimbatterie). Das gilt für das Haus und für geplantes Fahrzeugladen aus dem Netz. Benötigt eine konfigurierte Heimbatteriesteuerung und Netzpreise."));

        Register(x => x.HomeBatteryUsageCostsPerKwh,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Home Battery Usage Costs Per kWh",
                "Additional costs per kWh taken from the home battery, covering battery wear and charging losses. Used to decide if holding or grid charging the home battery is cheaper than using energy from the battery. Example: with 0.05 and a cheapest grid price of 0.18, energy from the battery is assumed to cost 0.23."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Nutzungskosten der Heimbatterie pro kWh",
                "Zusätzliche Kosten pro aus der Heimbatterie entnommener kWh für Batterieverschleiß und Ladeverluste. Wird verwendet, um zu entscheiden, ob Halten oder Netzladen der Heimbatterie günstiger ist als Energie aus der Batterie zu nutzen. Beispiel: Bei 0,05 und einem günstigsten Netzpreis von 0,18 werden für Energie aus der Batterie 0,23 angesetzt."));

        Register(x => x.ForceFullHomeBatteryBySunset,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Force Full Home Battery By Sunset",
                "If enabled, the system charges the home battery so it is full by sunset. If disabled, the system only ensures the battery does not run empty before the next sunrise."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Heimbatterie bis Sonnenuntergang vollständig laden erzwingen",
                "Wenn aktiviert, wird die Heimbatterie bis zum Sonnenuntergang vollständig geladen. Wenn deaktiviert, wird lediglich sichergestellt, dass die Batterie vor dem nächsten Sonnenaufgang nicht leerläuft."));

        Register(x => x.HomeBatteryChargingPower,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Home Battery Target charging power",
                "Set the power your home battery should charge with as long as SoC is below set minimum SoC. Leave empty if you do not have a home battery"),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Ziel-Ladeleistung der Heimbatterie",
                "Legen Sie die Leistung fest, mit der die Heimbatterie geladen wird, solange der Ladestand unter dem Mindestwert liegt. Leer lassen, wenn keine Heimbatterie vorhanden ist."));

        Register(x => x.HomeBatteryDischargingPower,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Home Battery target discharging power",
                "Used to discharge the home battery when option is set in either a charging target or directly at the car."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Ziel-Entladeleistung der Heimbatterie",
                "Wird verwendet, um die Heimbatterie zu entladen, wenn die Option entweder in einem Ladeziel oder direkt am Fahrzeug gesetzt ist."));

        Register(x => x.HomeBatteryUsableEnergy,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Home Battery Usable energy",
                "Set the usable energy your home battery has. It is used for charging and discharging until Solar4Car has learned from enough past charges and discharges how much energy it takes to charge the battery and how much it delivers; from then on the learned values are used instead."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Nutzbare Energie der Heimbatterie",
                "Geben Sie die nutzbare Energiemenge Ihrer Heimbatterie an. Sie wird fürs Laden und Entladen verwendet, bis Solar4Car aus genügend vergangenen Lade- und Entladevorgängen gelernt hat, wie viel Energie das Laden der Batterie braucht und wie viel sie abgibt; ab dann werden stattdessen die gelernten Werte verwendet."));

        Register(x => x.DischargeHomeBatteryToMinSocDuringDay,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Discharge Home Battery To Min Soc During Day",
                "When enabled Solar4Car discharges the home battery to its Min Soc after sunrise and before sunset. Note: Charging of cars is only started if minimum difference between actual home battery soc and min soc is at least 10%."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Heimbatterie tagsüber auf Mindest-Ladestand entladen",
                "Wenn aktiviert, entlädt Solar4Car die Heimbatterie zwischen Sonnenaufgang und Sonnenuntergang bis zum Mindest-Ladestand. Hinweis: Das Laden von Fahrzeugen startet erst, wenn die Differenz zwischen aktuellem und minimalem Ladestand mindestens 10 % beträgt."));

        Register(x => x.CarChargeLoss,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Car Charge Loss",
                "Energy lost when charging cars. Is used to calculate charging schedules based on battery capacity."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Ladeverlust des Fahrzeugs",
                "Energieverlust beim Laden der Fahrzeuge. Wird verwendet, um Ladepläne basierend auf der Batteriekapazität zu berechnen."));

        Register(x => x.UseLearnedUsableEnergy,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Learn usable energies from past charges",
                "Solar4Car measures how much energy changes the SoC of your cars and your home battery and uses the learned usable energy instead of the entered one once it is reliable. The entered values are kept and used again when this is switched off."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Nutzbare Energien aus vergangenen Ladungen lernen",
                "Solar4Car misst, wie viel Energie den Ladestand Ihrer Fahrzeuge und Ihrer Heimbatterie verändert, und verwendet die gelernte nutzbare Energie statt der eingegebenen, sobald sie zuverlässig ist. Die eingegebenen Werte bleiben erhalten und werden wieder verwendet, wenn dies ausgeschaltet wird."));

        Register(x => x.ChargingSwitchCosts,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Charging Switch Costs",
                "This value is used to reduce the number of charging starts and stops by artificially increasing the cost of short charging sessions. This way, during charge planning, continuous but slightly more expensive charging periods are preferred over cheaper, non-continuous ones. Set this value to 0 to ensure charging always occurs at the lowest-cost times."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Kosten für Ladeschaltungen",
                "Dieser Wert wird verwendet, um die Anzahl der Lade­starts und -stopps zu reduzieren, indem kurze Ladezeiten durch zusätzliche Kosten künstlich verteuert werden. Dadurch werden bei der Ladeplanung zusammenhängende, etwas teurere Ladezeiten gegenüber günstigeren, aber nicht zusammenhängenden Ladezeiten bevorzugt. Setzen Sie diesen Wert auf 0, damit stets zu den günstigsten Zeiten geladen wird."));

        Register(x => x.MaxCombinedCurrent,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Max combined current",
                "Set a value if you want to reduce the max combined used current per phase of all cars. E.g. if you have two cars each set to max 16A but your installation can only handle 20A per phase you can set 20A here. So if one car uses 16A per phase the other car can only use 4A per phase. Note: Power is distributed based on the set car priorities."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Maximaler Gesamtstrom",
                "Legen Sie einen Wert fest, um den maximalen Gesamtstrom pro Phase über alle Fahrzeuge zu begrenzen. Beispiel: Zwei Fahrzeuge sind jeweils auf 16 A eingestellt, die Installation erlaubt jedoch nur 20 A pro Phase – stellen Sie hier 20 A ein. Nutzt ein Fahrzeug 16 A, stehen dem anderen nur noch 4 A zur Verfügung. Hinweis: Die Leistung wird entsprechend der eingestellten Fahrzeugprioritäten verteilt."));

        Register(x => x.MaxInverterAcPower,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Max Inverter AC Power",
                "If you have a hybrid inverter that has more DC than AC power insert the maximum AC Power here. This is a very rare, so in most cases you can leave this field empty."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Maximale AC-Leistung des Wechselrichters",
                "Wenn Ihr Hybridwechselrichter mehr DC- als AC-Leistung besitzt, tragen Sie hier die maximale AC-Leistung ein. Dies ist selten erforderlich und kann in den meisten Fällen leer bleiben."));

        Register(x => x.GetVehicleDataViaBle,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Get data via BLE",
                "When enabled, Teslas with enabled BLE no longer stream data via Fleet Telemetry but are polled via BLE instead. Car presence is detected via BLE, so the car counts as at home as soon as it is in BLE range. The change is applied to a car when its car settings are saved. Does not affect cars with enabled tracking relevant fields. Leave undecided to use the default (enabled)."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Daten über BLE abrufen",
                "Wenn aktiviert, senden Teslas mit aktiviertem BLE keine Daten mehr über Fleet Telemetry, sondern werden über BLE abgefragt. Die Anwesenheit wird über BLE erkannt: Das Fahrzeug gilt als zu Hause, sobald es in BLE-Reichweite ist. Die Änderung wird für ein Fahrzeug übernommen, sobald dessen Fahrzeugeinstellungen gespeichert werden. Fahrzeuge mit aktivierten Tracking-relevanten Feldern sind nicht betroffen. Unentschieden lassen für den Standardwert (aktiviert)."));

        Register(x => x.BleDataRefreshIntervalSeconds,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "BLE data refresh interval (s)",
                "How often cars whose data is collected via BLE are polled. This runs independently of the charging cycle, so a car that is slow to answer or away can not delay the charging value calculation. Keep this clearly above the beacon scan window below, otherwise a scan for an absent car fills the whole interval. Leave empty to use the default (13 s)."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "BLE-Datenabrufintervall (s)",
                "Wie oft Fahrzeuge abgefragt werden, deren Daten über BLE erfasst werden. Dies läuft unabhängig vom Ladezyklus, sodass ein langsam antwortendes oder abwesendes Fahrzeug die Berechnung der Ladewerte nicht verzögern kann. Der Wert sollte deutlich über dem Beacon-Suchfenster weiter unten liegen, sonst füllt die Suche nach einem abwesenden Fahrzeug das gesamte Intervall. Leer lassen für den Standardwert (13 s)."));

        Register(x => x.BleSleepWindowMinutes,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "BLE sleep window (min)",
                "Minutes an idle car whose data is collected via BLE is not polled via the infotainment system so its standby timer can run out and it can fall asleep. Presence detection via BLE keeps running. When the window ends the car is polled once and, if still idle, a new window starts. Leave empty to use the default (13 min). Set to 0 to disable and poll every cycle like before."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "BLE-Schlaffenster (Min)",
                "Minuten, in denen ein inaktives Fahrzeug, dessen Daten über BLE abgerufen werden, nicht über das Infotainmentsystem abgefragt wird, damit sein Standby-Timer ablaufen und es einschlafen kann. Die Anwesenheitserkennung über BLE läuft weiter. Nach Ablauf des Fensters wird das Fahrzeug einmal abgefragt und, falls weiterhin inaktiv, startet ein neues Fenster. Leer lassen für den Standardwert (13 Min). 0 deaktiviert die Funktion und fragt wie bisher in jedem Zyklus ab."));

        Register(x => x.BleSleepStabilityMinutes,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "BLE sleep stability (min)",
                "Minutes the car must stay unchanged (all doors, frunk and trunk closed and unchanged, no occupant, and no change of the plugged in state or charge limit) before a BLE sleep window starts. Also applies after cancelling a sleep attempt. Leave empty to use the default (5 min)."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "BLE-Schlafstabilität (Min)",
                "Minuten, die das Fahrzeug unverändert bleiben muss (alle Türen, Frunk und Kofferraum geschlossen und unverändert, keine Person im Fahrzeug, keine Änderung des Einsteckzustands oder des Ladelimits), bevor ein BLE-Schlaffenster startet. Gilt auch nach dem Abbrechen eines Schlafversuchs. Leer lassen für den Standardwert (5 Min)."));

        Register(x => x.BlePresenceMaxAgeSeconds,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "BLE presence max age (s)",
                "How long ago a car may last have been heard and still count as being at home. Both its Bluetooth announcements and every command it answered count, which matters because a Tesla goes completely silent while Solar4Car is connected to it - the two sources cover exactly the periods the other cannot. Measured on real cars, a parked car is normally heard several times a second, so this value has a lot of headroom; raise it only if cars are reported as out of range while standing at home. A car not heard for this long is set to away. Leave empty to use the default (180 s)."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "BLE-Anwesenheit maximales Alter (s)",
                "Wie lange ein Fahrzeug zuletzt gehört worden sein darf, um noch als zu Hause zu gelten. Dabei zählen sowohl seine Bluetooth-Meldungen als auch jeder beantwortete Befehl. Das ist wichtig, weil ein Tesla vollständig verstummt, solange Solar4Car mit ihm verbunden ist - die beiden Quellen decken also genau die Zeiträume ab, die die jeweils andere nicht abdeckt. An echten Fahrzeugen gemessen wird ein geparktes Fahrzeug normalerweise mehrmals pro Sekunde gehört, dieser Wert hat also viel Reserve; erhöhen Sie ihn nur, wenn Fahrzeuge als außer Reichweite gemeldet werden, obwohl sie zu Hause stehen. Ein Fahrzeug, das so lange nicht gehört wurde, gilt als weggefahren. Leer lassen für den Standardwert (180 s)."));

        Register(x => x.UseBleDebug,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "BLE debug logging",
                "Let the BLE container log its detailed communication with the cars. Only enable while troubleshooting a BLE problem: the logs grow very large. Changing this restarts the worker process of a Bluetooth adapter the next time a car on that adapter is contacted, which briefly interrupts the connection to that car."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "BLE-Debug-Protokollierung",
                "Lässt den BLE-Container die detaillierte Kommunikation mit den Fahrzeugen protokollieren. Nur zur Fehlersuche aktivieren, da die Protokolle sehr groß werden. Eine Änderung startet den Worker-Prozess eines Bluetooth-Adapters neu, sobald das nächste Fahrzeug auf diesem Adapter kontaktiert wird, wodurch die Verbindung zu diesem Fahrzeug kurz unterbrochen wird."));

        Register(x => x.PersistFileLogLevel,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Keep file log level after restart",
                "When enabled, the file log level selected on the Support page is kept and applied again after a restart. Otherwise every restart sets it back to Fatal. Detailed levels like Verbose or Debug create large log files, which are kept for two days. Leave undecided to use the default (not kept)."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Datei-Protokollebene nach Neustart beibehalten",
                "Wenn aktiviert, wird die auf der Support-Seite gewählte Datei-Protokollebene gespeichert und nach einem Neustart wieder angewendet. Andernfalls wird sie bei jedem Neustart auf Fatal zurückgesetzt. Detaillierte Ebenen wie Verbose oder Debug erzeugen große Protokolldateien, die zwei Tage aufbewahrt werden. Unentschieden lassen für den Standardwert (nicht beibehalten)."));

        Register(x => x.UseTeslaMateIntegration,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Use TeslaMate Integration",
                "When you use TeslaMate you can enable this so calculated charging costs from Solar4Car are set in TeslaMate. Note: The charging costs in TeslaMate are only updated every 24 hours."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "TeslaMate-Integration verwenden",
                "Wenn Sie TeslaMate nutzen, können Sie hier aktivieren, dass die von Solar4Car berechneten Ladekosten in TeslaMate übernommen werden. Hinweis: Die Kosten werden in TeslaMate nur alle 24 Stunden aktualisiert."));

        Register(x => x.UseTeslaMateAsDataSource,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Use TeslaMate as Data Source",
                "If enabled TeslaMate MQTT is used as datasource. If disabled Tesla API is directly called. Note: If you use Solar4Car without TeslaMate the setting here does not matter. Then the Tesla API is used always."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "TeslaMate als Datenquelle nutzen",
                "Wenn aktiviert, wird TeslaMate MQTT als Datenquelle verwendet. Wenn deaktiviert, ruft Solar4Car direkt die Tesla-API auf. Hinweis: Wird Solar4Car ohne TeslaMate betrieben, hat diese Einstellung keine Wirkung – es wird immer die Tesla-API genutzt."));

        Register(x => x.HomeGeofenceRadius,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Home Radius",
                "Increase or decrease the radius of the home geofence. Note: Values below 50m are not recommended"),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Radius Zuhause",
                "Erhöhen oder verringern Sie den Radius des Home-Geofences. Hinweis: Werte unter 50 m werden nicht empfohlen."));

        Register(x => x.MaxModbusErrorBackoffDuration,
            new PropertyLocalizationTranslation(LanguageCodes.English,
                "Max Modbus Error Backoff Duration",
                "Time to wait before retrying after a modbus error occurred. Note: This backoff duration is increased exponentially."),
            new PropertyLocalizationTranslation(LanguageCodes.German,
                "Maximale Modbus-Fehler-Wartezeit",
                "Wartezeit vor einem erneuten Versuch nach einem Modbus-Fehler. Hinweis: Diese Wartezeit erhöht sich exponentiell."));
    }
}
