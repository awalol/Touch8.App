# Touch8 GUI for Windows

<img width="919" height="54" alt="image" src="https://github.com/user-attachments/assets/c2287c7b-73ea-4a82-87b0-1618ec07f4e9" />
<img width="917" height="53" alt="image" src="https://github.com/user-attachments/assets/1204aa96-1ff4-4abd-bfa5-8a299eb28aa4" />

English | [简体中文](README.zh.md)

Touch8 is a Windows user-mode application for the MacBook Touch Bar. Its WinUI 3 interface lets you edit and try out a layout on your desktop, then use the same visuals and controls on a physical T1 Touch Bar.

## Running Touch8

On Windows x64, use the .NET 10 SDK or a newer SDK that can target .NET 10.

```powershell
dotnet build Touch8.slnx
dotnet run --project src/Touch8.App
```

- **Layout editing** is off by default. Enable Edit Layout, then select an empty slot or a component in the preview to open its menu. Choosing a component already in another slot swaps the two slots' contents. Choose Empty to remove a component. Touch8 saves the layout automatically to `%LOCALAPPDATA%\Touch8\layout.json`.
- **Volume control** is available as soon as the app starts. Tap the volume button to open the slider, or hold it for about 380 milliseconds and drag left or right. After release, the slider stays open for 1.2 seconds. A pointer that reports HID pressure can open it sooner by reaching the pressure threshold. You can also swipe directly from the button. Dragging adjusts the volume of the default Windows multimedia output device.
- **Now playing and lyrics** follow the active Windows System Media Transport Controls (SMTC) session. The left side shows the artwork, track title, and artist provided by the player. Touch8 uses the SMTC playback position to highlight and scroll lyrics. In Online Lyrics, you can enable, disable, and reorder NetEase Cloud Music and LRCLIB. Touch8 queries them in that order by default. It uses the NetEase track ID when available. Otherwise, it matches the title and artist and considers the album and duration. The newer NetEase API prefers native YRC word timing and falls back to line-timed LRC. Touch8 highlights whole lines by default for lyrics with line-level timestamps. Enable the option to force the left-to-right sweep for line-timed lyrics.
- **Playback seeking** opens a progress slider to the right of the track information when you tap the artwork, title, or artist in the desktop preview or on the physical Touch Bar. While you hold the slider, its thumb turns square and the target time appears next to the touch point. Release to seek, or tap the track information again to close the slider. Its track background becomes translucent over an artwork background, matching the buttons on the right. Seeking requires the current player to report a valid duration and support seeking through Windows SMTC.
- **Lyrics and progress colors** use Material Design 3 colors extracted from the current track's artwork. The played portion uses the lyric highlight color, and the remaining portion uses a darker shade. Touch8 uses its default palette when artwork is unavailable.
- **Background options** in the live preview include No Background (default), Artwork Colors, and Blurred Artwork. Touch8 saves the selection automatically and applies it to both the preview and the physical Touch Bar. Artwork backgrounds crossfade between tracks and return to the default color when artwork is unavailable. Backgrounds switch immediately when Windows animation effects are off.
- **Touch Bar auto blanking** is configurable below the live preview. The default is 60 seconds, and 0 disables it. Following Android's dim timing, the display fades to half brightness up to 7 seconds before the timeout, proportionally less for short timeouts at 20% of the total. It fades to black when the timeout expires. SMTC track or playback position changes, touches on the physical bar, and preview control interactions restart the timer. The bar pauses refreshes while asleep, and the first touch wakes it without activating a control.
- **NetEase Cloud Music playback position** is available through InfLink-rs. If Touch8 reports that seeking is unavailable, follow the plugin's instructions to install and enable it, then restart NetEase Cloud Music. InfLink-rs exposes the track ID and playback timeline through SMTC. [InfLink-rs](https://github.com/apoint123/inflink-rs)
- **Media controls** for previous track, play/pause, and next track appear immediately to the right of the track information by default. To move them, enable Edit Layout, select the second slot on the left or the media area on the right, and choose Media Controls. Exit edit mode to use the SMTC actions supported by the active player.
- **Compact layout** uses 57 logical points for the volume control and 60 for the clock, based on the button proportions of the collapsed macOS Control Strip. Track information occupies 158 points on the left by default. Lyrics are centered in the space between the side components. Empty slots retain clickable areas in edit mode. Text is clipped or scrolls horizontally within its assigned area.

