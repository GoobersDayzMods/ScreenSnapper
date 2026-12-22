# Screen Snapper by Goobers

Take lots of screenshots quickly, for wiki pages: set an area or a window once, then each hotkey press saves a picture. No dialogs. It also records short video clips and turns them into GIFs.

## Download and install

1. Go to the **[Releases page](https://github.com/GoobersDayzMods/ScreenSnapper/releases/latest)** and download **`ScreenSnapper.exe`**.
2. Double-click it.
   - Windows may show **"Windows protected your PC"**, because the app isn't code-signed. Click **More info → Run anyway**.
3. The first time it asks **"Install Screen Snapper on this PC?"**. Click **Yes**, then **Install**.
   - It installs for your Windows user only (no admin): `%LOCALAPPDATA%\Programs\ScreenSnapper`
   - It adds Start Menu and desktop shortcuts, and an entry in *Settings › Apps* to uninstall it. You can tick *Start with Windows* if you want.
4. To pin it to the taskbar: start it, then right-click its taskbar icon → **Pin to taskbar**.

Runs on Windows 10/11 as-is. Only video recording needs one extra file (FFmpeg); the app offers to download it the first time you record.

## Updates

- Screen Snapper checks for a new version when it starts. When one is out, you get a notice, and **Check for updates** in the menu bar turns orange.
- Click **Check for updates** (or *Help › Check for updates…*), answer **Yes**. It downloads the new version, swaps it in and restarts. Your settings and screenshots stay.
- You can turn the automatic check off in *Settings › Startup*.
## Default hotkeys

| Keys | What it does |
|---|---|
| **Ctrl+PrintScreen** | Capture the area / window you set (or the monitor under the mouse if none is set) |
| **Shift+PrintScreen** | Pick an area: drag a box, or click a window |
| **Ctrl+Shift+PrintScreen** | Full screen: the monitor you chose (see "Which screen" below) |
| **Ctrl+Shift+E** | Open the last shot in the editor |
| **Ctrl+Shift+R** | Start / stop recording video |
| **Ctrl+Shift+P** | Pause / go on (only while recording) |

Change them in **Settings › Hotkeys**. Plain PrintScreen is taken by Windows' own Snipping Tool by default. To use it here, turn off *Windows Settings › Accessibility › Keyboard › "Use the Print screen key to open screen capture"*.

Hotkeys work while any window has focus, including a game, and **never take focus away from it**. Open menus stay open.

## Taking game screenshots (DayZ)

- Run DayZ in **Windowed** or **Borderless** mode. In exclusive Fullscreen, every screen-capture tool gets a black picture. A smaller window, for example 1600×900, is handy: the game no longer fills your main monitor.
- Click **Window list** (in the bar or the main window, or *Lock to window* in the tray menu) and pick **DayZ** from the list. You never have to click on the game itself.
- With *"inside of the window only"* on (the default), shots contain just the game picture without title bar or borders. The lock follows the window if you move it.
- Press **Ctrl+PrintScreen** for every shot.
- Need time to open a hover menu? Use **In 3 s** / **In 5 s** in the main window, or set a delay in *Settings › Capture*.

## The area marker and the bar

- The light blue outline only **marks** where pictures come from. It sits just outside the edges, nothing covers the area, and clicks always go straight through. If the area fills a whole monitor (a full-screen game), no outline is drawn at all.
- The small bar has: capture, re-pick, window list, outline on/off, edit last, open folder, main window, and **✕** (forget the area).
  - If the target fills a monitor, the bar goes to another monitor.
  - Drag the bar by its text to move it. Right-click it to reset the shot counter.
- The outline and the bar never show up in your screenshots.

## Recording video

1. Pick an area or window, as for pictures. With none picked, the full screen is recorded.
2. Click **Record** or press **Ctrl+Shift+R**. After a 3-second countdown it records. A small bar shows the time, with **Pause**, **Stop** and **Throw away**. The bar and the outline are never in the video.
3. Press **Ctrl+Shift+R** again to stop. The clip (`clip-0001.mp4`) appears under **Recent shots**, where you can name it like a picture.

- The first time, Screen Snapper asks to download **FFmpeg**, a free video tool (about 115 MB, once). It checks that the file is genuine.
- The small ▾ arrow next to **Record** has the quick options: full screen, PC sound, microphone, mouse cursor, 30 or 60 fps, quality. More (video size, countdown, automatic stop, file name) is in *Settings › Recording*.
- **PC sound is everything you hear**, so also Discord and music. Turn it off or mute those first.
- Don't move the window while recording: the recorded place stays where it was. The bar says "Window moved!" if that happens.
- It copies the picture from the screen and doesn't touch the game. Run DayZ in **Borderless** or **Windowed** mode.
- **Ctrl+Shift+R** also means "reload fully" in web browsers. While Screen Snapper runs, it gets those keys. Change it in *Settings › Hotkeys* if you need them.

### Trim and GIF

Double-click a clip. Drag the two handles to the part you want, then **Save trimmed video** or **Save as GIF**. Both save a new file; the original stays. GIFs have no sound and get big quickly, so keep them under about 10 seconds.

## Which screen full screen takes

Pick it in any of three places. The choice is remembered and used by the full-screen hotkey:

- **Main window › the small ▾ arrow next to Full screen:** pick the monitor. The Full screen button itself just takes the picture.
- **Tray icon › Full screen takes:** switch without capturing.
- **Settings › Capture › Full screen takes.**

Choices: *the monitor the mouse is on* (default), *Monitor 1, Monitor 2, …* (same numbers as Windows Settings › System › Display, with size and position), or *all monitors together*.

## Naming shots

Every shot appears at the top of **Recent shots** in the main window: a picture with a name box underneath. Keep the main window on your top monitor.

- Leave the name alone and the shot keeps its number (`shot-0001.png`, `shot-0002.png`, …).
- To rename: click the name under a picture, type, press **Enter**. The file is renamed and the next picture's name box is selected, so you can name a whole batch in a row. **Esc** undoes your typing.
- A new shot showing up never takes focus from the game. Only clicking in the main window does.
- Double-click a picture to edit it. Right-click it for rename, copy, show in folder, or delete to the Recycle Bin.
## File names and folder

- **Folder:** `Pictures\ScreenSnapper` by default (Settings › Saving).
- **File name template** (Settings › Saving): `{n}` = number, `{date}`, `{time}`, `{window}` = locked window title. Example: `wiki-spawner-{n}` → `wiki-spawner-0001.png`. Numbers continue from the highest one already in the folder.
- **Format:** PNG (crisp menus and text) or JPG (smaller).
- **Options:** copy each shot to the clipboard, open the editor after each shot, border / drop shadow.

## Editor

Double-click a shot in the main window, or press **Ctrl+Shift+E** for the last one. Tools, with the key that selects each:

| Key | Tool |
|---|---|
| **A** | Arrow |
| **L** | Line |
| **R** | Rectangle |
| **E** | Ellipse |
| **P** | Pen |
| **H** | Highlighter |
| **B** | Blur (hides names, IPs, Steam IDs) |
| **T** | Text (optional background pill) |
| **N** | Step numbers 1, 2, 3 |
| **C** | Crop |

- Hold **Shift** to snap lines to 45° or to draw squares and circles.
- **Ctrl+Z / Ctrl+Y** undo and redo. **Ctrl+S** saves over the file, **Ctrl+Shift+S** saves a copy, **Ctrl+C** copies the image.
- **Ctrl+wheel** zooms.

## Other

- **Main window:** big buttons (pick area, window list, capture, full screen, delayed capture, folder, settings) and recent shots with name boxes. **X quits the app**; minimize it (–) to keep the hotkeys running. Prefer the tray? Settings › Startup › "Close button hides to the tray".
- **Pin to the taskbar:** install it, start it from the Start Menu, then right-click its taskbar icon › Pin to taskbar.
- **Tray icon:** capture, pick, lock to window, open folder, settings, quit.
- **Multiple monitors and DPI scaling:** handled. All capture positions are real screen pixels.
- **Settings and log:** `%APPDATA%\ScreenSnapper\settings.ini` and `log.txt`. FFmpeg and video thumbnails: `%LOCALAPPDATA%\ScreenSnapper`.

## For developers: build and release

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

This uses the C# compiler that ships with Windows (.NET Framework 4.x), so no SDK is needed. The output goes to `dist\ScreenSnapper.exe`.

To publish a new version for everyone:

1. Raise `Version` in `src\Installer.cs` (e.g. `1.1.0` → `1.2.0`).
2. Run:

   ```powershell
   powershell -ExecutionPolicy Bypass -File release.ps1 "What changed"
   ```

   It builds, commits, tags `v1.2.0`, pushes, and creates a GitHub release with `ScreenSnapper.exe` attached. Installed copies then offer the update.
