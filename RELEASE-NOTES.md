# v0.4.0 release notes

Version 0.4.0 adds a launcher shortcut for keyboard and joystick setup and releases
the cursor so the original Options menu is accessible. The launcher checks
both the input and output hashes when adapting the English configuration
utility for Windows 11. Physical joystick testing is still pending.

From source, build the Windows launcher with Build-Launcher.ps1. Sharp is still the default.
Pixel Perfect selects whole-number scaling in cnc-ddraw. The CLI uses
`-Filter PixelPerfect`. A 1920x1080 desktop with a conventional menu allows
a centred 1712x960 image for the 856x480 surface. Expect larger borders.
HD movies retain their own framing independent of the gameplay filter.

## Performance checks

From the repository on Windows, with the same dependencies as HD playback,
run these commands. The second argument to benchmark.py is the installation
directory containing PrivateGame and HD-Cinematics.

    python -m unittest test_hd_player
    python benchmark.py "C:\Games\Return Fire Remastered"

The benchmark displays two silent passes of the 177-frame win1 film and the
victory emblem. Escape cancels. Both use the playback compositor. Pass A
prepares frames synchronously. B uses the same bounded three-frame lookahead
as live playback. Compare distinct frames, first-frame delay, prepare_wait_ms
and interval_ms. The nominal frame period is 66.7 ms. Cache warm-up can
affect pass order. Neither pass measures sound, actual scanout, game load or
file detection. Validate the live transition separately on The Cakewalk.

In a live run, check Settings/last-run.log for the first index, missed frames,
focus losses, probe latency and stage timings. File queries run in a separate
thread. During a movie only its handle is checked until it closes. The original
frame counter remains authoritative, including when the player skips a film.

## Portable player profiles and recovery

Use the desktop executable named Return Fire Remastered.exe. Standard installations
start with Windows (shared).
Choose Portable or create a named slot. On first play a missing slot copies
the current account's supported controls and mission records. New slots are
independent copies, not blank campaigns. Each installation uses its own
Profiles/Portable directory. Close the launcher before copying the folder.

On a clean exit the launcher writes the selected XML atomically and retains
up to five previous changed versions in its History folder. Restoring controls alone preserves existing mission progress and vice versa.
Short temporary and history filenames reduce failures in deep folders. The
launcher checks write access before play. If that fails, try a shorter writable
path. Settings/last-run.log distinguishes the initial copy from verified
reloads and records changed or unchanged saves.

In portable mode the game still needs temporary access to the Windows game
registry. A recovery journal under %LOCALAPPDATA%\Return Fire Remastered\Recovery
records the previous supported player values, display and installation values,
and temporary mapping. A separate worker restores them on exit. Close the
game and reopen the desktop launcher on the same PC after an interruption.
Recovery keeps interrupted records in a separate local XML and only releases
a temporary drive matching the recorded target. Use Restore from file on a
portable slot to import an interrupted XML if needed. Unsaved in-memory state
cannot be recovered. Never play two copies at once or use an older launcher
before recovery completes. Shared mode and Play.cmd retain normal Windows saves.

## Installation checks

Verify installation compares the known English ISO or RIP reference set and
the pinned ddraw.dll by SHA-256. The reference lists contain filenames and
hashes only. For an installed ISO movie folder the verifier loads the playback
dependencies and samples the first, middle and final frames of each HD clip.
This does not check every frame or audio. The selected portable XML is validated
if present. See Settings/verification.txt for results. Verification does not
overwrite game data. Reimport unsupported or damaged files into a fresh
directory from original media before copying profiles. The command-line
launcher does not perform these desktop-only checks.

## Profile regression tests

Run from the repository in Windows PowerShell. The test uses synthetic records
in a temporary registry branch with a unique name and cleans it up after testing.

    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /reference:System.Xml.Linq.dll /out:dist\SessionTests.exe launcher\Profiles.cs launcher\PortableSession.cs tests\SessionTests.cs
    & .\dist\SessionTests.exe
