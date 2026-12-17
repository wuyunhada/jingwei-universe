#!/usr/bin/env python3
"""
《梦 1/5》通用 1980 年代上美影赛璐珞摄影台总装引擎（studio_render.py）

核心功能：
1. 支持混合输入：
   - Colab 开源补帧生成的 MP4 片段（自动强制抽帧为一拍三 8fps / 一拍二 12fps，洗掉 AI 塑料丝滑感）
   - Nano Banana 原画关键帧序列（支持摄影台缓推/缓拉/微晃）
   - 多格纯白底赛璐珞动作表自动切格与泛洪去白底（保留内部浅色不透明）
   - 复古竖排片头/片尾卡
2. 全片统一套用 35mm 1981 老电影拷贝光学封釉：
   - 轻微老镜头柔焦 + 暗部青灰微抬 + 高光暖柔压缩 + 暖色微光晕 + 24fps 有机颗粒与走片微抖
3. 复古黑描边米白字幕 + 外部旁白/配乐混音导出 4:3 高清 MP4。

用法：
  python3 studio_render.py --manifest project_manifest.example.json
  python3 studio_render.py --extract-sheet 05_透明赛璐珞层/蝴蝶_2x3序列原图.jpg --rows 2 --cols 3 --out-dir 05_透明赛璐珞层/切格结果
"""

import argparse
import json
import math
import os
import subprocess
import tempfile
from collections import deque

import numpy as np
from PIL import Image, ImageDraw, ImageFilter, ImageFont

W, H = 960, 720
OUT_FPS = 24


def find_chinese_font():
    candidates = [
        "/usr/share/fonts/opentype/noto/NotoSerifCJK-Bold.ttc",
        "/usr/share/fonts/truetype/wqy/wqy-zenhei.ttc",
        "C:/Windows/Fonts/simsun.ttc",
        "C:/Windows/Fonts/msyhbd.ttc",
        "C:/Windows/Fonts/msyh.ttc",
        "/System/Library/Fonts/STHeiti Medium.ttc",
        "/System/Library/Fonts/Supplemental/Songti.ttc",
        "/System/Library/Fonts/PingFang.ttc",
    ]
    for p in candidates:
        if os.path.exists(p):
            return p
    return None


FONT_SERIF = find_chinese_font()


def build_vignette(w=W, h=H):
    yy, xx = np.mgrid[0:h, 0:w].astype(np.float32)
    nx = (xx - w / 2.0) / (w / 2.0)
    ny = (yy - h / 2.0) / (h / 2.0)
    r2 = nx * nx + ny * ny
    return (1.0 - 0.16 * np.clip((r2 - 0.35) / 1.35, 0.0, 1.0))[:, :, None]


VIGNETTE = build_vignette()


def fit_4_3(im, w=W, h=H):
    im = im.convert("RGB")
    iw, ih = im.size
    tr, sr = w / h, iw / ih
    if sr > tr:
        nw = int(ih * tr)
        x0 = (iw - nw) // 2
        im = im.crop((x0, 0, x0 + nw, ih))
    else:
        nh = int(iw / tr)
        y0 = (ih - nh) // 2
        im = im.crop((0, y0, iw, y0 + nh))
    return im.resize((w, h), Image.Resampling.LANCZOS)


def zoom_pan(im, scale=1.0, dx=0.0, dy=0.0):
    if abs(scale - 1.0) < 1e-4 and abs(dx) < 0.05 and abs(dy) < 0.05:
        return im
    nw, nh = int(round(W * scale)), int(round(H * scale))
    resized = im.resize((nw, nh), Image.Resampling.BICUBIC)
    x0 = max(0, min(nw - W, int(round((nw - W) / 2.0 + dx))))
    y0 = max(0, min(nh - H, int(round((nh - H) / 2.0 + dy))))
    return resized.crop((x0, y0, x0 + W, y0 + H))


def extract_sprite_sheet(sheet_path, rows, cols, out_dir):
    """四周泛洪法精准去白底，把多格动作表切成透明赛璐珞 PNG。"""
    os.makedirs(out_dir, exist_ok=True)
    sheet = Image.open(sheet_path).convert("RGB")
    sw, sh = sheet.size
    cw, ch = sw // cols, sh // rows
    out_paths = []
    idx = 0
    for r in range(rows):
        for c in range(cols):
            idx += 1
            cell = sheet.crop((c * cw, r * ch, (c + 1) * cw, (r + 1) * ch))
            arr = np.asarray(cell, dtype=np.uint8)
            h, w, _ = arr.shape
            mx = arr.max(axis=2).astype(np.int16)
            mn = arr.min(axis=2).astype(np.int16)
            sat = mx - mn
            is_bg_cand = (mn > 225) & (sat < 26)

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

            alpha = np.where(bg, 0, 255).astype(np.uint8)
            bg_pad = np.pad(bg, 1, mode="constant", constant_values=True)
            near_bg = bg_pad[:-2, 1:-1] | bg_pad[2:, 1:-1] | bg_pad[1:-1, :-2] | bg_pad[1:-1, 2:]
            fringe = near_bg & (~bg) & (mn > 190) & (sat < 35)
            alpha[fringe] = 60

            rgba = np.dstack([arr, alpha])
            ys, xs = np.where(alpha > 20)
            if len(ys) == 0:
                continue
            pad = 4
            cel = Image.fromarray(
                rgba[max(0, ys.min() - pad) : min(h, ys.max() + pad), max(0, xs.min() - pad) : min(w, xs.max() + pad)],
                mode="RGBA",
            )
            p = os.path.join(out_dir, f"cel_{idx:02d}.png")
            cel.save(p)
            out_paths.append(p)
    print(f"切格完成：共提取 {len(out_paths)} 张透明赛璐珞层 -> {out_dir}")
    return out_paths


