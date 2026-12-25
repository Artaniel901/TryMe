# TryMe

A menu bar, a Dock and a live desktop for Windows 11. TryMe runs beside Explorer as a normal user program and takes the place of the taskbar. When you quit, the taskbar and your own settings come back.

![The desktop in dark colours: the Menu Bar at the top, the Controls panel open on the right, a large clock in the corner, and the Dock with the icon under the pointer magnified](docs/desktop.png)

TryMe's own code drew the pictures on this page, with sample data: the song, the network name, the files and the notifications are made up.

> **The taskbar and the desktop icons disappear at the first start.** To get them back, click the Windows logo at the left end of the Menu Bar and choose **Quit TryMe**, or run `dist\TryMe.exe --quit`. The full list is under [What the first start changes](#what-the-first-start-changes).

## What is on the screen

| Part | What it does | How to open it |
|---|---|---|
| Dock | Pinned and running apps, a calendar, your downloads and the Recycle Bin. Icons grow under the pointer. | Always there, or hidden until you need it |
| Controls | Brightness, sound, Wi-Fi, Bluetooth, nine switches, the current song, battery, CPU, memory, GPU and the apps in the background | The sliders in the Menu Bar, or a click on RAM, Wi-Fi or the battery |
| Today | A calendar and your latest notifications | The clock or the bell in the Menu Bar |
| Now playing | Cover, position in the song, previous, pause and next | The cover in the Menu Bar, while something plays |
| Volume | A large volume line | The speaker in the Menu Bar, or the volume keys |
| Themes | Wallpaper, and switches for motion, the edge light and the desktop icons | The palette in the Menu Bar |
| Downloads | Your 16 newest downloads. The badge counts what came since you last looked. | The folder in the Dock |
| Window previews | Live pictures of an app's windows | Rest the pointer on a running app in the Dock |
| Spotlight | Finds apps, files and Windows settings pages, works out sums, converts units and currencies, searches the web | Alt+Space |
| Launchpad | All your apps | Ctrl+Alt+Down, the Dock, or the bottom left corner |
| Mission Control | All open windows side by side | Ctrl+Alt+Up, or the top left corner |
| App switcher | One icon per app | Alt+Tab |
| Space slide & 3-finger swipe | Smooth horizontal slide directly between open apps (no Alt+Tab picker) or virtual desktops; Menu Bar and Dock stay pinned | 3-finger touchpad swipe left/right (apps), up (Mission Control), down (Desktop); Ctrl+Win+Left/Right (virtual desktops) |
| File Explorer | Dark glass and three round window buttons | Every File Explorer window |
| Round window buttons | Matching red, yellow and green round buttons covering native caption buttons in other apps | Top right of other app windows (games, admin and anti-cheat apps excluded) |
| Desktop | A large clock, a light on the edge of the screen that moves with your music, and videos as wallpaper if you add some. On battery the light and the video stand still. | Always there |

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

If the C++ tools of Visual Studio or its Build Tools are installed, together with a Windows SDK, the build also makes `TryMeStart.exe`. With **Start with Windows** on, this small program shows a picture of the Menu Bar, the Dock and the clock right after you sign in, and TryMe replaces it once it has loaded. Without it everything works, TryMe only shows up later after a sign-in.

## What the first start changes

These are on from the start. Each has a switch in the settings (Windows logo, **TryMe Settings…**) or in Themes.

- The Windows taskbar is hidden.
- The icons on the desktop are hidden. The files stay where they are, and Launchpad lists the shortcuts.
- A new app window that would fill the screen opens in a smaller size. Games and full screen video are left alone.
- A full screen app goes to the Dock when you switch to another app.
- File Explorer turns into dark glass, as long as Windows is in dark mode with transparency effects on. Its row with New, Sort and View is hidden; the three dots next to the round buttons hold those commands and **Show Toolbar**.
- Other app windows get matching round window buttons in their top right corner (admin windows, games and anti-cheat apps are left alone).
- Alt+Tab opens TryMe's switcher, and TryMe takes Alt+Space, Ctrl+Alt+Up and Ctrl+Alt+Down unless another app already uses them.
- On a Windows Precision Touchpad, 3-finger swipes slide directly between open apps (left/right), open Mission Control (up) and show the desktop (down); Windows' built-in 3-finger swipe is disabled while TryMe runs and restored when you quit. Ctrl+Win+Left/Right slides between virtual desktops.
- Resting the pointer in a corner does something: top left opens Mission Control, bottom left opens Launchpad, bottom right shows the desktop.

The volume keys show TryMe's volume line in place of the one from Windows. There is no switch for that.

Off until you turn them on: starting with Windows, TryMe's own wallpaper (the hills in the pictures above) and TryMe's own mouse pointers.

Before TryMe changes the taskbar, the colour mode, the wallpaper, the pointers or the 3-finger touchpad swipe, it writes down your own values, and it puts them back when you quit. If it ever crashes, run `dist\TryMe.exe --quit`, or start TryMe again and quit it. Windows keeps a wallpaper for each virtual desktop: if yours is still missing on one of them, run `dist\TryMe.exe --quit` on that desktop. The settings also keep the latest 20 backups, with a **Restore** button.

With **Start with Windows** on, signing out or restarting does not count as quitting: the taskbar and the icons stay hidden, so that the old desktop does not flash up at the next sign-in. If you use a video and have one monitor, its first picture is your Windows wallpaper during that time. Quit TryMe to get everything back.

## Wallpaper videos

This repository contains no videos, because the three that TryMe's colours were chosen for belong to other people. Without videos you keep your normal wallpaper, with the clock and the edge light on top. To add your own you need Python and an [ffmpeg](https://ffmpeg.org) with libx264 (the GPL builds have it):

```powershell
pip install numpy
python tools\make-wallpaper.py C:\path\to\ffmpeg.exe C:\path\to\video.mp4 dist\Wallpaper\ocean
```

There are three places: `ae86`, `train` and `ocean`. Each has its own set of colours, which you can change in [`TryMe/Scene.cs`](TryMe/Scene.cs). After adding a video, choose it in Themes. The next one follows after each sleep or restart.

The video runs in a second process, on the graphics card. That process ends while an app is full screen, on battery, when the PC is locked or its screen is off, and with Motion or the animation effects of Windows switched off. Behind a maximised window the video pauses at once, and its process ends after 20 seconds.

## What it reads and stores

TryMe has no telemetry and no account. It goes online in one case: when you type an amount of money in Spotlight, it downloads the exchange rates of the European Central Bank. A web search opens in your browser.

| Place | What is in it |
|---|---|
| `%APPDATA%\TryMe` | Your settings and pinned apps, your own Windows values, the backups, TryMe's wallpaper and pointers, and two logs |
| `%LOCALAPPDATA%\TryMe` | The list of apps with their icons, and the exchange rates. You can delete it, TryMe makes it again. |
| `HKCU\Software\TryMe` | The picture for the next sign-in |
| Task Scheduler, `TryMe <your user name>` | Only with **Start with Windows** on. If Windows refuses the task, TryMe uses the `Run` key of your user account instead. |

Notifications are read only while Today is open and are never stored. The list of file names for Spotlight is only in memory, and is dropped two minutes after Spotlight closes. It covers Desktop, Documents, Downloads, Pictures, Videos and Music, and you can turn it off.

To remove TryMe, turn off **Start with Windows**, quit, check that your wallpaper is back, and delete its folder and the places above.

## Known limits

- It has been used on one laptop, with one screen at 150 % scaling. A second monitor, light mode and battery saver are not tested. If your monitors show different pictures, leave TryMe's wallpaper off: it goes on all of them, and only one of your pictures comes back.
- TryMe loads nothing into `explorer.exe`, because the anti-cheat of games can object to that. The price is that the row with the column names in File Explorer stays black. The Gallery page stays opaque on purpose, so that photos keep their colours.
- In light mode, or with transparency effects off, File Explorer stays as Windows made it. So do the file pickers of other apps.
- Do Not Disturb, Airplane Mode and Night Light use parts of Windows that Microsoft does not document, and the look of File Explorer depends on how its window is built today. An update of Windows can break them. File Explorer windows that TryMe does not recognise stay as Windows made them.

## Working on the code

```powershell
powershell -ExecutionPolicy Bypass -File tools\build.ps1   # build only
dotnet test TryMe.Tests -c Release                         # 526 tests
```

The app is C# and WPF without other libraries. `Starter/Start.cpp` is the small C++ program for the sign-in. The two share one picture format, so change `StartSheet.cs` and `Start.cpp` together.

## Licence

[MIT](LICENSE). The line icons come from [Lucide](https://lucide.dev), see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

TryMe is inspired by the macOS desktop and has no connection to Apple. Spotlight, Launchpad and Mission Control are Apple's names. The code, wallpaper, pointers and icons here are not Apple's.
