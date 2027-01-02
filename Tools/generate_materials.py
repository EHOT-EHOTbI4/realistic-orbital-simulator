#!/usr/bin/env python3
"""PBR-наборы материалов (albedo/normal/metallicGloss) 512² для Built-in RP.

Единый подход Этапа A: одна и та же схема карт у зданий, техники и ракеты
(переезд на HDRP позже меняет только пайплайн, карты остаются).
metallicGloss: R = металличность, A = гладкость (1 - шероховатость) —
так читает Unity Standard shader.
Текстуры вешаются с MirroredRepeat, поэтому бесшовность не критична.
"""
import pathlib

import numpy as np
from PIL import Image

ROOT = pathlib.Path(__file__).resolve().parent.parent
TEX_DIR = ROOT / "Assets/_Project/Resources/Textures"
S = 1024


def f32(a):
    return a.astype(np.float32)


def smoothstep(e0, e1, x):
    t = np.clip((x - e0) / (e1 - e0), 0.0, 1.0)
    return f32(t * t * (3 - 2 * t))


def value_noise(cells, seed, shape=(S, S)):
    rng = np.random.default_rng(seed)
    gh, gw = shape
    cy, cx = cells
    grid = rng.random((cy + 1, cx + 1)).astype(np.float32)
    ys = np.linspace(0, cy, gh)
    xs = np.linspace(0, cx, gw)
    y0 = np.clip(np.floor(ys).astype(int), 0, cy - 1)
    x0 = np.clip(np.floor(xs).astype(int), 0, cx - 1)
    fy = (ys - y0)[:, None].astype(np.float32)
    fx = (xs - x0)[None, :].astype(np.float32)
    sy = fy * fy * (3 - 2 * fy)
    sx = fx * fx * (3 - 2 * fx)
    top = grid[y0][:, x0] * (1 - sx) + grid[y0][:, x0 + 1] * sx
    bot = grid[y0 + 1][:, x0] * (1 - sx) + grid[y0 + 1][:, x0 + 1] * sx
    return f32(top * (1 - sy) + bot * sy)


def fbm(cells, octaves, seed):
    total = np.zeros((S, S), dtype=np.float32)
    amp, norm = 1.0, 0.0
    cy, cx = cells
    for i in range(octaves):
        total += amp * value_noise((cy * (2 ** i), cx * (2 ** i)), seed + i * 7919)
        norm += amp
        amp *= 0.55
    return f32(total / norm)


def height_to_normal(height, strength):
    gy, gx = np.gradient(height)
    nx = -gx * strength
    ny = gy * strength  # строки изображения вниз, +v вверх
    nz = np.ones_like(nx)
    length = np.sqrt(nx ** 2 + ny ** 2 + nz ** 2)
    return np.stack([nx / length, ny / length, nz / length], axis=-1)


def save_rgb(array, name):
    path = TEX_DIR / name
    Image.fromarray(np.clip(array * 255.0, 0, 255).astype(np.uint8), "RGB").save(path, optimize=True)


def save_rgba(array, name):
    path = TEX_DIR / name
    Image.fromarray(np.clip(array * 255.0, 0, 255).astype(np.uint8), "RGBA").save(path, optimize=True)


def panel_height(cell=128, groove=0.55):
    """Высота обшивки: швы панелей и ряды заклёпок."""
    ys, xs = np.mgrid[0:S, 0:S]
    h = np.full((S, S), 0.6, dtype=np.float32)
    seam = np.maximum(1.0 - np.minimum(xs % cell, cell - xs % cell) / 1.1,
                      1.0 - np.minimum(ys % cell, cell - ys % cell) / 1.1)
    seam = np.clip(seam, 0, 1)
    h -= 0.8 * seam
    # Ряды заклёпок вдоль каждой панели + рамочные линии крупных секций.
    rivet = ((np.minimum(xs % cell, cell - xs % cell) < 3) &
             ((ys % 12) < 2)).astype(np.float32) * 0.30
    h += rivet
    frame = np.clip(1.0 - np.abs((ys % 256) - 128.0) / 2.0, 0, 1) * 0.12
    h -= frame
    return f32(h), seam


