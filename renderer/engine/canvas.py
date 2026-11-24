"""Scene desenate pe canvas pentru canalul de arme (istorie, cum funcționează, comparații cu cifre).

Fiecare șablon primește un `spec` (dict) și întoarce draw(p) -> PIL.Image RGB 1080x1920, cu p = 0..1
progresul în scenă: exact ce acceptă cosmos_pro.pro_render ca scenă {"graphic": draw, "text": ...}.
Formele (grilă, bare, linii) sunt desenate cu cairo (antialiasing), textul cu Pillow (Montserrat).

Șabloane (cheia "type" din spec):
  dossier   {"name", "kicker", "facts": ["1949", "SOVIET UNION", "4.3 KG"]}   fișa de deschidere
  stats     {"title", "rows": [{"label", "value", "unit"}]}                     max 4 rânduri, cifrele cresc
  compare   {"title", "unit", "items": [{"name", "value"}]}                     primul = subiectul videoului
  timeline  {"title", "events": [{"year", "text"}]}                             max 4 evenimente
  scale     {"name", "length_m"}                                                lângă un obiect cunoscut,
                                                                                ales de cod (scale_spec)

Orice șablon acceptă și "image": calea unei poze reale, pusă pe fundal întunecată și virată în tonuri
de război (war_grade); fără ea fundalul e un gradient negru-oliv cu grilă.

Zona sigură: subtitrările stau sus (y 290-530), hook-ul primei scene în jur de y 690, iar interfața
Shorts acoperă de la ~1480 în jos. De aceea conținutul stă între y 620 și 1420.


"""
import math
import os
import random
import re

import cairo
import numpy as np
from PIL import Image, ImageDraw, ImageFont

W, H = 1080, 1920
FONT_DIR = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "assets", "fonts")

STYLE = {
    "bg_top": (12, 13, 10),        # negru cu tentă oliv
    "bg_bottom": (30, 14, 12),     # spre roșu-maroniu închis
    "grid": (120, 128, 88),        # oliv
    "accent": (206, 32, 32),       # roșu: subiectul videoului, cifrele, liniile
    "steel": (96, 104, 70),        # oliv închis: celelalte bare / obiectul de referință
    "text": (232, 226, 206),       # bej „os”
    "muted": (160, 152, 124),      # kaki
    "photo_dim": 0.42,             # cât de luminoasă rămâne poza din spatele graficelor (0..1)
    "top": 620,                    # unde începe conținutul (sub subtitrări)
    "bottom": 1420,                # unde se termină (deasupra interfeței Shorts)
}

# obiecte de referință pentru `scale` (nume, lungime în metri), de la mic la mare
REFS = [("A GROWN MAN", 1.8), ("A CAR", 4.5), ("A SCHOOL BUS", 12.0), ("A BLUE WHALE", 30.0),
        ("A FOOTBALL FIELD", 91.44), ("THE EIFFEL TOWER", 330.0)]


# ------------------------------------------------------------------ utilitare
_fonts = {}


def _font(weight, size):
    key = (weight, size)
    if key not in _fonts:
        _fonts[key] = ImageFont.truetype(os.path.join(FONT_DIR, f"Montserrat-{weight}.ttf"), size)
    return _fonts[key]


def _fit(text, weight, size, max_w, min_size=40):
    """Cel mai mare font (<= size) la care textul încape pe lățimea max_w."""
    while size > min_size and _font(weight, size).getlength(text) > max_w:
        size -= 4
    return _font(weight, size)


def _wrap(text, font, max_w, max_lines=2):
    lines, cur = [], ""
    for w in text.split():
        t = (cur + " " + w).strip()
        if cur and font.getlength(t) > max_w:
            lines.append(cur)
            cur = w
        else:
            cur = t
    if cur:
        lines.append(cur)
    if len(lines) > max_lines:
        lines = lines[:max_lines]
        lines[-1] = lines[-1].rstrip(".,;") + "..."
    return lines


def _ease(x):
    x = min(max(x, 0.0), 1.0)
    return 1 - (1 - x) ** 3


def _stage(p, k, step=0.11, dur=0.28, start=0.04):
    """Progresul (0..1) al elementului k: elementele intră pe rând."""
    return _ease((p - start - k * step) / dur)


