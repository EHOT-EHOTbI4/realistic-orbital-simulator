#!/usr/bin/env python3
"""Генератор локального рельефа стартового района (приполюсный участок).

Единый источник данных для визуала и физики:
- terrain_heightmap.bin — float32 LE, 513x513, row-major (z rows, x fastest),
  участок 4000x4000 м в локальных касательных координатах полюса +Y физики.
  Живёт в StreamingAssets (сырой файл): .bin в Resources плеер не импортирует.
  Загружается TerrainModel (C#): меш террейна и физика контакта берут
  высоты отсюда, поэтому картинка и коллизии не расходятся.
- terrain_albedo.png 2048² — биом (альпийская тундра), дороги и бетон
  рисуются прямо в текстуру по тем же координатам.
- terrain_normal.png 2048² — нормали по высоте текстуры + микрошум.

Детерминированно (фиксированный сид). Поля шума считаются в низком
разрешении и апсемплятся — иначе float64 2048² не влезает в память.
"""
import pathlib
import struct

import numpy as np
from PIL import Image

ROOT = pathlib.Path(__file__).resolve().parent.parent
DATA_DIR = ROOT / "Assets/StreamingAssets/Data"
TEX_DIR = ROOT / "Assets/_Project/Resources/Textures"

GRID = 513            # узлов сетки высоты
EXTENT = 4000.0       # метры, участок [-2000, 2000]
TEX = 2048
LOW = 512             # разрешение полей шума перед апсемплом


def f32(a):
    return a.astype(np.float32)


def smoothstep(edge0, edge1, x):
    t = np.clip((x - edge0) / (edge1 - edge0), 0.0, 1.0)
    return f32(t * t * (3.0 - 2.0 * t))


def value_noise(cells, shape, seed):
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


def fbm(cells, octaves, shape, seed):
    total = np.zeros(shape, dtype=np.float32)
    amp, norm = 1.0, 0.0
    cy, cx = cells
    for i in range(octaves):
        total += amp * value_noise((cy * (2 ** i), cx * (2 ** i)), shape, seed + i * 7919)
        norm += amp
        amp *= 0.55
    return total / norm


def ridged(cells, octaves, shape, seed):
    total = np.zeros(shape, dtype=np.float32)
    amp, norm = 1.0, 0.0
    cy, cx = cells
    for i in range(octaves):
        n = value_noise((cy * (2 ** i), cx * (2 ** i)), shape, seed + i * 104729)
        layer = 1.0 - np.abs(2.0 * n - 1.0)
        total += amp * layer * layer
        norm += amp
        amp *= 0.55
    return total / norm


def bilinear_resize(field, out_h, out_w):
    in_h, in_w = field.shape
    ys = np.linspace(0, in_h - 1, out_h)
    xs = np.linspace(0, in_w - 1, out_w)
    y0 = np.clip(np.floor(ys).astype(int), 0, in_h - 2)
    x0 = np.clip(np.floor(xs).astype(int), 0, in_w - 2)
    fy = (ys - y0)[:, None].astype(np.float32)
    fx = (xs - x0)[None, :].astype(np.float32)
    top = field[y0][:, x0] * (1 - fx) + field[y0][:, x0 + 1] * fx
    bot = field[y0 + 1][:, x0] * (1 - fx) + field[y0 + 1][:, x0 + 1] * fx
    return f32(top * (1 - fy) + bot * fy)


