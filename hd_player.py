"""Display the HD frame matching the English ISO game's own movie counter."""

import ctypes as c
import hashlib
import struct
import sys
import tempfile
import time
from concurrent.futures import ThreadPoolExecutor
from contextlib import ExitStack
from ctypes import wintypes as w
from pathlib import Path

import cv2
import numpy as np
import psutil
from build_cinematics import video_stream

u, k, g = c.windll.user32, c.windll.kernel32, c.windll.gdi32
u.SetProcessDPIAware()
u.SetThreadDpiAwarenessContext(-4)  # Per-monitor v2, physical client coordinates


def api(dll, name, result, *args):
    fn = getattr(dll, name)
    fn.argtypes, fn.restype = args, result
    return fn


ptr = c.c_void_p
create = api(
    u,
    "CreateWindowExW",
    ptr,
    w.DWORD,
    w.LPCWSTR,
    w.LPCWSTR,
    w.DWORD,
    c.c_int,
    c.c_int,
    c.c_int,
    c.c_int,
    ptr,
    ptr,
    ptr,
    ptr,
)
memory_dc = api(g, "CreateCompatibleDC", ptr, ptr)
dib = api(g, "CreateDIBSection", ptr, ptr, ptr, w.UINT, c.POINTER(ptr), ptr, w.DWORD)
select = api(g, "SelectObject", ptr, ptr, ptr)
delete_bitmap = api(g, "DeleteObject", w.BOOL, ptr)
delete_dc = api(g, "DeleteDC", w.BOOL, ptr)
update = api(
    u,
    "UpdateLayeredWindow",
    w.BOOL,
    ptr,
    ptr,
    ptr,
    ptr,
    ptr,
    ptr,
    w.DWORD,
    ptr,
    w.DWORD,
)
position = api(
    u, "SetWindowPos", w.BOOL, ptr, ptr, c.c_int, c.c_int, c.c_int, c.c_int, w.UINT
)


class Surface:
    """Complete each frame off screen before handing its bitmap to Windows."""

    def __init__(self, width, height):
        self.size = w.SIZE(width, height)
        header = struct.pack(
            "<IiiHHIIiiII", 40, width, -height, 1, 32, 0, 0, 0, 0, 0, 0
        )
        self.dc = memory_dc(None)
        address = ptr()
        self.bitmap = dib(self.dc, header, 0, c.byref(address), None, 0)
        if not self.bitmap:
            delete_dc(self.dc)
            raise c.WinError()
        self.old = select(self.dc, self.bitmap)
        self.pixels = np.ctypeslib.as_array(
            (c.c_uint8 * (width * height * 4)).from_address(address.value)
        ).reshape(height, width, 4)

    def close(self):
        select(self.dc, self.old)
        delete_bitmap(self.bitmap)
        delete_dc(self.dc)

    def present(self, window, origin):
        zero = w.POINT()
        if not update(
            window,
            None,
            c.byref(origin),
            c.byref(self.size),
            self.dc,
            c.byref(zero),
            0,
            None,
            4,
        ):
            raise c.WinError()


set_owner = api(
    u,
    "SetWindowLongPtrW" if c.sizeof(ptr) == 8 else "SetWindowLongW",
    ptr,
    ptr,
    c.c_int,
    ptr,
)
foreground = api(u, "GetForegroundWindow", ptr)
hidden = api(u, "ShowWindow", w.BOOL, ptr, c.c_int)
window_pid = api(u, "GetWindowThreadProcessId", w.DWORD, ptr, c.POINTER(w.DWORD))
read = api(k, "ReadProcessMemory", w.BOOL, ptr, ptr, ptr, c.c_size_t, ptr)
open_read = api(k, "OpenProcess", ptr, w.DWORD, w.BOOL, w.DWORD)
MSG = w.MSG()


def pump():
    while u.PeekMessageW(c.byref(MSG), None, 0, 0, 1):
        u.TranslateMessage(c.byref(MSG))
        u.DispatchMessageW(c.byref(MSG))


def log(msg):
    print(msg, flush=True)


