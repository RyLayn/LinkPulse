<p align="center"><img src="assets/banner.jpg" alt="LinkPulse" width="100%"></p>

# LinkPulse

**Nintendo Switch and Switch 2 presence for Discord.** Pick the game you're playing and it appears on your Discord profile with its cover art and play time.

[Download](../../releases) · [Guía de uso (español)](docs/GUIA.md) · [Compilar y publicar (español)](docs/DESARROLLO.md) · [License](LICENSE)

> The app is in English and Spanish; it follows your system's language. The documentation is in Spanish.

## What it does

- **Shows your game on Discord** through Rich Presence: title, cover art, console and elapsed time. If you like, also docked or handheld mode, number of players, a short message and your friend code.
- **Library of more than 20,000 Switch and Switch 2 games**, with instant search and favorites. New releases show up on their own: both apps check Nintendo's website twice a day. You can add your own.
- **History, your way.** See your sessions day by day, or by game: open one to see every day you played it and for how long, plus a chart of the last seven days. You can delete a session or the whole history. A session you forget to stop ends on its own.
- **Windows and Android, in sync.** Use the phone as a remote for the PC, or on its own with the PC turned off. When they connect, both keep the same history, favorites and game cards.
- **Game cards** with their status (backlog, playing, finished or dropped), your rating and your private notes.
- **A home page of your own**: your game, your week and streak, your backlog, and what is new and coming soon on Switch 2.
- **The whole catalog offline, if you want.** Update it the quick way, or download every name and cover to keep them on your device: about 1.6 GB on Windows and 550 MB on Android. It picks up where it left off, and later updates only download what is missing.
- **Quick Settings button on Android** to stop your game or go back to the last one without opening the app.
- **Themes.** Light, dark or black, 17 color schemes, a color taken from the cover of the game you are playing, or your own. Animations can be turned off.
- **Play without OBS (experimental, Windows).** See and hear your console from the capture card inside LinkPulse, up to 4K at 60 Hz or 1440p at 120 Hz if your card and computer allow it, with picture controls and your choice of speakers. Go full screen, take photos, save the last seconds as a clip, or keep the console in a mini window on top of everything else.
- **Optional HDMI capture card support.** It can tell docked from handheld, notice that the console was turned off and end the activity for you.

## How it works

You choose the game. LinkPulse does not connect to your console, read your Nintendo account or detect which game is running: Nintendo offers no public way to do that.

- **Works without the Discord app** if you connect your account, on Discord's official sign-in page.
- It never sees your Nintendo or Discord password.
- It does not use self-bots or modify the console.
- With a capture card, it only checks whether there is a signal. The image is never analyzed. Photos and clips are saved only when you ask.
- Your library, history and settings stay on your devices.

## Install

| | Requirements | File in [Releases](../../releases) |
|---|---|---|
| **Windows** | Windows 11 | `LinkPulse-Setup-X.Y.Z.exe` |
| **Android** | Android 8 or later | `LinkPulse-Android-X.Y.Z.apk` |

The files are not commercially signed, so Windows SmartScreen and Android may show a warning when you install them. To update on Windows, press **Update** when LinkPulse tells you there is a new version: it downloads the installer from this page, checks it and installs it. On Android, or by hand, install the new version over the old one. Your data is kept.

Press **Connect to Discord** and sign in, or just open the Discord app if you'd rather not connect your account. Then pick a game and you're done.

If your game doesn't show up, turn on **Share my activity** in Discord's settings. On Android without a connected account, also stop the game in LinkPulse, force-stop Discord, open it again and pick the game once more.

## Project status

LinkPulse is under active development. Every version is listed in the [changelog](CHANGELOG.md), and both apps have automated tests. The Console page is experimental.

## Built with

C# and .NET 10 (WPF), SQLite, Kotlin and Jetpack Compose. See the [technical notes](docs/TECNICO.md) (Spanish). To publish on Discord from your own build you need your own [Discord application ID](docs/DESARROLLO.md#aplicación-de-discord): it is not in this repository.

Developed by [RyLayn](https://github.com/RyLayn).

## Privacy

LinkPulse has no servers, accounts of its own, ads or analytics. See the [privacy policy](PRIVACY.md) ([español](PRIVACY.md#español)). Discord requires its integrations to be used only by people aged 13 or over.

## License

The source code is available under the [MIT License](LICENSE). It does not cover game names, cover art, Nintendo or Discord trademarks, or the Discord Social SDK, which is not included in this repository and has its own terms. Third-party components are listed in [THIRD-PARTY.md](THIRD-PARTY.md).

## Disclaimer

LinkPulse is a personal, unofficial project. It is not affiliated with, endorsed by or sponsored by Nintendo or Discord. Nintendo Switch is a trademark of Nintendo. Game names and cover art belong to their respective owners; this repository stores links to the covers, not the images.
