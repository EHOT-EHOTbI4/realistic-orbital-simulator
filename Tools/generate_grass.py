"""Текстура пучка травы для TerrainScatter: RGBA 256², прозрачный фон,
~900 травинок-многоугольников с градиентом затемнения книзу.
Запуск: python3 Tools/generate_grass.py
"""
import pathlib

import numpy as np
from PIL import Image, ImageDraw

ROOT = pathlib.Path(__file__).resolve().parent.parent
OUT = ROOT / "Assets/_Project/Resources/Textures/grass_blades.png"
SIZE = 256


def main():
    rng = np.random.default_rng(777)
    img = Image.new("RGBA", (SIZE, SIZE), (0, 0, 0, 0))
    draw = ImageDraw.Draw(img)

    for _ in range(900):
        x = float(rng.uniform(8, SIZE - 8))
        height = float(rng.uniform(120, 248))
        lean = float(rng.uniform(-42, 42))
        half_w = float(rng.uniform(1.6, 3.2))
        dry = rng.random() < 0.18
        if dry:
            r, g, b = 150 + rng.uniform(-25, 25), 128 + rng.uniform(-20, 20), 62 + rng.uniform(-15, 15)
        else:
            r, g, b = 62 + rng.uniform(-18, 30), 105 + rng.uniform(-25, 45), 42 + rng.uniform(-14, 22)
        color = (int(r), int(g), int(b), 255)
        mid_x = x + lean * 0.45
        mid_y = SIZE - height * 0.55
        tip_x = x + lean
        tip_y = SIZE - height
        bow = float(rng.uniform(-8, 8))
        points = [
            (x - half_w, SIZE),
            (x - half_w * 0.55, mid_y),
            (tip_x + bow, tip_y),
            (x + half_w * 0.55, mid_y),
            (x + half_w, SIZE),
        ]
        draw.polygon(points, fill=color)

    arr = np.asarray(img).astype(np.float32) / 255.0
    # Градиент: низ темнее (затенение у земли), верх ярче.
    shade = np.linspace(0.45, 1.08, SIZE, dtype=np.float32)[:, None, None]
    arr[..., :3] *= shade
    arr[..., 3] = np.clip(arr[..., 3] * 1.5, 0, 1)
    OUT.parent.mkdir(parents=True, exist_ok=True)
    Image.fromarray(np.clip(arr * 255, 0, 255).astype(np.uint8), "RGBA").save(OUT, optimize=True)
    print(f"{OUT}: {SIZE}x{SIZE} RGBA with alpha blades")


if __name__ == "__main__":
    main()