def painted(name, base_color, seed, metallic=0.08, smoothness=0.52, soot=False):
    height, seam = panel_height()
    grain = fbm((140, 140), 4, seed)
    height = height + (grain - 0.5) * 0.22
    streaks = fbm((3, 60), 3, seed + 7)
    grime = fbm((10, 10), 4, seed + 13)
    albedo = np.ones((S, S, 3), dtype=np.float32) * np.array(base_color, dtype=np.float32)
    albedo *= (0.94 + 0.10 * grain[..., None])
    albedo *= (1.0 - 0.28 * seam[..., None])
    albedo *= (1.0 - 0.40 * smoothstep(0.55, 0.85, grime)[..., None])
    albedo *= (1.0 - 0.22 * smoothstep(0.6, 0.9, streaks)[..., None])
    # Копоть двигательных отсеков: тёмные аморфные пятна + резкий нагар
    # у «горячих» материалов. Размытые пятна, блики выжигаются.
    soot_mask = 0.0
    if soot:
        soot_mask = smoothstep(0.52, 0.8, fbm((18, 18), 5, seed + 41))
        albedo *= (1.0 - 0.45 * soot_mask[..., None])
    rough = np.clip(1.0 - smoothness + 0.38 * smoothstep(0.5, 0.85, grime)
                    - 0.1 * (grain - 0.5) + 0.3 * soot_mask
                    - 0.15 * smoothstep(0.6, 0.9, streaks), 0.05, 1.0)
    gloss = np.stack([np.full((S, S), metallic, dtype=np.float32),
                      np.zeros((S, S), dtype=np.float32),
                      np.zeros((S, S), dtype=np.float32),
                      1.0 - rough], axis=-1)
    save_rgb(albedo, f"mat_{name}_albedo.png")
    save_rgb(height_to_normal(height, 1.9) * 0.5 + 0.5, f"mat_{name}_normal.png")
    save_rgba(gloss, f"mat_{name}_metallicgloss.png")
    print("mat", name)


def concrete(name, seed):
    height = fbm((70, 70), 5, seed)
    form = np.zeros((S, S), dtype=np.float32)
    ys, xs = np.mgrid[0:S, 0:S]
    form += np.clip(1.0 - np.minimum(ys % 128, 128 - ys % 128) / 2.0, 0, 1) * 0.5
    height = height * 0.7 + (1.0 - form) * 0.3
    stains = fbm((8, 8), 4, seed + 3)
    rust = smoothstep(0.78, 0.92, fbm((50, 50), 4, seed + 23))
    albedo = np.array([0.58, 0.58, 0.565], dtype=np.float32) * (0.86 + 0.24 * height[..., None])
    albedo *= (1.0 - 0.32 * smoothstep(0.55, 0.9, stains)[..., None])
    albedo = albedo * (1.0 - rust[..., None]) + \
        np.array([0.42, 0.27, 0.17], dtype=np.float32) * (rust[..., None] * 0.75)
    gloss = np.stack([np.zeros((S, S), dtype=np.float32)] * 3 +
                     [np.full((S, S), 0.22, dtype=np.float32) +
                      0.1 * (height - 0.5)], axis=-1)
    save_rgb(albedo, f"mat_{name}_albedo.png")
    save_rgb(height_to_normal(height, 1.1) * 0.5 + 0.5, f"mat_{name}_normal.png")
    save_rgba(gloss, f"mat_{name}_metallicgloss.png")
    print("mat", name)


def asphalt(name, seed):
    height = fbm((120, 120), 4, seed)
    chips = fbm((260, 260), 2, seed + 5)
    height = height * 0.8 + chips * 0.2
    albedo = np.array([0.16, 0.16, 0.165], dtype=np.float32) * (0.8 + 0.45 * height[..., None])
    gloss = np.stack([np.zeros((S, S), dtype=np.float32)] * 3 +
                     [np.full((S, S), 0.14, dtype=np.float32)], axis=-1)
    save_rgb(albedo, f"mat_{name}_albedo.png")
    save_rgb(height_to_normal(height, 1.3) * 0.5 + 0.5, f"mat_{name}_normal.png")
    save_rgba(gloss, f"mat_{name}_metallicgloss.png")
    print("mat", name)


