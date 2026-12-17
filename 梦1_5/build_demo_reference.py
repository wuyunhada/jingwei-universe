#!/usr/bin/env python3
"""
《梦 1/5》1980年代上海美术电影制片厂赛璐珞逐帧动画合成管线
- 真实透明赛璐珞蝴蝶抠图（边缘泛洪去白底，保留翅膀浅色不透明）
- 6fps/8fps 老动画步进节奏 + 24fps 35mm 胶片走片颗粒与微抖
- 对标用户样例图实测色调的 35mm 老胶片光学调色与柔焦
- 古寺铜钟 + 五声古琴泛音空灵配乐合成
"""

import math
import os
import random
import subprocess
import wave
from collections import deque

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ART_DIR = "/home/antigravity/.gemini/jetski/brain/v1/default/jetski_remote_agents_3p_devbox/0acc4717-66b1-4d89-8b53-ed9290dc0077"
SCRATCH_DIR = os.path.join(ART_DIR, "scratch", "film_build")
FRAMES_DIR = os.path.join(SCRATCH_DIR, "frames")
os.makedirs(FRAMES_DIR, exist_ok=True)

W, H = 960, 720
FPS = 24

ASSETS = {
    "shot1_a": os.path.join(ART_DIR, "film_shot1_a_1797422846384.jpg"),
    "shot1_b": os.path.join(ART_DIR, "film_shot1_b_1797422899253.jpg"),
    "shot1_c": os.path.join(ART_DIR, "film_shot1_c_1797422950951.jpg"),
    "shot2_f1": os.path.join(ART_DIR, "film_shot2_f1_1797422842704.jpg"),
    "shot2_f2": os.path.join(ART_DIR, "film_shot2_f2_1797422900967.jpg"),
    "shot2_f3": os.path.join(ART_DIR, "film_shot2_f3_1797422975452.jpg"),
    "shot2_f4": os.path.join(ART_DIR, "film_shot2_f4_1797422966373.jpg"),
    "shot3_a": os.path.join(ART_DIR, "film_shot3_base_1797422831468.jpg"),
    "shot3_b": os.path.join(ART_DIR, "film_shot3_b_1797422905940.jpg"),
    "butterflies": os.path.join(ART_DIR, "film_cel_butterflies_1797422830768.jpg"),
}

FONT_SERIF = "/usr/share/fonts/opentype/noto/NotoSerifCJK-Bold.ttc"
FONT_SANS = "/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc"


def load_fit_4_3(path, target_w=W, target_h=H):
    im = Image.open(path).convert("RGB")
    iw, ih = im.size
    target_ratio = target_w / target_h
    src_ratio = iw / ih
    if src_ratio > target_ratio:
        new_w = int(ih * target_ratio)
        x0 = (iw - new_w) // 2
        im = im.crop((x0, 0, x0 + new_w, ih))
    else:
        new_h = int(iw / target_ratio)
        y0 = (ih - new_h) // 2
        im = im.crop((0, y0, iw, y0 + new_h))
    return im.resize((target_w, target_h), Image.Resampling.LANCZOS)


