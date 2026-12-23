"""Render the user guide's narrated clips and full chapter demos.

    python tools/guide-film/build.py                     every clip, then every demo
    python tools/guide-film/build.py --clips http mock   these clips, then their chapters' demos
    python tools/guide-film/build.py --demos api         only these demos, from the clips as they are

Writes docs/guide/clips/<clip>.mp4 and clips.json, docs/guide/walkthroughs/<chapter>.mp4 and
walkthroughs.json, and the lengths shown on the chapter pages, then runs tools/Build-UserGuide.ps1.
"""
import os, sys
os.environ['PYTHONDONTWRITEBYTECODE'] = '1'   # worker processes inherit it
sys.dont_write_bytecode = True

import argparse, json, math, re, shutil, subprocess
from concurrent.futures import ProcessPoolExecutor, ThreadPoolExecutor, as_completed
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
GUIDE = REPO / 'docs' / 'guide'
CAPTURES = HERE / 'sources' / 'captures'
NARRATION = HERE / 'sources' / 'narration'
RECORDINGS = HERE / 'sources' / 'recordings'      # recorded.py's input: the window's frames and timeline.json
RECORDED = NARRATION / 'recorded'                 # their narration: <scene>/beat-00.mp3, one file per beat
WORK = REPO / 'artifacts' / 'guide-film'
CLIP_LINK = re.compile(r'(\[Watch the clip\]\(clips/([a-z-]+)\.mp4\) · )\d+ seconds')


def chapters(tour):
    """Each chapter's title and its clips, in the order its page lists them."""
    out = {}
    for p in tour:
        page = (GUIDE / f"{p['chapter']}.md").read_text('utf-8')
        out[p['chapter']] = (re.search(r'(?m)^# (.+)$', page).group(1), [m.group(2) for m in CLIP_LINK.finditer(page)])
    return out


def recorded_audio(scene):
    return sorted((RECORDED / scene).glob('beat-*.mp3'))


def recorded_beats(scene):
    return json.loads((RECORDINGS / scene / 'timeline.json').read_text('utf-8'))['beats']


def clip_sources(c, p):
    """The files a clip is rendered from: a capture and its narration, or a recording and one narration file per beat."""
    if 'recording' not in p:
        return [CAPTURES / f'{c}.mp4', NARRATION / f'{c}.mp3']
    rec = RECORDINGS / p['recording']
    if not (rec / 'timeline.json').exists():
        raise SystemExit(f'missing {(rec / "timeline.json").relative_to(REPO)}')
    audio, beats = recorded_audio(p['recording']), recorded_beats(p['recording'])
    if len(audio) != len(beats):
        raise SystemExit(f'{c}: {len(beats)} beats in {rec.relative_to(REPO)} but {len(audio)} narration files in {(RECORDED / p["recording"]).relative_to(REPO)}')
    return [rec / 'timeline.json', *sorted(rec.glob('*.png')), *audio]


def check_sources(paths):
    """Fail early on a missing source, or on a Git LFS pointer standing where the file should be."""
    for p in paths:
        if not p.exists():
            raise SystemExit(f'missing {p.relative_to(REPO)}')
        with open(p, 'rb') as f:
            if f.read(40).startswith(b'version https://git-lfs'):
                raise SystemExit(f'{p.relative_to(REPO)} is a Git LFS pointer: run git lfs pull first')


def verify(path, seconds):
    """A rendered clip must decode without errors and hold every frame."""
    err = subprocess.run(['ffmpeg', '-v', 'error', '-i', str(path), '-f', 'null', '-'], capture_output=True, text=True).stderr.strip()
    if err:
        return err[:200]
    n = int(subprocess.run(['ffprobe', '-v', 'error', '-select_streams', 'v:0', '-count_packets', '-show_entries',
                            'stream=nb_read_packets', '-of', 'csv=p=0', str(path)], capture_output=True, text=True).stdout)
    want = math.ceil(seconds * 60 - 1e-9)
    return None if abs(n - want) <= 1 else f'{n} frames, expected {want}'


def render_clips(ids, plan, titles, workers):
    from render import render
    from recorded import render_recorded
    jobs = []
    for c in ids:
        p = plan[c]
        out = str(GUIDE / 'clips' / f'{c}.mp4')
        if 'recording' in p:
            jobs.append((render_recorded, {'clip': c, 'recording': str(RECORDINGS / p['recording']), 'out': out, 'title': p['title'],
                                           'chapter': titles[c], 'audio': [str(a) for a in recorded_audio(p['recording'])], 'threads': 6}))
            continue
        jobs.append((render, {'clip': c, 'capture': str(CAPTURES / f'{c}.mp4'), 'audio': str(NARRATION / f'{c}.mp3'),
                              'out': out, 'title': p['title'], 'chapter': titles[c],
                              'steps': p['steps'], 'aspect': p['aspect'], 'texts': [p['narration']['intro']] + p['narration']['steps']}))
    results, failed = {}, []
    # Each worker holds a clip's frames and float layers: 16 to 20 at once fit in 64 GB, 40 did not.
    with ProcessPoolExecutor(max_workers=min(workers, len(jobs))) as ex:
        running = {ex.submit(fn, j): j['clip'] for fn, j in jobs}
        for f in as_completed(running):
            c = running[f]
            try:
                results[c] = f.result()
                print(f'{c}: {results[c]["duration"]:.1f} s', flush=True)
            except Exception as e:
                failed.append(c); print(f'{c}: FAILED {e}', file=sys.stderr, flush=True)
    with ThreadPoolExecutor(6) as ex:
        for c, err in zip(results, ex.map(lambda c: verify(GUIDE / 'clips' / f'{c}.mp4', results[c]['duration']), results)):
            if err:
                failed.append(c); print(f'{c}: FAILED the check: {err}', file=sys.stderr, flush=True)
    if failed:
        raise SystemExit(f'{len(failed)} clips failed: {" ".join(sorted(failed))}')
    return results


