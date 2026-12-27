<p align="center"><img src="assets/banner.jpg" alt="LinkPulse" width="100%"></p>

<p align="center"><b>English</b> · <a href="README.es.md">Español</a></p>

# LinkPulse

**Nintendo Switch and Switch 2 presence for Discord.** Pick the game you're playing and it appears on your Discord profile with its cover art and play time. For Windows and Android, free and open source.

[Download](../../releases/latest) · [What's new](CHANGELOG.md) · [User guide (Spanish)](docs/GUIA.md) · [License](LICENSE)

- [What it includes](#what-it-includes)
- [How it works](#how-it-works)
- [Install and get started](#install-and-get-started)
- [If your game doesn't show up](#if-your-game-doesnt-show-up)
- [Privacy](#privacy)
- [For developers](#for-developers)

## What it includes

### On your Discord profile

- Game title, cover art, console and elapsed time, through Discord's official Rich Presence.
- **Profiles you switch with one tap**: Full, Low key, With friends, or your own, with the text you write and a preview.
- If you like: docked or handheld mode, number of players, a short message, hours played, your Nintendo friend code and a small image on the cover.
- **Settings for one game**: its own profile, mode and message.
- Works with your Discord account connected, without having the Discord app open, or with the Discord app and no account connected.
- Pause, resume or switch games at any time. A session you forget to stop ends on its own after the hours you choose.

### Games

- **More than 20,000 Switch and Switch 2 games**, with instant search, filters and favorites.
- **New releases on their own**: both apps check Nintendo's website twice a day, without updating LinkPulse. There are sections for what is new and what is coming soon.
- **Your own lists**, with an icon and a color, and filters you can save.
- **Three views**: grid, compact list and large covers.
- **Add your own games** if one is missing.
- **Game cards**: backlog, playing, finished or dropped, your rating from one to five stars and private notes.
- **The whole catalog offline, if you want**: update it the quick way, or download every cover to keep it on your device, about 1.6 GB on Windows and 550 MB on Android. If the connection drops it continues on its own, and later updates only download what is missing. Saved covers show at once, even when you scroll fast.

### Your history

- **Day by day**, with the total of each day, or **by game**: open one to see every day you played it and for how long.
- Your last seven days in a chart, total time, streak and longest session.
- Delete one session or the whole history.

### Windows and Android together

- Use the phone as a remote for the PC, or on its own with the PC turned off. Pairing takes one QR code.
- When they connect, both keep the same history, favorites, game cards, lists, profiles and saved themes.
- Move the session in progress from one to the other without losing its time.
- On Android, a notification with pause and stop, and a Quick Settings button to stop your game or go back to the last one without opening the app.
- On Windows, a tray icon with your latest games, keyboard shortcuts and start with Windows.

### Your console on the PC, without OBS (experimental, Windows)

- See and hear your console from an HDMI capture card inside LinkPulse, up to 4K at 60 Hz or 1440p at 120 Hz if your card, computer and display allow it.
- Picture presets and controls, color options, HDR10, and your choice of speakers and sound delay.
- Full screen, or a mini window on top of everything else.
- Photos, and clips of the last 15 to 120 seconds, saved in a folder for each game.

### Optional capture card support

- Tells docked from handheld, and can end the activity when the console is turned off.
- You don't need a capture card for anything else in LinkPulse.

### Your style

- Light, dark or black theme, 17 color schemes, a color taken from the cover of the game you are playing, or your own.
- Plain, gradient or cover background, three cover sizes, and animations you can slow down, speed up or turn off.
- **Save your themes** and share them as a code or a file.
- Corners, panel transparency and text size.
- **Your home page**: choose its blocks and their order.
- Six app icons on Android.
- English and Spanish, following your system's language.

### Updates and backups

- LinkPulse tells you when there is a new version. On Windows, it can download, check and install it for you.
- On Windows, save a backup of your history, game cards, lists, profiles, settings, favorites and games to move them to another PC.

## How it works

You choose the game. LinkPulse does not connect to your console, read your Nintendo account or detect which game is running: Nintendo offers no public way to do that.

- It never asks for your Nintendo password, and never sees your Discord password: you sign in on Discord's official page.
- It does not use self-bots or modify the console.
- With a capture card, it only checks whether there is a signal. The image is never analyzed. Photos and clips are saved only when you ask.

## Install and get started

| | Requirements | File in [Releases](../../releases/latest) |
|---|---|---|
| **Windows** | Windows 11 | `LinkPulse-Setup-X.Y.Z.exe` |
| **Android** | Android 8 or later | `LinkPulse-Android-X.Y.Z.apk` |

1. Install it. The files are not commercially signed, so Windows SmartScreen and Android may show a warning.
2. Press **Connect to Discord** and sign in, or just open the Discord app if you'd rather not connect your account.
3. Pick a game. That's it.

**To pair your phone:** on the PC, open **Settings > Phone**, allow control from paired phones and press the pairing button. On the phone, open **Settings > Your PC** and scan the code. Both must be on the same Wi-Fi network.

**To update:** on Windows, press **Update** when LinkPulse tells you. On Android, or by hand, install the new version over the old one. Your data is kept.

## If your game doesn't show up

- Turn on **Share my activity** in Discord's settings.
- On Android without a connected account, stop the game in LinkPulse, force-stop Discord, open it again and pick the game once more.
- If it stops when the screen is off, remove the battery restriction for LinkPulse in Android's settings.

## Privacy

LinkPulse has no servers, accounts of its own, ads or analytics. Your library, history and settings stay on your devices. See the [privacy policy](PRIVACY.md). Discord requires its integrations to be used only by people aged 13 or over.

## For developers

Built with C# and .NET 10 (WPF), SQLite, Kotlin and Jetpack Compose. Both apps have automated tests.

- [Build and publish](docs/DESARROLLO.md) and [technical notes](docs/TECNICO.md), in Spanish.
- To publish on Discord from your own build you need your own [Discord application ID](docs/DESARROLLO.md#aplicación-de-discord): it is not in this repository.

LinkPulse is under active development; every version is listed in the [changelog](CHANGELOG.md).

## License and disclaimer

The source code is available under the [MIT License](LICENSE). It does not cover game names, cover art, Nintendo or Discord trademarks, or the Discord Social SDK, which is not included in this repository and has its own terms. Third-party components are listed in [THIRD-PARTY.md](THIRD-PARTY.md).

LinkPulse is a personal, unofficial project. It is not affiliated with, endorsed by or sponsored by Nintendo or Discord. Nintendo Switch is a trademark of Nintendo. Game names and cover art belong to their respective owners; this repository stores links to the covers, not the images.

Developed by [RyLayn](https://github.com/RyLayn).