def extract_butterfly_cels(sheet_path):
    """把 2x3 手绘蝴蝶赛璐珞表精准切分，并用四周泛洪法完美去白底。"""
    sheet = Image.open(sheet_path).convert("RGB")
    sw, sh = sheet.size
    cels = []
    # Row/Col 2x3 grid
    cw, ch = sw // 3, sh // 2
    for row in range(2):
        for col in range(3):
            cell = sheet.crop((col * cw, row * ch, (col + 1) * cw, (row + 1) * ch))
            arr = np.asarray(cell, dtype=np.uint8)
            h, w, _ = arr.shape
            # White background mask candidates: very bright and low saturation
            mx = arr.max(axis=2).astype(np.int16)
            mn = arr.min(axis=2).astype(np.int16)
            sat = mx - mn
            is_bg_cand = (mn > 225) & (sat < 26)

            # Flood-fill from border so internal light wing highlights remain opaque
            bg = np.zeros((h, w), dtype=bool)
            q = deque()
            for x in range(w):
                if is_bg_cand[0, x]:
                    bg[0, x] = True
                    q.append((0, x))
                if is_bg_cand[h - 1, x]:
                    bg[h - 1, x] = True
                    q.append((h - 1, x))
            for y in range(h):
                if is_bg_cand[y, 0] and not bg[y, 0]:
                    bg[y, 0] = True
                    q.append((y, 0))
                if is_bg_cand[y, w - 1] and not bg[y, w - 1]:
                    bg[y, w - 1] = True
                    q.append((y, w - 1))

            while q:
                cy, cx = q.popleft()
                for ny, nx in ((cy - 1, cx), (cy + 1, cx), (cy, cx - 1), (cy, cx + 1)):
                    if 0 <= ny < h and 0 <= nx < w and not bg[ny, nx] and is_bg_cand[ny, nx]:
                        bg[ny, nx] = True
                        q.append((ny, nx))

            # Build smooth alpha: soften 1px white halo around dark ink edges
            alpha = np.where(bg, 0, 255).astype(np.uint8)
            # Remove residual bright fringe touching bg
            bg_pad = np.pad(bg, 1, mode="constant", constant_values=True)
            near_bg = (
                bg_pad[:-2, 1:-1]
                | bg_pad[2:, 1:-1]
                | bg_pad[1:-1, :-2]
                | bg_pad[1:-1, 2:]
            )
            fringe = near_bg & (~bg) & (mn > 190) & (sat < 35)
            alpha[fringe] = 60

            rgba = np.dstack([arr, alpha])
            # Crop tightly around non-transparent pixels
            ys, xs = np.where(alpha > 20)
            pad = 4
            y0, y1 = max(0, ys.min() - pad), min(h, ys.max() + pad)
            x0, x1 = max(0, xs.min() - pad), min(w, xs.max() + pad)
            cel_im = Image.fromarray(rgba[y0:y1, x0:x1], mode="RGBA")
            cels.append(cel_im)
            cel_im.save(os.path.join(SCRATCH_DIR, f"butterfly_cel_{len(cels)}.png"))
    # Order smoothly for natural flapping cycle: [0, 1, 2, 3, 4, 5] -> bounce loop
    return cels


def draw_retro_subtitle(img_rgb, text, font_size=30, y_bottom=46):
    """仿 1980s 上美影老电影与样例图的经典粗白字黑描边字幕。"""
    if not text:
        return img_rgb
    im = img_rgb.copy()
    draw = ImageDraw.Draw(im)
    font = ImageFont.truetype(FONT_SERIF, font_size)
    bbox = draw.textbbox((0, 0), text, font=font)
    tw = bbox[2] - bbox[0]
    th = bbox[3] - bbox[1]
    x = (W - tw) // 2
    y = H - y_bottom - th

    # Soft vintage black stroke (slightly warm dark ink)
    stroke_col = (16, 14, 12)
    for dx in (-2, -1, 0, 1, 2):
        for dy in (-2, -1, 0, 1, 2):
            if dx * dx + dy * dy <= 5:
                draw.text((x + dx, y + dy), text, font=font, fill=stroke_col)
    # Creamy off-white subtitle text (never harsh digital 255 white)
    draw.text((x, y), text, font=font, fill=(238, 232, 218))
    return im


def apply_candle_flicker(base_rgb, step_idx):
    """在镜头1的蜡烛周围叠一层6fps柔和暖光呼吸，模拟实拍灯光微晃。"""
    rng = random.Random(1000 + step_idx)
    amp = 0.04 + 0.07 * (0.5 + 0.5 * math.sin(step_idx * 1.45)) + rng.uniform(-0.02, 0.02)
    # Candle flame sits around x=0.635*W, y=0.605*H in shot1
    cx, cy = W * 0.635, H * 0.605
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    dist2 = ((xx - cx) / 180.0) ** 2 + ((yy - cy) / 160.0) ** 2
    glow = np.exp(-dist2 * 1.4) * amp

    arr = np.asarray(base_rgb, dtype=np.float32)
    arr[:, :, 0] += glow * 255.0 * 1.05
    arr[:, :, 1] += glow * 255.0 * 0.72
    arr[:, :, 2] += glow * 255.0 * 0.25
    return Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), mode="RGB")


def zoom_pan(im, scale=1.0, dx=0.0, dy=0.0):
    """模拟老动画摄影台缓慢推拉摇移。"""
    if abs(scale - 1.0) < 1e-4 and abs(dx) < 0.05 and abs(dy) < 0.05:
        return im
    nw = int(round(W * scale))
    nh = int(round(H * scale))
    resized = im.resize((nw, nh), Image.Resampling.BICUBIC)
    x0 = (nw - W) / 2.0 + dx
    y0 = (nh - H) / 2.0 + dy
    x0 = max(0, min(nw - W, int(round(x0))))
    y0 = max(0, min(nh - H, int(round(y0))))
    return resized.crop((x0, y0, x0 + W, y0 + H))


