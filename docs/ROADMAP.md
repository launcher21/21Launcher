# Roadmap / Geplante Erweiterungen

## Neue Gerätequelle: Tasmota (geplant)

Ziel: eine einheitliche Quelle `DeviceSourceType.Tasmota` für alle Geräte mit Tasmota-Firmware (ESP8266/ESP32).

### API (lokal, HTTP)
- `http://<ip>/cm?cmnd=Status 0` – Name, Modul, Relais, Sensoren, Energie (JSON)
- Befehle über denselben Endpunkt (optional `user`/`password`): `Power<n> On|Off|Toggle`, `Dimmer <0-100>`, `Color <r,g,b>`, `CT <153-500>`, `HSBColor`, `ShutterPosition<n> <0-100>`, `FanSpeed`
- Discovery: Netzwerk-Scan (HTTP-Probe, vorhandene Erkennung in `MatterDeviceIdentifier` nutzen); mDNS nur ESP32

### Automatisches Mapping anhand Status-Antwort
- Relais (`POWER1..n`) → Schalter/Steckdose, mit Leistungsmessung falls `ENERGY` vorhanden
- `Dimmer`/`Color`/`CT` → Licht (dimmbar, RGB, CCT)
- Shutter-Modul → Rollladen
- `SENSOR`-Block (Temperatur, Feuchte, Bewegung, Kontakt, Helligkeit) → Sensoren
- Lüfter (`FanSpeed`) → Lüfter

### Vorerst ausgeklammert
- Zigbee über Tasmota (ZBBridge)
- IR-/RF-Bridges

### Hinweise
- Darstellung/Verhalten muss wie bei allen Quellen über die bestehenden Gerätetypen laufen (gilt für alle Quellen).
- Settings-Dialog nach den einheitlichen Launcher21-Regeln (Unterüberschriften, Einrückung, „Abbrechen“ zuletzt).

## Weitere Kandidaten
- Tuya / Smart Life (Cloud-API, optional lokaler Zugriff mit `localKey`) – deckt die meisten günstigen WLAN-Steckdosen ab
- TP-Link Kasa / Tapo
