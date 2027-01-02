#!/usr/bin/env python3
"""Генератор процедурных текстур планет (equirectangular) для OrbitalSimulator.

Детерминированно (фиксированные сиды): повторный запуск даёт те же PNG.
Шум тайлится по долготе (период по X), поэтому на сфере нет шва.
Выход: Assets/_Project/Resources/Textures/planet_earth.png (3072x1536),
planet_moon.png и planet_mars.png (1024x512).
"""
import pathlib

import numpy as np
from PIL import Image

OUT_DIR = pathlib.Path(__file__).resolve().parent.parent / \
    "Assets/_Project/Resources/Textures"


def fbm_tiling(width, height, base_cells, octaves, seed, anisotropy=1.0):
    """Значение шума/fBm с периодичностью по X (стык долготы незаметен)."""
    rng = np.random.default_rng(seed)
    total = np.zeros((height, width))
    amp = 1.0
    norm = 0.0
    xs_base = np.arange(width) / width
    ys_base = np.arange(height) / height
    for octave in range(octaves):
        cells_x = base_cells * (2 ** octave)
        cells_y = max(2, int(round(cells_x * 0.5 * anisotropy)))
        grid = rng.random((cells_y + 1, cells_x))
        xs = xs_base * cells_x
        ys = ys_base * cells_y
        x_floor = np.floor(xs).astype(int)
        x0 = x_floor % cells_x
        x1 = (x0 + 1) % cells_x
        fx = xs - x_floor
        y_floor = np.floor(ys).astype(int)
        y0 = np.clip(y_floor, 0, cells_y - 1)
        y1 = y0 + 1
        fy = ys - y_floor
        sx = fx * fx * (3.0 - 2.0 * fx)
        sy = fy * fy * (3.0 - 2.0 * fy)
        top = grid[y0][:, x0] * (1.0 - sx) + grid[y0][:, x1] * sx
        bot = grid[y1][:, x0] * (1.0 - sx) + grid[y1][:, x1] * sx
        layer = top * (1.0 - sy[:, None]) + bot * sy[:, None]
        total += amp * layer
        norm += amp
        amp *= 0.55
    return total / norm


def latitudes(height):
    """Широта в радианах для каждой строки equirectangular текстуры."""
    rows = np.arange(height)
    return (0.5 - (rows + 0.5) / height) * np.pi


def to_image(array_rgb):
    return Image.fromarray(
        np.clip(array_rgb * 255.0, 0, 255).astype(np.uint8), "RGB")


def f32(array):
    return array.astype(np.float32)


