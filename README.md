# SilkyScroll

**Make your mouse scroll silky smooth.**

English | [简体中文](docs/README.zh-CN.md)

SilkyScroll gives the mouse you already have the smooth, gliding scrolling of premium mice like the Logitech MX Master. Each wheel click turns into a smooth glide instead of a jump. Scroll faster and the page goes farther. Give the wheel a quick flick and the page coasts to a stop.

For Windows 10 and 11. A macOS version is included but **has not been tested on a real Mac yet**.

![SilkyScroll in action: smooth scrolling, the speed boost and a glide in the "Try it here" list](docs/images/demo.gif)

## What it does

- **Smooth steps.** Each wheel click scrolls in many small steps. Turn this off if you prefer quick clicks; the other features keep working.
- **Speed boost.** The faster you turn the wheel, the farther each click scrolls. Slow, precise scrolling stays exact.
- **Glide.** After a short, fast flick, the page keeps moving and slows to a stop. Scrolling the other way stops it at once.
- **Calibration.** Scroll the way you normally do; SilkyScroll measures it and suggests settings that fit you. You can try the suggestion before you apply it.
- **Try before you apply.** Changes wait for **Apply**. Until then, they're only used inside the SilkyScroll window, so the rest of your PC isn't affected while you experiment.
- **Profiles.** Save setups such as "Work" and "Gaming" and switch from the tray icon.
- **Game pause.** SilkyScroll steps aside while a full-screen game is in front, so games get your mouse untouched.
- **English and Simplified Chinese.**

![Calibration measures how you scroll](docs/images/calibration-live.png)

## Lightweight

Measured on Windows 11 with SilkyScroll running in the tray and its window closed:

| | |
|---|---|
| Download | One file, about 250 KB. No installer, no runtime to install. |
| Memory | About 2–7 MB in use. |
| CPU while you don't scroll | Practically none: about 0.2 ms per second, for a once-a-second check of which app is in front. |
| CPU while you move the mouse | About 1% of one CPU core while a 1000 Hz mouse moves non-stop (about 11 µs per mouse move, measured over 10,000 moves). |
| Network | None. |

The precise system timer that smooth scrolling needs is only requested while the page is actually moving.

## No dark patterns

- **Nothing starts with Windows** unless you tick **Start with Windows**.
- **Installing is optional.** SilkyScroll asks once; **Run without installing** is just as easy as **Install**.
- **Uninstalling is easy:** from the app or from **Windows Settings → Apps**. It lists what it removes, and your settings stay unless you tick a box (then they go to the Recycle Bin, not straight to deletion).
- **It shows everything it puts on your PC**, with the exact paths and a **Show in Explorer** button.
- **You decide what closing the window does:** keep running in the tray, or quit.
- **No account, no ads, no nag screens, no telemetry, no network access.**
- **Open source** under the MIT license.

## Download

Get the latest version from the [Releases](../../releases) page. Each release lists what changed; the full history is in [CHANGELOG.md](CHANGELOG.md).

| System | File | Notes |
|---|---|---|
| Windows 10 or 11 | `SilkyScroll.exe` | Nothing else to install: it uses the .NET Framework that comes with Windows. |
| macOS 13 or later | `SilkyScroll-mac.zip` | **Not tested on a real Mac yet.** Needs the Accessibility permission. See [mac/README.md](mac/README.md). |

## Windows

### Install

