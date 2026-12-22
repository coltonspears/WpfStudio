"""Render one narrated 60 fps user-guide clip from a recording of the WpfStudio window.

render.py rebuilds the older clips from 8 fps captures. A recording is the window itself: its
folder holds PNG frames (0001.png, ...) of the window drawn at `scale` times its size, and
timeline.json, which says what each frame shows:

    {"scene": "...", "width": 1600, "height": 880, "scale": 2,
     "beats": [{"caption": "...", "say": "..."}, ...],
     "steps": [{"frame": "0004.png", "kind": "type", "weight": 0.24, "beat": 1, "click": false,
                "pointer": [x, y] or null, "focus": [x, y, w, h] or null}, ...]}

Positions are window units from its top left. A beat is one caption and one spoken passage (one
audio file) over its steps, in order. Step kinds: hold, move (the pointer travels), press (it
presses), click (the result of a press), type (a few characters typed), scroll (one small step of
a smooth scroll) and wait (the app works).

Clips are twice render.py's size: 2560 x 1640, a 2560 x 1408 picture over a 232 px caption bar.

Timing: beat b starts at T_b and its speech at T_b + 0.35 s. Each step has a natural length
(type 0.11 s, scroll 1/30, press 0.3, move 0.65, click 0.5, wait 0.3, hold 0.6 x weight); a beat lasts the
longer of its steps' total and 0.35 + speech + 0.45 s, the extra going to its hold and click steps
by weight, or to its last step if it has neither. The clip ends 1 s after the last beat.

Picture: the camera shows each step's focus, grown to the picture's shape and never zoomed past
2.2x, or the whole window, and moves between them over 0.9 s. An arrow pointer glides to each new
position, and a teal ring marks each press. Pictures cut from frame to frame; at a new beat the
caption bar dissolves, as in render.py.

    python tools/guide-film/recorded.py REC --audio a.mp3 b.mp3 c.mp3 --out clip.mp4 --title T --chapter C
"""
import json, math, os, re, subprocess, threading
from bisect import bisect_right
from collections import OrderedDict
from concurrent.futures import Future, ThreadPoolExecutor
from pathlib import Path
import numpy as np, cv2
from PIL import Image, ImageDraw
import geom
from render import font, ease, zoom_view, FPS, VIDEO, FADE, TEAL, LOGO, TEXT, BG

S = 2                                            # twice render.py's clips in every dimension
W, H, V = geom.W * S, geom.H * S, geom.V * S     # 2560 x 1640, the picture 2560 x 1408
UW, UV = W // math.gcd(W, V), V // math.gcd(W, V)  # 20 x 11: a crop this shape scales exactly to the picture
BACKDROP, TEAL_BGR = BG[::-1], TEAL[::-1]

SPEECH_IN, SPEECH_OUT, TAIL = 0.35, 0.45, 1.0
NATURAL = {'type': 0.11, 'scroll': 1 / 30, 'press': 0.3, 'move': 0.65, 'click': 0.5, 'wait': 0.3, 'hold': 0.0}
HOLD = 0.6                                       # a hold's natural length per unit of weight
STRETCH = ('hold', 'click')                      # the steps that take a beat's spare time
CAMERA, MAX_ZOOM = 0.9, 2.2
GLIDE, APPEAR, RING = 0.55, 0.2, 0.45
CURSOR = 40                                      # the pointer's height in output pixels


