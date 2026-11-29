# Desktop Widgets

Lightweight widgets that live on your Windows desktop, without the Windows Widgets board.
One small app (about 120 MB of RAM for half a dozen widgets, ~0% CPU when idle) runs all of them.

| Widget | What it does |
|---|---|
| **Photo frame** | Slideshow from any folder, with fade transitions, fill or fit, rounded or ellipse shapes, and a frame color and thickness of your choice. Pixel-exact rendering with optional sharpening. |
| **Sticker** | The same widget set up with no frame, a transparent background and a transparent PNG: the image floats directly on the wallpaper. Can be rotated. |
| **Weather** | Current conditions plus a 3–7 day forecast from [Open-Meteo](https://open-meteo.com) (free, no account or API key). |
| **Locked note** | A notepad that opens with **Windows Hello**, the same PIN, face or fingerprint you use to sign in. The text is stored encrypted for your Windows account and locks again when Windows locks or after a few idle minutes. |

## Install

1. Download **`PhotoFrame.exe`** from the [latest release](../../releases/latest).
2. Put it somewhere permanent, for example `Documents\DesktopWidgets\`, and double-click it.
   - Windows SmartScreen may warn you because the exe isn't code-signed. Click **More info › Run anyway**, or build it yourself (see below).
3. A photo frame appears on your desktop. Use the tray icon or right-click a widget to add more: **New photo frame**, **New weather widget** or **New locked note**.

Requires Windows 10 or 11. The .NET Framework 4.8 it uses is already part of Windows.

## Using the widgets

- **Move:** drag the widget. **Resize:** drag an edge or the grip in the hover toolbar.
- **Hover toolbar:** ✕ remove · ⚙ settings · 🔒 lock position and size · plus buttons specific to each widget.
- **Photo frames:** scroll the wheel for the next or previous image, **Ctrl + scroll** to rotate, double-click to open the image.
- **Weather:** double-click to refresh. Choose a city in Settings and click **Find**.
- **Settings › Layer:** *On desktop* (behind your windows, survives Win+D), *Normal* or *Always on top*.
- **Settings › Stacking:** Back, Middle or Front among desktop widgets. For example, put stickers on Front so they stay above the frames.
- **Settings › Start with Windows**: creates a per-user scheduled task named `DesktopWidgets` that runs when you sign in. No admin rights needed; unticking removes it.
- Lost a widget off-screen? Use the tray icon › **Gather widgets to screen center**.

### Making a sticker

**Drag an image file onto any widget**, or use the tray icon or right-click › **New sticker from file…** or **New sticker from clipboard** (e.g. after *Copy image* in a browser). The sticker appears with:

- **Plain backgrounds removed automatically**: white, black or any solid color, with soft edges cleaned of the background color.
- **Images that already have transparency kept as they are.**
- **Empty margins trimmed**, no frame, and stacking set to Front.

In the sticker's settings you can adjust the **tolerance** (how much of the background color to remove) and **remove enclosed areas** (gaps inside the shape, like between a guitar's neck and body). Changes apply live, and your original file is never modified.

Busy backgrounds (rooms, landscapes) need an AI cut-out: use **Paint › Remove background** in Windows 11, save as PNG, then drop that in.

An existing photo frame showing a transparent PNG can be switched with **Settings › Make it a sticker**.

## Privacy

- Weather requests send only the city name or its coordinates to Open-Meteo.
- The locked note never sees your PIN: Windows shows and checks the prompt itself, and the app only receives yes or no. Notes are encrypted with Windows DPAPI for your user account, so other accounts or another PC can't read them. The lock is meant to stop people at your keyboard; it isn't protection against malware running as you.
- Settings are stored in `%APPDATA%\PhotoFrameWidget\`.

## Build from source

No SDK or Visual Studio needed. It uses the C# compiler that ships with Windows:

```powershell
.\build.ps1
```

This produces `PhotoFrame.exe` next to the script. The code is in `src/`:

- `WidgetBase.cs`: shared window behavior (drag, resize, layers, stacking, toolbar)
- `FrameWindow.cs`: photo frame and sticker
- `WeatherWindow.cs`, `WeatherIcons.cs`: weather widget
- `NoteWindow.cs`, `Hello.cs`: locked note and Windows Hello
- `*Settings.cs`: settings windows
- `App.cs`: tray icon and widget manager

The code is C# 5 (the language version of the built-in compiler), so newer syntax like `$"..."` or `?.` isn't available.

## Uninstall

Untick **Start with Windows** in any widget's settings, exit the app from the tray icon, then delete the exe and `%APPDATA%\PhotoFrameWidget\`.

---

Built with [Claude Code](https://claude.com/claude-code).
