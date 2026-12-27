# Changelog

## 1.14.0

**LinkPulse, your way**, on Windows and Android. Everything starts out as it was, and what you create is shared between your PC and your phone when they connect.

- **Presence profiles.** Switch what your Discord profile says with one tap: Full, Low key, With friends, or your own. Write the two lines yourself with pieces such as the console, the mode, the players, your message or your hours played, and see the result as you type.
- **Your Nintendo friend code** at hand to copy, with a separate switch to show it on Discord. It is off until you turn it on.
- **Settings for one game**: its own profile, console mode and message, applied each time you play it.
- **Your own lists**, with an icon and a color, and **saved filters** that combine console, status, rating, list and favorites.
- **Three library views**: grid, compact list and large covers.
- **Your home page**: choose which blocks you see and their order, including your lists.
- **Your themes**: save the current look, go back to it at any time, and share it as a code or a file.
- **Finishing touches**: corners, panel transparency, text size and animation speed.
- **Six app icons** on Android.
- **A new title bar on Windows**, drawn by LinkPulse: its buttons are no longer cut off when the window is maximized, and Windows 11 snap layouts still work.

## 1.13.2

- **Covers appear at once while you scroll the library on Windows.** Saved covers waited for the list to stop moving, so you saw empty squares even with the whole catalog downloaded. They are now read ahead of you, also when you jump with the scroll bar, and scrolling is smoother.
- If only the second picture of a game was saved, it is shown right away and replaced with its main cover when it arrives. A cover damaged by a power cut is detected and downloaded again.
- **The game in progress is safer.** On Android, a full phone no longer closes the app when you play or stop, the notification comes back if the system had closed the app, and an update that Discord rejects is sent again after 30 seconds.
- Full screen in the Console page stays open when the capture card disconnects for a moment.
- "Today" and the weekly chart change at midnight with the app open, on both apps. On Android, a session you stop from the notification always shows in the history, and rotating the phone no longer closes the open game card.
- LinkPulse recovers on its own if Discord rejects the connection for a moment, and settings survive a power cut while they are being saved.
- Updated components: Vortice 3.9 for the console picture, and the test tools of both apps.

## 1.13.1

- Removed the Android home screen widget. The Quick Settings button and the notification still let you pause or stop your game.
- **More reliable cover downloads**, on Windows and Android. Stopping and starting again right away works, covers on servers that no longer exist cannot hold up the rest, slow connections are not cut off, and choosing Complete is remembered even if the catalog update fails or you close the app.
- Changing another setting or restoring a backup can no longer lower the cover limit and delete covers you had just downloaded.
- **The console viewer retries on its own** after a temporary error, and the mini window and full screen stay open while it does. Clips now use the sound delay you chose, and are recorded with the processor if the graphics card cannot do it.
- The window and the mini window return to the right place with two monitors at different scales, and a window as tall as the screen no longer stops LinkPulse from opening.
- The Android history and "Today" are up to date when you come back to the app the next day.
- Smoother details: progress bars, dialogs and notices are animated, and screen readers announce more.
- The README is now also available in Spanish.

## 1.13.0

- **A clearer history**, on Windows and Android. See your sessions day by day with the total of each day, or by game: open one to see every day you played it and for how long.
- **Delete the whole history** in one step. It is also deleted on your paired device. Game cards and the session in progress are kept.
- **Keep every cover on your device.** When you update the catalog you can now choose Quick, as before, or Complete, which saves the names and covers of the whole catalog for good, so they load faster and work offline: about 1.6 GB on Windows and 550 MB on Android. If the connection drops, it waits and continues on its own, and later updates only download what is missing.
- The Android history no longer stops at the latest 300 sessions.
- The console test no longer says a picture uses full levels when the image is not enough to tell.

## 1.12.3

- Fixed: with the UGREEN 25173, black looked gray in 4K, 1440p at 144 Hz and the compressed modes, because the card reports the wrong black levels there.
- "1440p at 120 Hz" now uses the compressed mode when the card only reaches that speed through its 144 Hz mode, which does not fit uncompressed.
- The console test measures the real black levels and tells you when the picture changed during the test, instead of blaming the colors.

## 1.12.2

- The console test in `Diagnostico.exe` now describes every monitor (refresh rate, HDR, graphics card), opens on the external one, and compares the colors of each capture mode, telling you which setting matches if one looks different.