def earth_texture(width=3072, height=1536):
    lat = latitudes(height)[:, None] * np.ones((1, width))
    elev = fbm_tiling(width, height, 6, 7, seed=20261231)
    elev = np.power(elev, 1.25)
    detail = fbm_tiling(width, height, 48, 4, seed=777)
    sea = 0.46

    img = np.zeros((height, width, 3))
    ocean = elev < sea
    depth = np.clip((sea - elev) / sea, 0.0, 1.0)  # 0 у берега, 1 в глубине
    shallow = np.array([0.16, 0.42, 0.55])
    deep = np.array([0.02, 0.13, 0.35])
    ocean_col = shallow[None, None, :] * (1.0 - depth[..., None]) + \
        deep[None, None, :] * depth[..., None]
    ocean_col *= (0.92 + 0.16 * detail[..., None])
    img[ocean] = ocean_col[ocean]

    land = ~ocean
    h = np.clip((elev - sea) / (1.0 - sea), 0.0, 1.0)
    abs_lat = np.abs(np.degrees(lat))
    desert_band = np.exp(-((abs_lat - 28.0) / 13.0) ** 2)
    green = np.array([0.16, 0.38, 0.14])
    dry = np.array([0.72, 0.58, 0.34])
    boreal = np.array([0.30, 0.34, 0.18])
    land_col = green[None, None, :] * (1.0 - desert_band[..., None]) + \
        dry[None, None, :] * desert_band[..., None]
    boreal_mix = np.clip((abs_lat - 50.0) / 15.0, 0.0, 1.0)
    land_col = land_col * (1.0 - boreal_mix[..., None]) + \
        boreal[None, None, :] * boreal_mix[..., None]
    shade = 0.72 + 0.5 * h + 0.18 * (detail - 0.5)
    land_col *= shade[..., None]
    rock = np.array([0.45, 0.40, 0.34])
    rock_mix = np.clip((h - 0.55) / 0.3, 0.0, 1.0)
    land_col = land_col * (1.0 - rock_mix[..., None]) + \
        rock[None, None, :] * rock_mix[..., None]
    snow = np.clip((h - 0.78) / 0.12, 0.0, 1.0)
    land_col = land_col * (1.0 - snow[..., None]) + 0.92 * snow[..., None]
    ice_edge = 66.0 + 8.0 * (detail - 0.5)
    ice = np.clip((abs_lat - ice_edge) / 6.0, 0.0, 1.0)
    land_col = land_col * (1.0 - ice[..., None]) + 0.95 * ice[..., None]
    img[land] = land_col[land]

    # Полярные шапки поверх океана.
    ice_sea = np.clip((abs_lat - (70.0 + 4.0 * (detail - 0.5))) / 5.0, 0.0, 1.0)
    img = img * (1.0 - ice_sea[..., None]) + 0.93 * ice_sea[..., None]

    # Облачные полосы, «запечённые» в альбедо (плюс отдельная облачная
    # сфера в рантайме: здесь лёгкая основа, сверху живой слой).
    clouds = fbm_tiling(width, height, 10, 6, seed=4242, anisotropy=2.4)
    cloud_alpha = np.clip((clouds - 0.52) / 0.30, 0.0, 1.0) * 0.45
    img = img * (1.0 - cloud_alpha[..., None]) + 1.0 * cloud_alpha[..., None]

    # Маски для вспомогательных карт: океан (блик солнца) и лёд.
    ocean_mask = f32(ocean)
    ice_mask = f32(np.clip((abs_lat - 68.0) / 8.0, 0.0, 1.0))
    return to_image(img), ocean_mask, ice_mask


def earth_gloss(ocean_mask, ice_mask):
    """metallicGloss-карта Земли 1024x512: A = гладкость (океан глянцевый)."""
    small = Image.fromarray(
        np.clip(ocean_mask * 255.0, 0, 255).astype(np.uint8), "L"
    ).resize((1024, 512), Image.BILINEAR)
    ocean = np.asarray(small, dtype=np.float32) / 255.0
    small_ice = Image.fromarray(
        np.clip(ice_mask * 255.0, 0, 255).astype(np.uint8), "L"
    ).resize((1024, 512), Image.BILINEAR)
    ice = np.asarray(small_ice, dtype=np.float32) / 255.0
    smoothness = np.clip(ocean * 0.68 + ice * 0.12 + 0.02, 0.0, 1.0)
    gloss = np.zeros((512, 1024, 4), dtype=np.float32)
    gloss[..., 0] = 0.02  # диэлектрик: блику достаточно гладкости
    gloss[..., 3] = smoothness
    return gloss


def box_blur(field, radius, passes=1):
    """Сепарабельный box blur с отражающими краями (для карт-масок)."""
    out = field
    for _ in range(passes):
        for axis in (0, 1):
            pad_width = [(0, 0), (0, 0)]
            pad_width[axis] = (radius, radius)
            padded = np.pad(out, pad_width, mode="reflect")
            csum = np.cumsum(padded, axis=axis)
            csum = np.pad(csum,
                          [(1, 0) if i == axis else (0, 0) for i in range(2)],
                          mode="constant")
            size = 2 * radius + 1
            hi = [slice(None), slice(None)]
            lo = [slice(None), slice(None)]
            hi[axis] = slice(size, None)
            lo[axis] = slice(0, -size)
            out = (csum[tuple(hi)] - csum[tuple(lo)]) / np.float32(size)
    return f32(out)


