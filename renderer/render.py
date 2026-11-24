"""Randează un job JSON într-un MP4 vertical. Nu folosește rețeaua și nu apelează modele.

    python render.py --input <folder>/job.json --output <folder>/video.mp4

Toate fișierele media trebuie să fie în folderul jobului. Cod de ieșire: 0 = gata, 2 = job invalid, 1 = randare eșuată.
"""
import argparse
import json
import os
import re
import sys
import tempfile
from pathlib import Path

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

SCHEMA_VERSION = 1
TEMPLATE = "arms-v1"
WORDS_PER_SECOND = 2.2
TAIL_SECONDS = 0.9
MAX_SECONDS = 60
MEDIA_NAME = re.compile(r"[A-Za-z0-9_-]{1,80}\.(jpg|jpeg|png|mp4)")
GRAPHIC_KEYS = {
    "dossier": {"kicker", "name", "facts"},
    "stats": {"title", "rows"},
    "compare": {"title", "unit", "items"},
    "timeline": {"title", "events"},
    "scale": {"name", "length_m"},
}
ROW_KEYS = {"rows": {"label", "value", "unit"}, "items": {"name", "value"}, "events": {"year", "text"}}
SYSTEM_FONT = r"C:\Windows\Fonts\courbd.ttf"


class InvalidJob(Exception):
    pass


def check(condition, message):
    if not condition:
        raise InvalidJob(message)


def text(value, name, limit):
    check(isinstance(value, str) and 0 < len(value.strip()) <= limit,
          f"{name}: text între 1 și {limit} caractere, are {len(value) if isinstance(value, str) else 0}")
    check(not any(ord(c) < 32 for c in value), f"{name}: caractere de control")
    return value.strip()


def keys(value, allowed, required, name):
    check(isinstance(value, dict), f"{name}: trebuie să fie obiect")
    extra, missing = set(value) - allowed, required - set(value)
    check(not extra and not missing, f"{name}: câmpuri greșite {sorted(extra | missing)}")


def media(folder, name, kinds):
    check(isinstance(name, str) and MEDIA_NAME.fullmatch(name), "media: nume de fișier nepermis")
    check(name.rsplit(".", 1)[1] in kinds, f"media: tip nepermis pentru {name}")
    path = (folder / name).resolve()
    check(path.parent == folder and path.is_file(), f"media: {name} lipsește din folderul jobului")
    if path.suffix == ".mp4":
        with open(path, "rb") as f:
            check(f.read(12)[4:8] == b"ftyp", f"media: {name} nu este MP4")
    else:
        from PIL import Image
        try:
            with Image.open(path, formats=("JPEG", "PNG")) as image:
                image.verify()
        except Exception:
            raise InvalidJob(f"media: {name} nu este o imagine validă") from None
    return str(path)


def graphic(spec, folder):
    check(isinstance(spec, dict) and isinstance(spec.get("type"), str) and spec["type"] in GRAPHIC_KEYS, f"graphic: tip necunoscut, permise: {sorted(GRAPHIC_KEYS)}")
    kind = spec["type"]
    keys(spec, GRAPHIC_KEYS[kind] | {"type", "image"}, GRAPHIC_KEYS[kind], "graphic")
    out = {"type": kind}
    for key in GRAPHIC_KEYS[kind]:
        value = spec[key]
        if key == "length_m":
            check(isinstance(value, (int, float)) and not isinstance(value, bool) and 0 < value < 10000, "graphic: length_m")
            out[key] = float(value)
        elif key == "facts":
            check(isinstance(value, list) and 1 <= len(value) <= 3, "graphic: 1-3 facts")
            out[key] = [text(v, "fact", 24) for v in value]
        elif key in ROW_KEYS:
            low = 2
            check(isinstance(value, list) and low <= len(value) <= 4, f"graphic: {low}-4 {key}")
            out[key] = []
            for row in value:
                keys(row, ROW_KEYS[key], ROW_KEYS[key], key)
                out[key].append({k: "" if k == "unit" and v == "" else text(v, f"{key}.{k}", 48) for k, v in row.items()})
        else:
            out[key] = "" if key == "unit" and value == "" else text(value, key, 48)
    if spec.get("image") is not None:
        out["image"] = media(folder, spec["image"], {"jpg", "jpeg", "png"})
    from engine import canvas
    for row in out.get("rows", []) + out.get("items", []):
        check(canvas.parse_num(row["value"]) is not None, f"graphic: {row['value']} nu conține o cifră")
    if kind == "scale":
        check(canvas.scale_spec(out["name"], out["length_m"]) is not None, "graphic: nicio comparație utilă")
    return out


