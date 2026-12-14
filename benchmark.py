"""Standalone, silent Windows benchmark of the same presentation path as the launcher."""
import sys
import time
from pathlib import Path

import cv2
import numpy as np

from hd_player import Playback, Preload, create, hidden, log, position, pump, u, w


def run(root):
    cv2.setNumThreads(2)
    desktop = (u.GetSystemMetrics(0), u.GetSystemMetrics(1))
    menu = u.GetSystemMetrics(15)
    size = (desktop[0], desktop[1] - menu)
    origin = w.POINT(0, menu)
    path = root / "HD-Cinematics" / "win1.mp4"
    banner = cv2.imdecode(np.fromfile(root / "PrivateGame" / "Title" / "BanBH.BMP",
                                      dtype=np.uint8), cv2.IMREAD_COLOR)
    if banner is None:
        raise ValueError("Missing victory emblem")
    log(f"v0.4.0 trial / silent win1 / desktop={desktop} dpi={u.GetDpiForSystem()} "
        f"simulated_client={size}  OpenCV={cv2.__version__}")
    log("Measures Windows frame submissions. No game clock, audio or game process.")
    window = create(0x08080080, "STATIC", "Return Fire benchmark", 0x80000000,
                    0, 0, 1, 1, None, None, None, None)
    if not window:
        raise RuntimeError("Cannot create the benchmark window")
    try:
        for label, buffered in [("A - sequential", False), ("B - buffered", True)]:
            log(label)
            cap, prime = Preload.prepare(path)
            movie = Playback(cap, prime, "win1", banner, desktop, buffered)
            try:
                fps = cap.get(cv2.CAP_PROP_FPS)
                if movie.count != 177 or abs(fps - 15) > 0.01:
                    raise ValueError("Expected a 177-frame 15 fps win1.mp4")
                last = -1
                start = time.perf_counter()
                while True:
                    pump()
                    if u.GetAsyncKeyState(0x1B) & 0x8000:
                        log("Cancelled with Escape")
                        return 2
                    index = int((time.perf_counter() - start) * fps)
                    if index >= movie.count:
                        break
                    if index != last:
                        fw, fh, x, y = movie.draw(index, size, window, origin)
                        if last < 0:
                            if not position(window, -1, 0, 0, 0, 0, 0x0053):
                                raise RuntimeError("Could not display the benchmark")
                            log(f"picture={fw}x{fh} at {x},{y+menu}")
                        last = index
                    time.sleep(0.002)
                movie.stats.report(label, start)
                seen = set(movie.stats.indices)
                log(f"RESULT {label} frames={len(seen)}/{movie.count} "
                    f"missing={sorted(set(range(movie.count))-seen)}")
            finally:
                hidden(window, 0)
                movie.close()
            if not buffered:
                time.sleep(0.8)
        return 0
    finally:
        u.DestroyWindow(window)


if __name__ == "__main__":
    sys.exit(run(Path(sys.argv[1])))
