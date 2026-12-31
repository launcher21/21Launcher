# 21Launcher

**English** · [Deutsch](README.de.md)

**The Android launcher with a built-in smart home hub.**
Home screen, information, media, navigation and device control in one app – clear, customizable and preferably local on your home network.

[![Release](https://img.shields.io/github/v/release/launcher21/21Launcher?include_prereleases&label=Release)](https://github.com/launcher21/21Launcher/releases)
[![License: GPL-3.0](https://img.shields.io/badge/License-GPL--3.0-blue.svg)](LICENSE)
![Android 9+](https://img.shields.io/badge/Android-9%2B-green.svg)

The app is available in English, German, Dutch and French. See also the [product page](https://21launcher.de/).

## Screenshots

<p align="center">
  <img src="website/assets/screenshots/en/home-342.webp" alt="Home screen" height="480">
  <img src="website/assets/screenshots/en/info-342.webp" alt="Info and calendar" height="480">
  <img src="website/assets/screenshots/en/devices-342.webp" alt="Smart home" height="480">
  <img src="website/assets/screenshots/en/media-342.webp" alt="Media" height="480">
</p>
<p align="center">
  <img src="website/assets/screenshots/en/tablet-home.webp" alt="Home screen on a tablet" width="47%">
  <img src="website/assets/screenshots/en/tablet-devices.webp" alt="Smart home on a tablet" width="47%">
</p>

## Features

- **Home screen** – clock, weather, favorites and freely placeable tiles
- **Info & calendar** – appointments, news (RSS), public holidays
- **Media** – music (Spotify Premium, with your own free Client ID), internet radio (also in Android Auto), free TV, photos
- **Navigation** – maps, routing and nearby search with OpenStreetMap or, optionally, Google Maps
- **Smart home** – Shelly, Home Assistant, Matter, WLED, Philips Hue, WiZ, Govee, SwitchBot, tado°; lights, switches, climate, sensors, cameras, energy, groups, sensor alerts
- **Wall display mode** – turns the screen on and off on a schedule, ideal for a wall-mounted tablet
- **Data transfer & backup** – encrypted export of all settings and credentials
- No tracking, no ads, no server of its own – all data stays on your device

## Download

| Source | Status |
|---|---|
| [GitHub Releases](https://github.com/launcher21/21Launcher/releases) (APK) | available |
| Google Play | *in preparation* |

Both contain the same app. At the first start you choose OpenStreetMap or Google Maps.

Minimum requirement: Android 9 (API 28).

## Build

Prerequisites: .NET 11 SDK with the `android` and `maui-android` workloads, JDK 21, Android SDK (API 36).

```powershell
# Create the API key files (gitignored)
Copy-Item Launcher21\Resources\values\secrets_template.xml Launcher21\Resources\values\secrets.xml
Copy-Item Launcher21\Resources\values\secrets_template.xml Launcher21\Resources\values\secrets_debug.xml

# Signing for debug and release (your own keystore outside the repo, alias "launcher21")
$env:LAUNCHER21_KEYSTORE = "C:\path\to\launcher21.keystore"
$env:LAUNCHER21_KEYSTORE_PASS = "…"

# Debug build
dotnet build Launcher21\Launcher21.csproj -c Debug

# Release (app bundle; add -p:AndroidPackageFormat=apk for an APK)
dotnet publish Launcher21\Launcher21.csproj -c Release
```

Empty keys are allowed: you can enter your own HERE key in the app, and other features that depend on a missing key are unavailable.

| Configuration | Secrets files | Notes |
|---|---|---|
| `Debug` | `secrets.xml`, `secrets_debug.xml` | same keystore as release |
| `Release` | `secrets.xml` | AOT, R8 |

**Google Maps** (optional): the map is offered when `google_maps_api_key` is set in `secrets.xml` and Google Play services are available. Restrict this bundled key to the *Maps SDK for Android* and to your package name and signing certificate. Google place search and routes (Places API (New), Routes API) use only the key a user enters in the app; without it they run on OpenStreetMap services.

Releases are built with GitHub Actions: a `v*` tag triggers the [`release.yml`](.github/workflows/release.yml) workflow, which signs the APK and publishes it as a GitHub release.

## Contributing

Please report bugs and suggestions as an [issue](https://github.com/launcher21/21Launcher/issues). Pull requests are welcome; project notes (in German) are in [`docs/`](docs/).

## Support

21Launcher is free and ad-free. If you would like to support further development: [paypal.me/21Launcher](https://www.paypal.me/21Launcher). Donations are voluntary and do not unlock any features.

## Legal

- [Legal notice](https://21launcher.de/legal.html) · [Privacy policy](https://21launcher.de/privacy.html)
- Trademarks and product names (Shelly, Philips Hue, Spotify, Google, Android …) are the property of their respective owners; 21Launcher is not affiliated with these companies.
- **Smart home and sensors:** 21Launcher is not a safety system. Switching commands, displayed states and warnings may fail, be delayed or be wrong. Do not rely on it where people or property could be at risk. You use these functions at your own responsibility; statutory liability remains unaffected.


## License

21Launcher is free software under the [GNU General Public License v3.0](LICENSE).
Copyright © 2025–2026 Stefan Vogt.

The copyright holder grants an [additional permission](GPL-linking-exception.txt) under GPL section 7 to combine the app with the Google Maps, Places, Play services and Play Billing libraries.
Third-party components and fonts are listed with their license texts in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
