"""Render one user-guide clip at 60 fps, paced to its narration.

Each capture in sources/captures is 8 fps: every one of a clip's three steps is an 8-frame zoom
from a start view to an end view, then a still hold. The screenshots behind them are gone, but
plan.json records every view, so any in-between view can be rebuilt by warping the old frames,
coarse to fine.
"""
import math, re, subprocess
from pathlib import Path
import numpy as np, cv2
from PIL import Image, ImageDraw, ImageFont
from geom import W, H, V, N, EASE, step_views, old_frame_view, compose

cv2.setNumThreads(1)
FPS = 60
FONT = 'C:/Windows/Fonts/seguisb.ttf'
TEAL, LOGO, TEXT, BG = (127, 226, 218), (169, 186, 220), (242, 246, 254), (16, 23, 37)
LEAD, TAIL, MOVE, FADE = 0.5, 1.3, 1.25, 0.3
DEFAULT_ASPECT = 870 / 1400
# Clips and demo links are encoded alike, so a demo can copy the clips' video stream unchanged.
VIDEO = ['-c:v', 'libx264', '-preset', 'slow', '-crf', '21', '-tune', 'animation', '-g', str(FPS * 10), '-pix_fmt', 'yuv420p']


def read_frames(path):
    cap = cv2.VideoCapture(str(path)); frames = []
    while True:
        ok, f = cap.read()
        if not ok: return frames
        frames.append(f)


def predict_error(frames, steps, aspect, j, k=4):
    """How far a frame rebuilt from a step's first and last zoom frames is from the real frame k."""
    st, en = step_views(steps, aspect)[j]
    layers = [(frames[j * N + i][:V], old_frame_view(st, en, i)) for i in (0, 7)]
    pred = compose(layers, old_frame_view(st, en, k), aspect[steps[j]['shot']]).astype(int)
    d = np.abs(pred - frames[j * N + k][:V].astype(int)).mean(2)
    return float(d[8:-8, 8:-8].mean())


def fit_aspects(frames, steps):
    """Each shot's height/width. The capture window gives 870/1400; search only where frames disagree with it."""
    shots = sorted({st['shot'] for st in steps})
    aspect = {sh: DEFAULT_ASPECT for sh in shots}
    for sh in shots:
        js = [j for j, st in enumerate(steps) if st['shot'] == sh]
        err = lambda: max(predict_error(frames, steps, aspect, j) for j in js)
        base = err()
        if base <= 1.2:
            continue
        best = (base, DEFAULT_ASPECT)
        for a in np.arange(0.45, 0.85, 0.01):
            aspect[sh] = a; e = err()
            if e < best[0]: best = (e, a)
        for a in np.arange(best[1] - 0.01, best[1] + 0.01, 0.001):
            aspect[sh] = a; e = err()
            if e < best[0]: best = (e, a)
        aspect[sh] = best[1] if best[0] < base * 0.9 else DEFAULT_ASPECT
    return aspect


def gaps(audio, texts=None):
    """The three step pauses of the narration, in time order.

    They are the three longest interior pauses, clearly longer than any sentence break; given the
    four spoken texts, each must also fall near where its share of the words says it should.
    """
    out = subprocess.run(['ffmpeg', '-hide_banner', '-i', str(audio), '-af', 'silencedetect=noise=-38dB:d=0.3', '-f', 'null', '-'],
                         capture_output=True, text=True).stderr
    h, m, sec = re.search(r'Duration: (\d+):(\d+):([\d.]+)', out).groups()
    dur = int(h) * 3600 + int(m) * 60 + float(sec)
    starts = [float(x) for x in re.findall(r'silence_start: ([\d.]+)', out)]
    ends = [float(x) for x in re.findall(r'silence_end: ([\d.]+)', out)]
    pairs = [(s, e) for s, e in zip(starts, ends) if s > 0.3 and e < dur - 0.3]
    if len(pairs) < 3:
        raise RuntimeError(f'{audio}: found {len(pairs)} pauses, need 3')
    ranked = sorted(pairs, key=lambda p: p[0] - p[1])
    lengths = [round(e - s, 2) for s, e in ranked[:5]]
    third, fourth = lengths[2], (lengths[3] if len(lengths) > 3 else 0)
    if third < 0.75 or third < 1.4 * fourth:
        raise RuntimeError(f'{audio}: the step pauses are not clear: {lengths}')
    voice_start = next((e for s, e in zip(starts, ends) if s <= 0.05), 0.0)
    voice_end = next((s for s in starts if s >= dur - 0.6 and not any(abs(s - p[0]) < 1e-6 for p in pairs)), dur)
    chosen = sorted(ranked[:3])
    if texts:
        size = [len(t) for t in texts]
        speech = voice_end - voice_start - sum(e - s for s, e in chosen)
        before = 0.0
        for k, (s, e) in enumerate(chosen):
            expect = voice_start + speech * sum(size[:k + 1]) / sum(size) + before
            if abs(s - expect) > 0.15 * (voice_end - voice_start):
                raise RuntimeError(f'{audio}: pause {k + 1} is at {s:.2f}s, expected near {expect:.2f}s')
            before += e - s
    return chosen, dur, voice_start, voice_end


def font(size):
    return ImageFont.truetype(FONT, size)