## DFRDisplayKm-UMDF Display Driver

DFRDisplayKm-UMDF is a UMDF 2 port of the original DFRDisplayKm driver that runs in Windows user mode. Touch8 uses it to send frames to the physical Touch Bar.

**You can install and use this driver with Windows Test Mode (`TESTSIGNING`) turned off. Windows must trust the certificate used to sign the driver package.** If you use the self-signed certificate generated by the repository's script, import it into the local computer's Trusted Root Certification Authorities and Trusted Publishers stores before installing the driver.

The driver repository includes source code, build instructions, and installation steps. [DFRDisplayKm-UMDF](https://github.com/awalol/DFRDisplayKm-UMDF)

## Connecting a T1 Touch Bar

1. Connect the ESP32-P4 adapter board running the `touch8` firmware to Windows through HUSB. The adapter powers and drives the A1706 panel. For touch input, follow the firmware repository's instructions to embed and flash the J79 firmware.
2. Follow the DFRDisplayKm-UMDF installation instructions to install the signed `DFRDisplayUmdf.inf` for `USB\VID_05AC&PID_8600&MI_01`. The Touch8 adapter exposes `MI_01` directly. `MI_00` uses the Windows HID driver.
3. Run Touch8 and check the T1 display and T1 touch statuses below the preview. The display status changes to Connected when the driver acknowledges the first frame. Touch8 automatically retries lost connections. If the display interface is busy, close any other app using the Touch Bar.

The physical Touch Bar reflects layout changes in real time. The Edit Layout switch affects interactions in the desktop preview only. On the physical Touch Bar, you can tap the media buttons, tap the volume button and drag the slider, or hold or swipe on the volume button. The T1 HID report provides touch state and coordinates, so its volume gestures use press duration and movement.

The hardware integration targets one 2170 × 60 Touch8/A1706 device with USB ID `05AC:8600`. Testing covers the Touch8 adapter. The USB configuration and protocol compatibility of the built-in T1 iBridge in MacBooks require separate testing.

## Project Structure

| Project | Responsibilities |
| --- | --- |
| `Touch8.Core` | Defines components, slots, hit areas, and volume gestures. Parses lyrics and generates animation frames. `BarRenderer.Draw` draws the same `BarFrame` to an `SKCanvas` at the requested size. |
| `Touch8.Windows` | Integrates Core Audio, Windows media sessions, online lyrics, and T1 hardware. Background rendering uses the driver's RGB24 framebuffer interface. HID input maps touch points to `BarGeometry` logical coordinates. |
| `Touch8.App` | Provides the WinUI 3 interface, layout storage, Skia preview, and device status. Handles gestures and media actions from the desktop preview and physical Touch Bar on the dispatcher thread. |

## Related Projects and References

| Project | Reference |
| --- | --- |
| [DFRDisplayKm](https://github.com/imbushuo/DFRDisplayKm) | Windows display driver and user-mode frame update sample that serve as a starting point for hardware display integration. The project confirms support for T2 models and lists T1 support as unverified. |
| [mbp16-DFRContentHost](https://github.com/Naozumi520/mbp16-DFRContentHost) | Avalonia user-mode display host that shows the framebuffer path and resolution differences for 16-inch models. |
| [MacBook-TouchBar-Windows](https://github.com/Gleb200/MacBook-TouchBar-Windows) | DFRDisplayKm-based Windows user-mode host and control panel with examples of input handling, app switching, and media integration. |
| [Lyrimuse](https://github.com/Yudaotor/lyrimuse/blob/main/lyrimuse/Sources/lyrimuse/UI/TouchBarPreviewStage.swift) | Reference for opening the corresponding settings popover by clicking a region of the live preview. |
| [TaskbarLyrics](https://github.com/ANYNC/TaskbarLyrics) | Reference for media sessions, lyric sources, rendering layers, and how the current lyric line is highlighted and scrolled into view. |
| [Apple Touch Bar guide](https://support.apple.com/guide/mac-help/use-the-touch-bar-mchlbfd5b039/mac) | Reference for the Control Strip on the right and horizontal swipes to adjust volume. |