def _rgb(c, a=1.0):
    return c[0] / 255, c[1] / 255, c[2] / 255, a


_NUMRE = re.compile(r"-?\d[\d,]*(?:\.\d+)?")


def parse_num(value):
    """'1,200' -> 1200.0, 'Mach 2.5' -> 2.5, '7.62×39' -> 7.62. None dacă nu e nicio cifră."""
    m = _NUMRE.search(str(value))
    return float(m.group(0).replace(",", "")) if m else None


def count_up(value, k):
    """Textul valorii cu cifra la fracțiunea k (0..1), păstrând prefixul, sufixul, virgulele și zecimalele."""
    s = str(value)
    m = _NUMRE.search(s)
    if not m or k >= 1:
        return s
    raw = m.group(0)
    num = float(raw.replace(",", ""))
    dec = len(raw.split(".")[1]) if "." in raw else 0
    cur = f"{num * k:,.{dec}f}" if "," in raw else f"{num * k:.{dec}f}"
    return s[:m.start()] + cur + s[m.end():]


# ------------------------------------------------------------------ fundal (o singură dată)
_bg_cache = {}


def war_grade(img, dim=1.0):
    """Corecția de culoare „de război” pentru poze: aproape alb-negru, contrast mare, umbre oliv,
    lumini spre roșu-cărămiziu, apoi întunecată cu `dim`. Folosită și de pro_render pentru scenele foto."""
    g = np.asarray(img.convert("L"), np.float32) / 255
    g = np.clip((g - 0.5) * 1.25 + 0.5, 0, 1)                       # contrast
    col = np.asarray(img.convert("RGB"), np.float32) / 255
    shadow, light = np.array([0.20, 0.22, 0.14]), np.array([1.0, 0.80, 0.68])
    tone = shadow + (light - shadow) * g[..., None]                  # duotone oliv -> roșiatic
    out = tone * g[..., None] * 0.75 + col * 0.25 * g[..., None]     # puțin din culoarea reală
    return Image.fromarray((np.clip(out * dim, 0, 1) * 255).astype(np.uint8))


def _cover(img, w, h):
    s = max(w / img.width, h / img.height)
    img = img.resize((int(img.width * s + 0.5), int(img.height * s + 0.5)), Image.LANCZOS)
    x, y = (img.width - w) // 2, (img.height - h) // 2
    return img.crop((x, y, x + w, y + h))


def _background(image=None, seed=3):
    """Fundalul unui grafic: gradient închis sau, dacă e dată, poza reală întunecată, plus grila."""
    key = (image, seed)
    if key in _bg_cache:
        return _bg_cache[key]
    s = cairo.ImageSurface(cairo.FORMAT_ARGB32, W, H)
    c = cairo.Context(s)
    g = cairo.LinearGradient(0, 0, 0, H)
    g.add_color_stop_rgb(0, *[v / 255 for v in STYLE["bg_top"]])
    g.add_color_stop_rgb(1, *[v / 255 for v in STYLE["bg_bottom"]])
    c.set_source(g)
    c.paint()
    if image:
        photo = war_grade(_cover(Image.open(image).convert("RGB"), W, H), STYLE["photo_dim"])
        a = np.asarray(photo)
        bgra = np.dstack([a[:, :, 2], a[:, :, 1], a[:, :, 0], np.full((H, W), 255, np.uint8)])
        ps = cairo.ImageSurface.create_for_data(bytearray(bgra.tobytes()), cairo.FORMAT_ARGB32, W, H, W * 4)
        c.set_source_surface(ps)
        c.paint()
        # banda de conținut puțin mai închisă, ca textul să se citească peste orice poză
        c.set_source_rgba(0, 0, 0, 0.35)
        c.rectangle(0, STYLE["top"] - 60, W, STYLE["bottom"] - STYLE["top"] + 120)
        c.fill()
    # grilă de „blueprint”: fină la 60 px, accentuată la 300 px
    for step, a, lw in ((60, 0.045, 1), (300, 0.09, 1.5)):
        c.set_source_rgba(*_rgb(STYLE["grid"], a))
        c.set_line_width(lw)
        for x in range(0, W + 1, step):
            c.move_to(x + 0.5, 0)
            c.line_to(x + 0.5, H)
        for y in range(0, H + 1, step):
            c.move_to(0, y + 0.5)
            c.line_to(W, y + 0.5)
        c.stroke()
    # colțuri de vizor în jurul zonei de conținut
    c.set_source_rgba(*_rgb(STYLE["grid"], 0.35))
    c.set_line_width(3)
    x0, y0, x1, y1, L = 50, STYLE["top"] - 30, W - 50, STYLE["bottom"] + 30, 46
    for (x, y, dx, dy) in ((x0, y0, 1, 1), (x1, y0, -1, 1), (x0, y1, 1, -1), (x1, y1, -1, -1)):
        c.move_to(x, y + dy * L)
        c.line_to(x, y)
        c.line_to(x + dx * L, y)
    c.stroke()
    img = _to_pil(s)
    # puțin zgomot de film, ca fundalul să nu pară plat după compresia YouTube
    rng = np.random.default_rng(seed)
    arr = np.asarray(img, np.int16) + rng.integers(-5, 6, (H, W, 1), dtype=np.int16)
    img = Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8))
    _bg_cache[key] = img
    return img