def cloud_sphere_texture(width=2048, height=1024):
    """Альфа-текстура глобальной облачной оболочки (RGBA, белая).

    Крупные когерентные циклонические массы: низкочастотный fBm с высоким
    числом октав и мягким порогом — у краёв масс диффузный переход, внутри
    — лёгкая волокнистость. Мелкий «конфетти»-шум запрещён: с орбиты
    посыпался пиксельной мозаикой по всей планете.
    """
    systems = fbm_tiling(width, height, 4, 6, seed=31337, anisotropy=1.6)
    filaments = fbm_tiling(width, height, 9, 5, seed=31338, anisotropy=2.2)
    field = systems * 0.78 + filaments * 0.22
    # Полосатость по широтам: ITCZ и субтропические пояса.
    lat = np.abs(latitudes(height)[:, None])
    bands = 0.72 + 0.28 * np.cos(lat * np.pi * 2.4)
    field = field * bands
    mass = smoothstep_np(0.42, 0.60, field)
    body = smoothstep_np(0.35, 0.70, filaments) * 0.30
    alpha = np.clip(mass * (0.55 + body) + body * mass * 0.3, 0.0, 1.0) * 0.78
    shade = (0.94 + 0.06 * filaments)[..., None]
    img = np.ones((height, width, 3), dtype=np.float32) * shade
    rgba = np.concatenate([img, f32(alpha)[..., None]], axis=-1)
    return Image.fromarray(
        np.clip(rgba * 255.0, 0, 255).astype(np.uint8), "RGBA"
    )


def smoothstep_np(edge0, edge1, x):
    t = np.clip((x - edge0) / (edge1 - edge0), 0.0, 1.0)
    return f32(t * t * (3.0 - 2.0 * t))


def moon_texture(width=1024, height=512):
    base = fbm_tiling(width, height, 8, 7, seed=1917)
    maria = fbm_tiling(width, height, 3, 4, seed=5150)
    img = np.zeros((height, width, 3))
    grey = 0.42 + 0.30 * base - 0.16 * np.clip((0.55 - maria) / 0.3, 0.0, 1.0)
    img[:] = grey[..., None]
    rng = np.random.default_rng(31337)
    for _ in range(420):
        cx = int(rng.integers(0, width))
        cy = int(rng.integers(0, height))
        r = int(rng.integers(2, 15))
        x0, x1 = max(0, cx - r - 2), min(width, cx + r + 3)
        y0, y1 = max(0, cy - r - 2), min(height, cy + r + 3)
        ys, xs = np.mgrid[y0:y1, x0:x1]
        # Горизонтальная метрика с учётом долготной периодичности грубо
        # игнорируется у краёв: кратеры у шва урезаются, что незаметно
        # на серой поверхности при масштабе Луны.
        d = np.sqrt((xs - cx) ** 2 + (ys - cy) ** 2)
        patch = grey[y0:y1, x0:x1]
        patch = np.where(d < r, patch * 0.78, patch)
        patch = np.where((d >= r) & (d < r + 1.6), patch * 1.18, patch)
        grey[y0:y1, x0:x1] = patch
    img[:] = grey[..., None]
    return to_image(img)


