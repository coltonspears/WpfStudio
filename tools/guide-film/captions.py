"""Captions: narration written for the voice, turned back into text and timed by length."""
import re

LONG = 96
KEY = r"(?:Control|Shift|Alt|[A-Z0-9]|F\d{1,2}|Enter|Escape|Tab|Period|Comma|Semicolon|backslash|Minus|Page Down|Page Up|Delete|Insert|Home|End|click|Space)"
MOD = r"(?:Control|Shift|Alt)"


def _keys(m):
    parts = [p.strip() for p in m.group(0).split(',')]
    parts = ['Ctrl' if p == 'Control' else 'Esc' if p == 'Escape' else 'Backslash' if p == 'backslash' else 'PageDown' if p == 'Page Down' else p for p in parts]
    return '+'.join(parts)


def display(text):
    """The narration spells some things out for the voice ("Control, Shift, P", "zammel"); write them as the guide does."""
    t = re.sub(rf"\b{MOD}(?:, {KEY})+\b", _keys, text)
    t = re.sub(r"\bpress Escape\b", "press Esc", t)
    t = re.sub(r"\bPress Escape\b", "Press Esc", t)
    t = re.sub(r"\bEscape (keeps|closes|cancels)", r"Esc \1", t)
    t = t.replace(' dot zammel', '.xaml').replace(' dot C S proj', '.csproj').replace(' dot C S', '.cs')
    t = re.sub(r"\bzammel\b", "XAML", t)
    t = re.sub(r"\bC sharp\b", "C#", t)
    t = re.sub(r"\b(\w+) in double braces\b", r"{{\1}}", t)
    t = t.replace('Count plus plus', 'Count++').replace(' dot JSON', '.json').replace('CommunityToolkit dot Mvvm', 'CommunityToolkit.Mvvm')
    t = t.replace('W S D L', 'WSDL').replace(' dot CSV', '.csv').replace('W S S', 'WSS').replace('W S ', 'WS ').replace('DateTime Today ToString', 'DateTime.Today.ToString')
    t = t.replace('the at sign', '@').replace('x colon Name', 'x:Name')
    t = t.replace('zero point one point sixty-eight', '0.1.68').replace('docs controls folder', 'docs/controls folder')
    t = t.replace(' dot playlist', '.playlist').replace('dot runsettings', '.runsettings').replace('Task dot Wait', 'Task.Wait')
    return t


def pieces(text):
    """Sentences, with long ones split at the comma nearest their middle."""
    out = []
    for s in re.split(r'(?<=[.!?])\s+(?=[A-Z"])', text.strip()):
        while len(s) > LONG and ', ' in s:
            cuts = [m.start() + 1 for m in re.finditer(', ', s)]
            cut = min(cuts, key=lambda c: abs(c - len(s) / 2))
            if cut < 24 or len(s) - cut < 24: break
            out.append(s[:cut]); s = s[cut:].strip()
        out.append(s)
    return [p for p in out if p]


def cues(segments, texts):
    """Share each speech segment's time out among its pieces by length."""
    out = []
    for (a, b), text in zip(segments, texts):
        parts = pieces(display(text))
        total = sum(len(p) for p in parts)
        t = a
        for p in parts:
            end = t + (b - a) * len(p) / total
            out.append({'start': round(t, 2), 'end': round(end, 2), 'text': p})
            t = end
    return out
