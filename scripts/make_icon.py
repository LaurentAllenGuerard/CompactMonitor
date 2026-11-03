"""Draws the CompactPerf icon: a dark rounded tile with five bars in the series colors (CPU blue, memory
purple, disk green, network pink, GPU orange). Each size is laid out on its own pixel grid and rendered at
8x before downsampling, so the bars stay crisp at 16 px. Writes src/CompactPerf/Assets/app.ico (BMP entries
up to 128 px, PNG at 256 px, the mix every Windows shell reads) and app.png (256 px, for the Linux desktop
entry), plus a contact sheet in the given folder for a look.

    python scripts/make_icon.py [preview-folder]
"""
import os
import struct
import sys
from io import BytesIO

from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
ASSETS = os.path.join(HERE, "..", "src", "CompactPerf", "Assets")
COLORS = ["#1384ca", "#a86ffa", "#44ad49", "#ec5198", "#c98212"]
HEIGHTS = [0.55, 0.85, 0.40, 0.70, 1.00]
SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
SURFACE, RIM = "#202020", "#3d3d3a"


def geometry(size):
    """Bar width, gap, count and left/bottom margin in whole pixels of the target size."""
    bw = max(2, round(size / 8))
    gap = max(1, round(bw * 0.375))
    n = 5 if 5 * bw + 4 * gap <= size - 4 else 4
    used = n * bw + (n - 1) * gap
    margin = (size - used) // 2
    return bw, gap, n, margin


def render(size, ss=8):
    s = size * ss
    img = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    rim = max(1, round(size / 32)) * ss
    d.rounded_rectangle([0, 0, s - 1, s - 1], radius=s * 0.22, fill=RIM)
    d.rounded_rectangle([rim, rim, s - 1 - rim, s - 1 - rim], radius=s * 0.22 - rim, fill=SURFACE)
    bw, gap, n, margin = geometry(size)
    colors = COLORS if n == 5 else COLORS[:2] + COLORS[3:]
    heights = HEIGHTS if n == 5 else HEIGHTS[:2] + HEIGHTS[3:]
    max_h = size - 2 * margin
    bottom = size - margin
    for i, (color, frac) in enumerate(zip(colors, heights)):
        h = max(bw, round(frac * max_h))
        x0 = margin + i * (bw + gap)
        box = [x0 * ss, (bottom - h) * ss, (x0 + bw) * ss - 1, bottom * ss - 1]
        d.rounded_rectangle(box, radius=bw * ss / 2, fill=color)
    return img.resize((size, size), Image.LANCZOS)


def bmp_entry(img):
    """A 32-bit BITMAPINFOHEADER DIB with alpha, bottom-up, plus the 1-bit AND mask (1 = transparent)."""
    w, h = img.size
    px = img.load()
    rows = bytearray()
    mask = bytearray()
    stride = ((w + 31) // 32) * 4
    for y in range(h - 1, -1, -1):
        line = bytearray(stride)
        for x in range(w):
            r, g, b, a = px[x, y]
            rows += bytes((b, g, r, a))
            if a == 0:
                line[x // 8] |= 0x80 >> (x % 8)
        mask += line
    header = struct.pack("<IiiHHIIiiII", 40, w, h * 2, 1, 32, 0, len(rows) + len(mask), 0, 0, 0, 0)
    return header + rows + mask


def png_entry(img):
    buf = BytesIO()
    img.save(buf, format="PNG", optimize=True)
    return buf.getvalue()


def write_ico(path, images):
    entries = []
    for img in images:
        data = png_entry(img) if img.width >= 256 else bmp_entry(img)
        entries.append((img, data))
    offset = 6 + 16 * len(entries)
    out = bytearray(struct.pack("<HHH", 0, 1, len(entries)))
    for img, data in entries:
        w = 0 if img.width >= 256 else img.width
        h = 0 if img.height >= 256 else img.height
        out += struct.pack("<BBBBHHII", w, h, 0, 0, 1, 32, len(data), offset)
        offset += len(data)
    for _, data in entries:
        out += data
    with open(path, "wb") as f:
        f.write(out)


def contact_sheet(images, path):
    """Small sizes blown up 4x with nearest-neighbour next to the 256 at 1x, on a mid-grey and a dark strip."""
    cells = [(img, 4 if img.width <= 48 else 1) for img in images]
    width = sum(img.width * z + 12 for img, z in cells) + 12
    sheet = Image.new("RGBA", (width, 2 * 280), (0, 0, 0, 255))
    d = ImageDraw.Draw(sheet)
    d.rectangle([0, 0, width, 280], fill=(130, 130, 130, 255))
    d.rectangle([0, 280, width, 560], fill=(32, 32, 32, 255))
    for row in range(2):
        x = 12
        for img, z in cells:
            big = img.resize((img.width * z, img.height * z), Image.NEAREST)
            y = row * 280 + (280 - big.height) // 2
            sheet.alpha_composite(big, (x, y))
            x += big.width + 12
    sheet.save(path)


def main():
    os.makedirs(ASSETS, exist_ok=True)
    images = [render(s) for s in SIZES]
    write_ico(os.path.join(ASSETS, "app.ico"), images)
    images[-1].save(os.path.join(ASSETS, "app.png"), format="PNG", optimize=True)
    if len(sys.argv) > 1:
        contact_sheet(images, os.path.join(sys.argv[1], "icon_sheet.png"))
    ico = Image.open(os.path.join(ASSETS, "app.ico"))
    print("app.ico sizes:", sorted(ico.info.get("sizes", [])), "bytes:", os.path.getsize(os.path.join(ASSETS, "app.ico")))


if __name__ == "__main__":
    main()