1. Download `SilkyScroll.exe` and double-click it.
2. Windows shows a blue **Windows protected your PC** window when you open it. This is expected for a program that few people have downloaded. If the download isn't code-signed, the window also says **Unknown publisher**. Each release's notes say whether its download is signed; see the [code signing policy](#code-signing-policy). To open SilkyScroll:
   1. Select **More info**.
   2. Check that **App** says `SilkyScroll.exe`.
   3. Select **Run anyway**.
3. SilkyScroll asks whether to install it for your Windows user:
   - **Install** copies the program to your user folder and adds it to the Start menu and to **Windows Settings → Apps**. No administrator rights are needed. Tick **Start SilkyScroll when Windows starts** if you want that; it's off unless you tick it.
   - **Run without installing** runs it from where it is. You can install later in **Settings → General**.

### Use it

SilkyScroll runs in the tray, near the clock. If you don't see its icon, select the **^** arrow next to the tray icons.

- Click the icon to open the settings window.
- Right-click it for **Settings…**, **SilkyScroll on** (turn it on or off), **Profile** (switch profiles), **Start with Windows**, and **Exit**.

You can also open the settings window from the Start menu: search for **SilkyScroll**.

![The Mouse tab: smoothness, speed boost and glide](docs/images/screenshot-mouse.png)

In the settings window:

1. Change a setting. Hover over a setting's name, or over an ⓘ icon, to see what it does.
2. Scroll in the **Try it here** list to feel the change.
3. Select **Apply** to use it everywhere and save it, or **Discard changes** to go back.

![The General tab](docs/images/screenshot-general.png)

### Choose what happens when you close the window

In **Settings → General → Startup and closing**, under **When I close this window**:

- **Keep running in the tray** (the default): scrolling stays smooth.
- **Quit SilkyScroll**: scrolling goes back to normal until you start SilkyScroll again.

### Save and switch profiles

1. Set up the **Mouse** tab the way you like and select **Apply**.
2. On the **Profiles** tab, select **Save current as new…**, type a name, and select **Save**.
3. To switch, right-click the tray icon, then select **Profile** and a profile name.

A profile holds the **Mouse** (and **Knob**) settings only. Language, startup and the other **General** options stay as they are. **Delete…** moves a profile to the Recycle Bin. **Export…** and **Import…** copy profiles between PCs, and to or from a Mac. **Import…** also loads the profile you pick.

The **Save** and **Import** dialogs open in your profiles folder. To keep your profiles somewhere else, for example in a folder that syncs between PCs, save a profile in that folder. SilkyScroll keeps your profiles there from now on, shows the folder in **Settings → General → Installation and files**, and offers to move your other profiles there.

### Calibrate

1. On the **Mouse** tab, select **Calibrate…**.
2. Follow the three steps: normal scrolling (precise clicks, then the fastest speed you still want unboosted), fast continuous scrolling, and quick flicks.
3. On the results page, try **Suggested settings** in the list on the right, then select **Apply to Mouse tab**.

![Calibration results with suggested settings](docs/images/calibration-results.png)

### Uninstall

1. Open **Settings → General → Installation and files** and select **Uninstall…**, or go to **Windows Settings → Apps → SilkyScroll** and select **Uninstall**.
2. SilkyScroll lists what it removes. To also remove your settings and profiles, tick **Also delete my settings and saved profiles**. They go to the Recycle Bin. Profiles in a folder you chose yourself are not deleted.
3. Select **Uninstall**.

### Where SilkyScroll puts things

**Settings → General → Installation and files** lists these with their real paths. Click a row to copy its path, or double-click it to open it.

| What | Where |
|---|---|
| Program | `%LOCALAPPDATA%\Programs\SilkyScroll\SilkyScroll.exe` |
| Settings | `%APPDATA%\SilkyScroll\settings.ini` |
| Saved profiles | `%APPDATA%\SilkyScroll\profiles\`, or the folder you saved them in |
| Start menu shortcut | `%APPDATA%\Microsoft\Windows\Start Menu\Programs\SilkyScroll.lnk` |
| Start with Windows (only if you turn it on) | Registry: `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run`, value `SilkyScroll` |
| Entry in Windows Settings → Apps | Registry: `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Uninstall\SilkyScroll` |

Nothing is written anywhere else.

### If something doesn't work

| Problem | Cause and fix |
|---|---|
| Scrolling isn't smooth in one program | Programs running as administrator don't accept scrolling from a normal app. Run that program normally, or run SilkyScroll as administrator. |
| An older program jumps too far | Add its name in **Settings → General → Other → Whole-notch apps** (for example `notepad`). It then gets whole steps. |
| Smooth scrolling stops while a game is open | That's the game pause. Turn off **Pause during full-screen games** (in **Settings → General → While gaming**), or switch away from the game. |
| A touchpad or a free-spinning wheel feels unchanged | SilkyScroll only changes whole wheel clicks. Devices that already scroll in fine steps are left alone. |
| The tray icon is gone | SilkyScroll isn't running. Start it from the Start menu. |

### What SilkyScroll can see

To change scrolling, SilkyScroll watches mouse input on your PC:

- A mouse hook lets it catch wheel clicks and replace them with smooth steps. It ignores everything else, and it's removed while SilkyScroll is off or paused for a game.
- Only with **I use a scroll knob** on, for a knob recorded as its own wheel device: while you use the wheel, it checks which device each wheel click came from.
- Only for a knob recorded as two keys: a keyboard hook takes those two keys and lets every other key through untouched.
- Only with **Hold Shift to scroll sideways** on: when you scroll, it checks whether Shift is held.

It doesn't watch the keyboard otherwise, and it doesn't use the network.

## macOS

> **Not tested on a real Mac yet.** The Mac version was written without access to a Mac. GitHub builds it on every change, but nobody has run it yet. If you try it, please open an issue with what works and what doesn't.

It has the same features as the Windows version except **Record…** for knobs (on the Mac, only the 514C:8850 keypad's knob is recognized), and it reads the same profile files. It leaves trackpads and the Magic Mouse alone. See [mac/README.md](mac/README.md) for how to install it, grant the Accessibility permission, use it and uninstall it.

## Supports scroll knobs

A knob or dial, for example on a macro keypad, can get its own settings, separate from your mouse. Knobs send different things, so SilkyScroll records what yours sends:

1. In **Settings → General → Knob**, tick **I use a scroll knob** and select **Apply**. A **Knob** tab appears.
2. On the **Knob** tab, select **Record…**.
3. Turn the knob a few clicks in the direction that should scroll up, then a few clicks the other way.
4. Select **Use this**, then **Apply**.

SilkyScroll only listens: it never changes the knob or the keypad's own software. A knob can send:

- **Wheel clicks from its own device** (most knobs): SilkyScroll tells them apart from your mouse by the device.
- **Two keys**, for example F13 and F14: SilkyScroll turns just those two keys into scrolling. Windows can't tell keyboards apart in time, so if the knob sends keys you also use (volume keys, arrows), pressing them on your keyboard scrolls too. The recorder warns you; set the knob to spare keys such as F13 and F14 in the keypad's own software to avoid it.

While **I use a scroll knob** is off (the default), nothing about a knob appears and every wheel uses the **Mouse** settings.

## Build from source

**Windows** (no SDK needed; uses the C# compiler that comes with Windows):

```powershell
powershell -ExecutionPolicy Bypass -File windows\build.ps1
```

The program is written to `windows\bin\SilkyScroll.exe`. To run the built-in checks:

```powershell
windows\bin\SilkyScroll.exe --selftest | Out-String
```

`build.ps1 -Restart` replaces a running copy (and updates the installed copy, if there is one). `build.ps1 -Install` builds and installs.

**macOS:** see [mac/README.md](mac/README.md).

### Command line (Windows)

| Option | What it does |
|---|---|
| `--tray` | Start in the tray without opening the window. |
| `--install [--startup] [--quiet]` | Install for this Windows user and start in the tray. `--startup` also turns on start with Windows. |
| `--uninstall [--quiet]` | Uninstall. Asks first unless `--quiet`; keeps your settings. |
| `--exit` | Close the running copy. |
| `--selftest` | Run the built-in checks and print the results. |

## Make a release (maintainers)

1. Set the version in `windows/src/Installer.cs` (`Version = "1.0.9"`). Versions go 1.0.x first: raise the last number for each release.
2. Add a `## 1.0.9` section at the top of [CHANGELOG.md](CHANGELOG.md).
3. Commit, then tag and push: `git tag v1.0.9` and `git push origin main v1.0.9`.

The **Release** workflow then builds Windows and macOS, runs the Windows self-tests, and publishes the release with that version's changelog notes and both downloads. It stops if the tag and the version in `Installer.cs` don't match.

Once code signing is set up (the secret `SIGNPATH_API_TOKEN` and the variable `SIGNPATH_ORGANIZATION_ID` in the repository settings), the workflow also sends `SilkyScroll.exe` to SignPath and waits for you to approve the signing request there. Approve it within an hour. Without these settings, the release is built unsigned.

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org)

SilkyScroll has applied for free code signing through SignPath Foundation; until it is accepted, releases are not signed. Who may change and approve releases, what gets signed, and the privacy statement are in [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md).

## License

[MIT](LICENSE). SilkyScroll isn't affiliated with Logitech; "Logitech" and "MX Master" are trademarks of their owner, mentioned only to describe the scrolling feel.
