# 21Launcher

[English](README.md) · **Deutsch**

**Der Android-Launcher mit integrierter Smart-Home-Zentrale.**
Startbildschirm, Informationen, Medien, Navigation und Gerätesteuerung in einer App – übersichtlich, anpassbar und bevorzugt lokal im Heimnetz.

[![Release](https://img.shields.io/github/v/release/launcher21/21Launcher?include_prereleases&label=Release)](https://github.com/launcher21/21Launcher/releases)
[![Lizenz: GPL-3.0](https://img.shields.io/badge/Lizenz-GPL--3.0-blue.svg)](LICENSE)
![Android 9+](https://img.shields.io/badge/Android-9%2B-green.svg)

Die App-Oberfläche gibt es auf Deutsch, Englisch, Niederländisch und Französisch. Mehr auf der [Produktseite](https://21launcher.de/de/).

## Screenshots

<p align="center">
  <img src="website/assets/screenshots/de/home-342.webp" alt="Startseite" height="480">
  <img src="website/assets/screenshots/de/info-342.webp" alt="Info und Kalender" height="480">
  <img src="website/assets/screenshots/de/devices-342.webp" alt="Smart Home" height="480">
  <img src="website/assets/screenshots/de/media-342.webp" alt="Medien" height="480">
</p>
<p align="center">
  <img src="website/assets/screenshots/de/tablet-home.webp" alt="Startseite auf dem Tablet" width="47%">
  <img src="website/assets/screenshots/de/tablet-devices.webp" alt="Smart Home auf dem Tablet" width="47%">
</p>

## Funktionen

- **Startseite** – Uhr, Wetter, Favoriten und frei platzierbare Kacheln
- **Info & Kalender** – Termine, Nachrichten (RSS), Feiertage
- **Medien** – Musik (Spotify Premium, mit eigener kostenloser Client-ID), Internetradio (auch in Android Auto), Free-TV, Fotos
- **Navigation** – Karten, Routing und Umgebungssuche mit OpenStreetMap oder wahlweise Google Maps
- **Smart Home** – Shelly, Home Assistant, Matter, WLED, Philips Hue, WiZ, Govee, SwitchBot, tado°; Licht, Schalter, Klima, Sensoren, Kameras, Energie, Gruppen, Sensorwarnungen
- **Wanddisplay-Modus** – Bildschirm nach Zeitplan ein-/ausschalten, ideal für ein Tablet an der Wand
- **Datenübertragung & Backup** – verschlüsselter Export aller Einstellungen und Zugangsdaten
- Kein Tracking, keine Werbung, kein eigener Server – alle Daten bleiben auf dem Gerät

## Download

| Bezug | Stand |
|---|---|
| [GitHub Releases](https://github.com/launcher21/21Launcher/releases) (APK) | verfügbar |
| Google Play | *in Vorbereitung* |

Beides ist dieselbe App. Beim ersten Start wählst du zwischen OpenStreetMap und Google Maps.

Mindestvoraussetzung: Android 9 (API 28).

## Build

Voraussetzungen: .NET 11 SDK mit Workloads `android` und `maui-android`, JDK 21, Android SDK (API 36).

```powershell
# API-Schlüssel anlegen (gitignored)
Copy-Item Launcher21\Resources\values\secrets_template.xml Launcher21\Resources\values\secrets.xml
Copy-Item Launcher21\Resources\values\secrets_template.xml Launcher21\Resources\values\secrets_debug.xml

# Signatur für Debug und Release (eigener Keystore außerhalb des Repos, Alias "launcher21")
$env:LAUNCHER21_KEYSTORE = "C:\pfad\zu\launcher21.keystore"
$env:LAUNCHER21_KEYSTORE_PASS = "…"

# Debug-Build
dotnet build Launcher21\Launcher21.csproj -c Debug

# Release (App-Bundle; für eine APK -p:AndroidPackageFormat=apk ergänzen)
dotnet publish Launcher21\Launcher21.csproj -c Release
```

Leere Schlüssel sind erlaubt: Der HERE-Key lässt sich in der App selbst eintragen, andere Funktionen mit fehlendem Schlüssel stehen nicht zur Verfügung.

| Konfiguration | Secrets-Dateien | Besonderheiten |
|---|---|---|
| `Debug` | `secrets.xml`, `secrets_debug.xml` | gleicher Keystore wie Release |
| `Release` | `secrets.xml` | AOT, R8 |

**Google Maps** (optional): Die Karte wird angeboten, wenn `google_maps_api_key` in `secrets.xml` gesetzt ist und Google-Play-Dienste verfügbar sind. Beschränke diesen mitgelieferten Schlüssel auf das *Maps SDK for Android* sowie auf Paketname und Signaturzertifikat. Googles Ortssuche und Routen (Places API (New), Routes API) verwenden nur den Schlüssel, den Nutzer in der App eintragen; ohne ihn laufen sie über OpenStreetMap-Dienste.

Releases werden per GitHub Actions gebaut: ein Tag `v*` löst den Workflow [`release.yml`](.github/workflows/release.yml) aus, der die APK signiert und als GitHub-Release veröffentlicht.

## Mitwirken

Fehler und Vorschläge bitte als [Issue](https://github.com/launcher21/21Launcher/issues) melden. Pull Requests sind willkommen; Hinweise zum Projekt stehen unter [`docs/`](docs/).

## Unterstützen

21Launcher ist kostenlos und werbefrei. Wer die Weiterentwicklung unterstützen möchte: [paypal.me/21Launcher](https://www.paypal.me/21Launcher). Spenden sind freiwillig und schalten keine Funktionen frei.

## Rechtliches

- [Impressum](https://21launcher.de/de/impressum.html) · [Datenschutzerklärung](https://21launcher.de/de/datenschutz.html) · [Privacy Policy (EN)](https://21launcher.de/privacy.html)
- Marken- und Produktnamen (Shelly, Philips Hue, Spotify, Google, Android …) sind Eigentum der jeweiligen Rechteinhaber; 21Launcher steht in keiner Verbindung zu diesen Unternehmen.
- **Smart Home und Sensoren:** 21Launcher ist kein Sicherheitssystem. Schaltbefehle, angezeigte Zustände und Warnungen können ausfallen, verzögert oder falsch sein. Verlasse dich nicht darauf, wenn Personen oder Sachen gefährdet sein können. Die Nutzung erfolgt auf eigene Verantwortung; die gesetzliche Haftung bleibt unberührt.


## Lizenz

21Launcher ist freie Software unter der [GNU General Public License v3.0](LICENSE).
Copyright © 2025–2026 Stefan Vogt.

Der Urheber erteilt nach GPL Abschnitt 7 eine [zusätzliche Erlaubnis](GPL-linking-exception.txt), die App mit den Bibliotheken für Google Maps, Places, Play-Dienste und Play Billing zu kombinieren.
Drittanbieter-Komponenten und Schriftarten stehen mit ihren Lizenztexten in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