def mars_texture(width=1024, height=512):
    lat = latitudes(height)[:, None] * np.ones((1, width))
    base = fbm_tiling(width, height, 7, 7, seed=60606)
    detail = fbm_tiling(width, height, 40, 4, seed=1212)
    dark = np.array([0.38, 0.20, 0.12])
    bright = np.array([0.78, 0.42, 0.22])
    dust = np.array([0.85, 0.55, 0.32])
    t = np.clip(base * 1.15 - 0.08, 0.0, 1.0)
    img = dark[None, None, :] * (1.0 - t[..., None]) + \
        bright[None, None, :] * t[..., None]
    dust_mix = np.clip((detail - 0.62) / 0.25, 0.0, 1.0)
    img = img * (1.0 - dust_mix[..., None]) + dust[None, None, :] * dust_mix[..., None]
    shade = 0.85 + 0.3 * detail
    img *= shade[..., None]
    abs_lat = np.abs(np.degrees(lat))
    cap = np.clip((abs_lat - (68.0 + 9.0 * (detail - 0.5))) / 7.0, 0.0, 1.0)
    img = img * (1.0 - cap[..., None]) + 0.95 * cap[..., None]
    return to_image(img)


def starfield_texture(width=2048, height=1024):
    """Звёздное поле для скайбокса: чёрный космос, Млечный Путь, ~7000 звёзд."""
    img = np.zeros((height, width, 3))
    img[:] = (0.004, 0.005, 0.009)

    # Полоса Млечного Пути вдоль большого круга с нормалью n.
    xs = (np.arange(width) / width) * 2.0 * np.pi - np.pi
    ys = (0.5 - (np.arange(height) + 0.5) / height) * np.pi
    lon, lat = np.meshgrid(xs, ys)
    dx = np.cos(lat) * np.cos(lon)
    dy = np.sin(lat)
    dz = np.cos(lat) * np.sin(lon)
    normal = np.array([0.45, 0.75, 0.49])
    normal /= np.linalg.norm(normal)
    band_coord = dx * normal[0] + dy * normal[1] + dz * normal[2]
    band = np.exp(-((band_coord / 0.20) ** 2))
    glow = fbm_tiling(width, height, 5, 6, seed=8080)
    glow2 = fbm_tiling(width, height, 24, 4, seed=8081)
    band_light = band * (0.25 + 0.75 * glow) * (0.7 + 0.5 * glow2)
    img[:, :, 0] += band_light * 0.10
    img[:, :, 1] += band_light * 0.12
    img[:, :, 2] += band_light * 0.17

    # Звёзды: равномерные точки на сфере, сплат с переносом по X (шов
    # долготы). Звезда — 1-2 тексела с крутым спадом: широкие гауссовы
    # кляксы на скриншотах выглядели как боке, а не как звёзды.
    rng = np.random.default_rng(20261231)
    count = 9000
    star_lon = rng.random(count) * 2.0 * np.pi
    star_lat = np.arcsin(rng.uniform(-1.0, 1.0, count))
    bright = rng.power(0.35, count)
    warmth = rng.random(count)
    for i in range(count):
        u = (star_lon[i] / (2.0 * np.pi) * width) % width
        v = (0.5 - star_lat[i] / np.pi) * height
        b = 0.30 + 1.25 * bright[i]
        if bright[i] < 0.55:
            radius = 0.8
        elif bright[i] < 0.88:
            radius = 1.3
        else:
            radius = 2.2
        x0 = int(u - 2 * radius - 1)
        x1 = int(u + 2 * radius + 2)
        y0 = max(0, int(v - 2 * radius - 1))
        y1 = min(height, int(v + 2 * radius + 2))
        if y1 <= y0:
            continue
        color = np.array([1.0, 0.97 - 0.12 * warmth[i], 0.92 - 0.30 * warmth[i]])
        for yy in range(y0, y1):
            for xx in range(x0, x1):
                d2 = ((xx + 0.5 - u) ** 2 + (yy + 0.5 - v) ** 2) / (radius ** 2)
                if d2 > 4.0:
                    continue
                falloff = np.exp(-d2 * 3.0)
                img[yy, xx % width] += color * b * falloff
    return to_image(img)


