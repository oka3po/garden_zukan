"""アプリのアイコン（app.ico）を作る: python tools/make_icon.py"""
from PIL import Image, ImageDraw
import math

S = 1024
SIZES = [16, 24, 32, 48, 64, 128, 256]


def gradient_tile(top, bottom):
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    grad = Image.new("RGBA", (S, S))
    d = ImageDraw.Draw(grad)
    for y in range(S):
        t = y / (S - 1)
        d.line([(0, y), (S, y)], fill=tuple(int(top[i] + (bottom[i] - top[i]) * t) for i in range(3)) + (255,))
    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).rounded_rectangle([40, 40, S - 40, S - 40], radius=220, fill=255)
    img.paste(grad, (0, 0), mask)
    return img


def leaf(d, cx, cy, length, width, angle, fill, vein):
    # 葉（両端のとがった楕円）を angle 度に傾けて描く
    pts = []
    for i in range(0, 181):
        t = math.radians(i)
        x = -length / 2 * math.cos(t)
        y = -width / 2 * math.sin(t)
        pts.append((x, y))
    for i in range(0, 181):
        t = math.radians(i)
        x = length / 2 * math.cos(t)
        y = width / 2 * math.sin(t)
        pts.append((x, y))
    a = math.radians(angle)
    rot = [(cx + x * math.cos(a) - y * math.sin(a), cy + x * math.sin(a) + y * math.cos(a)) for x, y in pts]
    d.polygon(rot, fill=fill)
    p0 = (cx - length / 2 * math.cos(a), cy - length / 2 * math.sin(a))
    p1 = (cx + length / 2 * 0.8 * math.cos(a), cy + length / 2 * 0.8 * math.sin(a))
    d.line([p0, p1], fill=vein, width=18)


def main():
    img = gradient_tile((92, 196, 128), (28, 110, 70))
    d = ImageDraw.Draw(img)
    # 本（図鑑）
    d.rounded_rectangle([200, 560, 824, 840], radius=40, fill=(255, 255, 255, 235))
    d.rectangle([505, 560, 519, 840], fill=(28, 110, 70, 255))
    d.rounded_rectangle([250, 620, 470, 645], radius=12, fill=(160, 200, 175))
    d.rounded_rectangle([250, 680, 440, 705], radius=12, fill=(160, 200, 175))
    d.rounded_rectangle([555, 620, 775, 645], radius=12, fill=(160, 200, 175))
    d.rounded_rectangle([555, 680, 745, 705], radius=12, fill=(160, 200, 175))
    # 芽
    d.line([(512, 560), (512, 330)], fill=(240, 255, 245), width=30)
    leaf(d, 380, 330, 300, 150, -30, (240, 255, 245), (92, 196, 128))
    leaf(d, 640, 270, 340, 170, 210 - 180 - 20, (255, 255, 255), (92, 196, 128))
    img.save("app.ico", format="ICO", sizes=[(s, s) for s in SIZES])
    img.resize((256, 256), Image.LANCZOS).save("tools/icon_preview.png")
    print("wrote app.ico")


if __name__ == "__main__":
    main()