def build_heightmap():
    lin = np.linspace(-EXTENT / 2, EXTENT / 2, GRID).astype(np.float32)
    xs, zs = np.meshgrid(lin, lin)
    dist = np.sqrt(xs ** 2 + zs ** 2)

    base = (fbm((5, 5), 4, (GRID, GRID), 101) - 0.5) * 46.0
    hills = (fbm((16, 16), 4, (GRID, GRID), 202) - 0.5) * 34.0
    ridge = ridged((3, 3), 4, (GRID, GRID), 303)
    sector = fbm((2, 2), 3, (GRID, GRID), 404)
    mountain_mask = smoothstep(850.0, 1650.0, dist) * (0.45 + 0.75 * sector)
    mountains = np.power(np.clip(ridge - 0.18, 0.0, None) / 0.82, 1.35) * 560.0 * mountain_mask
    bowl = -14.0 * np.exp(-(((xs - 750.0) ** 2 + (zs - 950.0) ** 2) / (2 * 520.0 ** 2)))

    h = base + hills + mountains + bowl

    # Выравнивание под космодром: плато к нулю в радиусе ~260 м, переход к 430 м.
    plateau = 1.0 - smoothstep(260.0, 430.0, dist)
    h *= (1.0 - plateau)

    # У краёв участка высота сходится к сфере планеты (стык без обрыва).
    rim = smoothstep(1650.0, 1990.0, dist)
    h *= (1.0 - rim)
    # Низины не ниже сферы планеты; общий подъём +1.2 м — запас против
    # z-fighting на стыке с планетой на дистанции ~2 км при far=3.5e9
    # (mesh и физика берут одну высоту).
    h = np.maximum(h, 0.0) + np.float32(1.2)
    return f32(h)


ROADS = [
    ((0.0, 0.0), (-150.0, 120.0), 9.0),       # площадка -> VAB
    ((0.0, 0.0), (70.0, 1900.0), 8.0),        # площадка -> южные ворота
    ((-150.0, 120.0), (-420.0, 210.0), 7.0),  # VAB -> топливная ферма
]


def segment_distance(px, pz, ax, az, bx, bz):
    vx, vz = bx - ax, bz - az
    wx, wz = px - ax, pz - az
    length2 = vx * vx + vz * vz
    t = np.clip((wx * vx + wz * vz) / max(length2, 1e-9), 0.0, 1.0)
    dx = wx - t * vx
    dz = wz - t * vz
    return np.sqrt(dx * dx + dz * dz), t


def up(field):
    return bilinear_resize(field, TEX, TEX)


def box_blur(field, radius, passes=2):
    """Сепарабельный box blur с отражающими краями (cumsum, мало памяти)."""
    out = field
    for _ in range(passes):
        for axis in (0, 1):
            pad_width = [(0, 0), (0, 0)]
            pad_width[axis] = (radius, radius)
            padded = np.pad(out, pad_width, mode="reflect")
            csum = np.cumsum(padded, axis=axis)
            csum = np.pad(csum, [(1, 0) if i == axis else (0, 0) for i in range(2)], mode="constant")
            size = 2 * radius + 1
            hi = [slice(None), slice(None)]
            lo = [slice(None), slice(None)]
            hi[axis] = slice(size, None)
            lo[axis] = slice(0, -size)
            out = (csum[tuple(hi)] - csum[tuple(lo)]) / np.float32(size)
    return f32(out)


