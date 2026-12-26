# TryMe

A menu bar, a Dock and a live desktop for Windows 11. TryMe runs beside Explorer as a normal user program and takes the place of the taskbar. When you quit, the taskbar and your own settings come back.

![The desktop in dark colours: the Menu Bar at the top, the Controls panel open on the right, a large clock in the corner, and the Dock with the icon under the pointer magnified](docs/desktop.png)

TryMe's own code drew the pictures on this page, with sample data: the song, the network name, the files and the notifications are made up.

> **The taskbar and the desktop icons disappear at the first start.** To get them back, click the Windows logo at the left end of the Menu Bar and choose **Quit TryMe**, or run `dist\TryMe.exe --quit`. The full list is under [What the first start changes](#what-the-first-start-changes).

## What is on the screen

| Part | What it does | How to open it |
|---|---|---|
| Dock | Pinned and running apps, a calendar, your downloads and the Recycle Bin. Icons grow under the pointer. | Always there, or hidden until you need it |
| Controls | Brightness, sound, Wi-Fi, Bluetooth, nine switches, the current song, battery, CPU, memory, GPU and background apps | The sliders in the Menu Bar, or a click on RAM, Wi-Fi or the battery |
| Today | A calendar and your latest notifications | The clock or the bell in the Menu Bar |
| Now playing | Cover, position in the song, previous, pause and next | The cover in the Menu Bar, while something plays |
| Volume | A large volume line | The speaker in the Menu Bar, or the volume keys |
| Themes | Three built-in procedural themes (Dusk hills, Midnight fjord, Morning mist), optional video wallpapers, and desktop switches | The palette in the Menu Bar |
| Downloads | Your 16 newest downloads. The badge counts what arrived since you last looked. | The folder in the Dock |
| Window previews | Live pictures of an app's windows | Rest the pointer on a running app in the Dock |
| Quick Look | Frosted glass preview for images, text or code, media, ZIP contents, and Windows shell thumbnails for PDF and documents | Press Space on a selected file in File Explorer (arrow keys move between files, Enter opens, Space or Esc closes) |
| Window tiling menu | Eight snap layouts (left, right, fill, center, and four quarters) with a live snap frame | Hold the pointer for 0.4 s over a window's round green button |
| Dock minimize and restore animation | Smooth scale animation directly into and out of a window's Dock icon via DirectComposition | Click the round yellow button to minimize, click the Dock icon to restore |
| Screenshot HUD | Frozen screen area capture or window capture (Space), saved as PNG to `Pictures\Screenshots` and copied to the clipboard, with a 5 s draggable preview card | Ctrl+Shift+4 |
| Auto day and night mode | Switches TryMe and Windows between Light (07:00 to 18:00) and Dark (18:00 to 07:00) automatically | Settings > Appearance > Mode > Auto (day / night) |
| Spotlight | Finds apps, files and Windows settings pages, works out sums, converts units and currencies, searches the web | Alt+Space |
| Launchpad | All your apps | Ctrl+Alt+Down, the Dock, 4-finger touchpad pinch, or the bottom left corner |
| Mission Control | All open windows side by side (skipped when no window is open) | Ctrl+Alt+Up, 3-finger swipe up, or the top left corner |
| App switcher | One icon per app | Alt+Tab |
| Space slide and touchpad gestures | Smooth horizontal slide directly between open apps or virtual desktops while Menu Bar and Dock stay pinned | 3-finger swipe left/right (apps), up (Mission Control), down (Desktop); 4-finger pinch (Launchpad), spread (Desktop); Ctrl+Win+Left/Right (virtual desktops) |
| File Explorer | Dark glass and left round buttons in Dark mode; light Acrylic title bar, subtle translucency (~88%) and right round buttons in Light mode | Every File Explorer window while Windows transparency effects are on |
| Round window buttons | Matching red, yellow and green round buttons covering native caption buttons in other apps | Top right of other app windows (games, admin and anti-cheat apps excluded) |
| Desktop | A large clock, an edge light that moves with your music, built-in static themes, and optional video wallpapers | Always there |

![The desktop in light colours with the Today panel open: a month calendar and three notifications](docs/light.png)

![Four more panels: now playing, downloads, volume, and Spotlight working out a sum](docs/panels.png)

The menus are in English and Indonesian.

## Build and run

You need Windows 11 (x64), Git and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). TryMe asks for no administrator rights.

```powershell
git clone https://github.com/Artaniel901/TryMe.git
cd TryMe
powershell -ExecutionPolicy Bypass -File tools\build.ps1 -Publish
dist\TryMe.exe
```

