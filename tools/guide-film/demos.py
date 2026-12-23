"""Chain a chapter's clips into one narrated demo.

Needs the chapter's clips in docs/guide/clips with their entries in clips.json, and a narration
file sources/narration/demos/<chapter>-<key>.mp3 for each spoken line of tour.json, where key is
open, close or the clip the line leads into. Between two clips the last picture of one dissolves
into the dimmed first picture of the next, under a card naming the topic, while the link is spoken.

Writes docs/guide/walkthroughs/<chapter>.mp4 (with MP4 chapter marks), walkthroughs.json (length,
topic start times and captions) and the demo line at the top of each chapter page.

A demo is as large as its largest clip. Recorded clips (recorded.py) are twice render.py's size, so in a
chapter that mixes them, the smaller clips are scaled up for its demo, and every card is drawn at that size.
A recorded clip's sound is taken from the clip itself, as its narration is one file per beat.
"""
import json, math, re, subprocess
from concurrent.futures import ProcessPoolExecutor, ThreadPoolExecutor
from pathlib import Path
import numpy as np, cv2
from PIL import Image, ImageDraw
import geom
from render import font, bar as bar1, ease, TEAL, LOGO, TEXT, BG, LEAD, FPS, VIDEO
from recorded import bar as bar2
from captions import display, pieces

DEMO = re.compile(r'(?m)^\[Watch the full demo\]\(walkthroughs/([a-z-]+)\.mp4\) · .*$')


# A demo repeats clips that are published by themselves too, so it is compressed more than they are:
# GitHub Pages publishes at most 1 GB, which tools/Build-GuideSite.ps1 checks. At twice render.py's size
# the text is large enough to stay sharp when compressed further. S is the demo's size over render.py's.
def demo_video(S):
    return ['-c:v', 'libx264', '-preset', 'medium', '-crf', '28' if S == 2 else '24', '-tune', 'animation',
            '-g', str(FPS * 10), '-pix_fmt', 'yuv420p']


def probe(path):
    out = subprocess.run(['ffmpeg', '-hide_banner', '-i', str(path), '-af', 'silencedetect=noise=-40dB:d=0.12', '-f', 'null', '-'],
                         capture_output=True, text=True).stderr
    h, m, s = re.search(r'Duration: (\d+):(\d+):([\d.]+)', out).groups()
    dur = int(h) * 3600 + int(m) * 60 + float(s)
    starts = [float(x) for x in re.findall(r'silence_start: (-?[\d.]+)', out)]
    ends = [float(x) for x in re.findall(r'silence_end: ([\d.]+)', out)]
    v0 = next((e for s, e in zip(starts, ends) if s <= 0.05), 0.0)
    v1 = next((s for s in starts if s > dur - 1.0 and s > v0), dur)
    gain = re.search(r'"input_i" : "(-?[\d.]+|-inf)"', subprocess.run(
        ['ffmpeg', '-hide_banner', '-i', str(path), '-af', 'loudnorm=print_format=json', '-f', 'null', '-'],
        capture_output=True, text=True).stderr).group(1)
    return dur, v0, v1, -16 - float(gain)


def size_of(path):
    out = subprocess.run(['ffprobe', '-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=width,height',
                          '-of', 'csv=p=0', str(path)], capture_output=True, text=True, check=True).stdout
    w, h = out.strip().split(',')
    return int(w), int(h)


def frames(path, size, last=False):
    W, H = size
    cmd = ['ffmpeg', '-v', 'error'] + (['-sseof', '-0.5'] if last else []) + ['-i', str(path)]
    cmd += ([] if last else ['-frames:v', '1']) + ['-f', 'rawvideo', '-pix_fmt', 'bgr24', '-']
    raw = subprocess.run(cmd, capture_output=True, check=True).stdout
    n = len(raw) // (W * H * 3)
    return np.frombuffer(raw, np.uint8)[(n - 1) * W * H * 3:].reshape(H, W, 3).copy()


def upscale(src, out, size):
    """A clip re-encoded at a larger size, without sound, so a demo can join it to larger clips unchanged."""
    subprocess.run(['ffmpeg', '-y', '-loglevel', 'error', '-i', str(src), '-an', '-vf', f'scale={size[0]}:{size[1]}:flags=lanczos',
                    '-r', str(FPS)] + VIDEO + [str(out)], check=True)
    return out


def nframes(path):
    out = subprocess.run(['ffprobe', '-v', 'error', '-select_streams', 'v:0', '-count_packets',
                          '-show_entries', 'stream=nb_read_packets', '-of', 'csv=p=0', str(path)], capture_output=True, text=True)
    return int(out.stdout.strip())


