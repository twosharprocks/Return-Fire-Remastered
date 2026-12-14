"""Windows regression checks. Run python -m unittest test_hd_player with playback dependencies."""
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import patch, Mock

import cv2
import numpy as np
from hd_player import geometry, Preload, Playback, identify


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

    @patch("hd_player.game_has_movie")
    def test_only_active_movie_probed(self, probe):
        probe.return_value = True
        self.assertEqual(identify({"rf": 1, "win1": 2}, "win1", 3), "win1")
        probe.assert_called_once_with(2, 3)

    def test_buffered_pixels_match_sequential(self):
        class Decoder:
            pos = 1
            def get(self, prop):
                return 30 if prop == cv2.CAP_PROP_FRAME_COUNT else self.pos
            def set(self, prop, index):
                self.pos = index
            def grab(self):
                self.pos += 1
            def read(self):
                self.pos += 1
                return True, np.full((90,160,3), self.pos - 1, np.uint8)
            def release(self):
                pass

        def frames(buffered):
            movie = Playback(Decoder(), np.zeros((90,160,3), np.uint8), "win1",
                             np.full((52,180,3), 255, np.uint8), None, buffered)
            result = []
            try:
                with patch("hd_player.Surface.present"):
                    for i in (0,1,2,5,8,8,25,28,29):
                        size = (320,240) if i < 8 else (480,270)
                        movie.draw(i, size, None, None)
                        self.assertLessEqual(len(movie.queue), 3)
                        pixels = movie.surface.pixels
                        self.assertEqual(pixels[size[1]//2,size[0]//2,0], i)
                        result.append(pixels.copy())
            finally:
                movie.close()
            return result
        for a, b in zip(frames(False), frames(True)):
            np.testing.assert_array_equal(a, b)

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
