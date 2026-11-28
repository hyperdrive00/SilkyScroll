# Changelog

Versions before 1.0.8 were not published. They are listed for reference.

## 1.0.9

- Windows: the program file now carries its name and version (in its Properties → Details).
- Releases can be code-signed through SignPath Foundation; see the [code signing policy](CODE_SIGNING_POLICY.md). Each release's notes say whether its Windows download is signed.
- The README demo is a GIF, so it plays on GitHub.
- Windows: **Save current as new…** and **Import…** open your profiles folder. Save a profile in another folder (for example one that syncs between PCs) and SilkyScroll keeps your profiles there from now on; it offers to move the others, and **Settings → General** shows the new folder. **Import…** now also loads the profile you pick.
- Windows: in **Settings → General → Installation and files**, click a row to copy its path (or press Ctrl+C). A short "Copied" note confirms it.

## 1.0.8

First public release.

**Windows 10 and 11**

- Smooth scrolling for any mouse wheel: smooth steps (or quick clicks, if you prefer), a speed boost that grows with how fast you scroll, and a glide after a quick flick.
- Changes wait for **Apply**, so you can try them in the SilkyScroll window first. Hover over a setting or an ⓘ icon to see what it does.
- Calibration: measures how you scroll and suggests settings that fit you.
- Profiles: save setups, switch them from the tray icon, import and export them.
- Pauses during full-screen games. Whole-notch apps for programs that jump too far.
- Optional scroll-knob support: **Record…** learns what your knob sends.
- Installs per user without administrator rights. Start with Windows is off unless you turn it on. Uninstall from the app or from Windows Settings → Apps; your settings stay unless you choose to delete them.
- English and Simplified Chinese.

**macOS 13 or later** (not tested on a real Mac yet)

- The same features as Windows, except **Record…** for knobs (only the 514C:8850 keypad's knob is recognized).

## 1.0.7

- Knob support is a single switch, **I use a scroll knob**, off by default; while it's off, nothing about a knob appears.
- **Record…** learns what any knob sends (wheel clicks from its own device, or two keys) instead of only recognizing one keypad. SilkyScroll only listens and never changes the knob or its software. (Windows; the Mac still recognizes only the 514C:8850 keypad.)

## 1.0.6

- Mac: changes wait for **Apply** (and are tried in the settings window first), short labels with hover tips, calibration, pause while gaming, and whole-notch apps, as on Windows. Still not tested on a real Mac.
- New README with a Chinese version (`docs/README.zh-CN.md`) and screenshots.

## 1.0.5

- Windows: cleaner settings window. Short labels, with the explanations in hover tips (the ⓘ icons and each setting's label). Example text inside empty text boxes.

## 1.0.4

- macOS version (menu-bar app). Profile files work on Windows and Mac.
- Windows: settings wait for **Apply**. Until then, changes are only used in the SilkyScroll window, so you can try them there.
- Profiles: save, load, update, rename, delete (to the Recycle Bin), import and export. Switch profiles from the tray menu.
- The keypad-knob profile is optional and off for new users. Without it, SilkyScroll doesn't check which device each wheel click came from.
- Start with Windows is off unless you turn it on, in the install dialog or in **Settings → General**.
- New choice in **Settings → General**: when you close the window, keep running in the tray or quit.
- **Settings → General → Installation and files** lists everything SilkyScroll puts on your PC, with **Show in Explorer**.
- Uninstall asks first and can also move your settings to the Recycle Bin.
- Removed the keypad-programming commands (they did not work on this keypad) and the optional keyboard hook.

## 1.0.3

- Renamed from KnobScroll to SilkyScroll. Installing or starting SilkyScroll replaces an existing KnobScroll and keeps its settings.

## 1.0.2

- **Smooth each click** is its own switch; glides stay smooth either way.
- Calibration step 1 measures precise scrolling and the fastest speed you still want unboosted.

## 1.0.1

- Installs per user without administrator rights. Tray menu with on/off, settings, start with Windows and exit.
- Uses almost no CPU while idle: the precise system timer and the keypad listener only run while you scroll.
- Scrolling stays smooth while the settings window is closed (Windows 11 had been slowing the timer of the hidden tray app).

## 1.0.0

- Smooth, speed-sensitive scrolling for the mouse wheel and the 514C:8850 keypad knob, each with its own settings.
- Glide after a short, fast flick; continuous fast scrolling gets the speed boost only.
- Calibration that measures how you scroll and suggests settings.
- Pauses while a full-screen game is in front.
- English and Simplified Chinese.