def bar(label, caption):
    """render.py's caption strip at twice the size: a label, the WpfStudio mark and one line of text."""
    img = Image.new('RGB', (W, H - V), BG)
    d = ImageDraw.Draw(img)
    d.text((38 * S, 18 * S), label, font=font(17 * S), fill=TEAL)
    lw = d.textlength('WpfStudio', font=font(18 * S))
    d.text((W - 40 * S - lw, 17 * S), 'WpfStudio', font=font(18 * S), fill=LOGO)
    for size in (27, 25, 23, 21):
        if d.textlength(caption, font=font(size * S)) <= 1190 * S: break
    d.text((38 * S, (50 + (27 - size) // 2) * S), caption, font=font(size * S), fill=TEXT)
    return cv2.cvtColor(np.asarray(img), cv2.COLOR_RGB2BGR)


def speech(path):
    """An audio file's length and where its speech ends, before any trailing silence."""
    err = subprocess.run(['ffmpeg', '-hide_banner', '-nostdin', '-i', str(path), '-af', 'silencedetect=noise=-40dB:d=0.1',
                          '-f', 'null', '-'], capture_output=True, text=True).stderr
    times = re.findall(r'time=(\d+):(\d+):([\d.]+)', err)
    if not times:
        raise RuntimeError(f'{path}: could not decode it\n{err[-400:]}')
    h, m, s = times[-1]
    dur = int(h) * 3600 + int(m) * 60 + float(s)
    starts = [float(x) for x in re.findall(r'silence_start: (-?[\d.]+)', err)]
    ends = [float(x) for x in re.findall(r'silence_end: ([\d.]+)', err)]
    end = dur
    if starts and (len(ends) < len(starts) or ends[-1] >= dur - 0.05):
        end = max(starts[-1], 0.0)
    return dur, end


def natural(step):
    kind = step['kind']
    if kind not in NATURAL:
        raise ValueError(f"unknown step kind {kind!r} at {step['frame']}")
    return HOLD * step.get('weight', 1) if kind == 'hold' else NATURAL[kind]


def schedule(steps, voiced):
    """Give each step its start 't0' and length 'dur'. Returns when each beat starts and the clip's length."""
    groups, last = [[] for _ in voiced], 0
    for s in steps:
        b = s['beat']
        if not last <= b < len(voiced):
            raise ValueError(f"{s['frame']}: beat {b} is out of order or has no audio")
        groups[b].append(s); last = b
    starts, t = [], 0.0
    for b, group in enumerate(groups):
        starts.append(t)
        nat = [natural(s) for s in group]
        length = max(sum(nat), SPEECH_IN + voiced[b] + SPEECH_OUT)
        take = [max(s.get('weight', 1), 0) if s['kind'] in STRETCH else 0 for s in group]
        if group and sum(take) <= 0:
            stretchy = [s['kind'] in STRETCH for s in group]
            take = [1 if x else 0 for x in stretchy] if any(stretchy) else [0] * (len(group) - 1) + [1]
        u = t
        for s, d, w in zip(group, nat, take):
            s['t0'], s['dur'] = u, d + (length - sum(nat)) * w / sum(take)
            u += s['dur']
        t += length
    return starts, t + TAIL


def rest_view(focus, sw, sh, scale):
    """Where the camera settles for a step: (centre x, centre y, width) in source pixels.

    The focus grown to the picture's shape around its centre, never narrower than the window over
    MAX_ZOOM, kept inside the window; or the whole window. It lands on whole source pixels in
    UW x UV units, so a still picture is an exact crop and a move ends where the crop begins.
    """
    full = max(sw, sh * UW / UV)
    if focus:
        x, y, fw, fh = (v * scale for v in focus)
        cx, cy, w = x + fw / 2, y + fh / 2, max(fw, fh * UW / UV)
    else:
        cx, cy, w = sw / 2, sh / 2, full
    k = min(max(round(w / UW), math.ceil(sw / MAX_ZOOM / UW - 1e-9)), math.ceil(full / UW - 1e-9))
    cw, ch = k * UW, k * UV
    x0 = (sw - cw) / 2 if cw >= sw else min(max(round(cx - cw / 2), 0), sw - cw)
    y0 = (sh - ch) / 2 if ch >= sh else min(max(round(cy - ch / 2), 0), sh - ch)
    return (x0 + cw / 2, y0 + ch / 2, float(cw))


def affine(view):
    """2x3 matrix from source pixels to picture pixels for a view, with cv2.resize's pixel-centre convention."""
    cx, cy, w = view
    k = W / w
    return np.float32([[k, 0, k * (0.5 - cx + w / 2) - 0.5], [0, k, k * (0.5 - cy + w * V / W / 2) - 0.5]])


def to_picture(view, p):
    """A point in source pixels (continuous) to the picture's continuous coordinates."""
    cx, cy, w = view
    k = W / w
    return (p[0] - cx + w / 2) * k, (p[1] - cy + w * V / W / 2) * k


def warp(src, view, flags=cv2.INTER_LINEAR):
    return cv2.warpAffine(src, affine(view), (W, V), flags=flags, borderMode=cv2.BORDER_CONSTANT, borderValue=BACKDROP)


def still(src, view):
    """A resting view: the exact crop, scaled with INTER_AREA down or INTER_CUBIC up."""
    cx, cy, w = view
    cw = int(round(w)); ch = cw * UV // UW
    x0, y0 = cx - cw / 2, cy - ch / 2
    if x0 == int(x0) and y0 == int(y0) and x0 >= 0 and y0 >= 0 and x0 + cw <= src.shape[1] and y0 + ch <= src.shape[0]:
        crop = src[int(y0):int(y0) + ch, int(x0):int(x0) + cw]
        if cw == W: return crop
        return cv2.resize(crop, (W, V), interpolation=cv2.INTER_AREA if cw > W else cv2.INTER_CUBIC)
    return warp(src, view, cv2.INTER_CUBIC)     # a window not the picture's shape: the backdrop shows


class Frames:
    """The recording's decoded frames (17 MB each at 3200 x 1760), only the last few kept."""

    def __init__(self, folder, keep=8):
        self.folder, self.keep, self.lock, self.cache = Path(folder), keep, threading.Lock(), OrderedDict()

    def __call__(self, name):
        with self.lock:
            slot = self.cache.get(name); load = slot is None
            if load:
                slot = self.cache[name] = Future()
                while len(self.cache) > self.keep: self.cache.popitem(last=False)
            else:
                self.cache.move_to_end(name)
        if load:
            try:
                img = cv2.imread(str(self.folder / name), cv2.IMREAD_COLOR)
                if img is None: raise RuntimeError(f'cannot read {self.folder / name}')
                slot.set_result(img)
            except Exception as e:
                slot.set_exception(e)
        return slot.result()


def cursor_sprite(height=CURSOR):
    """The arrow pointer: premultiplied BGR and alpha (float32), and where its tip is in the sprite."""
    ss, ow, m = 4, 2.0, 12                           # supersampling, outline width and margin in output px
    pts = [(0, 0), (0, 16), (3.8, 12.4), (6.4, 18), (8.8, 17), (6.4, 11.6), (11.4, 11.6)]
    unit = (height - 2 * ow) / 18
    size = (int(11.4 * unit + 2 * m), int(18 * unit + 2 * m))
    poly = [((m + x * unit) * ss, (m + y * unit) * ss) for x, y in pts]
    shape, fill = Image.new('L', (size[0] * ss, size[1] * ss), 0), Image.new('L', (size[0] * ss, size[1] * ss), 0)
    d = ImageDraw.Draw(shape)
    d.polygon(poly, fill=255); d.line(poly + [poly[0]], fill=255, width=int(2 * ow * ss), joint='curve')
    ImageDraw.Draw(fill).polygon(poly, fill=255)
    a = cv2.resize(np.asarray(shape, np.float32) / 255, size, interpolation=cv2.INTER_AREA)
    f = cv2.resize(np.asarray(fill, np.float32) / 255, size, interpolation=cv2.INTER_AREA)
    colour = f[..., None] * np.float32([255, 255, 255]) + (a - f)[..., None] * np.float32([34, 30, 28])
    shadow = cv2.GaussianBlur(cv2.warpAffine(a, np.float32([[1, 0, 2], [0, 1, 3]]), size), (0, 0), 2.5) * 0.45
    alpha = a + shadow * (1 - a)
    return np.dstack([colour, alpha]).astype(np.float32), (m, m)


def blend(img, patch, x, y):
    """Composite a premultiplied BGRA float patch onto img with its top left at whole pixel (x, y), clipped."""
    h, w = patch.shape[:2]
    x0, y0, x1, y1 = max(x, 0), max(y, 0), min(x + w, img.shape[1]), min(y + h, img.shape[0])
    if x0 >= x1 or y0 >= y1: return
    p = patch[y0 - y:y1 - y, x0 - x:x1 - x]
    roi = img[y0:y1, x0:x1]
    roi[:] = np.clip(roi * (1 - p[..., 3:]) + p[..., :3] + 0.5, 0, 255).astype(np.uint8)


def draw_cursor(img, sprite, tip, X, Y, fade):
    """The pointer with its tip at continuous picture coordinates (X, Y), placed to the subpixel."""
    ox, oy = X - tip[0], Y - tip[1]
    ix, iy = math.floor(ox), math.floor(oy)
    h, w = sprite.shape[:2]
    shifted = cv2.warpAffine(sprite, np.float32([[1, 0, ox - ix], [0, 1, oy - iy]]), (w + 1, h + 1), flags=cv2.INTER_LINEAR)
    if fade < 1: shifted *= fade
    blend(img, shifted, ix, iy)


def draw_ring(img, X, Y, u):
    """A press: a teal ring around (X, Y) that grows and fades as u goes from 0 to 1."""
    grow = 1 - (1 - u) ** 3
    r, th, a = S * (6 + 18 * grow), max(1, round(S * (2.6 - 1.1 * u))), 0.9 * (1 - u) ** 1.5
    R = int(r + th + 4)
    x, y = int(math.floor(X)) - R, int(math.floor(Y)) - R
    mask = np.zeros((2 * R + 2, 2 * R + 2), np.uint8)
    centre = (int(round((X - 0.5 - x) * 16)), int(round((Y - 0.5 - y) * 16)))
    disc = mask.copy()
    cv2.circle(disc, centre, int(round(r * 16)), 255, -1, cv2.LINE_AA, shift=4)
    cv2.circle(mask, centre, int(round(r * 16)), 255, th, cv2.LINE_AA, shift=4)
    alpha = (np.maximum(mask, disc * 0.22) / 255 * a).astype(np.float32)[..., None]
    blend(img, np.dstack([alpha * np.float32(TEAL_BGR), alpha]), x, y)


def render_recorded(job):
    """job: recording (folder), audio (one narration file per beat), out (mp4), title, chapter; optionally
    threads (frame-drawing threads, default up to 12).

    Returns the clip's length, the start of each beat after the intro, and each beat's speech segment.
    """
    rec = Path(job['recording'])
    tl = json.loads((rec / 'timeline.json').read_text('utf-8'))
    beats, steps = tl['beats'], [dict(s) for s in tl['steps']]
    n, scale = len(beats), tl.get('scale', 1)
    sw, sh = tl['width'] * scale, tl['height'] * scale
    audio = [Path(a) for a in job['audio']]
    if len(audio) != n:
        raise ValueError(f'{rec}: {n} beats but {len(audio)} audio files')
    if not steps:
        raise ValueError(f'{rec}: the timeline has no steps')
    voiced = [speech(a)[1] for a in audio]
    beat_t, total = schedule(steps, voiced)
    step_t = [s['t0'] for s in steps]
    nframes = int(math.ceil(total * FPS - 1e-9))

    # The camera: a move whenever a step's resting view differs from the one before.
    moves = []
    def camera(t):
        t0, a, b = moves[max(bisect_right([m[0] for m in moves], t) - 1, 0)]
        u = (t - t0) / CAMERA
        return (b, False) if u >= 1 or a == b else (zoom_view(a, b, ease(u)), True)
    for s in steps:
        v = rest_view(s.get('focus'), sw, sh, scale)
        if not moves: moves.append((0.0, v, v))
        elif v != moves[-1][2]: moves.append((s['t0'], camera(s['t0'])[0], v))

    # The pointer: hidden until a step has one, then gliding to each new position. It glides over the
    # step's first GLIDE seconds, or until the pointer next moves if that is sooner, so a run of type
    # steps sharing a new position still gets a whole glide.
    legs, rings = [], []
    def pointer(t):
        t0, t1, a, b = legs[max(bisect_right([g[0] for g in legs], t) - 1, 0)]
        if t >= t1: return b
        e = ease((t - t0) / (t1 - t0))
        return a[0] + (b[0] - a[0]) * e, a[1] + (b[1] - a[1]) * e
    for i, s in enumerate(steps):
        p = tuple(v * scale for v in s['pointer']) if s.get('pointer') else None
        if p and not legs:
            legs.append((s['t0'], s['t0'], p, p))
        elif p and p != legs[-1][3]:
            later = (x['t0'] for x in steps[i + 1:] if x.get('pointer') and tuple(v * scale for v in x['pointer']) != p)
            glide = max(min(GLIDE, next(later, total) - s['t0']), 1 / FPS)
            legs.append((s['t0'], s['t0'] + glide, pointer(s['t0']), p))
        if (s['kind'] == 'press' or s.get('click')) and legs:
            rings.append((max(s['t0'], legs[-1][1]), legs[-1][3]))
    appear = legs[0][0] if legs else None

    title = job['title']
    bars = [bar(job['chapter'].upper(), beats[0]['caption'])] + \
           [bar(f'{k:02d}  /  {n - 1:02d}     {title.upper()}', beats[k]['caption']) for k in range(1, n)]
    sprite, tip = cursor_sprite()

    # Frames that show the same still picture share one drawing; a moving camera draws every frame.
    runs, frame_run = [], []
    for i in range(nframes):
        t = i / FPS
        name = steps[max(bisect_right(step_t, t) - 1, 0)]['frame']
        view, moving = camera(t)
        key = ('move', name, view, i) if moving else ('still', name, view)
        if not runs or runs[-1] != key: runs.append(key)
        frame_run.append(len(runs) - 1)

    frames = Frames(rec)
    def picture(key):
        src = frames(key[1])
        if src.shape[0] != sh or src.shape[1] != sw:
            raise RuntimeError(f'{rec / key[1]} is {src.shape[1]}x{src.shape[0]}, the timeline says {sw}x{sh}')
        return warp(src, key[2]) if key[0] == 'move' else still(src, key[2])

    out = Path(job['out']); out.parent.mkdir(parents=True, exist_ok=True)
    mix = ';'.join(f'[{k + 1}:a]aformat=sample_rates=44100:channel_layouts=mono,adelay={round((beat_t[k] + SPEECH_IN) * 44100)}S:all=1[a{k}]'
                   for k in range(n))
    mix += ';' + ''.join(f'[a{k}]' for k in range(n)) + f'amix=inputs={n}:normalize=0,loudnorm=I=-16:TP=-1.5:LRA=11,apad[a]'
    cmd = ['ffmpeg', '-y', '-loglevel', 'error', '-f', 'rawvideo', '-pix_fmt', 'bgr24', '-s', f'{W}x{H}', '-r', str(FPS), '-i', 'pipe:0']
    for a in audio: cmd += ['-i', str(a)]
    cmd += ['-filter_complex', mix, '-map', '0:v', '-map', '[a]', '-shortest'] + VIDEO + \
           ['-c:a', 'aac', '-b:a', '64k', '-ar', '44100', '-movflags', '+faststart', str(out)]

    threads = job.get('threads') or min(12, os.cpu_count() or 4)
    proc = subprocess.Popen(cmd, stdin=subprocess.PIPE)
    frame = np.empty((H, W, 3), np.uint8)
    pending, queued = {}, 0
    try:
        with ThreadPoolExecutor(threads) as pool:
            for i in range(nframes):
                t, r = i / FPS, frame_run[i]
                while queued < len(runs) and queued <= r + 2 * threads:
                    pending[queued] = pool.submit(picture, runs[queued]); queued += 1
                for k in [k for k in pending if k < r]: del pending[k]
                frame[:V] = pending[r].result()
                view = camera(t)[0]
                pic = frame[:V]
                for t0, p in rings:
                    if 0 <= t - t0 < RING: draw_ring(pic, *to_picture(view, p), (t - t0) / RING)
                if appear is not None and t >= appear:
                    draw_cursor(pic, sprite, tip, *to_picture(view, pointer(t)), min(1.0, (t - appear + 1 / FPS) / APPEAR))
                k = max(bisect_right(beat_t, t) - 1, 0)
                if k > 0 and t - beat_t[k] < FADE:
                    a = ease((t - beat_t[k]) / FADE)
                    frame[V:] = cv2.addWeighted(bars[k - 1], 1 - a, bars[k], a, 0)
                else:
                    frame[V:] = bars[k]
                frame[V:V + 4 * S, :int(round(W * min(t / total, 1)))] = TEAL_BGR
                proc.stdin.write(frame)
            pending.clear()
        proc.stdin.close()
    except BaseException:
        proc.kill(); proc.wait()
        raise
    if proc.wait():
        raise RuntimeError(f'ffmpeg failed for {out}')
    return {'duration': round(total, 2), 'steps': [round(t, 2) for t in beat_t[1:]],
            'segments': [[round(beat_t[k] + SPEECH_IN, 2), round(beat_t[k] + SPEECH_IN + voiced[k], 2)] for k in range(n)]}


if __name__ == '__main__':
    import argparse, time
    ap = argparse.ArgumentParser(description='Render a narrated clip from a recording folder.')
    ap.add_argument('recording')
    ap.add_argument('--audio', nargs='+', required=True, help='one narration file per beat')
    ap.add_argument('--out', required=True)
    ap.add_argument('--title', required=True)
    ap.add_argument('--chapter', required=True)
    ap.add_argument('--threads', type=int)
    args = ap.parse_args()
    began = time.perf_counter()
    result = render_recorded({'recording': args.recording, 'audio': args.audio, 'out': args.out,
                              'title': args.title, 'chapter': args.chapter, 'threads': args.threads})
    spent = time.perf_counter() - began
    print(json.dumps(result))
    print(f'{spent:.1f} s for {result["duration"]:.1f} s of video ({spent / result["duration"]:.2f} s per second)')
