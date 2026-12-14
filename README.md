![Return Fire Remastered project emblem and title](title.png)

# Return Fire Remastered

Play your original English Windows edition of *Return Fire* on Windows 11. The kit preserves the game's palette, keyboard controls and sharp pixel edges. The English ISO also supports an experimental wider battlefield and HD cinematics built from your own disc files.

## Install v0.4.0 on Windows 11 (64-bit)

1. [Download the Windows ZIP](https://github.com/twosharprocks/Return-Fire-Remastered/releases/download/v0.4.0/Return-Fire-Remastered-v0.4.0-Windows.zip). Extract the whole folder to a writable local directory. The ZIP contains the launcher and documentation. Supply your own English Windows game files.
2. Open **Return Fire Remastered.exe** and click **Choose game folder**. Select the folder containing **RFIRE.BIN** at the root of your mounted or extracted ISO, or inside your extracted RIP. Keep the two editions in separate folders.
3. Select a display mode and click **Play**. The launcher starts with the original 4:3 window and Sharp filtering. It remembers your display, window size, filter and HD preference in **Settings/launcher.xml**.

**Upgrading from v0.3.0 or a preview?** Close the game and launcher. Back up the folder, then copy the new EXE beside your existing **PrivateGame** folder. Keep **HD-Cinematics**, **Settings**, **Profiles** and any private **Tools** folder in place. Existing films work without rebuilding. If you use **Play.cmd**, update its accompanying scripts too.

First setup imports the game to **PrivateGame** and verifies a pinned cnc-ddraw download. For offline setup put the original [cnc-ddraw 7.1.0.0 archive](https://github.com/FunkyFr3sh/cnc-ddraw/releases/tag/v7.1.0.0) beside the EXE as **cnc-ddraw.zip**. Later launches work offline. Keep a drive letter available from S through Z. The launcher uses Windows PowerShell and .NET Framework, and unpacks its scripts into a versioned local folder.

### Change controls

Select your player, then choose **Keyboard & joystick** (Alt+K) before pressing Play. Select **1-Player** or **2-Player**, choose a vehicle and click a key field. Press the new key and confirm both dialogs with **OK**. Keep the same player selected when you launch. The original editor requires the matching English Config.bin. Changes are logged in Settings/controls.log without the key values.

The mouse can now reach **Options → Config** during play. The launcher creates compatible working copies of the original editor locally and leaves the imported game and Config.bin intact.

### Portable saves and installation checks

The desktop launcher defaults to **Windows (shared)** on upgrade. Select **Portable** or create a named player to keep automatic saves under **Profiles/Portable**. First play copies supported Windows records. Exit normally before moving the folder. The launcher keeps five previous changed saves per player in **History**. A partial restore updates only the supplied category in an existing save.

Click **Verify installation** to check known game files, the wrapper, installed HD clips and the selected profile. See **Settings/verification.txt** for issues. After an interruption reopen the launcher on the same PC before playing again. Check the recovery message for a separate copy of interrupted data. See [v0.4.0 notes](RELEASE-NOTES.md) for limits, Pixel Perfect scaling and cinematic improvements.

### Manual transfer

1. Exit the game on the source PC. Press **Back up to folder** in the launcher. A timestamped XML file appears under **Profiles**.
2. Close the launcher and copy the installation folder to the destination, or copy just that XML file to another installed kit.
3. On the destination, close the game and use **Restore from file**. Check the filename before confirming. The launcher saves existing supported records to **Profiles** before replacing the corresponding categories. You can restore that backup to undo the transfer.

The game still uses the current Windows user's registry across installations. The launcher transfers the 132-byte keyboard and joystick configuration plus recognised mission data under Levels (32-byte mission records, Active and Numb). Installation paths, device-specific settings and unrelated values are excluded. Play.cmd uses Windows saves. Single-player transfer was tested with a fresh Windows account and between two PCs during preview testing. Two-player progress remains unverified.

### Display and media support

| Display picker and media | English ISO | English RIP |
| --- | --- | --- |
| Original 4:3, windowed | Available | Available |
| Experimental 16:9, borderless fullscreen | Available for the verified English ISO executable | Disabled in the picker |
| Engine and weapon effects | Available | Available |
| Vehicle music | Included on the tested disc | The tested RIP has a 20-byte score placeholder |
| Build and play HD films | Available from your own ISO files | Requires ISO media and installation |

The 4:3 option opens a movable window that fits the desktop and retains the original 640×480 game surface. The 16:9 option fills the primary display, keeps the game menu accessible, and expands the battlefield from 320×152 to 428×152 logical pixels. The vehicles keep their proportions and the single-player HUD stays centred. Sharp is the default in both modes.

## Build the HD films from your ISO

1. Complete first setup with your English ISO. Install Python 3 and FFmpeg with the libx264 encoder. Open **Command Prompt** in the extracted kit folder and check that both tools are on PATH.
2. Install the optional playback dependencies into the same Python environment.

       python --version
       ffmpeg -version
       python -m pip install opencv-python psutil

3. In the launcher click **Build HD films**. Alternatively run the command below. The launcher also recognises a private Python environment under **Tools/python**.

       Play.cmd -BuildCinematics

   To read directly from a mounted disc or an extracted ISO folder, pass its root. For example, use the following command for a disc mounted on D.

       Play.cmd -BuildCinematics -Source D:\

4. Choose either display mode, tick **Play installed HD films** and select **Play**. Playback uses Python with OpenCV and psutil. Only conversion requires FFmpeg.

The builder checks five original STM files and writes **rf.mp4** (opening) and **win.mp4**, **win1.mp4**, **win2.mp4**, **win3.mp4** (victories) to **HD-Cinematics** beside Play.cmd. It preserves the original 15 fps and stereo audio and scales a 16:9 crop to 1920×1080. Rename an existing output folder before rebuilding. Keep the generated films with your private installation.

The two animated studio openings keep their centred 4:3 framing. The HD title uses the corrected fire palette. Victory films play automatically with the original single-player flag emblem. The game remains responsible for timing, skipping and sound.

### Playback and diagnostics

The HD player prepares the opening and four victory films in the background. It reuses the flag emblem and follows the original game clock, so a slow machine can still skip frames. Fullscreen uses physical primary display dimensions. On a 1920×1080 screen the victory picture targets 1440×810, centred within the game below the menu. Windowed playback fits the available client area.

After exiting the game, check **Settings/last-run.log** before launching again. The EXE records desktop resolution, DPI, display mode, render settings and window measurements. HD sessions also report decoder preparation, first visible frame submitted, time from detection, placement, skipped frames and slowest render time. The log stays local. Review paths and any errors before sharing it. If HD playback struggles, untick **Play installed HD films** to use the original movies.

## Direct launch and other options

Run these commands in the kit folder. To build the EXE from the repository, run `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\Build-Launcher.ps1`. Find the result in **dist**.

| Command | Effect |
| --- | --- |
| `Play.cmd -DisplayMode Windowed4x3` | Launch the original window directly. |
| `Play.cmd -DisplayMode Fullscreen16x9 -HDCinematics` | Launch experimental fullscreen with your installed HD films. Omit `-HDCinematics` for native films. |
| `Play.cmd -WidescreenTrial` | Existing shortcut for experimental fullscreen. |
| `Play.cmd -MovieFix` | Repair the horizontal band in native ISO films. The launcher creates a fingerprint-checked local executable. |
| `Play.cmd -Filter xBR` | Try the optional OpenGL pixel-art shader. Sharp and Smooth are also available. |
| `Play.cmd -ProfileName 720p` | Cap the original window at 720 pixels high. Use `Original` for 640×480. |
| `Play.cmd -WrapperZip "C:\Downloads\cnc-ddraw.zip"` | Install offline using the unmodified [cnc-ddraw 7.1.0.0 release archive](https://github.com/FunkyFr3sh/cnc-ddraw/releases/tag/v7.1.0.0). |

## Tested on Windows 11

The v0.4.0 release candidates were tested on two 1920×1080 Windows 11 PCs at 100% and 150% display scaling. Both editions retained changed keyboard bindings in portable mode and restored the original Windows player records after exit. All 12 isolated save and recovery checks passed on both machines. Upgrading copies of v0.3.0 retained display settings and an existing manual backup.

On the English ISO, completing The Cakewalk triggered the HD victory film. The player logged all 177 frames from 0 through 176 with no skips or focus losses. The tester confirmed centred playback with sound and the victory emblem. Physical joysticks and two-player progress still need testing.

During v0.2 testing both editions launched through the display picker in a 4:3 window. The ISO also launched in borderless fullscreen on a 1920×1080 desktop. On The Cakewalk, the wider view showed additional terrain on both sides and the HUD remained centred after switching to the jeep. Returning the flag automatically played the HD victory film. The visible frame matched the local HD source, and the player confirmed the restored emblem, clean playback and correct framing.

Full missions tested with the v0.1.0 kit confirmed engine and weapon effects in both editions. The ISO played *Mars, the Bringer of War* in the tank and *Ride of the Valkyries* in the helicopter. Further tests include the other three victory films on native Windows, additional vehicles, split-screen and Linux under Wine.

## Sharing and credits

Share only the original Windows release ZIP. Keep **Profiles**, **Settings** and your personal installation private. Your installed **PrivateGame** folder and generated **HD-Cinematics** contain material from your copy of the game. To move a personal installation, close the game and move the whole extracted folder. Windows (shared) saves stay with the account. For portable players, include Profiles and Settings when moving your personal copy.

The MIT licence covers the launcher and its documentation. The bundled xBR shader includes its own author credit and MIT notice. The original game, music and cinematics belong to their respective rights holders. The display wrapper is distributed by its maintainers. [Project licence](LICENSE) · [Shader notice](xbr-lv2-noblend.glsl) · [cnc-ddraw](https://github.com/FunkyFr3sh/cnc-ddraw)
