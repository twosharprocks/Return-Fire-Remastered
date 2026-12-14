"""Windows regression checks. Run python -m unittest test_hd_player with playback dependencies."""
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch, Mock

from hd_player import geometry, Preload


class PresentationTests(unittest.TestCase):
    def test_fullscreen_victory(self):
        hd = SimpleNamespace(shape=(1080, 1920, 3))
        for menu in (0, 20, 30, 40):
            viewport = 1080 - menu
            self.assertEqual(
                geometry("win1", 1920, viewport, hd, (1920, 1080)),
                (1440, 810, 240, (viewport - 810) // 2),
            )

    def test_original_window_and_opening(self):
        hd = SimpleNamespace(shape=(1080, 1920, 3))
        studio = SimpleNamespace(shape=(240, 320, 3))
        self.assertEqual(geometry("win", 640, 480, hd), (640, 360, 0, 60))
        self.assertEqual(geometry("twi", 1920, 1080, studio), (1440, 1080, 240, 0))
        self.assertEqual(geometry("rf", 1920, 1080, hd), (1920, 1080, 0, 0))

    @patch("hd_player.open_movie")
    def test_replay_and_cleanup(self, open_movie):
        caps = [Mock() for _ in range(3)]
        for index, cap in enumerate(caps):
            cap.read.return_value = (True, index)
        open_movie.side_effect = caps
        cache = Preload({"win": Path("win.mp4"), "win2": Path("win2.mp4")})
        try:
            cache.pending["win2"].result(timeout=3)
            cap, frame = cache.take("win")
            self.assertEqual(frame, 0)
            cap.release()
            cache.queue("win")
            cache.pending["win"].result(timeout=3)
            cap, frame = cache.take("win")
            self.assertEqual(frame, 2)
            cap.release()
        finally:
            cache.close()
        for cap in caps:
            cap.release.assert_called_once()


if __name__ == "__main__":
    unittest.main()
