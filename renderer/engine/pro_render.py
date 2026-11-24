"""
pro_render.py - montaj "cinematic" pentru Cosmos Daily (Shorts 1080x1920).

Ce face, pe scurt:
  * fiecare scenă = o imagine NASA cu zoom lent și continuu (fără sacadări)
  * prima scenă poate avea efectul de "apropiere" (imaginea crește dintr-un câmp de stele)
  * stele în viteză (warp) peste tot clipul, mai puternice la tranziții
  * tranziții crossfade cu "punch" de zoom + whoosh
  * hook mare pe ecran în primele ~2.4 secunde
  * subtitrări cuvânt cu cuvânt, cuvântul vorbit evidențiat
  * vinietă + gradient sus pentru lizibilitate
  * sunet: voce + muzică cu ducking automat (sau un pad ambiental generat) + efecte

Dependențe: numpy, Pillow, ffmpeg/ffprobe în PATH.

Folosire din cod:
    from pro_render import render_pro_video
    render_pro_video(
        scenes=[{"image": "a.jpg", "text": "Prima propoziție."},
                {"image": "b.jpg", "text": "A doua propoziție."}],
        voice_path="voice.mp3",
        out_path="video.mp4",
        words=None,              # sau lista [{"word","start","end"}] de la TTS
        hook=("LIFE NEAR", "PHOENIX A"),
        music_path=None,
        credit="Images: NASA, ESA, CSA, STScI · Not affiliated with NASA",
    )

Din linia de comandă:
    python pro_render.py scenes.json voice.mp3 out.mp4
(scenes.json: {"hook": ["...", "..."], "credit": "...", "scenes": [{"image": ..., "text": ...}]})
"""
from __future__ import annotations

import json
import math
import os
import random
import re
import shutil
import subprocess
import sys
import tempfile
import wave

import numpy as np
from PIL import Image, ImageChops, ImageDraw, ImageEnhance, ImageFilter, ImageFont

W, H, FPS = 1080, 1920, 30
SR = 44100
HERE = os.path.dirname(os.path.abspath(__file__))
FONT_DIR = os.path.join(os.path.dirname(HERE), "assets", "fonts")

STYLE = {
    # subtitrări
    "caption_font": "Montserrat-ExtraBold.ttf",
    "caption_size": 66,
    "caption_y": 290,            # sus, sub bara de căutare din Shorts
    "caption_max_w": 880,
    "caption_max_words": 8,
    "caption_color": (255, 255, 255),
    "highlight_color": (255, 206, 84),   # galben-auriu pe cuvântul vorbit; None = fără
    "caption_mode": "words",     # words = cuvânt cu cuvânt, sincron cu vocea | typewriter = literă cu literă
    "type_cps": 24,              # typewriter: litere pe secundă (crește singur dacă pagina e scurtă)
    "cursor_color": (206, 32, 32),
    "type_sound": None,          # typewriter: mp3/wav cu tastare, pus doar cât apar literele
    "type_sound_skip": 0.0,      # secunde de liniște de sărit la începutul sunetului
    "type_sound_volume": 0.9,
    "ambience": None,            # video fără voce: funcție (total, tranziții) -> pistă stereo de fundal
    # hook
    "hook_small_font": "Montserrat-Bold.ttf",
    "hook_big_font": "Montserrat-Black.ttf",
    "hook_duration": 2.4,
    "hook_color": (255, 255, 255),   # culoarea rândului mare din hook
    "hook_y": 0.36,
    # imagine
    "grade": None,              # funcție Image -> Image care înlocuiește corecția de culoare (ex. armory.canvas.war_grade)
    "zoom_range": (1.0, 1.24),  # zoom-ul pe fiecare scenă
    "approach_intro": True,     # efectul de apropiere pe prima scenă
    "transition": 0.5,
    "flash": 0.18,              # flash alb la schimbarea scenei; 0 = fără
    "warp": True,               # False = fără stele în viteză (ex. canalul de arme)
    "warp_base": 0.18,
    "warp_boost": 1.0,
    "vignette": 0.38,
    "top_shade": 0.50,
    # sunet
    "audio": True,              # False = video mut (fără voce, muzică, whoosh); pista audio rămâne, goală
    "music_volume": 0.22,
    "fx_volume": 0.55,
}

# ---------------------------------------------------------------- utilitare


def _font(name, size):
    return ImageFont.truetype(os.path.join(FONT_DIR, name), size)


def ease_in_out(p):
    p = min(max(p, 0.0), 1.0)
    return 0.5 - 0.5 * math.cos(math.pi * p)


def ease_out(p):
    p = min(max(p, 0.0), 1.0)
    return 1 - (1 - p) ** 3


def ease_in(p):
    p = min(max(p, 0.0), 1.0)
    return p ** 2.2


def ease_out_back(p, s=1.6):
    p = min(max(p, 0.0), 1.0) - 1
    return 1 + (s + 1) * p ** 3 + s * p ** 2