def _to_pil(surface):
    surface.flush()
    buf = np.ndarray((H, W, 4), np.uint8, surface.get_data(), strides=(surface.get_stride(), 4, 1))
    return Image.fromarray(buf[:, :, [2, 1, 0]].copy())  # BGRA (opac) -> RGB


def _canvas(bg):
    """Surface cairo cu fundalul deja pictat."""
    arr = np.asarray(bg)
    bgra = np.empty((H, W, 4), np.uint8)
    bgra[:, :, 0], bgra[:, :, 1], bgra[:, :, 2], bgra[:, :, 3] = arr[:, :, 2], arr[:, :, 1], arr[:, :, 0], 255
    s = cairo.ImageSurface.create_for_data(bytearray(bgra.tobytes()), cairo.FORMAT_ARGB32, W, H, W * 4)
    return s, cairo.Context(s)


def _text(d, xy, text, font, fill, anchor="la", alpha=1.0, bg=None, shadow=True):
    """Text cu umbră ușoară; alpha < 1 = estompat spre fundal (pentru intrări)."""
    if alpha <= 0.01:
        return
    if alpha < 1 and bg is not None:
        fill = tuple(int(b + (f - b) * alpha) for f, b in zip(fill, bg))
    x, y = xy
    if shadow:
        d.text((x + 3, y + 4), text, font=font, fill=(0, 0, 0), anchor=anchor)
    d.text((x, y), text, font=font, fill=fill, anchor=anchor)


def _title(c, d, p, title, y=None):
    """Titlul panoului, cu o linie portocalie care se desenează sub el."""
    y = STYLE["top"] + 20 if y is None else y
    k = _stage(p, 0)
    _text(d, (90, y), title.upper(), _fit(title.upper(), "ExtraBold", 54, W - 180), STYLE["text"],
          alpha=k, bg=STYLE["bg_top"])
    return y + 80, k


def _underline(c, y, k):
    c.set_source_rgba(*_rgb(STYLE["accent"]))
    c.rectangle(90, y, (W - 180) * k, 6)
    c.fill()


