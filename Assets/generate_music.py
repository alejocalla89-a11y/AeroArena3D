import os
import wave
import numpy as np

SR = 44100
OUT_DIR = r"C:\Users\Crismen\Projects\MonoGamePrototype\Assets\Music"
os.makedirs(OUT_DIR, exist_ok=True)


def midi_to_hz(m):
    return 440.0 * (2.0 ** ((m - 69.0) / 12.0))


def supersaw_stereo(t, freq, detune=0.0045, amp=0.25):
    """Warm stereo detuned supersaw oscillator (rich orchestral synth pad/lead)."""
    l = np.zeros_like(t)
    r = np.zeros_like(t)
    offsets = [-2.0, -1.0, 0.0, 1.0, 2.0]
    pans = [0.18, 0.35, 0.50, 0.65, 0.82]
    for off, pan in zip(offsets, pans):
        f = freq * (1.0 + off * detune)
        ph = (t * f) % 1.0
        # Soft band-limited-ish sawtooth (fundamental + harmonics for warmth)
        w = (2.0 * ph - 1.0) * 0.55 + np.sin(2.0 * np.pi * f * t) * 0.45
        l += w * (1.0 - pan)
        r += w * pan
    scale = amp / len(offsets) * 1.8
    return l * scale, r * scale


def warm_pad_chord(n_samples, sr, notes, amp=0.22):
    """Lush stereo string/synth pad chord with gentle vibrato & smooth swell."""
    t = np.arange(n_samples, dtype=np.float64) / sr
    dur = n_samples / sr
    env = np.minimum(1.0, t / 0.25) * np.minimum(1.0, (dur - t) / 0.25)
    vib = 1.0 + 0.0025 * np.sin(2.0 * np.pi * 4.2 * t)
    l = np.zeros(n_samples, dtype=np.float64)
    r = np.zeros(n_samples, dtype=np.float64)
    for idx, m in enumerate(notes):
        hz = midi_to_hz(m)
        phase = 2.0 * np.pi * hz * np.cumsum(vib) / sr
        # Warm mellow string harmonic stack
        w = (np.sin(phase) * 0.55
             + np.sin(2.0 * phase) * 0.25
             + np.sin(3.0 * phase) * 0.12
             + np.sin(0.5 * phase) * 0.18)
        pan = 0.25 + 0.5 * (idx / max(1, len(notes) - 1))
        l += w * (1.0 - pan)
        r += w * pan
    scale = amp / max(1, len(notes)) * 1.65
    return l * env * scale, r * env * scale


def add_pluck(buf_l, buf_r, start_idx, freq, dur_s, amp=0.18, pan=0.5, bright=1.0):
    n = int(dur_s * SR)
    end = min(len(buf_l), start_idx + n)
    if start_idx >= len(buf_l) or end <= start_idx:
        return
    m = end - start_idx
    t = np.arange(m, dtype=np.float64) / SR
    env = np.minimum(1.0, t / 0.006) * np.exp(-t * (5.2 / max(0.15, dur_s)))
    w = (np.sin(2.0 * np.pi * freq * t) * 0.62
         + np.sin(4.0 * np.pi * freq * t) * 0.26 * bright
         + np.sin(6.0 * np.pi * freq * t) * 0.12 * bright)
    sig = w * env * amp
    buf_l[start_idx:end] += sig * (1.0 - pan) * 1.4
    buf_r[start_idx:end] += sig * pan * 1.4


def add_lead(buf_l, buf_r, start_idx, freq, dur_s, amp=0.20, pan=0.5):
    n = int(dur_s * SR)
    end = min(len(buf_l), start_idx + n)
    if start_idx >= len(buf_l) or end <= start_idx:
        return
    m = end - start_idx
    t = np.arange(m, dtype=np.float64) / SR
    env = np.minimum(1.0, t / 0.03) * np.minimum(1.0, (dur_s - t) / 0.08)
    vib = 1.0 + 0.005 * np.sin(2.0 * np.pi * 5.5 * t) * np.minimum(1.0, t / 0.22)
    ph = 2.0 * np.pi * freq * np.cumsum(vib) / SR
    w = (np.sin(ph) * 0.50 + np.sin(2.0 * ph) * 0.30 + np.sin(3.0 * ph) * 0.14 + np.sin(4.0 * ph) * 0.06)
    sig = w * env * amp
    buf_l[start_idx:end] += sig * (1.0 - pan) * 1.35
    buf_r[start_idx:end] += sig * pan * 1.35