# Query only the five local movie files. Enumerating every handle in the
# game repeatedly can exhaust the Windows guest's thread/commit budget.
open_attributes = api(
    k, "CreateFileW", ptr, w.LPCWSTR, w.DWORD, w.DWORD, ptr, w.DWORD, w.DWORD, ptr
)
query_file = api(
    c.windll.ntdll, "NtQueryInformationFile", w.LONG, ptr, ptr, ptr, w.ULONG, w.ULONG
)
close_handle = api(k, "CloseHandle", w.BOOL, ptr)


def game_has_movie(path, pid):
    handle = open_attributes(str(path), 0x80, 7, None, 3, 0, None)
    if handle == c.c_void_p(-1).value:
        raise c.WinError()
    try:
        # FileProcessIdsUsingFileInformation returns a ULONG count followed
        # by pointer-aligned process IDs. The status block reports byte length.
        io_status = (c.c_size_t * 2)()
        size = 256
        while True:
            buf = c.create_string_buffer(size)
            status = query_file(handle, io_status, buf, size, 47) & 0xFFFFFFFF
            if status in (0xC0000004, 0x80000005) and size < 65536:
                size *= 2
                continue
            if status:
                raise OSError(f"Movie handle query failed (NTSTATUS 0x{status:08X})")
            count = w.ULONG.from_buffer(buf).value
            offset = c.sizeof(ptr)
            if count and (count + 1) * offset > min(size, io_status[1]):
                raise ValueError("Incomplete movie process list")
            return pid in (c.c_size_t * count).from_buffer(buf, offset)
    finally:
        close_handle(handle)


def open_movie(path):
    # Limit decoder threads and buffered frames when several clips are ready.
    if path.suffix == '.mp4' and hasattr(cv2, "CAP_PROP_N_THREADS"):
        cap = cv2.VideoCapture(str(path), cv2.CAP_FFMPEG, [cv2.CAP_PROP_N_THREADS, 2])
        if cap.isOpened():
            return cap
    cap = cv2.VideoCapture(str(path), cv2.CAP_FFMPEG)
    if not cap.isOpened():
        raise RuntimeError(f"Cannot decode {path.name}")
    return cap


class Preload:
    """A single background worker, one frame and decoder per pending HD film."""

    def __init__(self, sources):
        self.sources = sources
        self.worker = ThreadPoolExecutor(max_workers=1)
        self.pending = {}
        for name in sources:
            self.queue(name)

    def queue(self, name):
        if name not in self.pending and self.sources[name].suffix == ".mp4":
            self.pending[name] = self.worker.submit(self.prepare, self.sources[name])

    @staticmethod
    def prepare(path):
        start = time.perf_counter()
        cap = open_movie(path)
        try:
            ok, frame = cap.read()
            if not ok:
                raise RuntimeError(f"No first frame in {path.name}")
            log(f"ready {path.name} in {(time.perf_counter()-start)*1000:.0f} ms")
            return cap, frame
        except Exception:
            cap.release()
            raise

    def take(self, name):
        job = self.pending.pop(name, None)
        if job is not None and not job.cancel():
            try:
                return job.result()
            except Exception as exc:
                log(f"Preload failed, retrying on demand: {exc}")
        return open_movie(self.sources[name]), None

    def close(self):
        for job in self.pending.values():
            job.cancel()
        self.worker.shutdown(wait=True)
        for job in self.pending.values():
            if not job.cancelled() and job.exception() is None:
                job.result()[0].release()
        self.pending.clear()