def dark_metal(name, seed):
    ys, xs = np.mgrid[0:S, 0:S]
    brushing = np.sin(ys * 1.7 + fbm((4, 40), 3, seed) * 6.0) * 0.5 + 0.5
    height = fbm((30, 30), 4, seed) * 0.3 + brushing * 0.35
    scratches = smoothstep(0.82, 0.98, fbm((6, 90), 3, seed + 11))
    albedo = np.array([0.30, 0.32, 0.35], dtype=np.float32) * (0.8 + 0.35 * height[..., None])
    albedo = albedo * (1 - scratches[..., None]) + 0.55 * scratches[..., None]
    smooth = np.clip(0.45 + 0.25 * (brushing - 0.5) + 0.2 * scratches, 0.1, 0.9)
    gloss = np.stack([np.full((S, S), 0.88, dtype=np.float32),
                      np.zeros((S, S), dtype=np.float32),
                      np.zeros((S, S), dtype=np.float32),
                      smooth], axis=-1)
    save_rgb(albedo, f"mat_{name}_albedo.png")
    save_rgb(height_to_normal(height, 0.9) * 0.5 + 0.5, f"mat_{name}_normal.png")
    save_rgba(gloss, f"mat_{name}_metallicgloss.png")
    print("mat", name)


def rust_metal(name, seed):
    blotch = fbm((18, 18), 5, seed)
    rust = smoothstep(0.48, 0.72, blotch)
    pits = fbm((140, 140), 3, seed + 4)
    height = 0.55 - rust * 0.25 + (pits - 0.5) * 0.5 * rust + (fbm((80, 80), 3, seed + 9) - 0.5) * 0.15
    steel = np.array([0.36, 0.37, 0.38], dtype=np.float32)
    rust_col = np.array([0.42, 0.22, 0.10], dtype=np.float32) * (0.75 + 0.5 * pits[..., None])
    albedo = steel[None, None, :] * (1 - rust[..., None]) + rust_col * rust[..., None]
    metallic = 0.85 * (1 - rust) + 0.15 * rust
    smooth = 0.5 * (1 - rust) + 0.18 * rust
    gloss = np.stack([f32(metallic), np.zeros((S, S), dtype=np.float32),
                      np.zeros((S, S), dtype=np.float32), f32(smooth)], axis=-1)
    save_rgb(albedo, f"mat_{name}_albedo.png")
    save_rgb(height_to_normal(height, 1.5) * 0.5 + 0.5, f"mat_{name}_normal.png")
    save_rgba(gloss, f"mat_{name}_metallicgloss.png")
    print("mat", name)


def hazard(name, seed):
    ys, xs = np.mgrid[0:S, 0:S]
    stripe = (((xs + ys) // 32) % 2).astype(np.float32)
    wear = fbm((60, 60), 4, seed)
    yellow = np.array([0.85, 0.62, 0.10], dtype=np.float32)
    black = np.array([0.08, 0.08, 0.085], dtype=np.float32)
    albedo = yellow[None, None, :] * stripe[..., None] + black[None, None, :] * (1 - stripe[..., None])
    albedo *= (0.82 + 0.30 * wear[..., None])
    height = 0.55 + (wear - 0.5) * 0.25 + (stripe - 0.5) * 0.03
    gloss = np.stack([np.full((S, S), 0.12, dtype=np.float32),
                      np.zeros((S, S), dtype=np.float32),
                      np.zeros((S, S), dtype=np.float32),
                      np.full((S, S), 0.38, dtype=np.float32)], axis=-1)
    save_rgb(albedo, f"mat_{name}_albedo.png")
    save_rgb(height_to_normal(height, 0.8) * 0.5 + 0.5, f"mat_{name}_normal.png")
    save_rgba(gloss, f"mat_{name}_metallicgloss.png")
    print("mat", name)


def main():
    TEX_DIR.mkdir(parents=True, exist_ok=True)
    painted("painted_white", (0.88, 0.87, 0.84), seed=111)
    painted("painted_grey", (0.52, 0.55, 0.59), seed=222, metallic=0.25, smoothness=0.42)
    painted("signal_orange", (0.82, 0.36, 0.07), seed=888, metallic=0.05, smoothness=0.48)
    painted("heat_metal", (0.24, 0.20, 0.19), seed=999, metallic=0.85, smoothness=0.38, soot=True)
    painted("glass_dark", (0.05, 0.07, 0.10), seed=1212, metallic=0.10, smoothness=0.92)
    concrete("concrete", seed=333)
    asphalt("asphalt", seed=444)
    dark_metal("dark_metal", seed=555)
    rust_metal("rust_metal", seed=666)
    hazard("hazard", seed=777)


if __name__ == "__main__":
    main()