def add_bass(buf_l, buf_r, start_idx, freq, dur_s, amp=0.28, punch=1.0):
    n = int(dur_s * SR)
    end = min(len(buf_l), start_idx + n)
    if start_idx >= len(buf_l) or end <= start_idx:
        return
    m = end - start_idx
    t = np.arange(m, dtype=np.float64) / SR
    env = np.minimum(1.0, t / 0.008) * np.exp(-t * (2.6 * punch)) * np.minimum(1.0, (dur_s - t) / 0.02)
    w = (np.sin(2.0 * np.pi * freq * t) * 0.72
         + np.sin(4.0 * np.pi * freq * t) * 0.22
         + np.sin(6.0 * np.pi * freq * t) * 0.06)
    sig = w * env * amp
    buf_l[start_idx:end] += sig
    buf_r[start_idx:end] += sig


def add_kick(buf_l, buf_r, start_idx, amp=0.42):
    n = int(0.24 * SR)
    end = min(len(buf_l), start_idx + n)
    if start_idx >= len(buf_l) or end <= start_idx:
        return
    m = end - start_idx
    t = np.arange(m, dtype=np.float64) / SR
    freq = 44.0 + 125.0 * np.exp(-t * 32.0)
    ph = 2.0 * np.pi * np.cumsum(freq) / SR
    env = np.minimum(1.0, t / 0.003) * np.exp(-t * 11.5)
    sig = np.sin(ph) * env * amp
    buf_l[start_idx:end] += sig
    buf_r[start_idx:end] += sig


def add_snare(buf_l, buf_r, start_idx, rng, amp=0.24):
    n = int(0.18 * SR)
    end = min(len(buf_l), start_idx + n)
    if start_idx >= len(buf_l) or end <= start_idx:
        return
    m = end - start_idx
    t = np.arange(m, dtype=np.float64) / SR
    noise = rng.uniform(-1.0, 1.0, m)
    tone = np.sin(2.0 * np.pi * (195.0 * np.exp(-t * 14.0)) * t)
    env_n = np.exp(-t * 22.0)
    env_t = np.exp(-t * 28.0)
    sig = (noise * env_n * 0.72 + tone * env_t * 0.45) * amp
    buf_l[start_idx:end] += sig
    buf_r[start_idx:end] += sig


def add_hat(buf_l, buf_r, start_idx, rng, amp=0.075, pan=0.55):
    n = int(0.055 * SR)
    end = min(len(buf_l), start_idx + n)
    if start_idx >= len(buf_l) or end <= start_idx:
        return
    m = end - start_idx
    t = np.arange(m, dtype=np.float64) / SR
    noise = rng.uniform(-1.0, 1.0, m)
    # High-pass feel by first-order difference
    hp = np.diff(noise, prepend=0.0) * 0.65
    sig = hp * np.exp(-t * 72.0) * amp
    buf_l[start_idx:end] += sig * (1.0 - pan) * 1.4
    buf_r[start_idx:end] += sig * pan * 1.4


def apply_stereo_reverb(l, r, wet=0.22):
    """Fast multi-tap stereo feedback reverb for cinematic space & depth."""
    out_l = l.copy()
    out_r = r.copy()
    taps = [(0.043, 0.34), (0.079, 0.26), (0.131, 0.19), (0.197, 0.13)]
    for delay_s, gain in taps:
        d = int(delay_s * SR)
        if d < len(l):
            out_l += np.roll(r, d) * (gain * wet)
            out_r += np.roll(l, d + 173) * (gain * wet)
    return out_l, out_r


