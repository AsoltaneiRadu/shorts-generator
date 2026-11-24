"""Teste pentru validarea jobului: python -m unittest discover renderer"""
import json
import tempfile
import unittest
from pathlib import Path

from PIL import Image

import render


class LoadTests(unittest.TestCase):
    def setUp(self):
        self._temp = tempfile.TemporaryDirectory()
        self.folder = Path(self._temp.name).resolve()
        Image.new("RGB", (20, 20)).save(self.folder / "a.jpg")
        (self.folder / "fake.mp4").write_text("#EXTM3U\nhttp://example.test/x.ts")
        (self.folder / "fake.png").write_text("nu e imagine")
        (self.folder.parent / "outside.jpg").touch()

    def tearDown(self):
        (self.folder.parent / "outside.jpg").unlink(missing_ok=True)
        self._temp.cleanup()

    def job(self, **changes):
        scene = {"text": "A tank that never fought.", "image": "a.jpg"}
        return {"schemaVersion": 1, "template": "arms-v1", "hook": ["THE TANK", "THAT FAILED"],
                "scenes": [dict(scene) for _ in range(3)], "credit": "Credit", **changes}

    def load(self, job):
        path = self.folder / "job.json"
        path.write_text(job if isinstance(job, str) else json.dumps(job), encoding="utf-8")
        return render.load(path)

    def rejected(self, job):
        with self.assertRaises(render.InvalidJob):
            self.load(job)

    def test_valid(self):
        self.assertAlmostEqual(self.load(self.job())["seconds"], 15 / 2.2 + 0.9)

    def test_bad_json_and_schema(self):
        self.rejected("{")
        self.rejected(self.job(schemaVersion=2))
        self.rejected(self.job(template="other"))
        self.rejected(self.job(command="x"))
        self.rejected(self.job(scenes=[]))

    def test_paths(self):
        for name in ("../outside.jpg", "..\\outside.jpg", str(self.folder / "a.jpg"), "http://x/a.jpg", "a.jpg:x", "lipsa.jpg", "", 5):
            with self.subTest(name=name):
                scenes = self.job()["scenes"]
                scenes[1]["image"] = name
                self.rejected(self.job(scenes=scenes))

    def test_disguised_files(self):
        for key, name in (("video", "fake.mp4"), ("image", "fake.png"), ("image", "fake.mp4")):
            with self.subTest(name=name):
                scenes = self.job()["scenes"]
                scenes[1] = {"text": "Text here.", key: name}
                self.rejected(self.job(scenes=scenes))

    def test_duration(self):
        scenes = self.job()["scenes"]
        scenes[0]["text"] = "word " * 35
        self.rejected(self.job(scenes=scenes, maxSeconds=15))

    def test_graphics(self):
        good = {"type": "stats", "title": "Numbers", "rows": [{"label": "Mass", "value": "188", "unit": "t"}] * 2}
        bad = [{"type": "shell"}, {"type": ["stats"]}, {**good, "rows": []}, {**good, "extra": 1},
               {**good, "rows": [{"label": "Mass", "value": "heavy", "unit": ""}] * 2},
               {"type": "scale", "name": "X", "length_m": True}]
        scenes = self.job()["scenes"]
        scenes[1] = {"text": "Text here.", "graphic": good}
        self.load(self.job(scenes=scenes))
        for spec in bad:
            with self.subTest(spec=spec):
                scenes[1] = {"text": "Text here.", "graphic": spec}
                self.rejected(self.job(scenes=scenes))
        self.rejected(self.job(scenes=[{"text": "Text here.", "graphic": good}] * 3))


if __name__ == "__main__":
    unittest.main()