def bell(t, center, width):
    """1 în centru, 0 la +-width (formă cosinus)."""
    d = abs(t - center) / width
    return 0.0 if d >= 1 else 0.5 + 0.5 * math.cos(math.pi * d)


def media_duration(path):
    out = subprocess.run(
        ["ffprobe", "-v", "error", "-show_entries", "format=duration",
         "-of", "default=nw=1:nk=1", path],
        capture_output=True, text=True, check=True).stdout.strip()
    return float(out)


# ------------------------------------------------- sincronizare cuvinte / scene

_norm = re.compile(r"[^a-z0-9]+")


def _n(s):
    return _norm.sub("", s.lower())


def estimate_words(text, duration, lead=0.15):
    """Fără timpi de la TTS: împarte durata proporțional cu lungimea cuvintelor,
    cu pauze mai lungi după punctuație."""
    toks = text.split()
    weights = []
    for t in toks:
        w = len(_n(t)) + 2.5
        if t[-1] in ".!?":
            w += 6
        elif t[-1] in ",;:":
            w += 3
        weights.append(w)
    total = sum(weights)
    usable = max(duration - lead - 0.3, 0.5)
    words, t0 = [], lead
    for tok, w in zip(toks, weights):
        d = usable * w / total
        words.append({"word": tok, "start": t0, "end": t0 + d * 0.85})
        t0 += d
    return words


def align_tokens(scene_texts, words):
    """Leagă cuvintele scriptului (cu punctuație) de timpii primiți de la TTS.
    Returnează o listă de token-uri {word, start, end, scene}."""
    tokens = []
    for si, txt in enumerate(scene_texts):
        for tok in txt.split():
            tokens.append({"word": tok, "scene": si, "start": None, "end": None})

    # concatenăm textul normalizat al token-urilor și reținem intervalele
    full, spans = "", []
    for tk in tokens:
        a = len(full)
        full += _n(tk["word"])
        spans.append((a, len(full)))

    cursor = 0
    for w in words:
        key = _n(w["word"])
        if not key:
            continue
        pos = full.find(key, cursor)
        if pos < 0 or pos - cursor > 40:      # nu-l găsim aproape -> sărim
            continue
        cursor = pos + len(key)
        for ti, (a, b) in enumerate(spans):
            if a <= pos < b or (a < pos + len(key) <= b):
                tk = tokens[ti]
                tk["start"] = w["start"] if tk["start"] is None else min(tk["start"], w["start"])
                tk["end"] = w["end"] if tk["end"] is None else max(tk["end"], w["end"])
                break

    # interpolăm token-urile fără timpi (numere scrise diferit etc.)
    known = [i for i, t in enumerate(tokens) if t["start"] is not None]
    if not known:
        raise ValueError("Nu am putut alinia niciun cuvânt cu textul scenelor.")
    for i, tk in enumerate(tokens):
        if tk["start"] is not None:
            continue
        prev = max([k for k in known if k < i], default=None)
        nxt = min([k for k in known if k > i], default=None)
        if prev is None:
            tk["start"] = max(tokens[nxt]["start"] - 0.25 * (nxt - i), 0)
        elif nxt is None:
            tk["start"] = tokens[prev]["end"] + 0.25 * (i - prev)
        else:
            a, b = tokens[prev]["end"], tokens[nxt]["start"]
            tk["start"] = a + (b - a) * (i - prev) / (nxt - prev)
        tk["end"] = tk["start"] + 0.2
    return tokens






# ------------------------------------------------------------- imagini / scene

SRC_SCALE = 1.3   # sursa e pregătită la 1.3x rezoluția finală -> zoom fără pierdere


def _cover(img, w, h):
    iw, ih = img.size
    s = max(w / iw, h / ih)
    nw, nh = max(w, round(iw * s)), max(h, round(ih * s))
    img = img.resize((nw, nh), Image.LANCZOS)
    x, y = (nw - w) // 2, (nh - h) // 2
    return img.crop((x, y, x + w, y + h))


def _grade(img):
    if STYLE["grade"]:
        return STYLE["grade"](img)
    img = ImageEnhance.Contrast(img).enhance(1.08)
    img = ImageEnhance.Color(img).enhance(1.12)
    return img


def make_starfield(w, h, seed=7):
    rng = np.random.default_rng(seed)
    arr = np.zeros((h, w, 3), np.float32)
    # ceață foarte slabă
    fog = rng.random((h // 160 + 2, w // 160 + 2)).astype(np.float32)
    fog = Image.fromarray((fog * 255).astype(np.uint8)).resize((w, h), Image.BICUBIC)
    fog = np.asarray(fog.filter(ImageFilter.GaussianBlur(60)), np.float32) / 255
    arr += fog[..., None] * np.array([8, 11, 22], np.float32)
    n = int(w * h / 600)
    xs, ys = rng.integers(0, w, n), rng.integers(0, h, n)
    b = rng.random(n) ** 3 * 255
    tint = rng.choice([[1, .9, .8], [.8, .9, 1], [1, 1, 1]], n)
    arr[ys, xs] = np.maximum(arr[ys, xs], b[:, None] * tint)
    img = Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8))
    glow = img.filter(ImageFilter.GaussianBlur(2))
    return Image.fromarray(np.clip(np.asarray(img, np.float32) + np.asarray(glow, np.float32) * 1.6,
                                   0, 255).astype(np.uint8))