# ------------------------------------------------------------------ șabloane
def dossier(spec):
    """Fișa de deschidere: categoria, numele mare, 2-3 „etichete” cu fapte (an, țară, o cifră)."""
    bg = _background(spec.get("image"))
    name = spec["name"].upper()
    kicker = (spec.get("kicker") or "").upper()
    facts = [str(f).upper() for f in (spec.get("facts") or [])][:3]
    name_font = _fit(name, "Black", 150, W - 160, 70)
    lines = [name] if name_font.size >= 96 else _wrap(name, _font("Black", 110), W - 160)
    if len(lines) > 1:
        name_font = _font("Black", 110)
    chip_font = _font("Bold", 40)
    y_name = 980

    def draw(p):
        s, c = _canvas(bg)
        # rama numelui: o linie care „scanează” de sus în jos
        k0 = _stage(p, 0)
        c.set_source_rgba(*_rgb(STYLE["accent"], 0.9))
        c.rectangle(80, y_name - 40, 8, (len(lines) * name_font.size * 1.05 + 60) * k0)
        c.fill()
        # etichetele cu fapte
        chips, x = [], 100
        for i, f in enumerate(facts):
            w = chip_font.getlength(f) + 56
            if x + w > W - 80:
                break
            chips.append((x, w, f, _stage(p, 2 + i)))
            x += w + 22
        y_chip = y_name + len(lines) * name_font.size * 1.05 + 70
        for x, w, f, k in chips:
            if k <= 0:
                continue
            c.set_source_rgba(*_rgb(STYLE["accent"], 0.95 * k))
            c.set_line_width(3)
            c.rectangle(x, y_chip + 12 * (1 - k), w, 72)
            c.stroke()
        img = _to_pil(s)
        d = ImageDraw.Draw(img)
        if kicker:
            _text(d, (110, y_name - 70), kicker, _fit(kicker, "Bold", 46, W - 200), STYLE["accent"],
                  alpha=k0, bg=STYLE["bg_top"])
        for li, line in enumerate(lines):
            k = _stage(p, 1 + li * 0.5)
            _text(d, (110 - 30 * (1 - k), y_name + li * name_font.size * 1.05), line, name_font,
                  STYLE["text"], alpha=k, bg=STYLE["bg_top"])
        for x, w, f, k in chips:
            _text(d, (x + w / 2, y_chip + 36 + 12 * (1 - k)), f, chip_font, STYLE["text"], "mm",
                  alpha=k, bg=STYLE["bg_top"])
        return img
    return draw


def stats(spec):
    """Fișă tehnică: eticheta în stânga, valoarea mare în dreapta, numărând de la 0."""
    bg = _background(spec.get("image"))
    rows = (spec.get("rows") or [])[:4]
    label_f, val_f, unit_f = _font("Bold", 40), _font("Black", 84), _font("Bold", 38)
    y0 = STYLE["top"] + 150
    gap = min(190, (STYLE["bottom"] - y0) / max(len(rows), 1))

    def draw(p):
        s, c = _canvas(bg)
        img_y, k_title = STYLE["top"] + 20, _stage(p, 0)
        _underline(c, img_y + 70, k_title)
        for i, r in enumerate(rows):
            k = _stage(p, 1 + i)
            y = y0 + i * gap
            c.set_source_rgba(*_rgb(STYLE["grid"], 0.22 * k))
            c.rectangle(90, y + gap - 34, (W - 180) * k, 2)
            c.fill()
        img = _to_pil(s)
        d = ImageDraw.Draw(img)
        _title(c, d, p, spec.get("title", "SPECS"))
        for i, r in enumerate(rows):
            k = _stage(p, 1 + i)
            y = y0 + i * gap
            _text(d, (90, y + 30), str(r.get("label", "")).upper(), label_f, STYLE["muted"], alpha=k,
                  bg=STYLE["bg_top"])
            unit = str(r.get("unit") or "").upper()
            uw = unit_f.getlength(unit) + 14 if unit else 0
            val = count_up(r.get("value", ""), _ease((p - 0.08 - i * 0.11) / 0.45))
            _text(d, (W - 90 - uw, y + 50), val, _fit(val, "Black", 84, 560), STYLE["accent"], "rm",
                  alpha=k, bg=STYLE["bg_top"])
            if unit:
                _text(d, (W - 90, y + 62), unit, unit_f, STYLE["text"], "rm", alpha=k, bg=STYLE["bg_top"])
        return img
    return draw