def build_textures(heights):
    h_tex = up(heights)
    lin = np.linspace(-EXTENT / 2, EXTENT / 2, TEX).astype(np.float32)
    xs, zs = np.meshgrid(lin, lin)
    dist = np.sqrt(xs ** 2 + zs ** 2)

    # Наклон считаем на грубой сетке 256 и размываем: сыпной склон 513-й
    # сетки рисует «кружевные» контуры скал (мелкие гребни шума).
    heights_low = bilinear_resize(heights, 256, 256)
    gy, gx = np.gradient(heights_low, EXTENT / 255.0)
    slope_low = f32(np.sqrt(gx ** 2 + gy ** 2))
    del gy, gx, heights_low
    slope = up(box_blur(slope_low, 5, passes=2))
    del slope_low
    lap = (np.roll(heights, 1, 0) + np.roll(heights, -1, 0) +
           np.roll(heights, 1, 1) + np.roll(heights, -1, 1) - 4 * heights)
    lap_up = box_blur(up(f32(lap)), 3, passes=1)
    del lap

    tone = up(fbm((24, 24), 5, (LOW, LOW), 505))
    detail = up(fbm((160, 160), 4, (LOW, LOW), 606))
    patch = up(fbm((7, 7), 4, (LOW, LOW), 909))
    moss_a = np.array([0.30, 0.35, 0.19], dtype=np.float32)
    moss_b = np.array([0.46, 0.43, 0.27], dtype=np.float32)
    img = moss_a[None, None, :] * (1 - tone[..., None]) + moss_b[None, None, :] * tone[..., None]
    img *= (0.90 + 0.18 * detail[..., None])
    del tone

    # Тёмные лесные участки в низинах по пятнам шума.
    forest = smoothstep(0.52, 0.68, patch) * (1.0 - smoothstep(18.0, 60.0, h_tex))
    forest_col = np.array([0.20, 0.29, 0.15], dtype=np.float32)
    img = img * (1 - forest[..., None] * 0.8) + forest_col[None, None, :] * (forest[..., None] * 0.8)
    del forest

    # Осыпи на средних высотах и пологих склонах.
    scree_band = smoothstep(80.0, 140.0, h_tex) * (1.0 - smoothstep(210.0, 260.0, h_tex))
    scree = scree_band * smoothstep(0.45, 0.75, patch) * (1.0 - smoothstep(0.45, 0.8, slope))
    scree_col = np.array([0.48, 0.44, 0.38], dtype=np.float32)
    img = img * (1 - scree[..., None] * 0.85) + scree_col[None, None, :] * (scree[..., None] * 0.85)
    del scree_band, scree

    gravel = np.array([0.47, 0.44, 0.38], dtype=np.float32)
    near = (1.0 - smoothstep(320.0, 620.0, dist)) * 0.85
    img = img * (1 - near[..., None]) + gravel[None, None, :] * near[..., None]
    del near

    # Скалы: широкая высотная полоса + размытый склон, границы крупными пятнами.
    height_rock = smoothstep(50.0, 160.0, h_tex + (patch - 0.5) * 110.0)
    slope_rock = smoothstep(0.28, 0.85, slope)
    rock_mix = np.clip(height_rock * 0.8 + slope_rock * 0.6 - 0.18, 0.0, 1.0)
    rock_mix = smoothstep(0.10, 0.80, rock_mix)
    rock = np.array([0.43, 0.41, 0.39], dtype=np.float32) * (0.88 + 0.22 * detail[..., None])
    img = img * (1 - rock_mix[..., None]) + rock * rock_mix[..., None]
    del rock_mix, rock, patch, height_rock, slope_rock

    snow_edge = 225.0 + (up(fbm((12, 12), 3, (LOW, LOW), 707)) - 0.5) * 60.0
    snow_mix = smoothstep(snow_edge, snow_edge + 60.0, h_tex) * (1.0 - smoothstep(0.65, 1.15, slope))
    img = img * (1 - snow_mix[..., None]) + np.float32(0.93) * snow_mix[..., None]
    del snow_edge, snow_mix

    # Мягкое затенение впадин по кривизне сетки высот.
    img *= np.clip(1.0 - lap_up * 0.010, 0.88, 1.03)[..., None]
    del lap_up

    # Край участка выцветает в тёмные тона долины (пятнами шума): яркая
    # белая полоса «льда» резала глаз отдельными осколками между пиками,
    # а далёкая сфера в освещении темнее — тёмный край с ней сливается.
    rim_fade = smoothstep(1700.0, 1995.0, dist)
    mottle = up(fbm((40, 40), 3, (LOW, LOW), 909))
    rim_col = np.array([0.33, 0.35, 0.26], dtype=np.float32) * (0.82 + 0.34 * mottle[..., None])
    img = img * (1 - rim_fade[..., None]) + rim_col * rim_fade[..., None]
    del rim_fade, mottle, rim_col

    flat_mask = np.zeros((TEX, TEX), dtype=np.float32)
    asphalt = np.array([0.145, 0.145, 0.15], dtype=np.float32)
    for (ax, az), (bx, bz), width in ROADS:
        d, t = segment_distance(xs, zs, ax, az, bx, bz)
        road = 1.0 - smoothstep(width * 0.5, width * 0.62, d)
        img = img * (1 - road[..., None]) + asphalt[None, None, :] * road[..., None]
        edge = np.clip(1.0 - np.abs(d - width * 0.42) / 0.35, 0.0, 1.0) * 0.7
        img = img * (1 - edge[..., None]) + np.float32(0.75) * edge[..., None]
        dash = (np.sin(t * 900.0) > 0.2) & (d < 0.3)
        img[dash] = img[dash] * 0.25 + np.array([0.85, 0.75, 0.2], dtype=np.float32) * 0.75
        flat_mask = np.maximum(flat_mask, road)
        del d, t, road, edge, dash

    concrete = np.array([0.60, 0.60, 0.585], dtype=np.float32) * (0.92 + 0.14 * detail[..., None])
    del detail
    apron = 1.0 - smoothstep(28.0, 30.0, dist)
    img = img * (1 - apron[..., None]) + concrete * apron[..., None]
    flat_mask = np.maximum(flat_mask, apron)
    vab_rect = ((np.abs(xs + 150.0) < 52.0) & (np.abs(zs - 120.0) < 38.0)).astype(np.float32)
    img = img * (1 - vab_rect[..., None]) + concrete * vab_rect[..., None]
    flat_mask = np.maximum(flat_mask, vab_rect)
    del apron, vab_rect, concrete

    ring = np.clip(1.0 - np.abs(dist - 21.0) / 0.5, 0.0, 1.0)
    img = img * (1 - ring[..., None]) + np.array([0.85, 0.65, 0.12], dtype=np.float32)[None, None, :] * ring[..., None]
    del ring, dist, xs, zs, slope

    micro = (up(fbm((220, 220), 3, (LOW, LOW), 808)) - 0.5) * np.float32(0.55)
    h_for_normal = h_tex + micro * (1.0 - flat_mask)
    del micro, flat_mask, h_tex
    gy2, gx2 = np.gradient(h_for_normal)
    strength = np.float32(2.0)
    nx = -gx2 * strength
    ny = -gy2 * strength
    nz = np.ones_like(nx)
    length = np.sqrt(nx ** 2 + ny ** 2 + nz ** 2)
    normal_img = np.stack([nx / length, ny / length, nz / length], axis=-1)
    return f32(img), f32(normal_img)


