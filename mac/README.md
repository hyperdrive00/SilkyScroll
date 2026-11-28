# SilkyScroll for macOS

> **Not yet tested on a real Mac.** This version was written without access to a Mac. CI builds it, but nobody has run it yet. Please report what works and what does not.

SilkyScroll smooths the scroll wheel of a classic mouse. Each wheel click turns into many small scroll steps, so pages glide instead of jumping. The faster you turn the wheel, the farther each click scrolls, and a short fast flick keeps gliding for a moment. It works like the Windows version and reads the same profile files.

SilkyScroll leaves trackpads and the Magic Mouse alone. It only handles classic wheel clicks.

Requires macOS 13 (Ventura) or later, on Apple silicon or Intel.

## Install

1. Download `SilkyScroll-mac.zip` from the GitHub release (or from the build artifacts of the `mac` workflow) and double-click it to unzip it.
2. Drag `SilkyScroll.app` to your **Applications** folder.
3. The first time, **right-click** (or Control-click) `SilkyScroll.app` and choose **Open**, then confirm with **Open**. The app is not signed by a registered Apple developer, so macOS does not let you open it with a double-click the first time. If macOS still refuses, open **System Settings > Privacy & Security** and click **Open Anyway** next to the SilkyScroll message.
4. SilkyScroll appears as a mouse icon in the menu bar, and its settings window opens. Click **Open Accessibility settings…** and turn on **SilkyScroll** in the list. macOS needs this permission before an app can replace scroll-wheel events. SilkyScroll starts working a few seconds later; there is nothing to restart.

SilkyScroll does not start at login unless you turn on **Start at login** (in the menu or in **Settings > General**).

## Use

Click the menu-bar icon for the menu:

- a status line (on, off, or waiting for permission) and the active profile
- **Settings…** opens the settings window
- **SilkyScroll on** turns smoothing on and off
- **Profile** switches between saved profiles
- **Start at login**
- **Quit SilkyScroll**

The icon turns gray when SilkyScroll is off or does not have the permission yet.

| Settings tab | What it holds |
|---|---|
| Mouse | Lines per click, smoothing, reverse direction, speed boost and glide for the mouse wheel, and **Calibrate…**. The live line shows the speed of your last scroll and the boost it got. |
| Knob | The same for the knob of the 514C:8850 macro keypad. Shown only when **Use a separate profile for the keypad knob** is on. |
| Profiles | Load, save, update, rename, delete, import and export profiles. Shows which profile is active and whether the current settings differ from it. |
| General | On/off, language (Same as macOS, English, 中文), the knob profile, start at login, pause while gaming, whole-notch apps, where the files are, and how to uninstall. |

Hover over a setting, or over an ⓘ icon, to see what it does.

Changes wait for **Apply**. While the settings window is in front, your changes are already used, so you can try them by scrolling in any list in the window; every other app keeps the applied settings until you click **Apply**. **Discard Changes** goes back. Closing the window or quitting with changes you haven't applied asks whether to apply them.

### Calibrate

On the **Mouse** tab, click **Calibrate…** and follow the three steps: normal scrolling (precise clicks, then the fastest speed you still want unboosted), fast continuous scrolling, and quick flicks. The results page suggests settings; try them with **Try: Suggested**, then click **Apply to Mouse tab**.

### Pause while gaming

With **Pause during full-screen games** on (the default), SilkyScroll steps aside completely while an app in front covers a whole screen, and resumes when you switch away. **Also pause for** takes app names, comma separated.

### Whole-notch apps

Apps listed under **Whole-notch apps** get whole lines instead of smooth pixel steps, for apps that scroll too far or too oddly with smooth steps.

Holding **Command**, **Option** or **Control** while scrolling leaves the wheel exactly as macOS sends it, so zoom shortcuts keep working. **Shift** + wheel scrolls sideways, as macOS already does.

### Knob profile

With **Use a separate profile for the keypad knob** on, SilkyScroll opens the keypad (USB vendor 514C, product 8850) and watches its input reports. A wheel click that arrives within about 8 ms of a report from the keypad uses the Knob profile; any other wheel click uses the Mouse profile. With the setting off (the default), SilkyScroll never opens the keypad.

If macOS refuses to let SilkyScroll read the keypad, the Knob tab says so. Turn on SilkyScroll in **System Settings > Privacy & Security > Input Monitoring**, then turn the knob profile off and on again.

## Where things are

| What | Where |
|---|---|
| App | wherever you put `SilkyScroll.app`, usually `/Applications` |
| Settings | `~/Library/Application Support/SilkyScroll/settings.ini` |
| Profiles | `~/Library/Application Support/SilkyScroll/profiles/<name>.ini` |

**Settings > General > Where things are** shows these paths, with a **Show in Finder** button for each.

All files are plain text, one `key=value` per line, with the same key names as the Windows version (for example `Mouse.LinesPerClick=3` and `Knob.GlideStart=25`). A profile file holds only the `Mouse.*` and `Knob.*` keys, so you can export a profile on Windows and import it on the Mac, or the other way round. Keys that the Mac version does not use, such as Windows-only settings, are kept as they are when the settings file is saved.

One key is used only on the Mac: `PixelsPerLine` (default `20`) sets how many pixels one "line" scrolls. Edit it in `settings.ini` while SilkyScroll is not running.

## Uninstall

1. Quit SilkyScroll: menu-bar icon > **Quit SilkyScroll**.
2. If you turned on **Start at login**, turn it off first, or remove SilkyScroll in **System Settings > General > Login Items**.
3. Move `SilkyScroll.app` to the Trash.
4. Optional: delete the folder `~/Library/Application Support/SilkyScroll` (settings and profiles).
5. Optional: remove SilkyScroll from **System Settings > Privacy & Security > Accessibility**, and from **Input Monitoring** if it is listed there. Select it and click the minus button.

macOS may also keep a small preferences file at `~/Library/Preferences/io.github.silkyscroll.plist` (for example, the last folder used in the Import dialog). You can delete it too.

## Privacy

SilkyScroll makes no network connections, collects nothing and has no telemetry. It reads scroll-wheel events only, plus the keypad's input reports when you turn on the knob profile. It does not read the keyboard.

## Build from source

You need Xcode 15 or later (or its command line tools) on macOS 13 or later.

```sh
bash mac/build-app.sh
```

This builds a universal release binary (`swift build -c release --arch arm64 --arch x86_64`), wraps it into `mac/build/SilkyScroll.app` with its `Info.plist`, signs it ad hoc and zips it to `mac/build/SilkyScroll-mac.zip`. Set `VERSION=1.2.3` to stamp another version.

For a quick debug run from the terminal:

```sh
cd mac && swift run
```

macOS grants the Accessibility permission to one exact build. After you rebuild or replace the app, the old entry in the Accessibility list may no longer match: remove SilkyScroll from the list with the minus button and turn it on again.

The `mac` GitHub workflow (`.github/workflows/mac.yml`) runs the same script on every push and pull request, uploads the zip as a build artifact, and attaches it to the GitHub release when a `v*` tag is pushed.

## Known limits

- Not yet tested on a real Mac (see the top of this page).
- The app is signed ad hoc, not with an Apple Developer ID, so Gatekeeper asks once before it opens.
- Smooth scrolling is sent as pixel scroll events. Almost all apps handle these; for an app that doesn't, add it under **Whole-notch apps**.
- `PixelsPerLine` (how far one "line" scrolls) is a first guess and may need tuning.
