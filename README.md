# AirPods Handoff

A small Windows tray app that connects your AirPods to this PC and releases them again.

## Set up
1. Pair the AirPods in Windows Bluetooth settings if you haven't already.
2. Download [AirPodsHandoff.exe](https://github.com/eganbauersfeld/airpods-handoff/releases/latest/download/AirPodsHandoff.exe) and put it somewhere permanent, like Documents.
3. Run it. It starts with Windows from then on.

The app isn't code-signed, so Windows may show a "Windows protected your PC" warning the first time. Click **More info**, then **Run anyway**, or build it yourself from the source here.

## Use
- **The display key** (often F8, pressed without Fn), **Ctrl + Alt + A**, or a click on the tray icon connects or releases the AirPods.
- On most laptops the display key sends Win + P, so while the app is running, Win + P switches the AirPods instead of opening the projection menu. To project a screen, use Settings > System > Display.
- To use a different key or turn this off, right-click the tray icon and choose "Change one-press key...".
- Locking the PC or putting it to sleep releases them too.
- On release it pauses your media and mutes the speakers. You unmute them yourself.
- The tray icon has a green dot while the AirPods are on this PC, and is dim when they are not.
- Right-click the tray icon to choose headphones, change the hotkey, stop it starting with Windows, or quit.

## iPhone and iPad button
In Shortcuts, make a shortcut with "Set Playback Destination" and pick your AirPods (they must be connected at the time). Add it to the Home Screen to take them back with one tap.

## Tray icon
If the icon is hidden behind the ^ arrow, drag it out next to the clock.

## Uninstall
Untick "Start with Windows", choose Quit, then delete the app and `%APPDATA%\AirPodsHandoff`.

## Build it
Run `build.bat`. It uses the C# compiler built into Windows, so there is nothing to install. The code has to stay C# 5.

- `src/Handoff.cs`: connect and release logic
- `src/Audio.cs`: Windows audio
- `src/MediaPause.cs`: pauses players
- `src/OneKey.cs`: the one-press key. It uses a keyboard hook that only compares each press with the chosen key, and never stores or logs typing.
- `src/PopupWindow.cs`, `src/Look.cs`: visuals
- `src/Program.cs`: tray, menu and hotkey

`AirPodsHandoff.exe --simulate` runs it with fake headphones. The log is at `%APPDATA%\AirPodsHandoff\log.txt`.

The reconnect approach was learned from [ToothTray](https://github.com/m2jean/ToothTray) (BSD 2-Clause). No code was copied.