def build_detail_texture(heights):
    """Детальный оверлей центра участка: 2048² на 800×800 м (0.39 м/тексель).

    Базовая карта на 4000 м даёт ~2 м/тексель и вблизи выглядит мягкой;
    оверлей той же раскладки (дороги/бетон в тех же координатах) поверх
    неё резко поднимает детализацию у площадки. Края растворяются
    в альфе, поэтому шов с базовой картой не виден.
    """
    size = TEX
    extent = 800.0
    lin = np.linspace(-extent / 2, extent / 2, size).astype(np.float32)
    xs, zs = np.meshgrid(lin, lin)
    dist = np.sqrt(xs ** 2 + zs ** 2)

    tone = fbm((24, 24), 5, (size, size), 505)
    detail = fbm((160, 160), 4, (size, size), 606)
    patch = fbm((7, 7), 4, (size, size), 909)
    moss_a = np.array([0.30, 0.35, 0.19], dtype=np.float32)
    moss_b = np.array([0.46, 0.43, 0.27], dtype=np.float32)
    img = moss_a[None, None, :] * (1 - tone[..., None]) + moss_b[None, None, :] * tone[..., None]
    img *= (0.88 + 0.24 * detail[..., None])
    del tone

    gravel = np.array([0.47, 0.44, 0.38], dtype=np.float32) * (0.84 + 0.30 * detail[..., None])
    near = 1.0 - smoothstep(300.0, 520.0, dist)
    img = img * (1 - near[..., None] * 0.9) + gravel * (near[..., None] * 0.9)
    del near, gravel

    # Тёмные земляные пятна и зерно на уровне текселя.
    img *= (0.84 + 0.28 * patch[..., None])
    del patch, detail
    rng = np.random.default_rng(4242)
    img *= (0.93 + 0.14 * rng.random((size, size), dtype=np.float32)[..., None])

    asphalt = np.array([0.13, 0.13, 0.135], dtype=np.float32)
    for (ax, az), (bx, bz), width in ROADS:
        d, t = segment_distance(xs, zs, ax, az, bx, bz)
        road = 1.0 - smoothstep(width * 0.5, width * 0.62, d)
        img = img * (1 - road[..., None]) + asphalt[None, None, :] * road[..., None]
        track = np.clip(1.0 - np.abs(d - width * 0.24) / 0.4, 0.0, 1.0) * road * 0.35
        img *= (1.0 - track[..., None])
        edge = np.clip(1.0 - np.abs(d - width * 0.45) / 0.3, 0.0, 1.0) * 0.7
        img = img * (1 - edge[..., None]) + np.float32(0.75) * edge[..., None]
        dash = (np.sin(t * 900.0) > 0.2) & (d < 0.25)
        img[dash] = img[dash] * 0.2 + np.array([0.85, 0.75, 0.2], dtype=np.float32) * 0.8
        del d, t, road, track, edge, dash

    # Бетон площадки и VAB со швами плит: вблизи читаются как геометрия.
    concrete = np.array([0.60, 0.60, 0.585], dtype=np.float32)
    joint = np.zeros((size, size), dtype=np.float32)
    ring_line = np.clip(1.0 - np.abs(np.mod(dist, 5.0) - 2.5) / 0.18, 0.0, 1.0)
    ang = (np.arctan2(zs, xs) / (2.0 * np.pi)) % 1.0
    spoke_line = np.clip(1.0 - np.abs(np.mod(ang * 24.0, 1.0) - 0.5) / 0.06, 0.0, 1.0)
    joint = np.maximum(joint, np.maximum(ring_line, spoke_line) * 0.45)
    apron = 1.0 - smoothstep(28.0, 30.0, dist)
    conc = concrete[None, None, :] * (1.0 - joint[..., None])
    img = img * (1 - apron[..., None]) + conc * apron[..., None]
    del apron, conc, ring_line, spoke_line, ang

    grid_x = np.clip(1.0 - np.abs(np.mod(xs + 150.0, 8.0) - 4.0) / 0.25, 0.0, 1.0)
    grid_z = np.clip(1.0 - np.abs(np.mod(zs - 120.0, 8.0) - 4.0) / 0.25, 0.0, 1.0)
    vab_rect = ((np.abs(xs + 150.0) < 52.0) & (np.abs(zs - 120.0) < 38.0)).astype(np.float32)
    vab_conc = concrete[None, None, :] * (1.0 - np.maximum(grid_x, grid_z)[..., None] * 0.4)
    img = img * (1 - vab_rect[..., None]) + vab_conc * vab_rect[..., None]
    del vab_rect, vab_conc, grid_x, grid_z, joint, concrete

    ring = np.clip(1.0 - np.abs(dist - 21.0) / 0.4, 0.0, 1.0)
    img = img * (1 - ring[..., None]) + np.array([0.85, 0.65, 0.12], dtype=np.float32)[None, None, :] * ring[..., None]
    del ring, dist, xs, zs

    # Альфа: полная внутри, растворение у краёв квадрата.
    edge = extent / 2 - np.maximum(np.abs(lin[:, None]), np.abs(lin[None, :]))
    alpha = np.clip(edge / 90.0, 0.0, 1.0)
    alpha = alpha * alpha * (3.0 - 2.0 * alpha)
    rgba = np.concatenate([img, f32(alpha)[..., None]], axis=-1)
    return f32(np.clip(rgba, 0.0, 1.0))