def nal_params(path):
    """The SPS and PPS of a file's H.264 stream."""
    raw = subprocess.run(['ffmpeg', '-v', 'error', '-i', str(path), '-map', '0:v', '-c', 'copy', '-bsf:v', 'h264_mp4toannexb',
                          '-frames:v', '1', '-f', 'h264', '-'], capture_output=True, check=True).stdout
    units = [u for u in re.split(rb'\x00\x00\x01', raw) if u]
    return b''.join(u.rstrip(b'\x00') for u in units if u[0] & 0x1f in (7, 8))


def card(picture, kicker, title, sub=None, S=1):
    """Dim the picture and set the topic over it; S is the demo's size over render.py's."""
    W, V = geom.W * S, geom.V * S
    bg = np.full_like(picture, BG[::-1])
    img = Image.fromarray(cv2.cvtColor(cv2.addWeighted(picture, 0.28, bg, 0.72, 0), cv2.COLOR_BGR2RGB))
    d = ImageDraw.Draw(img)
    for size in (52, 46, 40, 34):
        if d.textlength(title, font=font(size * S)) <= W - 160 * S: break
    blocks = [(kicker, font(21 * S), TEAL, 0), (title, font(size * S), TEXT, 14 * S)] + ([(sub, font(22 * S), LOGO, 18 * S)] if sub else [])
    heights = [d.textbbox((0, 0), t, font=f)[3] for t, f, _, _ in blocks]
    y = (V - sum(heights) - sum(b[3] for b in blocks)) // 2
    for (t, f, c, gap), h in zip(blocks, heights):
        y += gap
        d.text(((W - d.textlength(t, font=f)) // 2, y), t, font=f, fill=c)
        y += h
    return cv2.cvtColor(np.asarray(img), cv2.COLOR_RGB2BGR)


def caption_bar(label, line, fallback, S=1):
    probe_img = ImageDraw.Draw(Image.new('RGB', (1, 1)))
    text = line if probe_img.textlength(line, font=font(21 * S)) <= 1190 * S else fallback
    return (bar1 if S == 1 else bar2)(label, text)


def link_segment(job):
    """Render one spoken link to an intermediate file; returns its frame count."""
    before, after, held, audio, pre, post, out = (job[k] for k in ('before', 'after', 'held', 'audio', 'pre', 'post', 'out'))
    W, H = job['size']
    n = int(math.ceil((pre + job['speech'] + post) * FPS))
    black = np.full((H, W, 3), BG[::-1], np.uint8)
    start = before if before is not None else black
    end = after if after is not None else black
    cmd = ['ffmpeg', '-y', '-loglevel', 'error', '-f', 'rawvideo', '-pix_fmt', 'bgr24', '-s', f'{W}x{H}', '-r', str(FPS), '-i', 'pipe:0',
           '-an'] + VIDEO + [str(out)]
    p = subprocess.Popen(cmd, stdin=subprocess.PIPE)
    fade_in, fade_out = min(0.5, pre + 0.2), min(0.55, post)
    for i in range(n):
        t = i / FPS
        img = held
        if t < fade_in:
            img = cv2.addWeighted(start, 1 - ease(t / fade_in), held, ease(t / fade_in), 0)
        elif t > n / FPS - fade_out:
            a = ease((t - (n / FPS - fade_out)) / fade_out)
            img = cv2.addWeighted(held, 1 - a, end, a, 0)
        p.stdin.write(img.tobytes())
    p.stdin.close(); p.wait()
    if p.returncode: raise RuntimeError(f'ffmpeg failed for {out}')
    return n


def build(guide, chapter, plan, narration, work, recorded=frozenset()):
    """Build one chapter's demo; narration holds the clips' MP3s and demos/ the links', work takes intermediate files.
    recorded names the clips that carry their own sound."""
    guide, narration, work = Path(guide), Path(narration), Path(work)
    clip_dir = guide / 'clips'
    page = (guide / f'{chapter}.md').read_text('utf-8')
    name = re.search(r'(?m)^# (.+)$', page).group(1)
    topics = re.findall(r'(?m)^## (.+)\n\n\[Watch the clip\]\(clips/([a-z-]+)\.mp4\)', page)
    clips = json.loads((guide / 'clips' / 'clips.json').read_text('utf-8'))
    ids = [c for _, c in topics]
    assert list(plan['links']) == ids[1:], chapter
    work.mkdir(parents=True, exist_ok=True)

    sizes = {c: size_of(clip_dir / f'{c}.mp4') for c in ids}
    size = max(sizes.values())
    S = size[0] // geom.W
    if S not in (1, 2) or size != (geom.W * S, geom.H * S): raise RuntimeError(f'{chapter}: a clip is {size[0]}x{size[1]}')
    W, V = size[0], geom.V * S
    small = [c for c in ids if sizes[c] != size]
    with ThreadPoolExecutor(4) as ex:
        scaled = dict(zip(small, ex.map(lambda c: upscale(clip_dir / f'{c}.mp4', work / f'{chapter}-{c}-{W}.mp4', size), small)))
    source = {c: scaled.get(c, clip_dir / f'{c}.mp4') for c in ids}

    def spoken(key):
        path = narration / 'demos' / f'{chapter}-{key}.mp3'
        dur, v0, v1, gain = probe(path)
        return {'audio': path, 'speech': dur, 'voice': (v0, v1), 'gain': gain}

    label = f'{name.upper()}   ·   FULL DEMO'
    first = {c: frames(source[c], size) for c in ids}
    last = {c: frames(source[c], size, last=True) for c in ids}
    segs, links = [], []
    lines = [('open', plan['open'])] + list(plan['links'].items()) + [('close', plan['close'])]
    for key, line in lines:
        job = spoken(key)
        job['line'] = line
        if key == 'open':
            nxt = ids[0]
            job.update(before=None, after=first[nxt], pre=0.8, post=0.6, kicker=f'FULL DEMO   ·   {len(ids)} TOPICS', title=display(name), sub=None)
        elif key == 'close':
            prev = ids[-1]
            job.update(before=last[prev], after=None, pre=0.4, post=1.4, kicker='END OF THE DEMO', title=display(name),
                       sub='Each topic has its own page in the guide')
        else:
            k = ids.index(key)
            job.update(before=last[ids[k - 1]], after=first[key], pre=0.4, post=0.6,
                       kicker=f'TOPIC {k + 1} OF {len(ids)}', title=topics[k][0], sub=None)
        base = job['after'] if job['after'] is not None else job['before']
        held = base.copy()
        held[:V] = card(base[:V], job['kicker'], job['title'], job['sub'], S)
        held[V:] = caption_bar(label, display(line), job['title'], S)
        job['held'], job['size'] = held, size
        job['out'] = work / f'{chapter}-{key}.mp4'
        links.append(job)
    # The opening card shows the length, which is only known once every link is timed.
    total = sum(nframes(source[c]) for c in ids) / FPS
    total += sum(math.ceil((j['pre'] + j['speech'] + j['post']) * FPS) for j in links) / FPS
    minutes = max(1, round(total / 60))
    links[0]['sub'] = f'About {minutes} minutes'
    links[0]['held'][:V] = card(links[0]['after'][:V], links[0]['kicker'], links[0]['title'], links[0]['sub'], S)

    for job in links:
        job['frames'] = link_segment(job)
    order = [links[0]]
    for k, c in enumerate(ids):
        if k: order.append(links[k])
        order.append({'clip': c, 'out': source[c], 'frames': nframes(source[c])})
    order.append(links[-1])

    t, cues, starts = 0.0, [], {}
    for seg in order:
        d = seg['frames'] / FPS
        if 'clip' in seg:
            starts.setdefault(seg['clip'], t)
            for q in clips[seg['clip']]['cues']:
                cues.append({'start': round(t + q['start'], 2), 'end': round(t + q['end'], 2), 'text': q['text']})
        else:
            if seg is not links[0] and seg is not links[-1]:
                starts[ids[links.index(seg)]] = t
            a, b = seg['voice']
            parts = pieces(display(seg['line']))
            span0, span1 = t + seg['pre'] + a, t + seg['pre'] + b
            size = sum(len(p) for p in parts); u = span0
            for p in parts:
                e = u + (span1 - span0) * len(p) / size
                cues.append({'start': round(u, 2), 'end': round(e, 2), 'text': p}); u = e
        seg['at'] = t
        t += d
    starts[ids[0]] = 0.0

    meta = work / f'{chapter}.ffmeta'
    marks = [(starts[c], topics[k][0]) for k, c in enumerate(ids)]
    body = ';FFMETADATA1\n' + f'title={name}: full demo\n'
    for k, (s, title) in enumerate(marks):
        e = marks[k + 1][0] if k + 1 < len(marks) else t
        body += f'[CHAPTER]\nTIMEBASE=1/1000\nSTART={int(s * 1000)}\nEND={int(e * 1000)}\ntitle={title}\n'
    meta.write_text(body, 'utf-8')

    out = guide / 'walkthroughs' / f'{chapter}.mp4'
    out.parent.mkdir(exist_ok=True)
    params = {nal_params(seg['out']) for seg in order}
    if len(params) != 1: raise RuntimeError(f'{chapter}: the segments were encoded with different settings')
    listing = work / f'{chapter}.concat'
    listing.write_text(''.join(f"file '{Path(seg['out']).as_posix()}'\nduration {seg['frames'] / FPS:.6f}\n" for seg in order), 'utf-8')
    # Audio from the narration files themselves: a clip's narration gets render.py's filter again.
    cmd, graph = ['ffmpeg', '-y', '-loglevel', 'error'], []
    for i, seg in enumerate(order):
        d = seg['frames'] / FPS
        if 'clip' in seg and seg['clip'] in recorded:
            cmd += ['-i', str(clip_dir / f"{seg['clip']}.mp4")]
            graph.append(f'[{i}:a]aresample=44100,aformat=sample_rates=44100:channel_layouts=mono,apad,atrim=0:{d:.6f},asetpts=PTS-STARTPTS[a{i}]')
        elif 'clip' in seg:
            cmd += ['-i', str(narration / f"{seg['clip']}.mp3")]
            graph.append(f'[{i}:a]aformat=channel_layouts=mono,adelay={int(LEAD * 1000)}:all=1,loudnorm=I=-16:TP=-1.5:LRA=11,'
                         f'aresample=44100,apad,atrim=0:{d:.6f},asetpts=PTS-STARTPTS[a{i}]')
        else:
            cmd += ['-i', str(seg['audio'])]
            graph.append(f'[{i}:a]aformat=sample_rates=44100:channel_layouts=mono,volume={seg["gain"]:.2f}dB,alimiter=limit=0.84:level=false,'
                         f'adelay={int(seg["pre"] * 1000)}:all=1,apad,atrim=0:{d:.6f},asetpts=PTS-STARTPTS[a{i}]')
    graph.append(''.join(f'[a{i}]' for i in range(len(order))) + f'concat=n={len(order)}:v=0:a=1[a]')
    script = work / f'{chapter}.filter'
    script.write_text(';\n'.join(graph), 'utf-8')
    sound = work / f'{chapter}.m4a'
    subprocess.run(cmd + ['-/filter_complex', str(script), '-map', '[a]', '-c:a', 'aac', '-b:a', '64k', '-ar', '44100', str(sound)], check=True)
    subprocess.run(['ffmpeg', '-y', '-loglevel', 'error', '-f', 'concat', '-safe', '0', '-i', str(listing), '-i', str(sound), '-i', str(meta),
                    '-map', '0:v', '-map', '1:a', '-map_metadata', '2', '-map_chapters', '2'] + demo_video(S) +
                   ['-fps_mode', 'passthrough', '-c:a', 'copy', '-movflags', '+faststart', str(out)], check=True)
    # The video has to decode cleanly from end to end, with every frame in place.
    check = subprocess.run(['ffmpeg', '-v', 'error', '-i', str(out), '-map', '0:v', '-f', 'null', '-'], capture_output=True, text=True)
    if check.stderr.strip(): raise RuntimeError(f'{chapter}: {check.stderr.strip()[:300]}')
    frames_out = nframes(out)
    if frames_out != sum(seg['frames'] for seg in order): raise RuntimeError(f'{chapter}: {frames_out} frames, expected {sum(seg["frames"] for seg in order)}')
    return chapter, {'seconds': round(t, 2), 'title': name,
                     'topics': [{'id': c, 'title': topics[k][0], 'start': round(starts[c], 2)} for k, c in enumerate(ids)],
                     'cues': cues}


def main(guide, tour, chapters, narration, work, recorded=frozenset()):
    """Build the demos of the chapters named (all when empty), then update walkthroughs.json and the chapter pages."""
    guide = Path(guide)
    plans = [p for p in tour if not chapters or p['chapter'] in chapters]
    index = guide / 'walkthroughs' / 'walkthroughs.json'
    data = json.loads(index.read_text('utf-8')) if index.exists() else {}
    n = len(plans)
    with ProcessPoolExecutor(max_workers=n) as ex:
        for chapter, info in ex.map(build, [guide] * n, [p['chapter'] for p in plans], plans, [narration] * n, [work] * n, [frozenset(recorded)] * n):
            data[chapter] = info
            print(f'{chapter}: {info["seconds"] / 60:.1f} min, {len(info["topics"])} topics, {len(info["cues"])} cues', flush=True)
    index.parent.mkdir(exist_ok=True)
    order = [p['chapter'] for p in tour]
    data = {k: data[k] for k in order if k in data}
    index.write_text(json.dumps(data, indent=1, ensure_ascii=False) + '\n', 'utf-8')
    for chapter, info in data.items():
        md = guide / f'{chapter}.md'
        raw = md.read_bytes().decode('utf-8')
        line = (f'[Watch the full demo](walkthroughs/{chapter}.mp4) · {max(1, round(info["seconds"] / 60))} minutes · '
                f'All {len(info["topics"])} topics in one narrated video')
        if DEMO.search(raw):
            new = DEMO.sub(line, raw, count=1)
        else:
            new = re.sub(r'(?m)^(\[All chapters\]\(README\.md\).*)$', lambda m: m.group(1) + '\n\n' + line, raw, count=1)
        if new != raw: md.write_bytes(new.encode('utf-8'))