def load(path):
    path = Path(path).resolve()
    folder = path.parent
    try:
        job = json.loads(path.read_text(encoding="utf-8"))
    except (OSError, ValueError):
        raise InvalidJob("job.json nu poate fi citit") from None
    keys(job, {"schemaVersion", "template", "hook", "scenes", "credit", "seed", "maxSeconds"},
         {"schemaVersion", "template", "hook", "scenes", "credit"}, "job")
    check(job["schemaVersion"] == SCHEMA_VERSION, "schemaVersion necunoscut")
    check(job["template"] == TEMPLATE, "șablon necunoscut")
    check(isinstance(job["hook"], list) and len(job["hook"]) == 2, "hook: două rânduri")
    hook = (text(job["hook"][0], "hook", 30).upper(), text(job["hook"][1], "hook", 22).upper())
    seed = job.get("seed", 0)
    check(isinstance(seed, int) and not isinstance(seed, bool) and 0 <= seed < 2**31, "seed")
    limit = job.get("maxSeconds", MAX_SECONDS)
    check(isinstance(limit, (int, float)) and not isinstance(limit, bool) and 0 < limit <= MAX_SECONDS, "maxSeconds")
    check(isinstance(job["scenes"], list) and 3 <= len(job["scenes"]) <= 8, "3-8 scene")
    scenes = []
    for i, scene in enumerate(job["scenes"]):
        keys(scene, {"text", "image", "video", "graphic"}, {"text"}, f"scena {i + 1}")
        visuals = [k for k in ("image", "video", "graphic") if scene.get(k) is not None]
        check(len(visuals) == 1, f"scena {i + 1}: exact un vizual")
        check(i > 0 or visuals[0] != "graphic", "prima scenă: imagine sau video")
        out = {"text": text(scene["text"], f"scena {i + 1}", 200)}
        check(any(c.isascii() and c.isalnum() for c in out["text"]), f"scena {i + 1}: fără cuvinte")
        if visuals[0] == "image":
            out["image"] = media(folder, scene["image"], {"jpg", "jpeg", "png"})
        elif visuals[0] == "video":
            out["video"] = media(folder, scene["video"], {"mp4"})
        else:
            out["spec"] = graphic(scene["graphic"], folder)
        scenes.append(out)
    words = sum(len(s["text"].split()) for s in scenes)
    seconds = words / WORDS_PER_SECOND + TAIL_SECONDS
    check(seconds <= limit, f"durată estimată {seconds:.1f} s, peste limita de {limit:g} s")
    return {"hook": hook, "scenes": scenes, "credit": text(job["credit"], "credit", 120), "seed": seed, "seconds": seconds}


def typing_sound(path):
    """Clicuri de mașină de scris generate din cod, deci fără drepturi de autor."""
    import numpy as np
    from engine import pro_render as pro
    rng = np.random.default_rng(11)
    out = np.zeros((pro.SR * 4, 2), np.float32)
    at = 0.0
    while at < 3.9:
        m = int(0.045 * pro.SR)
        t = np.arange(m) / pro.SR
        click = rng.standard_normal(m) * np.exp(-t / 0.004) + 0.5 * np.sin(2 * np.pi * rng.uniform(1500, 2300) * t) * np.exp(-t / 0.010)
        start = int(at * pro.SR)
        piece = (click * rng.uniform(0.16, 0.28)).astype(np.float32)[: len(out) - start]
        out[start:start + len(piece)] += piece[:, None]
        at += rng.uniform(0.07, 0.12)
    pro._write_wav(path, out)


def render(job, output):
    from engine import ambience, canvas
    from engine import pro_render as pro
    with tempfile.TemporaryDirectory(prefix="arsenal_") as temp:
        # tempfile-ul motorului ajunge tot aici, ca să dispară și când randarea eșuează
        tempfile.tempdir = temp
        sound = os.path.join(temp, "type.wav")
        typing_sound(sound)
        pro.STYLE.update(
            warp=False, grade=canvas.war_grade, hook_color=canvas.STYLE["accent"], vignette=0.55, flash=0.0, audio=False,
            highlight_color=None, caption_mode="typewriter", caption_size=60, type_sound=sound,
            ambience=lambda total, cuts: ambience.mix(total, ambience.VARIANTS["C_drone_static_rumble"], cuts, seed=job["seed"]))
        pro.STYLE["caption_font"] = SYSTEM_FONT if os.path.isfile(SYSTEM_FONT) else "Montserrat-Bold.ttf"
        scenes = []
        for scene in job["scenes"]:
            if "spec" in scene:
                scenes.append({"text": scene["text"], "graphic": canvas.drawer(scene["spec"])})
            else:
                scenes.append(scene)
        script = " ".join(s["text"] for s in scenes)
        words = pro.estimate_words(script, job["seconds"] - TAIL_SECONDS)
        try:
            pro.render_pro_video(scenes, output, words=words, hook=job["hook"], credit=job["credit"], duration=job["seconds"],
                                 seed=job["seed"], approach=False, log=lambda message: None)
        finally:
            tempfile.tempdir = None


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--input", required=True)
    parser.add_argument("--output")
    parser.add_argument("--check", action="store_true", help="doar validează jobul")
    args = parser.parse_args()
    sys.stderr.reconfigure(encoding="utf-8")
    try:
        job = load(args.input)
    except InvalidJob as error:
        print(f"invalid: {error}", file=sys.stderr)
        return 2
    if args.check:
        return 0
    if not args.output:
        print("invalid: lipsește --output", file=sys.stderr)
        return 2
    output = Path(args.output).resolve()
    if output.parent != Path(args.input).resolve().parent or output.suffix != ".mp4":
        print("invalid: rezultatul trebuie să fie un .mp4 în folderul jobului", file=sys.stderr)
        return 2
    render(job, str(output))
    return 0


if __name__ == "__main__":
    sys.exit(main())