def compare(spec):
    """Bare orizontale care cresc proporțional cu valorile; primul element (subiectul) e portocaliu."""
    bg = _background(spec.get("image"))
    items = [it for it in (spec.get("items") or []) if parse_num(it.get("value")) is not None][:4]
    vmax = max([parse_num(it["value"]) for it in items] + [1e-9])
    name_f, val_f = _font("Bold", 42), _font("Black", 50)
    unit = str(spec.get("unit") or "").upper()
    y0 = STYLE["top"] + 170
    gap = min(185, (STYLE["bottom"] - y0) / max(len(items), 1))
    bar_w = W - 180

    def draw(p):
        s, c = _canvas(bg)
        _underline(c, STYLE["top"] + 90, _stage(p, 0))
        grows = []
        for i, it in enumerate(items):
            k = _ease((p - 0.1 - i * 0.09) / 0.5)
            grows.append(k)
            y = y0 + i * gap + 80
            c.set_source_rgba(*_rgb(STYLE["grid"], 0.12))
            c.rectangle(90, y, bar_w, 56)
            c.fill()
            col = STYLE["accent"] if i == 0 else STYLE["steel"]
            w = max(6, bar_w * parse_num(it["value"]) / vmax * k)
            c.set_source_rgba(*_rgb(col))
            c.rectangle(90, y, w, 56)
            c.fill()
        img = _to_pil(s)
        d = ImageDraw.Draw(img)
        _title(c, d, p, spec.get("title", "") + (f"  ({unit})" if unit else ""))
        for i, it in enumerate(items):
            k = _stage(p, 1 + i * 0.8)
            y = y0 + i * gap
            _text(d, (90, y + 20), str(it["name"]).upper(), _fit(str(it["name"]).upper(), "Bold", 42, bar_w),
                  STYLE["text"] if i == 0 else STYLE["muted"], alpha=k, bg=STYLE["bg_top"])
            val = count_up(it["value"], grows[i])
            w = max(6, bar_w * parse_num(it["value"]) / vmax * grows[i])
            vw = val_f.getlength(val)
            # valoarea în bară dacă încape, altfel imediat după ea
            if w > vw + 40:
                _text(d, (90 + w - 20, y + 108), val, val_f, STYLE["text"], "rm", alpha=k,
                      bg=STYLE["accent"] if i == 0 else STYLE["steel"], shadow=False)
            else:
                _text(d, (90 + w + 20, y + 108), val, val_f, STYLE["text"], "lm", alpha=k, bg=STYLE["bg_top"])
        return img
    return draw


def timeline(spec):
    """Linie verticală care se desenează, cu anii mari și o frază scurtă la fiecare punct."""
    bg = _background(spec.get("image"))
    events = (spec.get("events") or [])[:4]
    year_f, txt_f = _font("Black", 64), _font("SemiBold", 38)
    x_line = 150
    y0 = STYLE["top"] + 150
    gap = (STYLE["bottom"] - y0) / max(len(events), 1)
    wrapped = [_wrap(str(e.get("text", "")), txt_f, W - x_line - 160) for e in events]

    def draw(p):
        s, c = _canvas(bg)
        _underline(c, STYLE["top"] + 90, _stage(p, 0))
        k_line = _ease((p - 0.06) / 0.6)
        c.set_source_rgba(*_rgb(STYLE["grid"], 0.5))
        c.set_line_width(4)
        c.move_to(x_line, y0)
        c.line_to(x_line, y0 + (len(events) - 0.5) * gap * k_line)
        c.stroke()
        for i in range(len(events)):
            k = _stage(p, 1 + i, step=0.13)
            if k <= 0:
                continue
            y = y0 + i * gap + 40
            c.set_source_rgba(*_rgb(STYLE["accent"]))
            c.arc(x_line, y, 18 * _ease(k * 1.3), 0, 2 * math.pi)
            c.fill()
            c.set_source_rgba(*_rgb(STYLE["accent"], 0.25 * k))
            c.arc(x_line, y, 34, 0, 2 * math.pi)
            c.fill()
        img = _to_pil(s)
        d = ImageDraw.Draw(img)
        _title(c, d, p, spec.get("title", "TIMELINE"))
        for i, e in enumerate(events):
            k = _stage(p, 1 + i, step=0.13)
            y = y0 + i * gap
            x = x_line + 70 + 30 * (1 - k)
            _text(d, (x, y + 40), str(e.get("year", "")), year_f, STYLE["accent"], "lm", alpha=k,
                  bg=STYLE["bg_top"])
            for li, line in enumerate(wrapped[i]):
                _text(d, (x, y + 90 + li * 46), line, txt_f, STYLE["text"], alpha=k, bg=STYLE["bg_top"])
        return img
    return draw


