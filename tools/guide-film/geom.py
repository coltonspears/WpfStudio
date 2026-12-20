"""Geometry of the 8 fps captures in sources/captures, as the renderer that made them laid them out.

Views are (centre x, centre y, visible width) in nominal source units: the screenshot is 1400
wide and A * 1400 tall, where A is its height over width (each clip's "aspect" in plan.json).
"""
import numpy as np, cv2
W, H, V, N, EASE = 1280, 820, 704, 32, 8
IW = 1400.0

def clamp(v, span, n):
    return n / 2 if span >= n else min(max(v, span / 2), n - span / 2)

def step_views(steps, aspect):
    """Start and end views (cx, cy, width) for each of the three steps, as the old renderer computed them."""
    out, last, prev = [], None, None
    for j, s in enumerate(steps):
        iw, ih = IW, IW * aspect[s['shot']]
        fw = max(iw, ih * W / V)
        if s['view']:
            X, Y, Z = s['view']; w = Z * iw / 1400; x = X * iw / 1400; y = Y * ih / 870
        else:
            w, x, y = fw, iw / 2, ih / 2
        x = clamp(x, w, iw); y = clamp(y, w * V / W, ih)
        if last != s['shot']:
            x0, y0 = iw / 2, ih / 2
            w0 = fw if j == 0 else min(fw, w * 1.08)
            if j > 0: x0, y0 = x, y
        else:
            x0, y0, w0 = prev
        out.append(((x0, y0, w0), (x, y, w)))
        last, prev = s['shot'], (x, y, w)
    return out

def lerp_view(a, b, t):
    return tuple(a[i] + (b[i] - a[i]) * t for i in range(3))

def old_frame_view(start, end, i):
    t = min(i, EASE - 1) / (EASE - 1); t = t * t * (3 - 2 * t)
    return lerp_view(start, end, t)

def affine(src_view, dst_view):
    """2x3 matrix taking a picture-area pixel of a frame at src_view to one at dst_view."""
    zs, zd = W / src_view[2], W / dst_view[2]
    k = zd / zs
    tx = (W / 2) * (1 - k) + (src_view[0] - dst_view[0]) * zd
    ty = (V / 2) * (1 - k) + (src_view[1] - dst_view[1]) * zd
    return np.float32([[k, 0, tx], [0, k, ty]])

def coverage(view, aspect_v):
    """Mask of the picture area that shows the screenshot (the rest is the dark backdrop)."""
    z = W / view[2]; ih = IW * aspect_v
    x0 = W / 2 - view[0] * z; y0 = V / 2 - view[1] * z
    m = np.zeros((V, W), np.float32)
    xa, xb = int(round(max(0, x0))), int(round(min(W, x0 + IW * z)))
    ya, yb = int(round(max(0, y0))), int(round(min(V, y0 + ih * z)))
    m[ya:yb, xa:xb] = 1
    return m

def compose(layers, dst_view, aspect_v, bg=(37, 23, 16)):
    """layers: list of (picture BGR image, its view), coarse to fine. Later layers overwrite where they cover."""
    out = np.empty((V, W, 3), np.float32); out[:] = bg
    for img, view in layers:
        M = affine(view, dst_view)
        warped = cv2.warpAffine(img.astype(np.float32), M, (W, V), flags=cv2.INTER_LANCZOS4 if M[0,0] > 1 else cv2.INTER_AREA, borderMode=cv2.BORDER_CONSTANT)
        mask = cv2.warpAffine(coverage(view, aspect_v), M, (W, V), flags=cv2.INTER_LINEAR)
        # erode the mask a little so resampled edges never bleed in
        mask = cv2.erode((mask > 0.999).astype(np.uint8), np.ones((3, 3), np.uint8)).astype(np.float32)[..., None]
        out = out * (1 - mask) + warped * mask
    return np.clip(out, 0, 255).astype(np.uint8)
