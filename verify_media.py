"""Sample locally generated films without requiring a particular encoder build."""
from pathlib import Path

import cv2
import numpy
import psutil


def check(path):
    if not path.is_file():
        return False
    cap = cv2.VideoCapture(str(path), cv2.CAP_FFMPEG)
    try:
        count = int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
        if count < 2 or abs(cap.get(cv2.CAP_PROP_FPS) - 15) > 0.01:
            return False
        for index in (0, count // 2, count - 1):
            if index and not cap.set(cv2.CAP_PROP_POS_FRAMES, index):
                return False
            ok, frame = cap.read()
            if not ok or frame.shape[:2] != (1080, 1920):
                return False
        return True
    finally:
        cap.release()


if __name__ == "__main__":
    for name in ("rf", "win", "win1", "win2", "win3"):
        print(name, int(check(Path(name + ".mp4"))))