## 1.12.1

- Fixed: colors looked burnt in the HDR modes of the Console page with capture cards that send a normal picture through them. If you play in HDR and the picture looks washed out, there is a new HDR10 option in Color standard, for every resolution.
- Removed the option that read the game's name on the HOME menu. You always choose the game yourself.

## 1.12.0

- **Game cards.** Mark each game as backlog, playing, finished or dropped, rate it from one to five stars and write a private comment, next to its play time and latest sessions. Open a card from the home page, the library or the history, on Windows and Android.
- **One history on both devices.** When your phone and PC connect, sessions and game cards are copied in both directions, so both show the same total time, also offline. A session deleted on one side is deleted on the other.
- **A livelier home page**, on Windows and Android: your game over its own cover art, your week and your streak, your backlog, and what is new and coming soon on Switch 2, with animations you can turn off.
- **Covers are kept on your device.** The ones you have seen load at once and work offline. On Windows, the covers of the games you have played, marked or added to favorites are never removed to make room.
- **Optional Android widget** for the home screen, with your game, its time and buttons to pause, stop or play again.
- **Translations reviewed** in English and Spanish, on both apps. Game descriptions now follow the app's language, and release dates spell out the month.
- A full review of the code on both apps. Fixed: watching the console kept working in the background while minimized, a cover could stay from the previous game, searches ignored words out of order in the history, and saving settings with a full disk could stop an action halfway.

## 1.11.0

- **Photos and clips.** On the Console page, press F to save a photo. Turn on clips and press C to save the last 15 to 120 seconds as a video with sound. Everything is sorted into a folder per game.
- **Mini window.** Press V to keep the console in a small window on top of everything else. It remembers its place and size.
- **LinkPulse can ask when you open a game.** With the Console page open, it can read the game's name on the HOME menu, on your PC, and ask whether to publish it. It is off by default and never switches games by itself.
- **One-click updates.** The Update button downloads the new version from GitHub, checks it and installs it. Nothing is installed unless you ask.
- **English and Spanish**, on Windows and Android. It follows your system's language; on Windows you can also choose it in Settings > Appearance.
- **Backups.** Save your history, settings, favorites and custom games to a file and restore them on another PC. Restoring adds to what you have, without deleting or repeating anything.
- Fixed: closing LinkPulse now always saves your session, even if another part of the app fails while closing.

## 1.10.10

- **The title bar now follows your theme.** It takes the color you chose and blends into the window, on every page and in every dialog.
- Fixed: with no game chosen, the cover and the title on the home page kept blinking, as if the app were reloading.
- Changing the game now has a softer transition, without going dark.
- The home page no longer redraws its status when nothing has changed, and no longer shows technical numbers next to the capture card's name.

## 1.10.9

A full review of every window, option and function, on Windows and Android.

- Fixed in the experimental Console page: turning the console on a few seconds after opening the page could leave compressed modes limited to 1080p 60 Hz until you restarted LinkPulse.
- Fixed: choosing a resolution that gives no picture could stop your game when the capture card was not calibrated.
- Fixed: signal checks could go to sleep if the capture card was plugged in while the Console page was waiting for it.
- Fixed: changing the capture card in Settings now also changes the one you are watching, and "Ver formatos" no longer blames another program while you watch the console.
- Fixed: a setting you were typing was lost if you closed the window right away. Enter also saves it now.
- Fixed: a message written for one game could be published with the next one.
- Fixed: "Detener" now works even if the session cannot be saved, for example with a full disk.
- Fixed: turning off the new version notice now also hides the current one, on Windows and Android.
- Fixed: "Iniciar con Windows" now follows the switch in Windows' Task Manager.
- Fixed: a favorite or an edit made during a catalog update could disappear until the next start.
- You can now remove the description of a game, and the history lists up to 20,000 sessions instead of 500.
- Ctrl+4 now opens Console and Ctrl+5 opens Settings, in the same order as the menu.
- The library's scroll bar is easier to grab.
- Android: starting or resuming a game from Quick Settings or the notification now stops the one on the PC, so both never show at once.
- Android: tapping the game you are already playing no longer restarts its time.
- Android: resuming a game on the PC no longer gets it closed by an older one on the phone.
- Android: disconnecting your account during a game now closes that connection right away.

## 1.10.8

