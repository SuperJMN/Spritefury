"""Prepara los dibujos de un pack para la pulsera.

Uso: python3 dibujos.py CARPETA_DEL_PACK CARPETA_COMMON

El resultado contiene arte del pack: no se versiona ni se publica.
"""
import json
import math
import sys
from pathlib import Path
from PIL import Image, ImageDraw

pack, out = Path(sys.argv[1]), Path(sys.argv[2])
FRAMES, STEP = 10, 2
SCENE = (212, 286)
# Hueco para cada lado: delante el rival, detrás el jugador.
BOXES = {'front': (150, 140), 'back': (124, 112)}


def frames(sheet):
    a = json.loads(sheet.read_text())
    image = Image.open(sheet.with_suffix('.png')).convert('RGBA')
    w, h, columns = a['frameWidth'], a['frameHeight'], a['columns']
    return [image.crop((i % columns * w, i // columns * h, i % columns * w + w, i // columns * h + h)) for i in range(a['frameCount'])]


def difference(a, b):
    return sum(abs(x - y) for x, y in zip(a.tobytes(), b.tobytes()))


def loop(all_frames):
    """Tramo que cierra mejor el bucle sin quedarse quieto."""
    if len(all_frames) <= FRAMES * STEP:
        return [all_frames[i * len(all_frames) // FRAMES] for i in range(FRAMES)]
    small = [f.resize((max(1, f.width // 3), max(1, f.height // 3)), Image.BOX) for f in all_frames]
    best = None
    for s in range(len(small) - FRAMES * STEP):
        seam = difference(small[s], small[s + FRAMES * STEP])
        move = sum(difference(small[s + i * STEP], small[s + (i + 1) * STEP]) for i in range(FRAMES)) / FRAMES
        if move and (best is None or seam / move < best[0]):
            best = (seam / move, s)
    start = best[1] if best else 0
    return [all_frames[start + i * STEP] for i in range(FRAMES)]


def enlarge(image, factor):
    size = (round(image.width * factor), round(image.height * factor))
    if factor == int(factor):
        return image.resize(size, Image.NEAREST)
    return image.resize((image.width * 4, image.height * 4), Image.NEAREST).resize(size, Image.BOX)


def save(image, name):
    image.save(out / name, optimize=True)


def fit(image, box):
    image = image.crop(image.getbbox())
    k = min(box / image.width, box / image.height)
    k = int(k) if k >= 2 else k
    image = image.resize((max(1, round(image.width * k)), max(1, round(image.height * k))), Image.NEAREST if k == int(k) else Image.LANCZOS)
    result = Image.new('RGBA', (box, box))
    result.paste(image, ((box - image.width) // 2, (box - image.height) // 2))
    return result


sprites = {}
sheets = {}
for sheet in sorted(pack.glob('assets/*/*/front-anim.anim.json')):
    sheets.setdefault(sheet.parent.name, sheet.parent)
for number, (name, folder) in enumerate(sheets.items()):
    entry = [number]
    for side, (width, height) in BOXES.items():
        chosen = loop(frames(folder / f'{side}-anim.anim.json'))
        boxes = [f.getbbox() for f in chosen if f.getbbox()]
        area = (min(b[0] for b in boxes), min(b[1] for b in boxes), max(b[2] for b in boxes), max(b[3] for b in boxes))
        w, h = area[2] - area[0], area[3] - area[1]
        factor = next((k for k in (2, 1.5, 1) if w * k <= width and h * k <= height), min(width / w, height / h))
        for i, frame in enumerate(chosen):
            image = enlarge(frame.crop(area), factor)
            save(image, f'{side[0]}{number}-{i}.png')
        entry += image.size
    icon = folder / 'icon.png'
    if icon.exists():
        save(fit(Image.open(icon).convert('RGBA'), 48), f'i{number}.png')
    sprites[name] = entry

backgrounds = {}
for manifest in sorted(pack.rglob('pack.json')):
    definition = json.loads(manifest.read_text())
    assets = (definition.get('ruleset') or {}).get('assets') or definition.get('assets') or (definition.get('presentation') or {}).get('assets') or []
    for asset in assets:
        path = manifest.parent / asset.get('path', '')
        if asset.get('kind') != 'background' or not path.is_file() or asset['id'] in backgrounds:
            continue
        image = Image.open(path).convert('RGB')
        w, h = SCENE[0] // 2, SCENE[1] // 2
        scaled = image.resize((max(w, round(image.width * h / image.height)), h), Image.LANCZOS)
        left = (scaled.width - w) // 2
        image = scaled.crop((left, 0, left + w, h))
        for y in range(h):
            shade = .75 * min(1, (h - y) / 24)
            for x in range(w):
                image.putpixel((x, y), tuple(int(v * shade) for v in image.getpixel((x, y))))
        backgrounds[asset['id']] = len(backgrounds)
        save(image.resize(SCENE, Image.NEAREST), f'b{backgrounds[asset["id"]]}.png')

# Efectos: los del pack que se reconocen por su nombre y, para el resto, una esfera del color del tipo.
MOTIFS = {'electric': 'lightning-bolt', 'fire': 'fireball', 'water': 'water-drop', 'ice': 'icicle', 'rock': 'rock-5',
          'ground': 'rock-3', 'flying': 'feather', 'fighting': 'punch', 'steel': 'sword', 'golpe': 'slash', 'estado': 'star'}
ORBS = {'normal': '#d8d8c8', 'grass': '#74d14c', 'poison': '#b45fd0', 'psychic': '#ff6fa3', 'bug': '#b7cc2e', 'ghost': '#7d62c4',
        'dragon': '#6d5cff', 'dark': '#5d4b66', 'fairy': '#ff9ee0', 'fire': '#ff7b2e', 'water': '#4a9bff', 'electric': '#ffd52e',
        'ice': '#9be8ff', 'rock': '#c2a55a', 'ground': '#d8a65a', 'flying': '#a9b8ff', 'fighting': '#e0503c', 'steel': '#b9c3d4',
        'golpe': '#ffffff', 'estado': '#ffe98a'}


def orb(color):
    rgb = tuple(int(color[i:i + 2], 16) for i in (1, 3, 5))
    image = Image.new('RGBA', (72, 72))
    for y in range(72):
        for x in range(72):
            d = math.hypot(x - 35.5, y - 35.5) / 34
            if d < 1:
                k = max(0, 1 - d * 1.6)
                image.putpixel((x, y), tuple(int(c + (255 - c) * k) for c in rgb) + (int(255 * min(1, (1 - d) * 2)),))
    return image


for affinity, color in ORBS.items():
    motif = pack / 'assets/effects' / f'{MOTIFS.get(affinity)}.png'
    image = Image.open(motif).convert('RGBA') if motif.is_file() else None
    save(fit(image, 72) if image else orb(color), f'x-{affinity}.png')

(out / 'dibujos.js').write_text(
    '// Generado por dibujos.py\n'
    f'export const SPRITES = {json.dumps(sprites, separators=(",", ":"))}\n'
    f'export const FONDOS = {json.dumps(backgrounds, separators=(",", ":"))}\n'
    f'export const EFECTOS = {json.dumps(list(ORBS), separators=(",", ":"))}\n')

logo = Image.new('RGBA', (96, 96))
draw = ImageDraw.Draw(logo)
draw.ellipse((0, 0, 95, 95), fill='#2a1f5c')
draw.polygon([(56, 10), (24, 54), (45, 54), (38, 86), (72, 40), (51, 40)], fill='#ffcf33')
save(logo, 'logo.png')
print(f'{len(sprites)} combatientes, {len(backgrounds)} fondos, {sum(f.stat().st_size for f in out.glob("*.png")) // 1024} KB')