def save_rgba(array, path):
    Image.fromarray(np.clip(array * 255.0, 0, 255).astype(np.uint8), "RGBA").save(path, optimize=True)


def save_rgb(array, path):
    Image.fromarray(np.clip(array * 255.0, 0, 255).astype(np.uint8), "RGB").save(path, optimize=True)


def main():
    DATA_DIR.mkdir(parents=True, exist_ok=True)
    TEX_DIR.mkdir(parents=True, exist_ok=True)
    heights = build_heightmap()

    bin_path = DATA_DIR / "terrain_heightmap.bin"
    with open(bin_path, "wb") as handle:
        handle.write(struct.pack(f"<{heights.size}f", *heights.ravel().tolist()))
    print(f"{bin_path}: {GRID}x{GRID} float32, min={heights.min():.1f} max={heights.max():.1f}")

    albedo, normals = build_textures(heights)
    save_rgb(albedo, TEX_DIR / "terrain_albedo.png")
    save_rgb(normals * 0.5 + 0.5, TEX_DIR / "terrain_normal.png")
    print("terrain_albedo.png / terrain_normal.png:", TEX)
    del albedo, normals

    detail = build_detail_texture(heights)
    save_rgba(detail, TEX_DIR / "terrain_detail.png")
    print("terrain_detail.png (800 m overlay):", detail.shape)


if __name__ == "__main__":
    main()
