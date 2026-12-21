# Neue Gerätequelle (Hersteller/Plattform) anbinden

Ziel: UI, Kacheln, Effekte, Presets und Warnungen kennen **keine** Hersteller. Alles Quellspezifische liegt im Provider.

## 1. Quelle registrieren
- `DeviceSourceType` um den neuen Wert erweitern.
- Discovery/Polling/Push im eigenen `DevicesData<Quelle>.cs` implementieren. Quellabfragen (`SourceType == ...`) sind **nur** in Transport-, Discovery- und API-Code erlaubt.

## 2. Capability-Provider
In `DevicesDataCapabilityProviders.cs` eine Klasse `<Quelle>Capabilities : DeviceCapabilityProvider` anlegen und in `_capabilityProviders` (`DevicesDataCapabilities.cs`) eintragen. Nur benötigte Methoden überschreiben:

| Bereich | Methoden |
|---|---|
| Anzeige | `GetSourceDisplayName`, `CanShareDevice` |
| Funktion | `GetFunction`, `GetLevel/SetLevel`, `GetModes/SetMode`, `GetOscillating`, `GetVolume`, `GetValvePosition`, `CanStopCover/StopCover`, `GetTargetTemperatureRange` |
| Aktionen | `SupportsAction`, `ActionRequiresCode`, `RunAction` |
| Licht | `SupportsColor`, `SupportsEffects`, `SupportsGroupEffects`, `SupportsCustomEffects`, `GetNativeEffects`, `ApplyNativeEffect`, `StopNativeEffect` |
| Segmente | `SupportsSegments`, `GetEffectSegmentCount`, `GetEffectZones`, `GetEffectSegmentLayoutAsync` |
| Presets | `SupportsColorPresets`, `HasOwnPresetList`, `LoadPresets`, `IsPresetForDevice`, `SupportsDynamicPresets` |
| Sonstiges | `CanControlOffline`, `SupportsLightTypeSelection` |

## 3. Sensoren
- Typen ausschließlich über `SensorTypes`-Konstanten setzen (native Namen im Provider darauf abbilden).
- `SensorItem.Value` = Rohwert, invariant formatiert, in der **kanonischen Einheit** (`SensorTypes.GetCanonicalUnit`: °C, hPa, mm, W, Wh, V, %, lx).
- Liefert die Quelle imperiale Werte (z. B. °F), im Provider nach metrisch umrechnen (`UnitsService.ToCelsius`).
- Anzeige/Umrechnung für den Nutzer erfolgt zentral über `SensorItem.FullValue` → `UnitsService.ToDisplay`. Numerischer Zugriff über `SensorItem.NumericValue`.
- Hauptwert des Geräts (Kachel) **nie** direkt in `DeviceItem.SensorValue` schreiben, sondern:
  - `device.SetSensorReading(wert, kanonischeEinheit, format)` für Messwerte (setzt `SensorRawValue`/`SensorUnit`, erzeugt Anzeigetext),
  - `device.SetSensorText(text)` für Zustände/Texte,
  - `device.ApplyMainSensor(sensor)` zur Übernahme eines Sensors.
- Bei Wechsel metrisch/imperial baut `DataPoolDevices.RefreshSensorDisplays()` alle Anzeigetexte aus den Rohwerten neu auf.

## 4. Gerätetypen
Vorhandene `DeviceType`-Werte nutzen (z. B. `Fan`, `TRV`, `Climate`/`WaterHeater` bleiben getrennt). Neue Typen nur, wenn Semantik fehlt.

## 5. Checkliste
- [ ] Keine `SourceType`-Abfrage in UI/Settings/Kacheln
- [ ] Sensorwerte kanonisch + `SensorTypes`
- [ ] Build erfolgreich, Gerät im Testbetrieb geprüft