def city_lights(ocean_mask, width=1024, height=512):
    """Карта ночных огней городов (RGB, чёрный фон, тёплые кластеры).

    Города привязаны к береговым линиям (суша рядом с океаном), редкие
    внутренние — по пятнам шума. Мягкое гало + яркое ядро, без
    однопиксельного «снега».
    """
    small = Image.fromarray(
        np.clip(ocean_mask * 255.0, 0, 255).astype(np.uint8), "L"
    ).resize((width, height), Image.BILINEAR)
    ocean = np.asarray(small, dtype=np.float32) / 255.0

    # Прибрежная полоса: океан, размытый на 6-12 текселей, рядом с сушей.
    ocean_dil = box_blur(ocean, 6, passes=2)
    coast = np.clip(ocean_dil * (1.0 - ocean), 0.0, 1.0)
    inland_bias = fbm_tiling(width, height, 8, 4, seed=9091)
    weight = coast * 0.85 + smoothstep_np(0.62, 0.8, inland_bias) * 0.15
    flat = weight.ravel()
    # Запрет городов у полюсов (лёд).
    lat_rows = np.abs(latitudes(height))[:, None] * np.ones((1, width))
    flat_weight = (weight * (1.0 - np.clip((lat_rows - 62.0) / 8.0, 0.0, 1.0))).ravel()
    del flat

    rng = np.random.default_rng(4321)
    img = np.zeros((height, width, 3), dtype=np.float32)
    for _ in range(170):
        # Выбор точки пропорционально весу (2 попытки).
        idx = None
        for _try in range(4):
            pick = rng.integers(0, flat_weight.size)
            if flat_weight[pick] > 0.25:
                idx = pick
                break
        if idx is None:
            continue
        cy, cx = divmod(int(idx), width)
        size = int(rng.integers(6, 26))
        intensity = 0.5 + 0.5 * rng.random()
        warm = 0.75 + 0.25 * rng.random()
        for _b in range(int(size * 0.6)):
            bx = (cx + int(rng.normal(0, size * 0.4))) % width
            by = int(np.clip(cy + rng.normal(0, size * 0.35), 0, height - 1))
            blob = size * (0.25 + 0.5 * rng.random())
            b = intensity * (0.4 + 0.6 * rng.random())
            color = np.array([1.0, 0.78 * warm + 0.1, 0.45 * warm], dtype=np.float32)
            r = int(blob) + 2
            for yy in range(max(0, by - r), min(height, by + r + 1)):
                for xx in range(bx - r, bx + r + 1):
                    d2 = ((xx + 0.5 - bx) ** 2 + (yy + 0.5 - by) ** 2) / (blob * blob + 1e-6)
                    if d2 > 3.0:
                        continue
                    img[yy, xx % width] += color * b * np.exp(-d2 * 2.0)
    img = np.clip(img, 0.0, 1.0)
    return Image.fromarray(
        np.clip(img * 255.0, 0, 255).astype(np.uint8), "RGB")


def main():
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    earth, ocean_mask, ice_mask = earth_texture()
    jobs = [
        ("planet_earth.png", earth),
        ("planet_moon.png", moon_texture()),
        ("planet_mars.png", mars_texture()),
        ("sky_stars.png", starfield_texture()),
    ]
    for name, image in jobs:
        path = OUT_DIR / name
        image.save(path, optimize=True)
        print(f"{path}: {image.size[0]}x{image.size[1]}")

    gloss_path = OUT_DIR / "planet_earth_gloss.png"
    Image.fromarray(
        np.clip(earth_gloss(ocean_mask, ice_mask) * 255.0, 0, 255)
        .astype(np.uint8), "RGBA"
    ).save(gloss_path, optimize=True)
    print(f"{gloss_path}: 1024x512")

    clouds_path = OUT_DIR / "planet_clouds.png"
    cloud_sphere_texture().save(clouds_path, optimize=True)
    print(f"{clouds_path}: 1024x512")

    lights_path = OUT_DIR / "planet_lights.png"
    city_lights(ocean_mask).save(lights_path, optimize=True)
    print(f"{lights_path}: 1024x512")


if __name__ == "__main__":
    main()