def draw_subtitle(im_rgb, text, font_size=30, y_bottom=46):
    if not text:
        return im_rgb
    im = im_rgb.copy()
    draw = ImageDraw.Draw(im)
    font = ImageFont.truetype(FONT_SERIF, font_size)
    bbox = draw.textbbox((0, 0), text, font=font)
    tw, th = bbox[2] - bbox[0], bbox[3] - bbox[1]
    x, y = (W - tw) // 2, H - y_bottom - th
    for dx in (-2, -1, 0, 1, 2):
        for dy in (-2, -1, 0, 1, 2):
            if dx * dx + dy * dy <= 5:
                draw.text((x + dx, y + dy), text, font=font, fill=(16, 14, 12))
    draw.text((x, y), text, font=font, fill=(238, 232, 218))
    return im


def apply_35mm_film_look(im_rgb, frame_idx, warm_wash=0.0, grain_sigma=3.8):
    """统一 35mm 1981 上美影赛璐珞光学后期封釉。"""
    rng = np.random.default_rng(198100 + frame_idx)
    soft = im_rgb.filter(ImageFilter.GaussianBlur(radius=0.65))
    arr = np.asarray(im_rgb, dtype=np.float32) * 0.38 + np.asarray(soft, dtype=np.float32) * 0.62

    bright_mask = np.clip((arr.max(axis=2) - 185.0) / 70.0, 0.0, 1.0)
    if bright_mask.max() > 0.05:
        glow = np.asarray(
            Image.fromarray((bright_mask * 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(radius=9)),
            dtype=np.float32,
        ) / 255.0
        arr[:, :, 0] += glow * 20.0
        arr[:, :, 1] += glow * 12.0
        arr[:, :, 2] += glow * 4.0

    x = np.clip(arr / 255.0, 0.0, 1.0)
    x = 0.025 + 0.875 * (x ** 0.96)
    r = x[:, :, 0] * 1.015 + 0.008
    g = x[:, :, 1] * 0.995 + 0.006
    b = x[:, :, 2] * 0.935 + 0.014 * (1.0 - x[:, :, 2])
    arr = np.stack([r, g, b], axis=2) * 255.0

    if warm_wash > 0.0:
        paper = np.array([232.0, 220.0, 192.0], dtype=np.float32)
        arr = arr * (1.0 - warm_wash) + paper * warm_wash

    arr *= VIGNETTE

    g_luma = np.repeat(np.repeat(rng.normal(0.0, grain_sigma, (H // 2, W // 2, 1)).astype(np.float32), 2, 0), 2, 1)
    g_chr = np.repeat(np.repeat(rng.normal(0.0, 1.3, (H // 2, W // 2, 3)).astype(np.float32), 2, 0), 2, 1)
    arr = arr + g_luma + g_chr

    if frame_idx % 29 == 7:
        sx = int(rng.integers(int(W * 0.12), int(W * 0.88)))
        arr[:, sx : sx + 1, :] = arr[:, sx : sx + 1, :] * 0.90 + 18.0

    out = Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), mode="RGB")
    gx = float(rng.normal(0.0, 0.35))
    gy = float(rng.normal(0.0, 0.35))
    return out.transform((W, H), Image.Transform.AFFINE, (1, 0, gx, 0, 1, gy), resample=Image.Resampling.BILINEAR)


def load_video_stepped_frames(video_path, target_cel_fps, duration_sec):
    """
    核心去 AI 塑料丝滑感模块：
    从 Colab 补帧视频里按 target_cel_fps（如 8fps 一拍三 / 12fps 一拍二）强行抽帧，
    再以 24fps 摄影台步进重复播放。
    """
    with tempfile.TemporaryDirectory() as td:
        cmd = [
            "ffmpeg", "-y", "-i", video_path,
            "-vf", f"fps={target_cel_fps}",
            os.path.join(td, "f_%04d.png"),
        ]
        subprocess.run(cmd, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        files = sorted(os.listdir(td))
        cel_frames = [fit_4_3(Image.open(os.path.join(td, fn))) for fn in files]

    n_out = int(round(duration_sec * OUT_FPS))
    if not cel_frames:
        return [Image.new("RGB", (W, H), (14, 13, 12))] * n_out

    hold = max(1, int(round(OUT_FPS / target_cel_fps)))
    out = []
    for i in range(n_out):
        src_idx = min(len(cel_frames) - 1, i // hold)
        out.append(cel_frames[src_idx])
    return out


def render_title_card(lines, sub_text, alpha=1.0):
    bg = Image.new("RGB", (W, H), (14, 13, 12))
    if alpha <= 0.01:
        return bg
    ov = Image.new("RGBA", (W, H), (0, 0, 0, 0))
    draw = ImageDraw.Draw(ov)
    f_big = ImageFont.truetype(FONT_SERIF, 62)
    f_sub = ImageFont.truetype(FONT_SERIF, 20)
    y0 = H // 2 - (len(lines) * 78) // 2 - 12
    for i, ch in enumerate(lines):
        bb = draw.textbbox((0, 0), ch, font=f_big)
        draw.text(((W - (bb[2] - bb[0])) // 2, y0 + i * 78), ch, font=f_big, fill=(236, 226, 200, int(235 * alpha)))
    if sub_text:
        sb = draw.textbbox((0, 0), sub_text, font=f_sub)
        draw.text(((W - (sb[2] - sb[0])) // 2, H - 96), sub_text, font=f_sub, fill=(182, 172, 148, int(185 * alpha)))
    return Image.alpha_composite(bg.convert("RGBA"), ov).convert("RGB")


def render_manifest(manifest_path):
    base_dir = os.path.dirname(os.path.abspath(manifest_path))
    with open(manifest_path, "r", encoding="utf-8") as f:
        cfg = json.load(f)

    out_mp4 = os.path.join(base_dir, cfg.get("output_mp4", "07_成品输出/dream_1_5_master.mp4"))
    os.makedirs(os.path.dirname(out_mp4), exist_ok=True)
    grain_sigma = float(cfg.get("film_grain", 3.8))

    with tempfile.TemporaryDirectory() as frames_dir:
        global_idx = 0
        for shot in cfg["shots"]:
            stype = shot["type"]
            dur = float(shot["duration"])
            n_frames = int(round(dur * OUT_FPS))
            sub = shot.get("subtitle", "")
            print(f"渲染镜头：{shot.get('name', stype)} ({dur}s, {stype})")

            if stype == "video":
                vpath = os.path.join(base_dir, shot["source"])
                cel_fps = float(shot.get("cel_fps", 8))
                raw_frames = load_video_stepped_frames(vpath, cel_fps, dur)
            elif stype == "keyframes":
                kf_imgs = [fit_4_3(Image.open(os.path.join(base_dir, p))) for p in shot["sources"]]
                scale0 = float(shot.get("scale_start", 1.0))
                scale1 = float(shot.get("scale_end", 1.02))
                raw_frames = []
                for i in range(n_frames):
                    p = (i // 2) / max(1, n_frames / 2)
                    k_idx = min(len(kf_imgs) - 1, int((i / max(1, n_frames)) * len(kf_imgs)))
                    raw_frames.append(zoom_pan(kf_imgs[k_idx], scale=scale0 + (scale1 - scale0) * p))
            elif stype == "black":
                raw_frames = [Image.new("RGB", (W, H), (12, 12, 12))] * n_frames
            elif stype == "title_card":
                chars = shot.get("vertical_chars", ["梦", "·", "壹"])
                sub_t = shot.get("sub_text", "")
                raw_frames = []
                for i in range(n_frames):
                    a = min(1.0, i / 10.0) * min(1.0, (n_frames - i) / 8.0)
                    raw_frames.append(render_title_card(chars, sub_t, alpha=max(0.0, a)))
            else:
                raise ValueError(f"未知镜头类型: {stype}")

            for i, fr in enumerate(raw_frames):
                if sub:
                    fr = draw_subtitle(fr, sub)
                final_im = apply_35mm_film_look(fr, global_idx, grain_sigma=grain_sigma)
                final_im.save(os.path.join(frames_dir, f"frame_{global_idx:05d}.png"))
                global_idx += 1

        cmd = ["ffmpeg", "-y", "-framerate", str(OUT_FPS), "-i", os.path.join(frames_dir, "frame_%05d.png")]
        audio_rel = cfg.get("audio_file")
        if audio_rel and os.path.exists(os.path.join(base_dir, audio_rel)):
            cmd += ["-i", os.path.join(base_dir, audio_rel), "-c:a", "aac", "-b:a", "160k", "-shortest"]
        cmd += ["-c:v", "libx264", "-preset", "medium", "-crf", "19", "-pix_fmt", "yuv420p", "-movflags", "+faststart", out_mp4]
        subprocess.run(cmd, check=True)
        print(f"全部完成！成片已导出：{out_mp4}（总帧数 {global_idx}，约 {global_idx/OUT_FPS:.1f} 秒）")


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--manifest", help="分镜总装配置文件 JSON 路径")
    ap.add_argument("--extract-sheet", help="仅执行多格动作表自动切格去白底")
    ap.add_argument("--rows", type=int, default=2)
    ap.add_argument("--cols", type=int, default=3)
    ap.add_argument("--out-dir", default="extracted_cels")
    args = ap.parse_args()
    if args.extract_sheet:
        extract_sprite_sheet(args.extract_sheet, args.rows, args.cols, args.out_dir)
    elif args.manifest:
        render_manifest(args.manifest)
    else:
        ap.print_help()