def save_wav(filename, l, r):
    l, r = apply_stereo_reverb(l, r, wet=0.24)
    # Soft limiting & normalization to -1.5 dB
    peak = max(float(np.max(np.abs(l))), float(np.max(np.abs(r))), 1e-6)
    l = np.tanh((l / peak) * 1.15) * 0.86
    r = np.tanh((r / peak) * 1.15) * 0.86
    # Seamless loop micro-fade (15ms) so looping has zero click
    fade = int(0.015 * SR)
    ramp = np.linspace(0.0, 1.0, fade)
    l[:fade] *= ramp; r[:fade] *= ramp
    l[-fade:] *= ramp[::-1]; r[-fade:] *= ramp[::-1]

    interleaved = np.empty(len(l) * 2, dtype=np.int16)
    interleaved[0::2] = np.clip(l * 32767.0, -32767, 32767).astype(np.int16)
    interleaved[1::2] = np.clip(r * 32767.0, -32767, 32767).astype(np.int16)

    path = os.path.join(OUT_DIR, filename)
    with wave.open(path, "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(SR)
        wf.writeframes(interleaved.tobytes())
    print(f"Generated {filename} ({len(l)/SR:.2f}s, {os.path.getsize(path)//1024} KB)")


def build_intro_theme():
    # 90 BPM, 8 bars (21.33s), D minor epic sci-fi cinema (Dm -> Bb -> F -> C)
    bpm = 90.0
    beat = 60.0 / bpm
    bar = beat * 4.0
    total_n = int(bar * 8 * SR)
    l = np.zeros(total_n); r = np.zeros(total_n)
    rng = np.random.default_rng(101)

    chords = [
        [50, 57, 62, 65],  # Dm
        [46, 53, 58, 62],  # Bb
        [41, 48, 53, 57],  # F
        [48, 55, 60, 64],  # C
    ] * 2
    bass_roots = [38, 34, 29, 36] * 2
    arp_patterns = [
        [62, 65, 69, 74, 69, 65, 69, 74],
        [58, 62, 65, 70, 65, 62, 65, 70],
        [60, 65, 69, 72, 69, 65, 69, 72],
        [60, 64, 67, 72, 67, 64, 67, 72],
    ] * 2
    melody = [
        (0.0, 74, 1.5), (1.5, 77, 1.0), (2.5, 76, 1.5),
        (4.0, 74, 2.0), (6.0, 70, 2.0),
        (8.0, 72, 1.5), (9.5, 77, 1.0), (10.5, 76, 1.5),
        (12.0, 72, 2.0), (14.0, 76, 2.0),
        (16.0, 81, 1.5), (17.5, 79, 1.0), (18.5, 77, 1.5),
        (20.0, 74, 2.0), (22.0, 77, 2.0),
        (24.0, 81, 1.5), (25.5, 84, 1.0), (26.5, 81, 1.5),
        (28.0, 79, 4.0),
    ]

    bar_n = int(bar * SR)
    for bi in range(8):
        s0 = int(bi * bar * SR)
        pl, pr = warm_pad_chord(min(bar_n, total_n - s0), SR, chords[bi], amp=0.28)
        l[s0:s0+len(pl)] += pl; r[s0:s0+len(pr)] += pr
        # Deep cinematic pulse bass
        for step in range(4):
            add_bass(l, r, int((bi * 4 + step) * beat * SR), midi_to_hz(bass_roots[bi]), beat * 0.95, amp=0.30, punch=0.7)
        # Shimmering stereo 8th-note arpeggio
        for step, note in enumerate(arp_patterns[bi]):
            pan = 0.28 + 0.44 * (step % 2)
            add_pluck(l, r, int((bi * 4 + step * 0.5) * beat * SR), midi_to_hz(note), beat * 0.65, amp=0.14, pan=pan, bright=1.1)
        # Epic cinema percussion in second half (bars 4-7)
        if bi >= 4:
            add_kick(l, r, int((bi * 4) * beat * SR), amp=0.36)
            add_kick(l, r, int((bi * 4 + 2.5) * beat * SR), amp=0.28)
            add_snare(l, r, int((bi * 4 + 2.0) * beat * SR), rng, amp=0.18)

    for b_pos, note, b_dur in melody:
        add_lead(l, r, int(b_pos * beat * SR), midi_to_hz(note), b_dur * beat * 0.95, amp=0.19, pan=0.52)

    save_wav("intro_theme.wav", l, r)


def build_lobby_theme():
    # 100 BPM, 8 bars (19.20s), A minor sleek tactical hangar groove
    bpm = 100.0
    beat = 60.0 / bpm
    bar = beat * 4.0
    total_n = int(bar * 8 * SR)
    l = np.zeros(total_n); r = np.zeros(total_n)
    rng = np.random.default_rng(202)

    chords = [
        [57, 60, 64, 67],  # Am7
        [53, 57, 60, 64],  # Fmaj7
        [48, 55, 60, 64],  # C
        [55, 59, 62, 67],  # G
    ] * 2
    bass_roots = [33, 29, 36, 31] * 2
    bar_n = int(bar * SR)

    for bi in range(8):
        s0 = int(bi * bar * SR)
        pl, pr = warm_pad_chord(min(bar_n, total_n - s0), SR, chords[bi], amp=0.22)
        l[s0:s0+len(pl)] += pl; r[s0:s0+len(pr)] += pr
        # Tactical pulsing bass
        for step in [0.0, 0.75, 1.5, 2.0, 3.0, 3.5]:
            add_bass(l, r, int((bi * 4 + step) * beat * SR), midi_to_hz(bass_roots[bi]), beat * 0.48, amp=0.24, punch=1.3)
        # Soft futuristic hi-hat & light pulse
        for h in range(8):
            add_hat(l, r, int((bi * 4 + h * 0.5) * beat * SR), rng, amp=0.055 if h % 2 == 0 else 0.032, pan=0.38 + 0.24 * (h % 2))
        add_kick(l, r, int((bi * 4) * beat * SR), amp=0.24)
        add_kick(l, r, int((bi * 4 + 2.5) * beat * SR), amp=0.18)
        # Crystal sonar-bell plucks
        for k, note in enumerate([chords[bi][3] + 12, chords[bi][2] + 12, chords[bi][1] + 12, chords[bi][2] + 12]):
            add_pluck(l, r, int((bi * 4 + k * 1.0 + 0.5) * beat * SR), midi_to_hz(note), beat * 0.9, amp=0.11, pan=0.3 + 0.4 * (k % 2), bright=1.2)

    save_wav("lobby_theme.wav", l, r)


def build_combat_theme():
    # 132 BPM, 8 bars (14.55s), E minor high-energy aerial dogfight anthem
    bpm = 132.0
    beat = 60.0 / bpm
    bar = beat * 4.0
    total_n = int(bar * 8 * SR)
    l = np.zeros(total_n); r = np.zeros(total_n)
    rng = np.random.default_rng(303)

    chords = [
        [52, 55, 59, 64],  # Em
        [48, 55, 60, 64],  # C
        [55, 59, 62, 67],  # G
        [50, 57, 62, 66],  # D
    ] * 2
    bass_roots = [40, 36, 43, 38] * 2
    lead_seq = [
        (0.0, 76, 0.75), (0.75, 79, 0.75), (1.5, 83, 1.0), (2.5, 81, 0.75), (3.25, 79, 0.75),
        (4.0, 76, 1.5), (5.5, 79, 1.0), (6.5, 76, 1.5),
        (8.0, 79, 0.75), (8.75, 83, 0.75), (9.5, 86, 1.0), (10.5, 83, 0.75), (11.25, 81, 0.75),
        (12.0, 78, 2.0), (14.0, 81, 2.0),
        (16.0, 88, 1.0), (17.0, 86, 0.5), (17.5, 83, 1.0), (18.5, 79, 1.5),
        (20.0, 84, 1.5), (21.5, 83, 1.0), (22.5, 79, 1.5),
        (24.0, 83, 1.0), (25.0, 86, 1.0), (26.0, 83, 1.0), (27.0, 81, 1.0),
        (28.0, 78, 2.5), (30.5, 79, 1.5),
    ]
    bar_n = int(bar * SR)

    for bi in range(8):
        s0 = int(bi * bar * SR)
        pl, pr = warm_pad_chord(min(bar_n, total_n - s0), SR, chords[bi], amp=0.20)
        l[s0:s0+len(pl)] += pl; r[s0:s0+len(pr)] += pr
        # Driving 8th-note synth bass
        for step in range(8):
            oct_boost = 12 if step % 2 == 1 else 0
            add_bass(l, r, int((bi * 4 + step * 0.5) * beat * SR), midi_to_hz(bass_roots[bi] + oct_boost), beat * 0.44, amp=0.25, punch=1.6)
        # Energetic 16th-note stereo arp
        for step in range(16):
            note = chords[bi][step % 4] + 12
            add_pluck(l, r, int((bi * 4 + step * 0.25) * beat * SR), midi_to_hz(note), beat * 0.24, amp=0.095, pan=0.22 + 0.56 * ((step % 4) / 3.0), bright=1.3)
        # Punchy drums
        for b in range(4):
            if b in (0, 2):
                add_kick(l, r, int((bi * 4 + b) * beat * SR), amp=0.40)
            if b in (1, 3):
                add_snare(l, r, int((bi * 4 + b) * beat * SR), rng, amp=0.24)
            add_hat(l, r, int((bi * 4 + b + 0.5) * beat * SR), rng, amp=0.075, pan=0.6)
        add_kick(l, r, int((bi * 4 + 2.5) * beat * SR), amp=0.30)

    for b_pos, note, b_dur in lead_seq:
        add_lead(l, r, int(b_pos * beat * SR), midi_to_hz(note), b_dur * beat * 0.92, amp=0.21, pan=0.48)

    save_wav("combat_theme.wav", l, r)


def build_boss_theme():
    # 148 BPM, 8 bars (12.97s), C minor intense orchestral-industrial Boss Battle!
    bpm = 148.0
    beat = 60.0 / bpm
    bar = beat * 4.0
    total_n = int(bar * 8 * SR)
    l = np.zeros(total_n); r = np.zeros(total_n)
    rng = np.random.default_rng(404)

    chords = [
        [48, 51, 55, 60],  # Cm
        [44, 48, 51, 56],  # Ab
        [41, 44, 48, 53],  # Fm
        [43, 47, 50, 55],  # G (dramatic dominant tension!)
    ] * 2
    bass_roots = [36, 32, 29, 31] * 2
    lead_seq = [
        (0.0, 72, 0.5), (0.5, 75, 0.5), (1.0, 79, 1.0), (2.0, 78, 0.5), (2.5, 79, 0.5), (3.0, 84, 1.0),
        (4.0, 80, 1.0), (5.0, 79, 0.5), (5.5, 75, 0.5), (6.0, 72, 2.0),
        (8.0, 77, 0.5), (8.5, 80, 0.5), (9.0, 84, 1.0), (10.0, 80, 0.5), (10.5, 77, 0.5), (11.0, 75, 1.0),
        (12.0, 74, 1.5), (13.5, 79, 1.0), (14.5, 83, 1.5),
        (16.0, 84, 0.75), (16.75, 87, 0.75), (17.5, 86, 1.0), (18.5, 84, 0.75), (19.25, 79, 0.75),
        (20.0, 80, 1.5), (21.5, 84, 1.0), (22.5, 80, 1.5),
        (24.0, 77, 0.75), (24.75, 80, 0.75), (25.5, 84, 1.0), (26.5, 86, 1.5),
        (28.0, 83, 2.0), (30.0, 79, 2.0),
    ]
    bar_n = int(bar * SR)

    for bi in range(8):
        s0 = int(bi * bar * SR)
        pl, pr = warm_pad_chord(min(bar_n, total_n - s0), SR, chords[bi], amp=0.24)
        l[s0:s0+len(pl)] += pl; r[s0:s0+len(pr)] += pr
        # Heavy galloping 16th-note boss bass
        for step in range(16):
            if step % 4 in (0, 2, 3):
                add_bass(l, r, int((bi * 4 + step * 0.25) * beat * SR), midi_to_hz(bass_roots[bi]), beat * 0.23, amp=0.31, punch=2.0)
        # Relentless double-time percussion
        for b in range(4):
            add_kick(l, r, int((bi * 4 + b) * beat * SR), amp=0.44)
            add_kick(l, r, int((bi * 4 + b + 0.5) * beat * SR), amp=0.28)
            if b in (1, 3):
                add_snare(l, r, int((bi * 4 + b) * beat * SR), rng, amp=0.28)
            add_hat(l, r, int((bi * 4 + b + 0.25) * beat * SR), rng, amp=0.07, pan=0.35)
            add_hat(l, r, int((bi * 4 + b + 0.75) * beat * SR), rng, amp=0.07, pan=0.65)
        # Dramatic minor arpeggio stab
        for step in range(8):
            note = chords[bi][step % 4] + 12
            add_pluck(l, r, int((bi * 4 + step * 0.5) * beat * SR), midi_to_hz(note), beat * 0.42, amp=0.13, pan=0.25 + 0.5 * (step % 2), bright=1.4)

    for b_pos, note, b_dur in lead_seq:
        add_lead(l, r, int(b_pos * beat * SR), midi_to_hz(note), b_dur * beat * 0.90, amp=0.23, pan=0.5)

    save_wav("boss_theme.wav", l, r)


def build_warp_victory():
    # 120 BPM, 8 bars (16.00s), C major triumphant cosmic Star-Jump & Victory!
    bpm = 120.0
    beat = 60.0 / bpm
    bar = beat * 4.0
    total_n = int(bar * 8 * SR)
    l = np.zeros(total_n); r = np.zeros(total_n)
    rng = np.random.default_rng(505)

    chords = [
        [48, 55, 60, 64],  # C
        [55, 59, 62, 67],  # G
        [57, 60, 64, 69],  # Am
        [53, 57, 60, 65],  # F
    ] * 2
    bass_roots = [36, 31, 33, 29] * 2
    melody = [
        (0.0, 72, 1.0), (1.0, 76, 1.0), (2.0, 79, 2.0),
        (4.0, 83, 1.5), (5.5, 81, 0.5), (6.0, 79, 2.0),
        (8.0, 81, 1.5), (9.5, 79, 0.5), (10.0, 76, 2.0),
        (12.0, 77, 1.0), (13.0, 79, 1.0), (14.0, 81, 2.0),
        (16.0, 84, 2.0), (18.0, 79, 2.0),
        (20.0, 86, 1.5), (21.5, 84, 0.5), (22.0, 83, 2.0),
        (24.0, 81, 1.5), (25.5, 84, 0.5), (26.0, 88, 2.0),
        (28.0, 84, 4.0),
    ]
    bar_n = int(bar * SR)

    for bi in range(8):
        s0 = int(bi * bar * SR)
        pl, pr = warm_pad_chord(min(bar_n, total_n - s0), SR, chords[bi], amp=0.30)
        l[s0:s0+len(pl)] += pl; r[s0:s0+len(pr)] += pr
        for step in range(4):
            add_bass(l, r, int((bi * 4 + step) * beat * SR), midi_to_hz(bass_roots[bi]), beat * 0.9, amp=0.26, punch=0.8)
        # Sparkling cosmic harp/bell arpeggios
        for step in range(8):
            note = chords[bi][step % 4] + 12 + (12 if step >= 4 else 0)
            add_pluck(l, r, int((bi * 4 + step * 0.5) * beat * SR), midi_to_hz(note), beat * 0.75, amp=0.14, pan=0.25 + 0.5 * (step / 7.0), bright=1.3)
        add_kick(l, r, int((bi * 4) * beat * SR), amp=0.32)
        add_snare(l, r, int((bi * 4 + 2) * beat * SR), rng, amp=0.16)

    for b_pos, note, b_dur in melody:
        add_lead(l, r, int(b_pos * beat * SR), midi_to_hz(note), b_dur * beat * 0.95, amp=0.20, pan=0.5)

    save_wav("warp_victory.wav", l, r)


def build_snow_theme():
    # 124 BPM, 8 bars (15.48s), F# minor — Arctic Blizzard & Frost-Bell Aerial Combat!
    bpm = 124.0
    beat = 60.0 / bpm
    bar = beat * 4.0
    total_n = int(bar * 8 * SR)
    l = np.zeros(total_n); r = np.zeros(total_n)
    rng = np.random.default_rng(606)

    chords = [
        [54, 57, 61, 66],  # F#m
        [50, 57, 62, 66],  # D
        [57, 61, 64, 69],  # A
        [49, 56, 61, 64],  # C#m
    ] * 2
    bass_roots = [42, 38, 33, 37] * 2
    # Crystalline frost-bell high arpeggios + soaring Nordic-arctic lead
    lead_seq = [
        (0.0, 78, 1.5), (1.5, 81, 0.5), (2.0, 80, 1.0), (3.0, 76, 1.0),
        (4.0, 74, 2.0), (6.0, 78, 1.0), (7.0, 76, 1.0),
        (8.0, 81, 1.5), (9.5, 83, 0.5), (10.0, 85, 1.0), (11.0, 81, 1.0),
        (12.0, 80, 2.5), (14.5, 76, 1.5),
        (16.0, 85, 1.0), (17.0, 88, 1.0), (18.0, 86, 1.0), (19.0, 85, 1.0),
        (20.0, 81, 2.0), (22.0, 78, 2.0),
        (24.0, 81, 1.0), (25.0, 85, 1.0), (26.0, 88, 1.0), (27.0, 85, 1.0),
        (28.0, 80, 2.5), (30.5, 78, 1.5),
    ]
    bar_n = int(bar * SR)

    # Subtle airy arctic blizzard wind bed (gentle filtered stereo breath)
    t_all = np.arange(total_n, dtype=np.float64) / SR
    wind_mod = 0.55 + 0.45 * np.sin(2.0 * np.pi * 0.25 * t_all)
    wind_raw = rng.uniform(-1.0, 1.0, total_n)
    # Simple moving-average lowpass for soft wind swoosh
    kernel = np.ones(48) / 48.0
    wind_lp = np.convolve(wind_raw, kernel, mode="same") * wind_mod * 0.055
    l += wind_lp * 0.9
    r += np.roll(wind_lp, 440) * 1.1

    for bi in range(8):
        s0 = int(bi * bar * SR)
        pl, pr = warm_pad_chord(min(bar_n, total_n - s0), SR, chords[bi], amp=0.25)
        l[s0:s0+len(pl)] += pl; r[s0:s0+len(pr)] += pr
        # Deep Nordic war-drum & pulsing bass
        for step in range(8):
            if step in (0, 2, 3, 4, 6):
                add_bass(l, r, int((bi * 4 + step * 0.5) * beat * SR), midi_to_hz(bass_roots[bi]), beat * 0.46, amp=0.26, punch=1.4)
        # Sparkling high icy crystal bells (octave +2)
        for step in range(8):
            note = chords[bi][step % 4] + 24
            add_pluck(l, r, int((bi * 4 + step * 0.5) * beat * SR), midi_to_hz(note), beat * 0.62, amp=0.11, pan=0.20 + 0.60 * ((step % 4) / 3.0), bright=1.6)
        # Driving arctic drums
        for b in range(4):
            if b in (0, 2):
                add_kick(l, r, int((bi * 4 + b) * beat * SR), amp=0.38)
            if b in (1, 3):
                add_snare(l, r, int((bi * 4 + b) * beat * SR), rng, amp=0.21)
            add_hat(l, r, int((bi * 4 + b + 0.5) * beat * SR), rng, amp=0.06, pan=0.45)
        add_kick(l, r, int((bi * 4 + 3.5) * beat * SR), amp=0.24)

    for b_pos, note, b_dur in lead_seq:
        add_lead(l, r, int(b_pos * beat * SR), midi_to_hz(note), b_dur * beat * 0.94, amp=0.20, pan=0.50)

    save_wav("snow_theme.wav", l, r)


def build_space_theme():
    # 128 BPM, 8 bars (15.00s), G minor — Deep Space Cosmic Synthwave & Zero-G Combat!
    bpm = 128.0
    beat = 60.0 / bpm
    bar = beat * 4.0
    total_n = int(bar * 8 * SR)
    l = np.zeros(total_n); r = np.zeros(total_n)
    rng = np.random.default_rng(707)

    chords = [
        [55, 58, 62, 67],  # Gm
        [51, 55, 58, 63],  # Eb
        [46, 53, 58, 62],  # Bb
        [53, 57, 60, 65],  # F
    ] * 2
    bass_roots = [43, 39, 34, 41] * 2
    lead_seq = [
        (0.0, 79, 1.0), (1.0, 82, 0.5), (1.5, 86, 1.5), (3.0, 84, 1.0),
        (4.0, 82, 1.5), (5.5, 79, 1.0), (6.5, 75, 1.5),
        (8.0, 74, 1.0), (9.0, 79, 1.0), (10.0, 82, 1.0), (11.0, 86, 1.0),
        (12.0, 84, 2.5), (14.5, 81, 1.5),
        (16.0, 86, 1.5), (17.5, 89, 1.0), (18.5, 86, 1.5),
        (20.0, 87, 1.5), (21.5, 86, 0.5), (22.0, 82, 2.0),
        (24.0, 86, 1.0), (25.0, 82, 1.0), (26.0, 86, 1.0), (27.0, 89, 1.0),
        (28.0, 84, 2.5), (30.5, 82, 1.5),
    ]
    bar_n = int(bar * SR)

    for bi in range(8):
        s0 = int(bi * bar * SR)
        # Wide ethereal cosmic supersaw/pad chord
        pl, pr = warm_pad_chord(min(bar_n, total_n - s0), SR, chords[bi], amp=0.28)
        l[s0:s0+len(pl)] += pl; r[s0:s0+len(pr)] += pr
        # Hypnotic 16th-note retro-space synthwave bassline
        for step in range(16):
            oct_up = 12 if step % 4 == 2 else 0
            add_bass(l, r, int((bi * 4 + step * 0.25) * beat * SR), midi_to_hz(bass_roots[bi] + oct_up), beat * 0.23, amp=0.24, punch=1.8)
        # Floating starry cosmic ping-pong arpeggios
        for step in range(16):
            note = chords[bi][(step * 3) % 4] + (24 if step % 4 == 3 else 12)
            pan = 0.15 + 0.70 * (0.5 + 0.5 * np.sin(step * 0.8))
            add_pluck(l, r, int((bi * 4 + step * 0.25) * beat * SR), midi_to_hz(note), beat * 0.34, amp=0.105, pan=pan, bright=1.5)
        # Crisp electronic space-combat beat
        for b in range(4):
            add_kick(l, r, int((bi * 4 + b) * beat * SR), amp=0.38)
            if b in (1, 3):
                add_snare(l, r, int((bi * 4 + b) * beat * SR), rng, amp=0.22)
            add_hat(l, r, int((bi * 4 + b + 0.5) * beat * SR), rng, amp=0.075, pan=0.62)

    for b_pos, note, b_dur in lead_seq:
        add_lead(l, r, int(b_pos * beat * SR), midi_to_hz(note), b_dur * beat * 0.94, amp=0.21, pan=0.52)

    save_wav("space_theme.wav", l, r)


if __name__ == "__main__":
    build_intro_theme()
    build_lobby_theme()
    build_combat_theme()
    build_snow_theme()
    build_space_theme()
    build_boss_theme()
    build_warp_victory()
    print("All 7 stereo soundtrack tracks generated cleanly!")
