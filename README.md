# 21Launcher

**Der Android-Launcher mit integrierter Smart-Home-Zentrale.**
Startbildschirm, Informationen, Medien, Navigation und Gerätesteuerung in einer App – übersichtlich, anpassbar und bevorzugt lokal im Heimnetz.

[![Release](https://img.shields.io/github/v/release/launcher21/Launcher21?include_prereleases&label=Release)](https://github.com/launcher21/Launcher21/releases)
[![Lizenz: GPL-3.0](https://img.shields.io/badge/Lizenz-GPL--3.0-blue.svg)](LICENSE)
![Android 9+](https://img.shields.io/badge/Android-9%2B-green.svg)

> *English:* 21Launcher is an Android launcher with a built-in smart home hub (Shelly, Home Assistant, Matter, WLED, Philips Hue, WiZ, Govee and more). The app UI is available in English, German, Dutch and French. See the [English product page](website/en/index.html) and the [privacy policy](website/en/privacy.html).

## Funktionen

- **Startseite** – Uhr, Wetter, Favoriten und frei platzierbare Kacheln
- **Info & Kalender** – Termine, Nachrichten (RSS), Feiertage
- **Medien** – Musik (Spotify), Internetradio, Free-TV, Fotos
- **Navigation** – Karten, Routing und Umgebungssuche auf OpenStreetMap-Basis
- **Smart Home** – Shelly, Home Assistant, Matter, WLED, Philips Hue, WiZ, Govee, SwitchBot, tado°; Licht, Schalter, Klima, Sensoren, Kameras, Energie, Gruppen, Sensorwarnungen
- **Wanddisplay-Modus** – Bildschirm nach Zeitplan ein-/ausschalten, ideal für ein Tablet an der Wand
- **Datenübertragung & Backup** – verschlüsselter Export aller Einstellungen und Zugangsdaten
- Kein Tracking, keine Werbung, kein eigener Server – alle Daten bleiben auf dem Gerät

## Download

| Variante | Bezug | Unterschiede |
|---|---|---|
| **Ohne Google-Dienste** | [GitHub Releases](https://github.com/launcher21/Launcher21/releases) (APK) | OpenStreetMap-Karten, Spende per PayPal |
| **Google Play** | *in Vorbereitung* | zusätzlich Google Maps / Places, Spende per In-App-Kauf |

Mindestvoraussetzung: Android 9 (API 28).

## Build

Voraussetzungen: .NET 11 SDK mit Workloads `android` und `maui-android`, JDK 21, Android SDK (API 36).

```powershell
# API-Schlüssel anlegen (gitignored)
Copy-Item Launcher21\Resources\values\secrets_template.xml Launcher21\Resources\values\secrets.xml
Copy-Item Launcher21\Resources\values\secrets_template.xml Launcher21\Resources\values\secrets_debug.xml
Copy-Item Launcher21\Resources\values\secrets_template.xml Launcher21\Resources\values\secrets_withoutgoogle.xml

# Signatur für Debug und Release (eigener Keystore außerhalb des Repos, Alias "launcher21")
$env:LAUNCHER21_KEYSTORE = "C:\pfad\zu\launcher21.keystore"
$env:LAUNCHER21_KEYSTORE_PASS = "…"

# Debug-Build
dotnet build Launcher21\Launcher21.csproj -c Debug

# Release ohne Google-Dienste
dotnet publish Launcher21\Launcher21.csproj -c ReleaseWithoutGoogle
```

Leere Schlüssel sind erlaubt – betroffene Funktionen (Wetter, Spotify, Pexels, HERE, Google Maps, Hue-Fernzugriff) deaktivieren sich dann automatisch.

| Konfiguration | Secrets-Datei | Besonderheiten |
|---|---|---|
| `Debug` | `secrets_debug.xml` | gleicher Keystore wie Release, PayPal-Button sichtbar |
| `ReleaseWithoutGoogle` | `secrets_withoutgoogle.xml` | `WITHOUT_GOOGLE` definiert, `AndroidManifestWithoutGoogle.xml`, keine Google-SDKs |
| `ReleaseWithGoogle` | `secrets.xml` | Google Maps, Play Billing, AOT |

Releases werden per GitHub Actions gebaut: ein Tag `v*` löst den Workflow [`release.yml`](.github/workflows/release.yml) aus, der die `ReleaseWithoutGoogle`-APK signiert und als GitHub-Release veröffentlicht.

## Mitwirken

Fehler und Vorschläge bitte als [Issue](https://github.com/launcher21/Launcher21/issues) melden. Pull Requests sind willkommen; Hinweise zu Projektkonventionen stehen in [`.github/copilot-instructions.md`](.github/copilot-instructions.md) und unter [`docs/`](docs/).

## Unterstützen

21Launcher ist kostenlos und werbefrei. Wer die Weiterentwicklung unterstützen möchte: [paypal.me/21Launcher](https://www.paypal.me/21Launcher). Spenden sind freiwillig und schalten keine Funktionen frei.

## Rechtliches

- [Impressum](website/impressum.html) · [Datenschutzerklärung](website/datenschutz.html) · [Privacy Policy (EN)](website/en/privacy.html)
- Marken- und Produktnamen (Shelly, Philips Hue, Spotify, Google, Android …) sind Eigentum der jeweiligen Rechteinhaber; 21Launcher steht in keiner Verbindung zu diesen Unternehmen.

## Lizenz

21Launcher ist freie Software unter der [GNU General Public License v3.0](LICENSE).
Copyright © 2025–2026 Stefan Vogt.