class Scene:
    def __init__(self, path, idx, approach=False, seed=0):
        self.idx = idx
        self.approach = approach
        sw, sh = int(W * SRC_SCALE), int(H * SRC_SCALE)
        self.sw, self.sh = sw, sh
        img = _grade(Image.open(path).convert("RGB"))
        self.src = _cover(img, sw, sh)
        rng = random.Random(seed * 31 + idx)
        ang = rng.uniform(0, 2 * math.pi)
        self.drift = (math.cos(ang) * 0.035, math.sin(ang) * 0.035)
        if approach:
            self.stars = make_starfield(sw, sh, seed=seed + 3)
            # mască circulară estompată, ca imaginea să "iasă" din stele
            yy, xx = np.mgrid[0:sh, 0:sw].astype(np.float32)
            r = np.hypot((xx - sw / 2) / (sw / 2), (yy - sh / 2) / (sh / 2) * (sh / sw))
            mask = np.clip((0.95 - r) / 0.45, 0, 1) ** 1.5
            self.rgba = self.src.copy()
            self.rgba.putalpha(Image.fromarray((mask * 255).astype(np.uint8)))

    def _view(self, img, zoom, cx, cy, fill=None):
        # zoom=1 -> vedem toată sursa; afinare sub-pixel => mișcare lină
        a = SRC_SCALE / zoom
        c = cx - a * W / 2
        f = cy - a * H / 2
        kw = {"fillcolor": fill} if fill is not None else {}
        return img.transform((W, H), Image.AFFINE, (a, 0, c, 0, a, f), resample=Image.BILINEAR, **kw)

    def frame(self, p, punch=0.0):
        """p = progresul în scenă 0..1, punch = zoom suplimentar la intrare."""
        z0, z1 = STYLE["zoom_range"]
        e = ease_in_out(p) * 0.55 + p * 0.45          # zoom continuu, ușor accelerat la mijloc
        zoom = (z0 + (z1 - z0) * e) * (1 + punch)
        cx = self.sw / 2 + self.drift[0] * self.sw * (e - 0.5)
        cy = self.sh / 2 + self.drift[1] * self.sh * (e - 0.5)
        if not self.approach:
            return self._view(self.src, zoom, cx, cy)
        # apropiere: câmpul de stele zoom lent, imaginea crește de la 0.22 la 1.3
        bg = self._view(self.stars, 1.0 + 0.35 * p, self.sw / 2, self.sh / 2)
        q = ease_in(min(p / 0.8, 1.0))
        sc = 0.22 + (1.3 - 0.22) * q
        fg = self._view(self.rgba, sc * (1 + punch), self.sw / 2, self.sh / 2, fill=(0, 0, 0, 0))
        bg.paste(fg, (0, 0), fg)
        return bg


class VideoScene:
    """Scenă din clip video (1080x1920, 30 fps, deja tăiat de armory/clips.py). Cadrele se citesc din ffmpeg
    pe măsură ce avansează scena; `span` (durata scenei, în secunde) e setat de render_pro_video.
    Dacă clipul e mai scurt decât scena, e încetinit ca să o acopere (fără cadru înghețat)."""
    approach = False

    def __init__(self, path, idx=0):
        self.path, self.idx = path, idx
        self.n = max(1, int(round(media_duration(path) * FPS)))
        self.span = self.n / FPS
        self.proc, self.pos, self.last = None, -1, None

    def _open(self):
        if self.proc:
            self.proc.kill()
        self.proc = subprocess.Popen(["ffmpeg", "-v", "error", "-nostdin", "-protocol_whitelist", "file,pipe", "-f", "mov", "-i", self.path, "-f", "rawvideo", "-pix_fmt", "rgb24",
                                      "-s", f"{W}x{H}", "-"], stdout=subprocess.PIPE)
        self.pos = -1

    def _read(self, idx):
        if self.proc is None or idx < self.pos:
            self._open()
        while self.pos < idx:
            buf = self.proc.stdout.read(W * H * 3)
            if len(buf) < W * H * 3:   # clipul s-a terminat mai devreme: rămâne ultimul cadru
                break
            self.pos += 1
            self.last = buf
        img = Image.frombuffer("RGB", (W, H), self.last, "raw", "RGB", 0, 1)
        return _grade(img)

    def frame(self, p, punch=0.0):
        p = min(max(p, 0.0), 1.0)
        need = self.span * FPS
        idx = int(p * need) if self.n >= need else int(p * (self.n - 1))
        idx = min(idx, self.n - 1)
        if idx != getattr(self, "_idx", None):
            self._idx, self._img = idx, self._read(idx)
        img = self._img
        if punch > 0.001:  # același „punch” de zoom la intrare ca la poze
            z = 1 + punch
            img = img.transform((W, H), Image.AFFINE, (1 / z, 0, W * (1 - 1 / z) / 2, 0, 1 / z, H * (1 - 1 / z) / 2),
                                resample=Image.BILINEAR)
        return img

    def close(self):
        if self.proc:
            self.proc.kill()
            self.proc = None


