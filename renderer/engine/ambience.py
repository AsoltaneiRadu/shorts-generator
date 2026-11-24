"""Fundal sonor generat din cod pentru canalul de arme (fără drepturi de autor, puțin diferit la fiecare video).

Straturi:
  drone(total)            ton grav și întunecat, cu bătăi lente și o creștere ușoară spre final.
                          Armonicele stau în 100-500 Hz, ca să se audă și pe difuzorul telefonului.
  radio_static(total)     fâșâit de stație radio, foarte încet, cu pârâituri rare.
  rumbles(total, times)   bubuituri înfundate, ca un tunet îndepărtat, la momentele date (schimbările de scenă).

Toate întorc array-uri stereo float32 (n, 2) la 44.1 kHz.


"""
import os
import subprocess

import numpy as np

SR = 44100


def _lowpass(x, cutoff, slope=4.0):
    """Trece-jos în domeniul frecvență (rapid pe semnale lungi)."""
    f = np.fft.rfftfreq(len(x), 1 / SR)
    g = 1 / (1 + (f / cutoff) ** slope)
    return np.fft.irfft(np.fft.rfft(x) * g, len(x)).astype(np.float32)


def _bandpass(x, lo, hi):
    f = np.fft.rfftfreq(len(x), 1 / SR)
    g = (1 / (1 + (lo / np.maximum(f, 1)) ** 4)) * (1 / (1 + (f / hi) ** 4))
    return np.fft.irfft(np.fft.rfft(x) * g, len(x)).astype(np.float32)


def _norm(x, peak=1.0):
    return x / (np.abs(x).max() + 1e-9) * peak


def _stereo(l, r=None):
    return np.stack([l, l if r is None else r], 1).astype(np.float32)


def drone(total, seed=0, root=55.0):
    rng = np.random.default_rng(seed)
    n = int(total * SR)
    t = np.arange(n) / SR
    out = np.zeros(n, np.float32)
    # dinte de fierăstrău pe fundamentală + o cvintă joasă și o secundă mică (tensiune), ușor dezacordate
    for mult, gain in ((1.0, 1.0), (1.0 * 1.006, 0.8), (1.5, 0.35), (1.059, 0.18)):
        f = root * mult
        ph = rng.uniform(0, 1)
        saw = 2 * ((t * f + ph) % 1) - 1
        out += gain * saw
    out = _lowpass(out, 420)
    # respirație lentă + creștere spre final
    lfo = 0.75 + 0.25 * np.sin(2 * np.pi * rng.uniform(0.05, 0.09) * t + rng.uniform(0, 6))
    swell = 0.65 + 0.35 * (t / max(total, 1e-6)) ** 1.5
    rumble = _lowpass(rng.standard_normal(n).astype(np.float32), 160)  # „aerul” unei încăperi mari
    out = _norm(out) * lfo * swell + _norm(rumble) * 0.25
    fade = np.minimum(1, np.minimum(t / 1.2, (total - t) / 1.5))
    l = _norm(out * fade, 0.9)
    return _stereo(l, np.roll(l, int(0.013 * SR)))


def radio_static(total, seed=1):
    rng = np.random.default_rng(seed)
    n = int(total * SR)
    t = np.arange(n) / SR
    hiss = _bandpass(rng.standard_normal(n).astype(np.float32), 900, 5200)
    # semnalul „pâlpâie” ușor, ca o stație slabă
    wob = _lowpass(rng.standard_normal(n).astype(np.float32), 2.0)
    wob = 0.6 + 0.4 * _norm(wob)
    out = _norm(hiss) * wob * 0.5
    # pârâituri: impulsuri scurte, rare, în rafale mici
    for _ in range(int(total * 1.2)):
        at = int(rng.uniform(0, total - 0.2) * SR)
        for _ in range(rng.integers(1, 5)):
            p = at + int(rng.uniform(0, 0.08) * SR)
            m = int(rng.uniform(0.002, 0.012) * SR)
            env = np.exp(-np.arange(m) / (m / 4))
            out[p:p + m] += rng.standard_normal(m).astype(np.float32) * env * rng.uniform(0.6, 1.4)
    fade = np.minimum(1, np.minimum(t / 0.8, (total - t) / 1.0))
    l = _norm(out * fade, 0.9)
    return _stereo(l, np.roll(l, int(0.007 * SR)))


def rumbles(total, times, seed=2):
    rng = np.random.default_rng(seed)
    n = int(total * SR)
    out = np.zeros(n, np.float32)
    m = int(2.6 * SR)
    tt = np.arange(m) / SR
    for at in times:
        noise = _lowpass(rng.standard_normal(m).astype(np.float32), rng.uniform(220, 320))
        env = (1 - np.exp(-tt / 0.06)) * np.exp(-tt / rng.uniform(0.6, 0.9))
        f = 48 * np.exp(-tt * 1.2) + 38
        thump = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-tt * 3.0)
        sig = _norm(noise) * env + thump * 0.5
        a = int(max(at - 0.05, 0) * SR)
        b = min(a + m, n)
        out[a:b] += sig[:b - a]
    l = _norm(out, 0.9) if np.abs(out).max() > 0 else out
    # bubuitura vine „din depărtare”: puțin spre stânga sau dreapta
    return _stereo(l * 0.95, np.roll(l, int(0.02 * SR)))


def mix(total, layers, transitions=(), seed=0):
    """layers: {"drone": vol, "static": vol, "rumble": vol} -> pistă stereo."""
    out = np.zeros((int(total * SR), 2), np.float32)
    if layers.get("drone"):
        out += drone(total, seed) * layers["drone"]
    if layers.get("static"):
        out += radio_static(total, seed + 1) * layers["static"]
    if layers.get("rumble") and transitions:
        out += rumbles(total, transitions, seed + 2) * layers["rumble"]
    return out


VARIANTS = {
    "A_drone": {"drone": 0.16},
    "B_drone_static": {"drone": 0.15, "static": 0.035},
    "C_drone_static_rumble": {"drone": 0.14, "static": 0.035, "rumble": 0.40},
}