def geometry(clip, width, height, frame, desktop=None):
    # The menu consumes a DPI-dependent number of rows. Base the victory
    # inset on the full display in fullscreen, while keeping it inside the client.
    limit = height * 4 // 3
    if clip.startswith("win") and desktop and width == desktop[0]:
        limit = desktop[1] * 4 // 3
    fw = min(width, height * frame.shape[1] // frame.shape[0])
    if clip != "rf":
        fw = min(fw, limit)
    fh = fw * frame.shape[0] // frame.shape[1]
    return fw, fh, (width-fw)//2, (height-fh)//2


def play(pid, base, runtime, resources, desktop=None):
    process = psutil.Process(pid)
    identity = hashlib.sha256(Path(process.exe()).read_bytes()).hexdigest()
    if identity not in {
        "90cd971aff6570ae508d3011c6a0a84b9f61b433f3fef568bbf5854f14de9dd8",
        "25a90fec1fb0adc33cd51161c23f48e712c2d3298fcd823a6a583da1ad6487a7",
    }:
        raise ValueError("Unsupported cinematic build")
    handle = open_read(0x10, False, pid)
    if not handle:
        raise c.WinError()
    # The standard STATIC class supplies a non-interactive display surface.
    window = create(
        0x080800A0,  # Non-activating, click-through, layered tool window
        "STATIC",
        "Return Fire HD Cinematics",
        0x80000000,
        0,
        0,
        1,
        1,
        None,
        None,
        None,
        None,
    )
    if not window:
        raise c.WinError()
    game_window = None
    movies = runtime.parent / "HD-Cinematics"
    clips = {
        name: runtime / "Title" / (name + ".stm")
        for name in ("rf", "win", "win1", "win2", "win3")
        if (movies / (name + ".mp4")).is_file()
    }
    sources = {name: movies / (name + ".mp4") for name in clips}
    scratch = Path(resources.enter_context(tempfile.TemporaryDirectory()))
    for name, digest in {
        "prolific": "f64e28c87af5c3cd7a846350b3783cf95fdcbeeaed79c4bb4e1406b926707140",
        "twi": "f3ba15654eba1d605b342abb2d53944b77ac31a9871c004021bc05a394b7ee1d",
    }.items():
        stm = runtime / "Title" / (name + ".stm")
        if stm.is_file():
            data = stm.read_bytes()
            if hashlib.sha256(data).hexdigest() == digest:
                avi = scratch / (name + ".avi")
                avi.write_bytes(
                    video_stream(data, struct.unpack_from("<I", data, 216)[0], b"")
                )
                sources[name] = avi
                clips[name] = stm
    banner = cv2.imdecode(
        np.fromfile(runtime / "Title" / "BanBH.BMP", dtype=np.uint8), cv2.IMREAD_COLOR
    )
    if banner is None:
        raise ValueError("Could not read the original victory banner")
    cv2.setNumThreads(2)
    cache = Preload(sources)
    resources.callback(cache.close)
    surface = None
    badge_key = None
    previous_bounds = None
    prime = None
    detected = 0
    missed = 0
    worst_ms = 0
    counter = c.c_uint32()
    cap = None
    clip = None
    last = -1
    probe_failed = False
    next_probe = 0
    visible = False
    first = None
    highest = -1
    presented = 0
    finished = False
    try:
        while process.is_running():
            pump()
            now = time.perf_counter()
            if now >= next_probe:
                try:
                    identifier = next(
                        (
                            name
                            for name, path in clips.items()
                            if game_has_movie(path, pid)
                        ),
                        None,
                    )
                except OSError as exc:
                    if not probe_failed:
                        log(f"Movie detection temporarily unavailable: {exc}")
                    probe_failed = True
                    next_probe = now + 1
                    hidden(window, 0)
                    visible = False
                    continue
                probe_failed = False
                next_probe = now + (0.060 if visible else 0.030)
                if identifier != clip:
                    if visible:
                        hidden(window, 0)
                    if cap:
                        cap.release()
                    if clip:
                        log(
                            f"end {clip}: frame range {first}..{highest}, {presented} presentations, "
                            f"{missed} skipped before/between frames, slowest render {worst_ms:.1f} ms"
                        )
                        if clip.startswith("win"):
                            cache.queue(clip)
                    clip = identifier
                    detected = now
                    missed = 0
                    worst_ms = 0
                    prime = None
                    cap = None
                    visible = False
                    first = None
                    last = -1
                    highest = -1
                    presented = 0
                    finished = False
                    if clip:
                        cap, prime = cache.take(clip)
                        log(f"detected {clip}, preloaded={prime is not None}")
            if probe_failed:
                time.sleep(0.05)
                continue
            # The game replaces its startup window. Find the currently focused
            # game window each time so a stale handle cannot suppress playback.
            hwnd = foreground()
            owner = w.DWORD()
            if hwnd:
                window_pid(hwnd, c.byref(owner))
            if (
                cap
                and owner.value == pid
                and read(handle, base + 0x5A4AC, c.byref(counter), 4, None)
            ):
                index = counter.value
                # The original clears its frame counter before closing the file.
                if index == 0 and highest > 1:
                    finished = True
                    if visible:
                        hidden(window, 0)
                        visible = False
                if (
                    not finished
                    and index < int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
                    and (index != last or not visible)
                ):
                    render_start = time.perf_counter()
                    if index == 0 and prime is not None:
                        ok, frame = True, prime
                    else:
                        next_frame = int(cap.get(cv2.CAP_PROP_POS_FRAMES))
                        if next_frame > index or index - next_frame > 12:
                            cap.set(cv2.CAP_PROP_POS_FRAMES, index)
                        else:
                            for _ in range(index - next_frame):
                                cap.grab()
                        ok, frame = cap.read()
                    prime = None
                    if ok:
                        rect = w.RECT()
                        u.GetClientRect(hwnd, c.byref(rect))
                        pt = w.POINT()
                        u.ClientToScreen(hwnd, c.byref(pt))
                        width, height = rect.right, rect.bottom
                        if width >= 16 and height >= 16:
                            if game_window != hwnd:
                                # An owned popup stays above its game window even when the
                                # renderer raises the game during the victory transition.
                                k.SetLastError(0)
                                if not set_owner(window, -8, hwnd) and k.GetLastError():
                                    raise c.WinError()
                                game_window = hwnd
                            victory = clip.startswith("win")
                            bounds = (pt.x, pt.y, width, height)
                            if bounds != previous_bounds:
                                log(f"client {width}x{height} at {pt.x},{pt.y} dpi={u.GetDpiForWindow(hwnd)}")
                                previous_bounds = bounds
                            film_width, film_height, inset_x, inset_y = geometry(
                                clip, width, height, frame, desktop
                            )
                            if surface is None or (
                                surface.size.cx,
                                surface.size.cy,
                            ) != (width, height):
                                if surface:
                                    surface.close()
                                surface = Surface(width, height)
                                surface.pixels.fill(0)
                            elif not visible:
                                surface.pixels.fill(0)
                            film = cv2.resize(
                                frame,
                                (film_width, film_height),
                                interpolation=cv2.INTER_AREA
                                if film_width < frame.shape[1]
                                else cv2.INTER_LINEAR,
                            )
                            target = surface.pixels[
                                inset_y : inset_y + film_height,
                                inset_x : inset_x + film_width,
                            ]
                            cv2.cvtColor(film, cv2.COLOR_BGR2BGRA, dst=target)
                            if victory:
                                # Cache the scaled original banner and transparency mask.
                                if badge_key != (width, height):
                                    scale = min(height / 480, width / 360)
                                    bw, bh = round(360 * scale), round(104 * scale)
                                    bx = (width - bw) // 2
                                    by = round(363 * height / 480)
                                    badge = cv2.resize(banner, (bw, bh), interpolation=cv2.INTER_NEAREST)
                                    mask = np.any(badge, axis=2).astype(np.uint8)
                                    badge = cv2.cvtColor(badge, cv2.COLOR_BGR2BGRA)
                                    badge_key = (width, height)
                                cv2.copyTo(badge, mask, surface.pixels[by:by+bh, bx:bx+bw])
                            origin = pt
                            surface.present(window, origin)
                            if not visible and not position(
                                window, -1, 0, 0, 0, 0, 0x0053
                            ):
                                raise c.WinError()
                            visible = True
                            worst_ms = max(worst_ms, (time.perf_counter()-render_start)*1000)
                            missed += max(0, index-highest-1)
                            last = index
                            highest = max(highest, index)
                            presented += 1
                            if first is None:
                                first = index
                                log(
                                    f"show {sources[clip].name} frame {index} "
                                    f"source {frame.shape[1]}x{frame.shape[0]} "
                                    f"display {film_width}x{film_height} at "
                                    f"{pt.x + inset_x},"
                                    f"{pt.y + inset_y} "
                                    f"after {(time.perf_counter()-detected)*1000:.1f} ms from detection"
                                )
            elif visible:
                hidden(window, 0)
                visible = False
            time.sleep(0.003 if cap else 0.010)
    except psutil.NoSuchProcess:
        pass
    finally:
        if cap:
            cap.release()
        if surface:
            surface.close()
        u.DestroyWindow(window)
        k.CloseHandle(handle)


if __name__ == "__main__":
    with ExitStack() as resources:
        desktop = tuple(map(int, sys.argv[4:6])) or None
        play(*map(int, sys.argv[1:3]), Path(sys.argv[3]), resources, desktop)