class GraphicScene:
    """Scenă desenată de cod (ex. graficul de scară): `draw(p)` întoarce cadrul RGB W x H pentru progresul p."""
    approach = False

    def __init__(self, draw):
        self.draw = draw

    def frame(self, p, punch=0.0):
        return self.draw(min(max(p, 0.0), 1.0))


# ------------------------------------------------------------------- warp


class Warp:
    def __init__(self, n=900, seed=1):
        self.rng = np.random.default_rng(seed)
        self.n = n
        self.x = self.rng.uniform(-1, 1, n)
        self.y = self.rng.uniform(-1.8, 1.8, n)
        self.z = self.rng.uniform(0.05, 1.0, n)
        self.w, self.h = W // 2, H // 2

    def step(self, dt, intensity):
        speed = 0.18 + 1.25 * intensity
        z_prev = self.z.copy()
        self.z -= speed * dt
        trail = 0.035 + 0.25 * intensity
        f = self.w * 0.55
        cx, cy = self.w / 2, self.h * 0.46
        img = Image.new("L", (self.w, self.h), 0)
        d = ImageDraw.Draw(img)
        zt = np.maximum(self.z + trail, z_prev)
        zc = np.maximum(self.z, 0.02)
        x0, y0 = cx + self.x / zt * f, cy + self.y / zt * f
        x1, y1 = cx + self.x / zc * f, cy + self.y / zc * f
        bright = np.clip((1 - self.z) ** 2 * (0.35 + 0.9 * intensity), 0, 1) * 255
        for i in range(self.n):
            if bright[i] < 6:
                continue
            d.line((x0[i], y0[i], x1[i], y1[i]), fill=int(bright[i]), width=1)
        # reînnoim stelele trecute de cameră sau ieșite din cadru
        dead = (self.z < 0.03) | (np.abs(x1 - cx) > self.w) | (np.abs(y1 - cy) > self.h)
        k = int(dead.sum())
        if k:
            self.x[dead] = self.rng.uniform(-1, 1, k)
            self.y[dead] = self.rng.uniform(-1.8, 1.8, k)
            self.z[dead] = self.rng.uniform(0.7, 1.0, k)
        img = img.filter(ImageFilter.GaussianBlur(0.6)).resize((W, H), Image.BILINEAR)
        return Image.merge("RGB", (img.point(lambda v: int(v * 0.92)), img.point(lambda v: int(v * 0.96)), img))


# ---------------------------------------------------------------- text


def _text_sprite(text, font, color, shadow=0.75, glow=0.0):
    l, t, r, b = font.getbbox(text)
    pad = 24
    w, h = r - l + pad * 2, b - t + pad * 2
    base = Image.new("L", (w, h), 0)
    ImageDraw.Draw(base).text((pad - l, pad - t), text, font=font, fill=255)
    out = Image.new("RGBA", (w, h), (0, 0, 0, 0))
    if shadow:
        sh = base.filter(ImageFilter.GaussianBlur(7)).point(lambda v: int(v * shadow))
        sh_img = Image.new("RGBA", (w, h), (0, 0, 0, 255))
        sh_img.putalpha(sh)
        out.alpha_composite(sh_img, (0, 4))
    if glow:
        gl = base.filter(ImageFilter.GaussianBlur(14)).point(lambda v: int(v * glow))
        g_img = Image.new("RGBA", (w, h), color + (255,))
        g_img.putalpha(gl)
        out.alpha_composite(g_img)
    fill = Image.new("RGBA", (w, h), color + (255,))
    fill.putalpha(base)
    out.alpha_composite(fill)
    return out, pad - l, pad - t  # sprite + poziția stiloului în sprite


def _with_alpha(img, a):
    if a >= 0.999:
        return img
    im = img.copy()
    im.putalpha(im.getchannel("A").point(lambda v: int(v * a)))
    return im