- **Compressed modes are much faster** in the experimental Console page: the picture is now decompressed by several processor threads at once instead of one. On the test laptop, compressed 4K went from 39 to 87-90 frames per second.
- If a mode does not reach its speed, LinkPulse now suggests its compressed version first.
- Fixed in the experimental Console page: on some laptops, 1.10.7 made compressed modes slower. Windows could lower the processor speed for the threads that 1.10.7 marked as multimedia, so they are no longer marked.
- Fixed: opening the Console page could show "Modo portátil" on Discord for a few seconds.
- Fixed: a game started from the phone while watching the console could be shown as handheld, with cards whose picture proves the console is docked.
- Fixed: sound could stay silent after changing the speakers' format in Windows. It now comes back on its own.
- Fixed: the screen was kept on even when no picture arrived from the console, or after leaving the Console page.
- Fixed: on Android, changing the game at the exact moment Discord renewed its permission could sign you out.
- Fixed: on Android, the latest games played on the phone could be missing from the history right after connecting to the PC.
- The console diagnostic also reports how fast the processor is running.

## 1.10.7

- **Steadier at 1440p 120 Hz and in compressed modes** in the experimental Console page: Windows no longer slows LinkPulse down to save power while you are watching. No system setting is changed.
- If your computer cannot keep up with the resolution you chose, LinkPulse now says so and tells you what to do (plug in the charger, turn off battery saver).
- The console diagnostic also reports the power source and the Windows power mode, and how much of the processor each mode uses.

## 1.10.6

- Fixed in the experimental Console page: sound could be lost after changing the resolution or reopening the page, because LinkPulse had not fully released the capture card's sound.
- Fixed: if the capture card was unplugged while you were watching, the console did not come back when you plugged it in again.
- Fixed: a brief slowdown could leave lower quality or a longer sound delay until you restarted LinkPulse. Both now recover.
- A microphone you choose as the sound input is never reserved, so Discord can still use it.
- Fixed: after trying a compressed mode, the automatic choice could stay at 1080p 60 Hz.

## 1.10.5

- **Less sound delay** in the experimental Console page: smaller buffers, and the capture card's sound is opened in exclusive mode when the card allows it. If your computer cannot keep up, the margin grows back on its own.
- **Less picture delay at 60 Hz:** it now prefers the video format that takes less time to cross USB.
- Fixed in the experimental Console page: with some capture cards, 1.10.4 could show 1080p when 4K or 1440p was selected. LinkPulse now checks the mode Windows really set.

## 1.10.4

Console page (experimental):

- **Full screen no longer has anything on top of the game.** The bar now sits at the top, appears only when you move the pointer there, and leaves after two seconds. Before, it could stay on screen for good.
- Shorter resolution list: Switch 2 modes first, and the rest under "Ver todos los formatos".
- 1440p at 120 Hz can now be chosen on cards that offer 144 Hz instead of 120.
- LinkPulse tells you if your card delivers fewer frames than it promised.

## 1.10.3

Console page (experimental):

- **Choose the device on the page itself.** Every connected capture card and camera is listed, and cameras are labelled. "Buscar la capturadora" goes back to finding the card on its own.
- **Clearer resolution list, now at the top.** It shows every mode Switch 2 can output from the dock (4K 60 Hz, 1440p and 1080p at 120 or 60 Hz, 720p) and greys out the ones your capture card does not offer.
- Sound: the automatic choices are now labelled as such, so they do not look like one more device.
- LinkPulse warns you if it is showing a camera instead of your capture card.
- Fixed: quality limits learned from one device were kept after switching to another.

## 1.10.2

Console page (experimental):

- **Up to 120 Hz or 4K.** It now picks the most your capture card offers, instead of stopping at 1080p and 60 Hz. Choose between smoother and more detailed. It steps down only if your computer cannot keep up, and tells you.
- HDR (P010) formats can be chosen and are adapted to a normal display.
- `Diagnostico.exe consola` measures picture and sound with your real capture card and writes a report.

## 1.10.1

Mostly improvements to the experimental Console page:

- **Smoother and much lighter.** Compressed video is now decoded by the graphics card, and by the processor only if that fails. On the test laptop, 1080p at 60 Hz went from 52-60 to a steady 59-60 frames per second, with a fraction of the processor use.
- Fixed: changing the resolution stopped the picture.
- Fixed: there was no sound if Windows took longer to recognize the card's sound than its picture.
- If another program is using the card, the console now opens on its own when you close it. It also recovers when the card stops sending pictures without notice.
- Sound: Windows no longer applies microphone effects such as noise suppression, the volume changes without clicks, and the delay returns to its minimum after an interruption.
- Moving a game between the phone and the PC keeps its timer running instead of starting over. The history still counts each part once.
- Works with capture cards that only offer UYVY, I420 or YV12 pictures.
- Sharper picture when it is enlarged, for example full screen on a 1440p or 4K monitor.
- New setting to delay the sound, for cards whose sound arrives before the picture.
- Low-cost cards with a MacroSilicon MS2109 or MS210x chip announce their stereo sound as mono; it is now put back together. Not tried with a real one yet.
- Finds the sound of internal (PCIe) capture cards, and keeps trying when a card does not answer because another program has it.
- New color standard setting, and cleaner fine lines in a small window.

## 1.10.0

- **Watch and hear your console in LinkPulse (experimental, Windows).** The new Console page shows your capture card with its sound, so you can play without opening OBS. Full screen with F11 or a double click.
- Picture controls: brightness, contrast, saturation, gamma, hue and sharpness, with four ready-made looks.
- Choose which speakers or headphones the console plays through, with its own volume. The page shows how much delay LinkPulse adds and warns you when Bluetooth adds more.
- The picture and sound are not recorded, analyzed or sent anywhere.

## 1.9.0

- **Docked or handheld, on your profile.** Automatic by default: docked when the capture card receives the console, handheld when it does not or when you start the game from the phone. You can also pick it yourself, or hide it.
- **Players and a message**, such as "2 jugadores, Rey final", from Windows or Android, without restarting the timer.
- Optional, in the settings: your Nintendo friend code, hiding the time played, and a button on your profile that links to LinkPulse.
- Fixed: in the weekly chart, a session that runs past midnight is now split between the days it lasted.
- Fixed: on Android, opening History closed the app when the paired PC was still on a version older than 1.8.
- Windows and Android tell a closed Discord apart from one that is open but not answering, and say what to do.
- Fixed: the weekly chart could keep yesterday's day names after midnight, and the time played on the home page did not change when a session was deleted from the phone.

## 1.8.0

- **Clearer history** on Windows and Android: a chart of the last seven days, readable times and total time per game. On Android you can also play a game again or delete a session, including those stored on a paired PC.
- **Forgotten sessions stop on their own** after 12 hours in a row, with a notice. You can change the limit or turn it off.
- **New version notice.** LinkPulse asks GitHub once a day whether there is a newer release. It never installs anything, and you can turn it off.
- Windows: favorites on the home page, recent games in the tray menu, and shortcuts (Ctrl+1 to Ctrl+4, Ctrl+F).
- Android: a Quick Settings button to stop the game or go back to the last one.
- Each game shows how long you have played it.

## 1.7.1

- Confirmation before deleting a session or a custom game, unpairing a phone or forgetting a PC, in dialogs that follow the chosen theme.
- Android: while playing, the game and its buttons come first. History shows local sessions right away, and dates and numbers are always in Spanish.
- Android: switching games quickly reuses the connection to Discord, and stopping removes the game from your profile right away.
- Settings link to the latest release.
- Fixed: an unreadable reply from Discord could close the Android app; an unexpected error could stop the Windows app from reconnecting; some elements flickered when the sign-in window opened.

## 1.7.0

- **Show your game without opening Discord.** Connect your Discord account once, from Windows or Android, and LinkPulse publishes on its own. You sign in on Discord's official page, inside LinkPulse; it never sees your password. This is optional: without it, everything works as before.
- LinkPulse connects to your account only while a game is active.
- You can disconnect at any time, which also asks Discord to cancel the permission.

## 1.6.1

First public release.

- **Windows and Android apps** that show the Nintendo Switch or Switch 2 game you pick on your Discord profile, with nothing to configure.
- Library of more than 20,000 games that updates itself, favorites, history and play time.
- Phone as a remote for the PC, or on its own.
- Layout that adapts to small windows, phones, landscape and tablets, with settings grouped by category.
- Themes, color schemes and optional HDMI capture card support.

**Known issues**

- Discord for Android occasionally accepts the game without showing it. Stop the game, force-stop Discord, open it again and pick the game once more.
- The interface is in Spanish only.