def write_clips_json(results, plan, order):
    """Update clips.json with the clips just rendered, and the length each chapter page shows for them."""
    from captions import cues
    index = GUIDE / 'clips' / 'clips.json'
    clips = json.loads(index.read_text('utf-8')) if index.exists() else {}
    for c, r in results.items():
        p = plan[c]
        texts = [b['say'] for b in recorded_beats(p['recording'])] if 'recording' in p else [p['narration']['intro']] + p['narration']['steps']
        clips[c] = {'seconds': r['duration'], 'steps': r['steps'], 'cues': cues(r['segments'], texts)}
    missing = [c for c in order if c not in clips]
    if missing:
        raise SystemExit(f'clips.json has no entry for {" ".join(missing)}: render them with --clips')
    index.write_text(json.dumps({c: clips[c] for c in order}, indent=1, ensure_ascii=False) + '\n', 'utf-8')
    for md in sorted(GUIDE.glob('*.md')):
        raw = md.read_bytes().decode('utf-8')
        new = CLIP_LINK.sub(lambda m: f'{m.group(1)}{round(clips[m.group(2)]["seconds"])} seconds', raw)
        if new != raw:
            md.write_bytes(new.encode('utf-8'))


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument('--clips', nargs='+', metavar='CLIP', help='render only these clips (and rebuild their chapters\' demos)')
    ap.add_argument('--demos', nargs='+', metavar='CHAPTER', help='build only these demos, without rendering clips')
    ap.add_argument('--workers', type=int, default=16, help='clips rendered at once (default 16; each needs up to 3 GB)')
    args = ap.parse_args()
    if args.clips and args.demos:
        ap.error('use --clips or --demos, not both')
    for tool in ('ffmpeg', 'ffprobe', 'pwsh'):
        if not shutil.which(tool):
            raise SystemExit(f'{tool} is not on PATH')

    plan = json.loads((HERE / 'plan.json').read_text('utf-8'))
    tour = json.loads((HERE / 'tour.json').read_text('utf-8'))
    pages = chapters(tour)
    tour = [p for p in tour if 'links' in p]      # a chapter without spoken links, such as What's new, has no demo
    titles = {c: title for title, ids in pages.values() for c in ids}
    order = [c for _, ids in pages.values() for c in ids]
    if sorted(order) != sorted(plan):
        raise SystemExit(f'the chapter pages and plan.json list different clips: {" ".join(sorted(set(order) ^ set(plan)))}')

    if args.demos:
        unknown = set(args.demos) - {p['chapter'] for p in tour}
        if unknown:
            raise SystemExit(f'no demo of {" ".join(sorted(unknown))}; chapters with one: {" ".join(p["chapter"] for p in tour)}')
        ids, demo_chapters = [], args.demos
    else:
        ids = args.clips or order
        unknown = set(ids) - set(plan)
        if unknown:
            raise SystemExit(f'no clip {" ".join(sorted(unknown))} in plan.json')
        demo_chapters = [p['chapter'] for p in tour if set(pages[p['chapter']][1]) & set(ids)]

    if ids:
        check_sources([f for c in ids for f in clip_sources(c, plan[c])])
        print(f'Rendering {len(ids)} clips', flush=True)
        results = render_clips(ids, plan, titles, args.workers)
        write_clips_json(results, plan, order)

    demo_plans = [p for p in tour if p['chapter'] in demo_chapters]
    keys = [k for p in demo_plans for k in ['open', *p['links'], 'close']]
    chs = [p['chapter'] for p in demo_plans for _ in ['open', *p['links'], 'close']]
    recorded = {c for c, p in plan.items() if 'recording' in p}
    check_sources([NARRATION / f'{c}.mp3' for ch in demo_chapters for c in pages[ch][1] if c not in recorded]
                  + [NARRATION / 'demos' / f'{ch}-{k}.mp3' for ch, k in zip(chs, keys)])
    if demo_chapters:
        print(f'Building {len(demo_chapters)} demos', flush=True)
        import demos
        demos.main(GUIDE, tour, set(demo_chapters), NARRATION, WORK, recorded)

    build = REPO / 'tools' / 'Build-UserGuide.ps1'
    subprocess.run(['pwsh', '-NoProfile', '-File', str(build)], check=True)
    subprocess.run(['pwsh', '-NoProfile', '-File', str(build), '-Check'], check=True)


if __name__ == '__main__':
    sys.path.insert(0, str(HERE))
    main()