class Captions:
    def __init__(self, tokens, total):
        self.font = _font(STYLE["caption_font"], STYLE["caption_size"])
        self.space = self.font.getlength(" ")
        self.lh = int(STYLE["caption_size"] * 1.2)
        self.pages = self._paginate(tokens, total)

    def _paginate(self, tokens, total):
        pages, cur = [], []
        maxw = STYLE["caption_max_w"]
        for i, tk in enumerate(tokens):
            cur.append(tk)
            end_sentence = tk["word"][-1] in ".!?"
            soft = tk["word"][-1] in ",;:" and len(cur) >= 5
            if end_sentence or soft or len(cur) >= STYLE["caption_max_words"] or \
                    len(self._lines(cur, maxw)) > 3:
                if len(self._lines(cur, maxw)) > 3:
                    cur.pop()
                    pages.append(cur)
                    cur = [tk]
                else:
                    pages.append(cur)
                    cur = []
        if cur:
            pages.append(cur)
        out = []
        for i, pg in enumerate(pages):
            start = pg[0]["start"] - 0.05
            nxt = pages[i + 1][0]["start"] - 0.05 if i + 1 < len(pages) else total
            end = min(nxt, pg[-1]["end"] + 0.9)
            out.append(self._layout(pg, start, end))
        return out

    def _lines(self, toks, maxw):
        lines, line, lw = [], [], 0
        for tk in toks:
            ww = self.font.getlength(tk["word"])
            add = ww if not line else lw + self.space + ww
            if line and add > maxw:
                lines.append(line)
                line, lw = [tk], ww
            else:
                line.append(tk)
                lw = add
        if line:
            lines.append(line)
        return lines

    def _layout(self, toks, start, end):
        items = []
        lines = self._lines(toks, STYLE["caption_max_w"])
        for li, line in enumerate(lines):
            widths = [self.font.getlength(t["word"]) for t in line]
            total = sum(widths) + self.space * (len(line) - 1)
            x = (W - total) / 2
            y = STYLE["caption_y"] + li * self.lh
            for t, ww in zip(line, widths):
                spr, ox, oy = _text_sprite(t["word"], self.font, STYLE["caption_color"])
                hl = None
                if STYLE["highlight_color"]:
                    hl = _text_sprite(t["word"], self.font, STYLE["highlight_color"])[0]
                items.append({"tok": t, "x": int(x - ox), "y": int(y - oy), "spr": spr, "hl": hl,
                              "ox": ox, "oy": oy})
                x += ww + self.space
        return {"start": start, "end": end, "items": items}

    # ---- modul typewriter: literă cu literă, cu cursor
    def _type_rate(self, pg):
        chars = sum(len(it["tok"]["word"]) + 1 for it in pg["items"])
        avail = max(pg["end"] - pg["start"] - 0.5, 0.3) * 0.75   # tastarea se termină înainte de final
        return chars, max(STYLE["type_cps"], chars / avail)

    def typing_spans(self):
        """[(început, sfârșit)] cât timp se tastează pe fiecare pagină: acolo pune pro_render sunetul."""
        out = []
        for pg in self.pages:
            chars, cps = self._type_rate(pg)
            out.append((pg["start"], pg["start"] + chars / cps))
        return out

    def _draw_typewriter(self, frame, t, pg):
        chars, cps = self._type_rate(pg)
        n = int((t - pg["start"]) * cps)
        page_a = min(1.0, (pg["end"] - t) / 0.15)
        cursor = None
        for it in pg["items"]:
            word = it["tok"]["word"]
            if n <= 0:
                break
            if n >= len(word):
                spr, pos = it["spr"], (it["x"], it["y"])
            else:  # cuvântul e pe jumătate tastat: aliniat la același punct de scriere ca tot cuvântul
                spr, ox, oy = _text_sprite(word[:n], self.font, STYLE["caption_color"])
                pos = (int(it["x"] + it["ox"] - ox), int(it["y"] + it["oy"] - oy))
            spr = _with_alpha(spr, page_a)
            frame.paste(spr, pos, spr)
            shown = min(n, len(word))
            cursor = (it["x"] + it["ox"] + self.font.getlength(word[:shown]) + 6, it["y"] + it["oy"])
            n -= len(word) + 1
        if cursor and (t - pg["start"] < chars / cps or int(t * 2.5) % 2 == 0):  # clipește după tastare
            d = ImageDraw.Draw(frame)
            x, y = cursor
            h = STYLE["caption_size"]
            d.rectangle((x, y + h * 0.08, x + h * 0.12, y + h * 0.95), fill=STYLE["cursor_color"])

    def draw(self, frame, t):
        for pg in self.pages:
            if not (pg["start"] <= t < pg["end"]):
                continue
            if STYLE["caption_mode"] == "typewriter":
                return self._draw_typewriter(frame, t, pg)
            page_a = min(1.0, (pg["end"] - t) / 0.15)
            items = pg["items"]
            for k, it in enumerate(items):
                st = it["tok"]["start"]
                if t < st:
                    break
                a = ease_out((t - st) / 0.12) * page_a
                dy = int(14 * (1 - ease_out((t - st) / 0.18)))
                nxt = items[k + 1]["tok"]["start"] if k + 1 < len(items) else it["tok"]["end"] + 0.25
                active = st <= t < max(nxt, it["tok"]["end"])
                spr = it["hl"] if (active and it["hl"] is not None) else it["spr"]
                spr = _with_alpha(spr, a)
                frame.paste(spr, (it["x"], it["y"] + dy), spr)
            return


