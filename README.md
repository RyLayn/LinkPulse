<p align="center"><img src="assets/banner.jpg" alt="LinkPulse" width="100%"></p>

# LinkPulse

**Nintendo Switch and Switch 2 presence for Discord.** Pick the game you're playing and it appears on your Discord profile with its cover art and play time.

[Download](../../releases) · [Guía de uso (español)](docs/GUIA.md) · [Compilar y publicar (español)](docs/DESARROLLO.md) · [License](LICENSE)

> The app is in English and Spanish; it follows your system's language. The documentation is in Spanish.

## What it does

- **Shows your game on Discord** through Rich Presence: title, cover art, console and elapsed time. If you like, also docked or handheld mode, number of players, a short message and your friend code.
- **Library of more than 20,000 Switch and Switch 2 games**, with instant search and favorites. New releases show up on their own: both apps check Nintendo's website twice a day. You can add your own.
- **History** of your sessions, with a chart of the last seven days and total time per game. Your PC and your phone keep the same one. A session you forget to stop ends on its own.
- **Windows and Android.** Use the phone as a remote for the PC, or on its own with the PC turned off.
- **Game cards** with their status, your rating and your notes.
- **Themes.** Light, dark or black, 17 color schemes, a color taken from the cover of the game you are playing, or your own.
- **Play without OBS (experimental, Windows).** See and hear your console from the capture card inside LinkPulse, with picture controls and your choice of speakers. Take photos, save the last seconds as a clip, or keep the console in a mini window on top of everything else.
- **It can ask when you open a game (optional, Windows).** With the Console page open, LinkPulse can read the game's name on the HOME menu, on your PC, and ask whether to publish it. It is off by default and never switches games by itself.
- **Optional HDMI capture card support.** It can tell docked from handheld, notice that the console was turned off and end the activity for you.

## How it works

You choose the game. LinkPulse does not connect to your console, read your Nintendo account or detect which game is running: Nintendo offers no public way to do that.

- **Works without the Discord app** if you connect your account, on Discord's official sign-in page.
- It never sees your Nintendo or Discord password.
- It does not use self-bots or modify the console.
- With a capture card, it only checks whether there is a signal. The image is never analyzed unless you turn on the HOME menu reader, which runs on your PC and discards each image after reading it. Photos and clips are saved only when you ask.
- Your library, history and settings stay on your devices.

## Install

| | Requirements | File in [Releases](../../releases) |
|---|---|---|
| **Windows** | Windows 11 | `LinkPulse-Setup-X.Y.Z.exe` |
| **Android** | Android 8 or later | `LinkPulse-Android-X.Y.Z.apk` |

The files are not commercially signed, so Windows SmartScreen and Android may show a warning when you install them. To update on Windows, press **Update** when LinkPulse tells you there is a new version: it downloads the installer from this page, checks it and installs it. On Android, or by hand, install the new version over the old one. Your data is kept.

Press **Conectar con Discord** and sign in, or just open the Discord app if you'd rather not connect your account. Then pick a game and you're done.

If your game doesn't show up, turn on **Share my activity** in Discord's settings. On Android without a connected account, also stop the game in LinkPulse, force-stop Discord, open it again and pick the game once more.

## Project status

The Windows and Android apps have automated tests. Publishing from Android without the PC has been verified on one physical phone (Galaxy S24+, Android 17). Discord for Android occasionally accepts the game without showing it until Discord is force-stopped; the cause is unknown. Capture card detection has been tested with simulated devices only.

## Built with

C# and .NET 10 (WPF), SQLite, Kotlin and Jetpack Compose. See the [technical notes](docs/TECNICO.md) (Spanish). To publish on Discord from your own build you need your own [Discord application ID](docs/DESARROLLO.md#aplicación-de-discord): it is not in this repository.

Developed by [RyLayn](https://github.com/RyLayn).

## Privacy

LinkPulse has no servers, accounts of its own, ads or analytics. See the [privacy policy](PRIVACY.md) ([español](PRIVACY.md#español)). Discord requires its integrations to be used only by people aged 13 or over.

## License

The source code is available under the [MIT License](LICENSE). It does not cover game names, cover art, Nintendo or Discord trademarks, or the Discord Social SDK, which is not included in this repository and has its own terms. Third-party components are listed in [THIRD-PARTY.md](THIRD-PARTY.md).

## Disclaimer

LinkPulse is a personal, unofficial project. It is not affiliated with, endorsed by or sponsored by Nintendo or Discord. Nintendo Switch is a trademark of Nintendo. Game names and cover art belong to their respective owners; this repository stores links to the covers, not the images.
