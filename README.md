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
- To use a different key or turn this off, change it in Settings.
- Releasing them pauses your media.
- Locking the PC or putting it to sleep releases them too.
- The speakers are muted while the AirPods are in use and stay muted after they leave. You unmute them yourself.
- The tray icon has a green dot while the AirPods are on this PC, and is dim when they are not.
- Right-click the tray icon to choose headphones, open Settings, or quit.

## Settings
Right-click the tray icon and choose **Settings...**. Changes apply right away.

- **Pausing:** whether releasing the AirPods pauses your media, and pausing when you take one out (off by default, see below).
- **Muting:** mute the speakers while the AirPods are in use, and keep them muted afterwards.
- **Release automatically:** when you lock the PC, and when it goes to sleep.
- **Keys and startup:** the one-press key, the hotkey, and starting with Windows.

### Pausing when you take one out
This is off by default because it is unreliable. Windows apps can only hear the status message AirPods broadcast, and one AirPod sends it for both. It reports itself within a couple of seconds, but it often reports the other one late or not at all, and the two can swap roles. So one side may pause while the other does nothing, or pauses at the wrong moment.

If you turn it on in Settings, taking one out pauses your media and putting it back resumes it. Taking both out moves sound to the speakers. You can change each of these.

## iPhone and iPad button
In Shortcuts, make a shortcut with "Set Playback Destination" and pick your AirPods (they must be connected at the time). Add it to the Home Screen to take them back with one tap.

## Tray icon
If the icon is hidden behind the ^ arrow, drag it out next to the clock.

## Uninstall
Turn off "Start with Windows" in Settings, choose Quit from the tray icon, then delete the app and `%APPDATA%\AirPodsHandoff`.

## Build it
Run `build.bat`. It uses the C# compiler built into Windows, so there is nothing to install. The code has to stay C# 5.

- `src/Handoff.cs`: connect and release logic
- `src/Audio.cs`: Windows audio
- `src/MediaPause.cs`: pauses and resumes players
- `src/Ears.cs`: hears when an AirPod is taken out, from the status message AirPods broadcast over Bluetooth
- `src/SettingsWindow.cs`: the settings window
- `src/OneKey.cs`: the one-press key. It uses a keyboard hook that only compares each press with the chosen key, and never stores or logs typing.
- `src/PopupWindow.cs`, `src/Look.cs`: visuals
- `src/Program.cs`: tray, menu and hotkey

`AirPodsHandoff.exe --simulate` runs it with fake headphones. The log is at `%APPDATA%\AirPodsHandoff\log.txt`.

The reconnect approach was learned from [ToothTray](https://github.com/m2jean/ToothTray) (BSD 2-Clause). No code was copied.