def bar(label, caption):
    """The caption strip under the picture: a label, the WpfStudio mark and one line of text."""
    img = Image.new('RGB', (W, H - V), BG)
    d = ImageDraw.Draw(img)
    d.text((38, 18), label, font=font(17), fill=TEAL)
    lw = d.textlength('WpfStudio', font=font(18))
    d.text((W - 40 - lw, 17), 'WpfStudio', font=font(18), fill=LOGO)
    for size in (27, 25, 23, 21):
        if d.textlength(caption, font=font(size)) <= 1190: break
    d.text((38, 50 + (27 - size) // 2), caption, font=font(size), fill=TEXT)
    return cv2.cvtColor(np.asarray(img), cv2.COLOR_RGB2BGR)


def ease(u):
    u = min(max(u, 0.0), 1.0)
    return u * u * u * (u * (u * 6 - 15) + 10)


def zoom_view(a, b, u):
    """Interpolate the visible width geometrically so the zoom speed looks even."""
    w = math.exp(math.log(a[2]) + (math.log(b[2]) - math.log(a[2])) * u)
    k = u if abs(b[2] - a[2]) < 1e-6 else (w - a[2]) / (b[2] - a[2])
    return (a[0] + (b[0] - a[0]) * k, a[1] + (b[1] - a[1]) * k, w)


def render(job):
    """job: clip, capture, audio, out, title, chapter, steps, texts and optionally aspect.

    Returns the clip's length, the time each step starts, the four speech segments (intro and
    three steps) and the aspects used.
    """
    frames = read_frames(job['capture'])
    if len(frames) != 3 * N:
        raise RuntimeError(f"{job['capture']}: {len(frames)} frames, expected {3 * N}")
    steps = job['steps']
    aspect = job.get('aspect') or fit_aspects(frames, steps)
    views = step_views(steps, aspect)
    g, adur, v0, v1 = gaps(job['audio'], job.get('texts'))
    starts = [LEAD + max(s + 0.1, e - 0.85) for s, e in g]   # zoom k starts here, lands as speech k begins
    total = LEAD + adur + TAIL
    title = job['title']
    bars = [bar(job['chapter'].upper(), title)] + [bar(f'0{k+1}  /  03     {title.upper()}', steps[k]['caption']) for k in range(3)]

    def picture(t):
        k = sum(1 for s in starts if t >= s)          # 0 = intro, 1..3 = step
        if k == 0:
            return frames[0][:V]
        j = k - 1; st, en = views[j]; s0 = starts[j]
        u = (t - s0) / MOVE
        if u >= 1 or (abs(st[2] - en[2]) < 1e-6 and abs(st[0] - en[0]) < 1e-6 and abs(st[1] - en[1]) < 1e-6):
            img = frames[j * N + EASE - 1][:V]
        else:
            view = zoom_view(st, en, ease(u))
            layers = [(frames[j * N + i][:V], old_frame_view(st, en, i)) for i in range(EASE)]
            img = compose(layers, view, aspect[steps[j]['shot']])
        # a new screenshot cuts in on the old film; dissolve from the previous one instead
        if j > 0 and steps[j]['shot'] != steps[j - 1]['shot'] and t - s0 < FADE:
            prev = frames[(j - 1) * N + EASE - 1][:V]
            a = ease((t - s0) / FADE)
            img = cv2.addWeighted(prev, 1 - a, img, a, 0)
        return img

    def strip(t):
        k = sum(1 for s in starts if t >= s)
        img = bars[k]
        if k > 0 and t - starts[k - 1] < FADE:
            a = ease((t - starts[k - 1]) / FADE)
            img = cv2.addWeighted(bars[k - 1], 1 - a, img, a, 0)
        img = img.copy()
        img[0:4, :int(round(W * min(t / total, 1)))] = TEAL[::-1]
        return img

    out = Path(job['out']); out.parent.mkdir(parents=True, exist_ok=True)
    cmd = ['ffmpeg', '-y', '-loglevel', 'error',
           '-f', 'rawvideo', '-pix_fmt', 'bgr24', '-s', f'{W}x{H}', '-r', str(FPS), '-i', 'pipe:0',
           '-i', str(job['audio']),
           '-filter_complex', f'[1:a]aformat=channel_layouts=mono,adelay={int(LEAD*1000)}:all=1,loudnorm=I=-16:TP=-1.5:LRA=11,apad[a]',
           '-map', '0:v', '-map', '[a]', '-shortest'] + VIDEO + [
           '-c:a', 'aac', '-b:a', '64k', '-ar', '44100', '-movflags', '+faststart', str(out)]
    p = subprocess.Popen(cmd, stdin=subprocess.PIPE)
    frame = np.empty((H, W, 3), np.uint8)
    for i in range(int(math.ceil(total * FPS))):
        t = i / FPS
        frame[:V] = picture(t); frame[V:] = strip(t)
        p.stdin.write(frame.tobytes())
    p.stdin.close(); p.wait()
    if p.returncode: raise RuntimeError(f'ffmpeg failed for {out}')
    bounds = [v0] + [x for p in g for x in p] + [v1]          # speech runs between pauses
    segments = [[round(LEAD + bounds[2 * i], 2), round(LEAD + bounds[2 * i + 1], 2)] for i in range(4)]
    return {'clip': job['clip'], 'duration': round(total, 2), 'steps': [round(s, 2) for s in starts], 'segments': segments,
            'aspect': {k: round(float(v), 4) for k, v in aspect.items()}}