def build_vignette():
    yy, xx = np.mgrid[0:H, 0:W].astype(np.float32)
    nx = (xx - W / 2.0) / (W / 2.0)
    ny = (yy - H / 2.0) / (H / 2.0)
    r2 = nx * nx + ny * ny
    vig = 1.0 - 0.16 * np.clip((r2 - 0.35) / 1.35, 0.0, 1.0)
    return vig[:, :, None]


VIGNETTE = build_vignette()


def apply_35mm_cel_film_look(im_rgb, frame_idx, warm_wash=0.0):
    """
    35mm 1981 上海美术电影制片厂实拍光学后期管线：
    1) 轻微光学镜头柔焦（一秒去掉数码锐利AI感）
    2) 对标用户样例图曲线的暗部青灰微抬 + 高光暖柔压缩
    3) 暖光微弱光晕（Halation）
    4) 24fps 有机 35mm 胶片细颗粒 + 走片机械微抖（Gate Weave）
    5) 极克制的偶然垂直老胶片细纹
    """
    rng = np.random.default_rng(202601 + frame_idx)

    # 1) Subtle optical softness (vintage 35mm animation stand lens)
    soft = im_rgb.filter(ImageFilter.GaussianBlur(radius=0.65))
    arr = np.asarray(im_rgb, dtype=np.float32) * 0.38 + np.asarray(soft, dtype=np.float32) * 0.62

    # 2) Subtle warm halation on highlights (candles, sunlight, golden butterflies)
    bright_mask = np.clip((arr.max(axis=2) - 185.0) / 70.0, 0.0, 1.0)
    if bright_mask.max() > 0.05:
        glow_im = Image.fromarray((bright_mask * 255).astype(np.uint8)).filter(
            ImageFilter.GaussianBlur(radius=9)
        )
        g = np.asarray(glow_im, dtype=np.float32) / 255.0
        arr[:, :, 0] += g * 20.0
        arr[:, :, 1] += g * 12.0
        arr[:, :, 2] += g * 4.0

    # 3) Vintage 1980s film tone curve (calibrated to user's @古卷残灯 reference percentiles)
    # Soft highlight shoulder (never harsh 255 digital white) + lifted cool-slate shadows
    x = np.clip(arr / 255.0, 0.0, 1.0)
    # Gentle S-curve with rolled-off ceiling (~0.88) and lifted floor (~0.025)
    x = 0.025 + 0.875 * (x ** 0.96)
    # Subtle vintage print color matrix: warm creamy mids/highlights, slightly cool shadows
    r = x[:, :, 0] * 1.015 + 0.008
    g = x[:, :, 1] * 0.995 + 0.006
    b = x[:, :, 2] * 0.935 + 0.014 * (1.0 - x[:, :, 2])
    arr = np.stack([r, g, b], axis=2) * 255.0

    # Optional golden rice-paper fade wash at ending
    if warm_wash > 0.0:
        paper = np.array([232.0, 220.0, 192.0], dtype=np.float32)
        arr = arr * (1.0 - warm_wash) + paper * warm_wash

    # 4) Vignette
    arr *= VIGNETTE

    # 5) Organic 35mm film grain (luma-weighted, slightly stronger in midtones)
    grain_small = rng.normal(0.0, 3.8, size=(H // 2, W // 2, 1)).astype(np.float32)
    grain = np.repeat(np.repeat(grain_small, 2, axis=0), 2, axis=1)
    # Slight color chroma grain
    c_grain = rng.normal(0.0, 1.3, size=(H // 2, W // 2, 3)).astype(np.float32)
    c_grain = np.repeat(np.repeat(c_grain, 2, axis=0), 2, axis=1)
    arr = arr + grain + c_grain

    # 6) Subtle vertical vintage film emulsion hairline (rare, very faint like ref_portrait)
    if frame_idx % 29 == 7:
        sx = int(rng.integers(int(W * 0.12), int(W * 0.88)))
        arr[:, sx : sx + 1, :] = arr[:, sx : sx + 1, :] * 0.90 + 18.0

    out = Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), mode="RGB")

    # 7) Gate weave: tiny +-0.55px projector jitter (24fps film transport)
    gx = float(rng.normal(0.0, 0.35))
    gy = float(rng.normal(0.0, 0.35))
    out = out.transform(
        (W, H),
        Image.Transform.AFFINE,
        (1, 0, gx, 0, 1, gy),
        resample=Image.Resampling.BILINEAR,
    )
    return out


def make_butterfly_particles(n=34):
    """生成 34 只手绘赛璐珞蝴蝶的飞行轨迹（从主角攥紧五十元的手掌处缓缓升起、漫殿飞舞）。"""
    rng = random.Random(8088)
    particles = []
    # Origin near protagonist's cupped hands in shot3_base (~0.525*W, 0.675*H)
    ox, oy = W * 0.525, H * 0.675
    for i in range(n):
        # First 4 butterflies emerge gently right around her hands; then swell into a flock
        if i < 4:
            t_start = 0.25 + i * 0.30
            depth = rng.uniform(0.42, 0.68)
            start_x = ox + rng.uniform(-22, 22)
            start_y = oy + rng.uniform(-18, 12)
        else:
            t_start = 1.15 + rng.uniform(0.0, 2.55)
            depth = rng.uniform(0.32, 1.15)  # <0.5 far, >0.9 foreground large
            # Mix of rising from her + drifting in from the sunlit window on the right
            if rng.random() < 0.62:
                start_x = ox + rng.uniform(-80, 90)
                start_y = oy + rng.uniform(-60, 40)
            else:
                start_x = W * rng.uniform(0.68, 1.05)
                start_y = H * rng.uniform(0.18, 0.72)

        vx = rng.uniform(-110, 125) * (0.65 + 0.55 * depth)
        if abs(vx) < 28:
            vx = 45 if vx >= 0 else -45
        vy = rng.uniform(-95, -35) * (0.65 + 0.55 * depth)
        amp_y = rng.uniform(14, 38) * depth
        freq_y = rng.uniform(1.8, 3.6)
        phase = rng.uniform(0, 2 * math.pi)
        flap_phase = rng.randint(0, 5)
        flap_speed = rng.choice([1, 1, 2])  # steps per 8fps tick
        flip_x = vx > 0  # butterflies face direction of horizontal flight
        rot_bias = rng.uniform(-14, 14)
        particles.append(
            {
                "t_start": t_start,
                "depth": depth,
                "x0": start_x,
                "y0": start_y,
                "vx": vx,
                "vy": vy,
                "amp_y": amp_y,
                "freq_y": freq_y,
                "phase": phase,
                "flap_phase": flap_phase,
                "flap_speed": flap_speed,
                "flip_x": flip_x,
                "rot_bias": rot_bias,
            }
        )
    # Sort back-to-front by depth
    particles.sort(key=lambda p: p["depth"])
    return particles


def composite_butterflies(base_rgb, cels, particles, shot_t, cel_step_8fps):
    """按 8fps（一拍三）步进合成手绘透明赛璐珞蝴蝶层，带极轻赛璐珞暖晕与阴影。"""
    canvas = base_rgb.convert("RGBA")
    # Discrete stepped time at 8fps so butterfly flight ALSO feels authentically hand-animated!
    t_step = cel_step_8fps / 8.0
    cycle = [0, 1, 2, 3, 4, 5, 4, 1]  # natural wing up/down bounce

    for p in particles:
        age = t_step - p["t_start"]
        if age < 0:
            continue
        x = p["x0"] + p["vx"] * age + math.sin(age * 1.3 + p["phase"]) * 18.0
        y = p["y0"] + p["vy"] * age + math.sin(age * p["freq_y"] + p["phase"]) * p["amp_y"]
        if x < -140 or x > W + 140 or y < -140 or y > H + 140:
            continue

        # Smooth fade-in right as butterfly emerges from her hands
        appear = min(1.0, age / 0.25)

        cel_idx = cycle[(cel_step_8fps * p["flap_speed"] + p["flap_phase"]) % len(cycle)]
        cel = cels[cel_idx]
        if p["flip_x"]:
            cel = cel.transpose(Image.Transpose.FLIP_LEFT_RIGHT)

        # Scale by depth (base width ~88px)
        target_w = max(24, int(round(92 * p["depth"])))
        scale = target_w / cel.width
        target_h = max(20, int(round(cel.height * scale)))
        b_im = cel.resize((target_w, target_h), Image.Resampling.LANCZOS)

        # Gentle dynamic tilt synced with wingbeat
        tilt = p["rot_bias"] + math.cos(age * p["freq_y"] + p["phase"]) * 10.0
        b_im = b_im.rotate(tilt, resample=Image.Resampling.BICUBIC, expand=True)

        # Slightly soften very close foreground butterflies for real film depth-of-field
        if p["depth"] > 0.95:
            b_im = b_im.filter(ImageFilter.GaussianBlur(radius=0.9))

        # Apply emerge opacity & warm ambient tint to match temple sunlight
        b_arr = np.asarray(b_im, dtype=np.float32)
        b_arr[:, :, 0] *= 1.04
        b_arr[:, :, 1] *= 0.98
        b_arr[:, :, 2] *= 0.86
        b_arr[:, :, 3] *= appear * (0.78 if p["depth"] < 0.45 else 0.96)
        b_im = Image.fromarray(np.clip(b_arr, 0, 255).astype(np.uint8), mode="RGBA")

        px = int(round(x - b_im.width / 2))
        py = int(round(y - b_im.height / 2))

        # Subtle warm golden cel glow behind each butterfly
        glow_r = max(14, int(b_im.width * 0.45))
        glow_patch = Image.new("RGBA", (glow_r * 2, glow_r * 2), (0, 0, 0, 0))
        gdraw = ImageDraw.Draw(glow_patch)
        gdraw.ellipse((4, 4, glow_r * 2 - 4, glow_r * 2 - 4), fill=(255, 224, 130, int(34 * appear)))
        glow_patch = glow_patch.filter(ImageFilter.GaussianBlur(radius=glow_r * 0.35))
        canvas.alpha_composite(glow_patch, (int(round(x - glow_r)), int(round(y - glow_r))))

        canvas.alpha_composite(b_im, (px, py))

    return canvas.convert("RGB")


def render_end_title_card(alpha_text):
    """复古 1980s 上美影竖排黑底暖白片尾卡：《梦 · 壹》。"""
    bg = Image.new("RGB", (W, H), (14, 13, 12))
    if alpha_text <= 0.01:
        return bg
    overlay = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    draw = ImageDraw.Draw(overlay)
    f_big = ImageFont.truetype(FONT_SERIF, 62)
    f_sub = ImageFont.truetype(FONT_SERIF, 20)

    # Vertical title: 梦 · 壹
    chars = ["梦", "·", "壹"]
    y_start = H // 2 - 125
    a_main = int(235 * alpha_text)
    for idx, ch in enumerate(chars):
        bbox = draw.textbbox((0, 0), ch, font=f_big)
        cw = bbox[2] - bbox[0]
        draw.text(((W - cw) // 2, y_start + idx * 78), ch, font=f_big, fill=(236, 226, 200, a_main))

    sub = "一九八〇年代赛璐珞逐帧样片"
    sb = draw.textbbox((0, 0), sub, font=f_sub)
    sw = sb[2] - sb[0]
    draw.text(((W - sw) // 2, H - 96), sub, font=f_sub, fill=(182, 172, 148, int(185 * alpha_text)))

    return Image.alpha_composite(bg.convert("RGBA"), overlay).convert("RGB")


def synthesize_soundtrack(wav_path, duration_sec):
    """
    合成贴合《梦 1/5》古寺偏殿化蝶的真实感音轨（44.1kHz 立体声）：
    - 0.1s：深沉稳固的古寺大铜钟一响（非谐真实泛音衰减）
    - 全片：极轻的老胶片放映空气底噪与幽静寺庙空间感
    - 4.4s 起：五声音阶空灵古琴泛音拨弦单音，随落泪与化蝶缓缓飘荡
    """
    sr = 44100
    n = int(round(sr * duration_sec))
    t = np.arange(n, dtype=np.float64) / sr
    left = np.zeros(n, dtype=np.float64)
    right = np.zeros(n, dtype=np.float64)

    # 1) Temple bronze bell toll at t=0.08s (deep, steady, warm harmonics)
    bell_t0 = 0.08
    mask = t >= bell_t0
    tb = t[mask] - bell_t0
    # Strike envelope (smooth 18ms attack, long natural decay)
    env_strike = (1.0 - np.exp(-tb / 0.018))
    bell_partials = [
        (110.0, 0.42, 4.8),   # hum
        (220.4, 0.30, 3.6),   # prime
        (264.8, 0.18, 2.7),   # minor third temple bell character
        (331.2, 0.14, 2.1),   # fifth
        (442.5, 0.11, 1.5),   # nominal
        (661.0, 0.05, 0.9),
        (886.0, 0.03, 0.5),
    ]
    bell_sig = np.zeros_like(tb)
    for freq, amp, tau in bell_partials:
        # Subtle temple bell beating shimmer (0.7 Hz)
        beat = 1.0 + 0.08 * np.sin(2 * math.pi * 0.65 * tb)
        bell_sig += amp * beat * np.exp(-tb / tau) * np.sin(2 * math.pi * freq * tb)
    bell_sig *= env_strike * 0.42
    left[mask] += bell_sig * 0.96
    right[mask] += bell_sig * 1.04

    # 2) Subtle vintage film room tone (filtered pink-ish gentle noise)
    rng = np.random.default_rng(777)
    white = rng.normal(0.0, 1.0, size=n)
    # Simple moving-average lowpass for warm analog hiss
    k = np.ones(18) / 18.0
    room = np.convolve(white, k, mode="same") * 0.011
    # Gentle breathing swell
    room *= 0.8 + 0.2 * np.sin(2 * math.pi * 0.18 * t)
    left += room
    right += np.roll(room, 113)

    # 3) Minimalist Chinese Guqin pentatonic harmonics (D minor / Gong-Shang-Jue-Zhi-Yu)
    # Notes: (start_sec, freq_hz, amp, decay_sec, pan_0_to_1)
    guqin_notes = [
        (4.45, 293.66, 0.20, 2.9, 0.42),  # D4 - tear close-up begins
        (5.55, 329.63, 0.17, 2.6, 0.58),  # E4
        (6.65, 220.00, 0.21, 3.4, 0.48),  # A3 - eyes close
        (7.55, 440.00, 0.17, 3.1, 0.35),  # A4 - first butterflies emerge
        (8.40, 523.25, 0.14, 2.8, 0.65),  # C5
        (9.10, 587.33, 0.16, 3.2, 0.40),  # D5 - flock rises
        (9.85, 659.25, 0.13, 3.0, 0.62),  # E5
        (10.65, 440.00, 0.17, 3.5, 0.50), # A4 - release
        (11.35, 293.66, 0.22, 3.8, 0.50), # D4 - final lingering resonance
    ]

    for t0, freq, amp, decay, pan in guqin_notes:
        idx0 = int(t0 * sr)
        dur = min(n - idx0, int((decay * 2.2) * sr))
        if dur <= 0:
            continue
        tn = np.arange(dur, dtype=np.float64) / sr
        # Plucked silk-string attack + gentle pitch slide (guqin glide) + warm harmonics
        glide = freq * (1.0 - 0.012 * np.exp(-tn / 0.07))
        phase = 2 * math.pi * np.cumsum(glide) / sr
        env = (1.0 - np.exp(-tn / 0.012)) * np.exp(-tn / decay)
        sig = (
            1.00 * np.sin(phase)
            + 0.36 * np.exp(-tn / (decay * 0.55)) * np.sin(2.0 * phase)
            + 0.14 * np.exp(-tn / (decay * 0.32)) * np.sin(3.0 * phase)
            + 0.05 * np.exp(-tn / (decay * 0.18)) * np.sin(4.0 * phase)
        ) * env * amp

        # Subtle wood-hall echo (140ms & 290ms)
        echo1 = np.zeros_like(sig)
        d1 = int(0.145 * sr)
        if d1 < dur:
            echo1[d1:] = sig[:-d1] * 0.22
        echo2 = np.zeros_like(sig)
        d2 = int(0.295 * sr)
        if d2 < dur:
            echo2[d2:] = sig[:-d2] * 0.11

        left[idx0 : idx0 + dur] += (sig * (1.0 - pan * 0.45)) + echo1 * 0.7 + echo2 * 0.9
        right[idx0 : idx0 + dur] += (sig * (0.55 + pan * 0.45)) + echo1 * 0.9 + echo2 * 0.7

    # 4) Soft master fade-in & fade-out + warm soft clipping
    fade_in = np.minimum(1.0, t / 0.15)
    fade_out = np.minimum(1.0, (duration_sec - t) / 1.1)
    master_env = np.clip(fade_in * fade_out, 0.0, 1.0)
    left = np.tanh(left * master_env * 1.15) * 0.88
    right = np.tanh(right * master_env * 1.15) * 0.88

    stereo = np.stack([left, right], axis=1)
    pcm = np.clip(stereo * 32767.0, -32768, 32767).astype(np.int16)
    with wave.open(wav_path, "wb") as wf:
        wf.setnchannels(2)
        wf.setsampwidth(2)
        wf.setframerate(sr)
        wf.writeframes(pcm.tobytes())
    print("Soundtrack synthesized:", wav_path)


def main():
    print("Loading keyframes...")
    imgs = {k: load_fit_4_3(v) for k, v in ASSETS.items() if k != "butterflies"}
    cels = extract_butterfly_cels(ASSETS["butterflies"])
    print(f"Extracted {len(cels)} transparent butterfly cels.")

    particles = make_butterfly_particles(34)

    total_sec = 13.0
    total_frames = int(round(total_sec * FPS))  # 312 frames @ 24fps

    # Timeline boundaries (seconds)
    # 0.0 - 4.4: Shot 1 (Grandmother hands 50 yuan -> clutches -> tear)
    # 4.4 - 7.4: Shot 2 (Close-up crying 4 true hand-drawn frames)
    # 7.4 - 11.6: Shot 3 (Squatting temple -> butterflies emerge & flock -> memory flash -> paper wash)
    # 11.6 - 13.0: Vintage End Title Card 《梦 · 壹》

    for f in range(total_frames):
        t = f / FPS
        warm_wash = 0.0

        if t < 4.4:
            # Shot 1: 3 true hand-drawn relay keyframes + 6fps candle flicker + slow stand push
            if t < 1.65:
                base = imgs["shot1_a"]
            elif t < 3.05:
                base = imgs["shot1_b"]
            else:
                base = imgs["shot1_c"]

            # 6fps candle light breathing (steps every 4 frames = 1-on-4 cel timing)
            candle_step = f // 4
            frame_im = apply_candle_flicker(base, candle_step)

            # Stepped camera push at 12fps (subtle 1.00 -> 1.032)
            p = (f // 2) / (4.4 * FPS / 2)
            frame_im = zoom_pan(frame_im, scale=1.0 + 0.032 * p, dx=p * 6.0, dy=-p * 3.0)

            # Fade in from black during first 0.45s
            if t < 0.45:
                alpha_in = t / 0.45
                arr = np.asarray(frame_im, dtype=np.float32) * alpha_in
                frame_im = Image.fromarray(arr.astype(np.uint8))

            sub = "我已经很久没有看见钱了，而且数值这么大……" if 0.65 <= t <= 4.2 else ""
            frame_im = draw_retro_subtitle(frame_im, sub)

        elif t < 7.4:
            # Shot 2: 4 true hand-drawn tear frames (1-on-4 / classic cel timing)
            st = t - 4.4
            if st < 0.72:
                base = imgs["shot2_f1"]
            elif st < 1.44:
                base = imgs["shot2_f2"]
            elif st < 2.18:
                base = imgs["shot2_f3"]
            else:
                base = imgs["shot2_f4"]

            # Extremely subtle 6fps breathing motion (1.015 -> 1.035 + micro vertical breath)
            step6 = int(st * 6)
            breath_y = math.sin(step6 * 0.75) * 1.4
            frame_im = zoom_pan(base, scale=1.012 + 0.022 * (st / 3.0), dx=0.0, dy=breath_y)

            sub = "眼泪止不住地往下流。" if 0.2 <= st <= 2.75 else ""
            frame_im = draw_retro_subtitle(frame_im, sub)

        elif t < 11.6:
            # Shot 3: Wide temple + squatting girl + 8fps real hand-drawn cel butterflies + memory flash
            st = t - 7.4
            base = imgs["shot3_a"] if st < 1.55 else imgs["shot3_b"]

            # Slow stepped camera pull/drift (1.045 -> 1.00)
            p = min(1.0, (int(st * 12) / 12.0) / 4.2)
            frame_im = zoom_pan(base, scale=1.045 - 0.045 * p, dx=0.0, dy=(1.0 - p) * 10.0)

            # Subtle fleeting memory double-exposure (走马灯淡墨残影 of grandmother giving 50 yuan)
            if 2.15 <= st <= 3.15:
                mem_p = math.sin(((st - 2.15) / 1.0) * math.pi)
                mem_alpha = 0.22 * mem_p
                mem_arr = np.asarray(imgs["shot1_a"], dtype=np.float32)
                # Desaturate slightly into warm sepia ink memory
                lum = mem_arr.mean(axis=2, keepdims=True)
                sepia = np.concatenate([lum * 1.08, lum * 0.99, lum * 0.84], axis=2)
                cur_arr = np.asarray(frame_im, dtype=np.float32)
                frame_im = Image.fromarray(
                    np.clip(cur_arr * (1.0 - mem_alpha) + sepia * mem_alpha, 0, 255).astype(np.uint8)
                )

            # Real 8fps (1-on-3) hand-drawn cel butterflies rising & swarming!
            cel_step_8fps = int(st * 8)
            frame_im = composite_butterflies(frame_im, cels, particles, st, cel_step_8fps)

            # Gentle warm rice-paper overexposure wash at end of Shot 3 (st: 3.3 -> 4.2)
            if st > 3.25:
                warm_wash = min(1.0, (st - 3.25) / 0.85)

            sub = "眼前忽然飞过成群的蝴蝶……我这次，大概是真的死去了。" if 0.25 <= st <= 3.45 else ""
            if warm_wash < 0.75:
                frame_im = draw_retro_subtitle(frame_im, sub)

        else:
            # 11.6 - 13.0: Dissolve from warm rice paper to vintage title card 《梦 · 壹》
            et = t - 11.6
            if et < 0.35:
                # Warm paper fading into dark ink black
                k = 1.0 - (et / 0.35)
                col = (int(232 * k + 14 * (1 - k)), int(220 * k + 13 * (1 - k)), int(192 * k + 12 * (1 - k)))
                frame_im = Image.new("RGB", (W, H), col)
            else:
                alpha_txt = min(1.0, (et - 0.35) / 0.45)
                if et > 1.15:
                    alpha_txt *= max(0.0, 1.0 - (et - 1.15) / 0.25)
                frame_im = render_end_title_card(alpha_txt)

        # Apply unified 35mm 1981 cel-film optical grading + grain + gate weave
        final_frame = apply_35mm_cel_film_look(frame_im, f, warm_wash=warm_wash)
        final_frame.save(os.path.join(FRAMES_DIR, f"frame_{f:04d}.png"))
        if f % 60 == 0:
            print(f"Rendered frame {f}/{total_frames} (t={t:.2f}s)")

    # Synthesize soundtrack
    wav_path = os.path.join(SCRATCH_DIR, "soundtrack.wav")
    synthesize_soundtrack(wav_path, total_sec)

    # Encode final MP4 with H.264 + AAC (broad browser/mobile compatibility)
    out_mp4 = os.path.join(ART_DIR, "dream_1_5_cel_demo.mp4")
    cmd = [
        "ffmpeg",
        "-y",
        "-framerate",
        str(FPS),
        "-i",
        os.path.join(FRAMES_DIR, "frame_%04d.png"),
        "-i",
        wav_path,
        "-c:v",
        "libx264",
        "-preset",
        "medium",
        "-crf",
        "19",
        "-pix_fmt",
        "yuv420p",
        "-c:a",
        "aac",
        "-b:a",
        "160k",
        "-movflags",
        "+faststart",
        "-shortest",
        out_mp4,
    ]
    subprocess.run(cmd, check=True)
    print("DONE! Final MP4:", out_mp4, "size:", os.path.getsize(out_mp4))

    # Also create a 2x3 contact sheet of key rendered final frames for quick visual QA
    sample_indices = [20, 78, 128, 168, 224, 294]
    thumbs = [Image.open(os.path.join(FRAMES_DIR, f"frame_{i:04d}.png")).resize((480, 360), Image.Resampling.LANCZOS) for i in sample_indices]
    sheet = Image.new("RGB", (480 * 3, 360 * 2))
    for idx, th in enumerate(thumbs):
        sheet.paste(th, ((idx % 3) * 480, (idx // 3) * 360))
    qa_path = os.path.join(ART_DIR, "film_qa_contact_sheet.jpg")
    sheet.save(qa_path, quality=92)
    print("QA contact sheet saved:", qa_path)


if __name__ == "__main__":
    main()