def scale_spec(name, length_m):
    """Alege obiectul de referință și calculează comparația (în cod, nu de AI).
    Întoarce (spec pentru `scale`, propoziția pentru prompt) sau None dacă nu iese o comparație utilă."""
    if not length_m or length_m <= 0:
        return None
    fit = [r for r in REFS if 0.35 <= length_m / r[1] <= 40]
    if not fit:
        return None
    # referința cu raportul cel mai apropiat de 1..4 (ușor de imaginat)
    ref = min(fit, key=lambda r: abs(math.log(length_m / r[1] / 2.0)))
    ratio = length_m / ref[1]
    if ratio >= 1.25:
        head = f"{ratio:.1f}X {ref[0]}".replace(".0X", "X")
        text = f"About {ratio:.1f} times the length of {ref[0].lower()}".replace(".0 times", " times")
    elif ratio >= 0.85:
        head, text = f"ABOUT {ref[0]}", f"About as long as {ref[0].lower()}"
    else:
        head = f"{ratio * 100:.0f}% OF {ref[0]}"
        text = f"About {ratio * 100:.0f}% of the length of {ref[0].lower()}"
    spec = {"type": "scale", "name": name, "length_m": length_m, "ref": ref[0], "ref_m": ref[1], "headline": head}
    return spec, f"{text} ({length_m:g} m vs {ref[1]:g} m)."


def scale(spec):
    """Lungimea subiectului lângă un obiect cunoscut, la aceeași scară."""
    if "ref" not in spec:
        spec = scale_spec(spec["name"], float(spec["length_m"]))[0]
    bg = _background(spec.get("image"))
    big = max(spec["length_m"], spec["ref_m"])
    bar_w = W - 180
    rows = [(spec["name"].upper(), spec["length_m"], STYLE["accent"]),
            (spec["ref"], spec["ref_m"], STYLE["steel"])]
    name_f, val_f = _font("Bold", 44), _font("Black", 60)
    y0 = STYLE["top"] + 330

    def fmt_m(m):
        return f"{m:,.0f} M" if m >= 100 else f"{m:.1f} M".replace(".0 M", " M")

    def draw(p):
        s, c = _canvas(bg)
        _underline(c, STYLE["top"] + 90, _stage(p, 0))
        # rigla: gradații la fiecare 10% din lungimea maximă
        k_r = _stage(p, 0.5)
        c.set_source_rgba(*_rgb(STYLE["grid"], 0.5 * k_r))
        c.set_line_width(2)
        for i in range(11):
            x = 90 + bar_w * i / 10
            c.move_to(x, y0 - 40)
            c.line_to(x, y0 - (62 if i % 5 == 0 else 52))
        c.move_to(90, y0 - 40)
        c.line_to(90 + bar_w * k_r, y0 - 40)
        c.stroke()
        for i, (_, m, col) in enumerate(rows):
            k = _ease((p - 0.12 - i * 0.12) / 0.5)
            y = y0 + i * 260 + 100
            c.set_source_rgba(*_rgb(col))
            c.rectangle(90, y, max(6, bar_w * m / big * k), 90)
            c.fill()
        img = _to_pil(s)
        d = ImageDraw.Draw(img)
        _title(c, d, p, spec["headline"])
        for i, (n, m, col) in enumerate(rows):
            k = _stage(p, 1 + i)
            y = y0 + i * 260
            _text(d, (90, y + 30), n, _fit(n, "Bold", 44, bar_w - 260), STYLE["text"] if i == 0 else STYLE["muted"],
                  alpha=k, bg=STYLE["bg_top"])
            _text(d, (W - 90, y + 30), fmt_m(m * _ease((p - 0.12 - i * 0.12) / 0.5)), val_f, col, "rm",
                  alpha=k, bg=STYLE["bg_top"])
        return img
    return draw


TEMPLATES = {"dossier": dossier, "stats": stats, "compare": compare, "timeline": timeline, "scale": scale}


def drawer(spec):
    """spec -> draw(p) pentru pro_render. Ridică ValueError pentru un tip necunoscut."""
    t = spec.get("type")
    if t not in TEMPLATES:
        raise ValueError(f"șablon canvas necunoscut: {t}")
    return TEMPLATES[t](spec)