Quit TryMe before you build again, because Windows does not let the build replace a running program. To use the finished `dist` folder on another PC, the .NET 10 Desktop Runtime (x64) is enough.

If the C++ tools of Visual Studio or its Build Tools are installed, together with a Windows SDK, the build also makes `TryMeStart.exe`. With **Start with Windows** on, this small program shows a picture of the Menu Bar, the Dock and the clock right after you sign in, and TryMe replaces it once it has loaded. Without it everything works, TryMe just shows up later after a sign-in.

## What the first start changes

These are on from the start. Each has a switch in Settings (Windows logo, **TryMe Settings…**) or in Themes.

- The Windows taskbar is hidden.
- Desktop icons are hidden. The files stay where they are, and Launchpad lists the shortcuts.
- A new app window that would fill the screen opens in a smaller size. Games and full screen video are left alone.
- A full screen app goes to the Dock when you switch to another app.
- File Explorer turns into dark glass when Windows is in Dark mode with transparency effects on (with its command row moved into the three dots next to the round buttons). In Windows Light mode, TryMe applies light Acrylic to the title bar and subtle whole-window translucency (~88%) with round buttons on the top right; you can turn that off in Settings.
- Other app windows get matching round window buttons in their top right corner. Admin windows, games and anti-cheat apps are left alone.
- Hovering the round green button for 0.4 s opens the 8-slot window tiling menu; clicking the round yellow button scales the window into its Dock icon.
- Pressing Space on a selected item in File Explorer opens Quick Look. It stays off while renaming a file or typing in the search box.
- Alt+Tab opens TryMe's switcher, and TryMe registers Alt+Space (Spotlight), Ctrl+Alt+Up (Mission Control), Ctrl+Alt+Down (Launchpad) and Ctrl+Shift+4 (Screenshot HUD) unless another app already owns them.
- On a Windows Precision Touchpad, 3-finger swipes slide directly between open apps (left/right), open Mission Control (up) and show the desktop (down); 4-finger or 5-finger pinch opens Launchpad and spread shows the desktop. Windows' built-in 3-finger swipe is turned off while TryMe runs and restored when you quit. Ctrl+Win+Left/Right slides between virtual desktops.
- Resting the pointer in a corner runs a corner action: top left opens Mission Control, bottom left opens Launchpad, bottom right shows the desktop.

The volume keys show TryMe's volume line in place of the one from Windows. There is no switch for that.

Off until you turn them on: starting with Windows, Auto day/night appearance, TryMe's built-in wallpaper themes (choose one in the Themes palette), and TryMe's own mouse pointers.

Before TryMe changes the taskbar, the colour mode, the wallpaper, the pointers or the 3-finger touchpad swipe, it writes down your own values and puts them back when you quit. If it ever crashes, run `dist\TryMe.exe --quit`, or start TryMe again and quit it. Windows keeps a wallpaper for each virtual desktop: if yours is still missing on one of them, run `dist\TryMe.exe --quit` on that desktop. Settings also keeps the latest 20 backups, with a **Restore** button.

With **Start with Windows** on, signing out or restarting does not count as quitting: the taskbar and the icons stay hidden so the old desktop does not flash up at the next sign-in. If you use a video and have one monitor, its first picture is your Windows wallpaper during that time. Quit TryMe to get everything back.

## Themes and wallpaper videos

TryMe includes three original themes drawn in code (`Dusk hills`, `Midnight fjord` and `Morning mist`). They appear in the Themes panel on every PC with no extra files, and each sets matching glass tint, accent colour, clock shade and edge light. Your original Windows wallpaper comes back when you pick **My wallpaper** or quit TryMe.