class Hook:
    def __init__(self, small, big):
        f_small = _font(STYLE["hook_small_font"], 58)
        size = 150
        while size > 70:
            f_big = _font(STYLE["hook_big_font"], size)
            if f_big.getlength(big) <= 960:
                break
            size -= 6
        s1, _, _ = _text_sprite(small, f_small, (255, 255, 255), shadow=0.8)
        s2, _, _ = _text_sprite(big, f_big, STYLE["hook_color"], shadow=0.9, glow=0.35)
        w = max(s1.width, s2.width)
        h = s1.height + s2.height - 40
        img = Image.new("RGBA", (w, h), (0, 0, 0, 0))
        img.alpha_composite(s1, ((w - s1.width) // 2, 0))
        img.alpha_composite(s2, ((w - s2.width) // 2, s1.height - 40))
        self.img = img

    def draw(self, frame, t):
        dur = STYLE["hook_duration"]
        if t >= dur:
            return
        a = min(ease_out(t / 0.18), min(1.0, (dur - t) / 0.3))
        s = 1.0 + 0.22 * (1 - ease_out_back(t / 0.45)) + 0.03 * t / dur
        im = self.img.resize((max(1, int(self.img.width * s)), max(1, int(self.img.height * s))),
                             Image.BILINEAR)
        im = _with_alpha(im, a)
        frame.paste(im, ((W - im.width) // 2, int(H * STYLE["hook_y"] - im.height / 2)), im)


# ------------------------------------------------------------------- sunet


def _write_wav(path, data):
    data = np.clip(data, -1, 1)
    pcm = (data * 32767).astype(np.int16)
    with wave.open(path, "wb") as w:
        w.setnchannels(2)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


def _onepole_lp(x, cutoff):
    """Filtru trece-jos cu frecvență variabilă (cutoff = array)."""
    y = np.empty_like(x)
    acc = 0.0
    k = 1 - np.exp(-2 * np.pi * cutoff / SR)
    for i in range(len(x)):
        acc += k[i] * (x[i] - acc)
        y[i] = acc
    return y


def make_fx(total, transitions, seed=5):
    """Whoosh la fiecare tranziție + impact la început. Stereo."""
    rng = np.random.default_rng(seed)
    n = int(total * SR) + SR
    out = np.zeros((n, 2), np.float32)

    def whoosh(at, dur=0.9, gain=0.5):
        m = int(dur * SR)
        t = np.linspace(0, 1, m, dtype=np.float32)
        noise = rng.standard_normal(m).astype(np.float32)
        peak = 0.62
        env = np.where(t < peak, (t / peak) ** 2.2, ((1 - t) / (1 - peak)) ** 1.6)
        cutoff = 250 + 3800 * np.where(t < peak, t / peak, 1 - (t - peak) / (1 - peak) * 0.75)
        sig = _onepole_lp(noise, cutoff)
        sig = sig - _onepole_lp(sig, np.full(m, 120.0))
        sig = sig / (np.abs(sig).max() + 1e-6) * env * gain
        pan = np.linspace(-0.6, 0.6, m)               # trece de la stânga la dreapta
        st = np.stack([sig * (1 - pan) / 1.4, sig * (1 + pan) / 1.4], 1)
        a = int(max(at - dur * peak, 0) * SR)
        b = min(a + m, n)
        out[a:b] += st[: b - a]

    def impact(at, gain=0.8):
        m = int(1.8 * SR)
        t = np.arange(m) / SR
        f = 58 * np.exp(-t * 1.5) + 34
        ph = 2 * np.pi * np.cumsum(f) / SR
        sig = np.sin(ph) * np.exp(-t * 2.6) * gain
        nz = _onepole_lp(rng.standard_normal(m).astype(np.float32), np.full(m, 900.0))
        sig += nz / (np.abs(nz).max() + 1e-6) * np.exp(-t * 9) * 0.25
        a = int(at * SR)
        b = min(a + m, n)
        out[a:b] += np.stack([sig, sig], 1)[: b - a]

    impact(0.0)
    whoosh(0.9, dur=1.1, gain=0.35)
    for tt in transitions:
        whoosh(tt)
    return out[: int(total * SR)]


def make_ambient(total, seed=9):
    """Pad ambiental întunecat (folosit doar dacă nu dai muzică)."""
    rng = np.random.default_rng(seed)
    n = int(total * SR)
    t = np.arange(n) / SR
    out = np.zeros(n, np.float32)
    for f, g in [(55, .30), (82.41, .22), (110, .18), (130.81, .10), (164.81, .07), (220, .05)]:
        lfo = 0.6 + 0.4 * np.sin(2 * np.pi * rng.uniform(0.03, 0.09) * t + rng.uniform(0, 6))
        out += g * lfo * np.sin(2 * np.pi * f * t * (1 + rng.uniform(-0.002, 0.002)))
    air = _onepole_lp(rng.standard_normal(n).astype(np.float32), np.full(n, 700.0))
    out += air / (np.abs(air).max() + 1e-6) * 0.05
    fade = np.minimum(1, np.minimum(t / 1.5, (total - t) / 2.0))
    out = out * fade / (np.abs(out).max() + 1e-6) * 0.6
    l = out
    r = np.roll(out, int(0.011 * SR))
    return np.stack([l, r], 1)


def typing_track(spans, total, tmp):
    """Pista cu sunetul de tastare pus doar în intervalele `spans`, repetat dacă intervalul e mai lung."""
    out = np.zeros((int(total * SR), 2), np.float32)
    if not (STYLE["type_sound"] and spans):
        return out
    raw = subprocess.run(["ffmpeg", "-v", "error", "-ss", str(STYLE["type_sound_skip"]), "-i", STYLE["type_sound"],
                          "-f", "f32le", "-ac", "2", "-ar", str(SR), "-"], capture_output=True, check=True).stdout
    snd = np.frombuffer(raw, np.float32).reshape(-1, 2) * STYLE["type_sound_volume"]
    if not len(snd):
        return out
    fade = int(0.03 * SR)
    for k, (a, b) in enumerate(spans):
        i0, i1 = max(int(a * SR), 0), min(int(b * SR) + fade, len(out))
        m = i1 - i0
        if m <= fade * 2:
            continue
        off = (k * int(0.7 * SR)) % len(snd)          # alt început la fiecare pagină: nu sună identic
        seg = np.tile(snd, (m // len(snd) + 2, 1))[off:off + m].copy()
        env = np.ones(m, np.float32)
        env[:fade] = np.linspace(0, 1, fade)
        env[-fade:] = np.linspace(1, 0, fade)
        out[i0:i1] += seg * env[:, None]
    return out


def mix_audio(voice_path, music_path, fx, total, out_wav, tmp, typing=None, transitions=()):
    if not STYLE["audio"]:  # video fără voce și muzică: tastarea + fundalul generat (dacă sunt activate)
        out = typing_track(typing, total, tmp)
        if STYLE["ambience"]:
            out = out + STYLE["ambience"](total, list(transitions))[:len(out)]
        peak = np.abs(out).max()
        _write_wav(out_wav, out / peak * 0.8 if peak > 0 else out)   # vârf la -2 dB (marjă pentru AAC), fără compresie
        return
    fx_path = os.path.join(tmp, "fx.wav")
    _write_wav(fx_path, fx * STYLE["fx_volume"])
    if music_path is None:
        music_path = os.path.join(tmp, "ambient.wav")
        _write_wav(music_path, make_ambient(total))
        mvol = 0.9 if not voice_path else 0.3
    else:
        mvol = STYLE["music_volume"] * 4
    inputs = ["-i", fx_path, "-stream_loop", "-1", "-i", music_path]
    if voice_path:
        inputs += ["-i", voice_path]
        fc = (f"[1:a]atrim=0:{total},volume={mvol},afade=t=out:st={max(total - 2, 0)}:d=2[m];"
              f"[2:a]aresample={SR},pan=stereo|c0=c0|c1=c0,loudnorm=I=-16:TP=-2,apad=whole_dur={total}[v];"
              f"[v]asplit[v1][v2];"
              f"[m][v1]sidechaincompress=threshold=0.04:ratio=8:attack=20:release=400[md];"
              f"[0:a][md][v2]amix=inputs=3:normalize=0,loudnorm=I=-14:TP=-1.5:LRA=11[a]")
    else:
        fc = (f"[1:a]atrim=0:{total},volume={mvol},afade=t=out:st={max(total - 2, 0)}:d=2[m];"
              f"[0:a][m]amix=inputs=2:normalize=0,loudnorm=I=-14:TP=-1.5:LRA=11[a]")
    subprocess.run(["ffmpeg", "-y", "-v", "error", *inputs, "-filter_complex", fc,
                    "-map", "[a]", "-t", f"{total}", "-ar", str(SR), out_wav], check=True)


# ------------------------------------------------------------------ randare


def render_pro_video(scenes, out_path, voice_path=None, words=None, hook=None,
                     music_path=None, credit=None, duration=None, seed=0, log=print,
                     approach=None, overlay=None):
    """scenes: [{"image": path, "text": "..."}] sau [{"graphic": draw(p) -> Image, "text": "..."}]
    words:  timpi pe cuvânt de la TTS [{"word","start","end"}]; dacă lipsesc, se estimează.
    hook:   (rând_mic, rând_mare) sau None.
    approach: suprascrie STYLE["approach_intro"] (intro din stele doar pentru galaxii / nebuloase).
    overlay: funcție (frame, t) apelată pe fiecare cadru, înainte de subtitrări (ex. cifrele animate).
    """
    if approach is None:
        approach = STYLE["approach_intro"]
    texts = [s["text"] for s in scenes]
    if voice_path:
        total = media_duration(voice_path) + 0.9
    else:
        total = duration or max(8.0, len(" ".join(texts).split()) / 2.6 + 1.2)
    if not words:
        words = estimate_words(" ".join(texts), total - 0.9 if voice_path else total)
    tokens = align_tokens(texts, words)

    # unde începe fiecare scenă = primul cuvânt al ei
    starts = [0.0]
    for si in range(1, len(scenes)):
        first = next(t for t in tokens if t["scene"] == si)
        starts.append(max(first["start"] - 0.1, starts[-1] + 0.8))
    ends = starts[1:] + [total]
    tr = STYLE["transition"]
    pre, post = tr * 0.6, tr * 0.4

    log(f"[pro_render] {len(scenes)} scene, {total:.1f}s, pregătesc imaginile...")
    objs = [GraphicScene(s["graphic"]) if s.get("graphic") else VideoScene(s["video"], i) if s.get("video") else
            Scene(s["image"], i, approach=(i == 0 and approach), seed=seed)
            for i, s in enumerate(scenes)]
    for i, o in enumerate(objs):  # clipurile trebuie să știe cât durează scena lor
        if isinstance(o, VideoScene):
            o.span = (ends[i] + (post if i + 1 < len(objs) else 0)) - (starts[i] - (pre if i else 0))
    caps = Captions(tokens, total)
    hk = Hook(*hook) if hook else None
    warp = Warp(seed=seed + 1)

    # vinietă + umbră sus (o singură înmulțire pe cadru, făcută în C de Pillow)
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    r2 = ((xx - W / 2) / (W / 2)) ** 2 * 0.8 + ((yy - H / 2) / (H / 2)) ** 2
    mult = 1 - STYLE["vignette"] * np.clip(r2 - 0.25, 0, 1.2) / 1.2
    top = np.clip(1 - yy / 760, 0, 1) ** 1.6
    mult *= 1 - STYLE["top_shade"] * top
    mult_img = Image.fromarray((mult * 255).astype(np.uint8)).convert("RGB")
    white = Image.new("RGB", (W, H), (255, 255, 255))

    credit_spr = None
    if credit:
        credit_spr = _with_alpha(_text_sprite(credit, _font("Montserrat-SemiBold.ttf", 24),
                                              (255, 255, 255), shadow=0.9)[0], 0.65)

    tmp = tempfile.mkdtemp(prefix="pro_render_")
    silent = os.path.join(tmp, "video.mp4")
    enc = subprocess.Popen(
        ["ffmpeg", "-y", "-v", "error", "-f", "rawvideo", "-pix_fmt", "rgb24", "-s", f"{W}x{H}",
         "-r", str(FPS), "-i", "-", "-c:v", "libx264", "-preset", "medium", "-crf", "18",
         "-pix_fmt", "yuv420p", "-movflags", "+faststart", silent],
        stdin=subprocess.PIPE)

    nframes = int(total * FPS)
    for fi in range(nframes):
        t = fi / FPS
        # ce scene sunt vizibile
        cur = max(i for i in range(len(objs)) if starts[i] - pre <= t or i == 0)

        def scene_img(i):
            a = starts[i] - (pre if i else 0)
            b = ends[i] + (post if i + 1 < len(objs) else 0)
            p = (t - a) / (b - a)
            punch = 0.10 * (1 - ease_out((t - a) / (tr * 1.6))) if i else 0.0
            return objs[i].frame(p, punch)

        img = scene_img(cur)
        if cur > 0 and t < starts[cur] + post:
            k = ease_in_out((t - (starts[cur] - pre)) / tr)
            img = Image.blend(scene_img(cur - 1), img, k)

        boost = max([bell(t, s, tr * 1.3) for s in starts[1:]] + [0.0])
        if objs[0].approach:
            boost = max(boost, 0.55 * (1 - ease_out(t / max(ends[0], 0.1))))
        frame = ImageChops.multiply(img, mult_img)
        if STYLE["warp"]:
            intensity = STYLE["warp_base"] + STYLE["warp_boost"] * boost
            frame = ImageChops.screen(frame, warp.step(1 / FPS, intensity))
        flash = max([bell(t, s, 0.12) for s in starts[1:]] + [0.0]) * STYLE["flash"]
        if flash > 0:
            frame = Image.blend(frame, white, flash)

        if credit_spr is not None:
            frame.paste(credit_spr, (40, 1455), credit_spr)
        if hk:
            hk.draw(frame, t)
        if overlay:
            overlay(frame, t)
        caps.draw(frame, t)
        enc.stdin.write(frame.tobytes())
        if fi % (FPS * 5) == 0:
            log(f"[pro_render] {t:5.1f}s / {total:.1f}s")
    enc.stdin.close()
    if enc.wait() != 0:
        raise RuntimeError("ffmpeg nu a putut codifica video-ul")
    for o in objs:
        if isinstance(o, VideoScene):
            o.close()

    log("[pro_render] sunet...")
    audio = os.path.join(tmp, "audio.wav")
    fx = make_fx(total, starts[1:])
    typing = caps.typing_spans() if STYLE["caption_mode"] == "typewriter" else None
    mix_audio(voice_path, music_path, fx, total, audio, tmp, typing, starts[1:])

    subprocess.run(["ffmpeg", "-y", "-v", "error", "-i", silent, "-i", audio, "-c:v", "copy",
                    "-c:a", "aac", "-b:a", "192k", "-ar", "48000", "-ac", "2",  # cerința Meta pentru Reels
                    "-shortest", "-movflags", "+faststart",
                    out_path], check=True)
    shutil.rmtree(tmp, ignore_errors=True)
    log(f"[pro_render] gata: {out_path}")
    return out_path
