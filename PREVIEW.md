# v0.4.0 development preview

Build the Windows launcher with Build-Launcher.ps1. Sharp is still the default.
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
victory emblem. Escape cancels. Both use the preview compositor. Pass A
prepares frames synchronously. B uses the same bounded three-frame lookahead
as live playback. Compare distinct frames, first-frame delay, prepare_wait_ms
and interval_ms. The nominal frame period is 66.7 ms. Cache warm-up can
affect pass order. Neither pass measures sound, actual scanout, game load or
file detection. Validate the live transition separately on The Cakewalk.

In a live run, check Settings/last-run.log for the first index, missed frames,
focus losses, probe latency and stage timings. File queries run in a separate
thread. During a movie only its handle is checked until it closes. The original
frame counter remains authoritative, including when the player skips a film.