This repository contains no video files, because the three videos used during development belong to other people. If you want animated video wallpapers, convert your own MP4 files with Python and an [ffmpeg](https://ffmpeg.org) build that has libx264:

```powershell
pip install numpy
python tools\make-wallpaper.py C:\path\to\ffmpeg.exe C:\path\to\video.mp4 dist\Wallpaper\ocean
```

There are three video slots: `ae86`, `train` and `ocean`. Their colour palettes live in [`TryMe/Scene.cs`](TryMe/Scene.cs). Once converted, they appear alongside the built-in themes in the Themes panel and rotate after sleep or restart.

Video playback runs in a second process on the GPU. That process stops while an app is full screen, on battery, when the PC is locked or the screen is off, when Motion or Windows animation effects are off, and 20 seconds after a maximised window covers the desktop.

## What it reads and stores

TryMe has no telemetry and no account. It goes online in one case: when you type an amount of money in Spotlight, it downloads exchange rates from the European Central Bank. A web search opens in your browser.

| Place | What is in it |
|---|---|
| `%APPDATA%\TryMe` | Settings, pinned apps, original Windows values, backups, generated theme art and pointers, and logs |
| `%LOCALAPPDATA%\TryMe` | App list with cached icons, and ECB exchange rates. Safe to delete; TryMe recreates it. |
| `%USERPROFILE%\Pictures\Screenshots` | PNG files saved when you take a screenshot with Ctrl+Shift+4 |
| `HKCU\Software\TryMe` | Startup picture cache for `TryMeStart.exe` |
| Task Scheduler, `TryMe <your user name>` | Only when **Start with Windows** is on. Falls back to the user `Run` key if Task Scheduler refuses. |

Notifications are read only while Today is open and are never stored. Spotlight's file index stays in memory only and is dropped two minutes after Spotlight closes. It covers Desktop, Documents, Downloads, Pictures, Videos and Music, and can be switched off.

To remove TryMe, turn off **Start with Windows**, quit, check that your taskbar and wallpaper are back, and delete its folder and the paths above.

## Known limits

TryMe runs entirely from outside Windows and other apps (no DLL injection, no explorer hooks, no administrator privileges). That design keeps anti-cheat software happy and leaves Windows clean on quit, and it comes with real trade-offs:

- Full background blur behind the File Explorer file list works in Windows Dark mode only, because in Light mode Windows paints Explorer's file list in opaque white with black GDI text. In Light mode, TryMe uses light Acrylic on the title bar plus subtle whole-window translucency (~88% opacity, optional in Settings > Appearance) so the desktop stays visible without injecting DLLs into `explorer.exe`; text and thumbnails fade slightly with the window. When Windows Transparency effects are turned off, File Explorer stays native.
- File Explorer's glass layout relies on matching Explorer's internal WinUI header height. TryMe tolerates small DPI rounding differences, and a future Windows 11 redesign can still change Explorer's child windows enough that TryMe leaves it alone. Column header bars stay black because nothing is injected into `explorer.exe`, Gallery stays opaque to keep photo colours accurate, and file pickers of other apps stay native.
- Round buttons on other apps cover native caption buttons with live DWM thumbnails copied from neighbouring pixels of the title bar. On patterned or animated browser themes (such as Chrome themes), a faint rectangular seam can still show beside the dots. If an app draws custom buttons without standard hit-testing, resizes aggressively, or exposes a sliver of its native close button during a window zoom, Windows' red close hover fill can briefly bleed into the cover until the window settles.
- Elevated apps (Task Manager, elevated terminals, installers), games, and Riot software keep their native Windows buttons. Windows UIPI blocks non-admin overlays over elevated windows, and games/anti-cheat paths are skipped on purpose.
- Touchpad gestures (3-finger app slide, 4-finger or 5-finger pinch/spread) require a Windows Precision Touchpad that exposes HID multitouch digitizer reports (`0x0D/0x05`). Older non-Precision touchpad drivers will not trigger them, and Windows 11's own 4-finger desktop swipe can still win if your fingers drift sideways instead of pinching straight in or out.
- Quick Look previews images, plain text and code, audio/video, ZIP file lists, and Windows shell thumbnails for PDF or Office documents. It does not render interactive multi-page PDF scrolling or embedded Office editors.
- Screenshot HUD (`Ctrl+Shift+4`) captures the primary monitor only.
- Multi-monitor setups (mixed DPI scales or separate per-monitor wallpapers), battery saver mode, and live `dwm.exe` restarts have limited testing; primary development and testing ran on a single screen at 150% scaling. If monitors use separate wallpapers, avoid turning on TryMe's wallpaper or built-in themes, since Windows restores only one wallpaper path cleanly.
- Do Not Disturb, Airplane Mode, Night Light, and live toggling of Windows' 3-finger touchpad swipe rely on undocumented Windows interfaces and can break after a Windows feature update.

## Working on the code

```powershell
powershell -ExecutionPolicy Bypass -File tools\build.ps1   # build only
dotnet test TryMe.Tests -c Release                         # 572 tests
```

The app is C# and WPF with no third-party NuGet dependencies (only xUnit for tests). `Starter/Start.cpp` is the small C++ helper for fast sign-in. Both share one binary image format, so keep `StartSheet.cs` and `Start.cpp` in sync when changing the startup picture.

## Licence

[MIT](LICENSE). Line icons come from [Lucide](https://lucide.dev), see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

TryMe is inspired by the macOS desktop and has no connection to Apple. Spotlight, Launchpad, Mission Control and Quick Look are Apple's names. All code, procedural themes, pointers and icons here are original.
