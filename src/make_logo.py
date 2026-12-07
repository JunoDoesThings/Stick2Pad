# Stick2Pad logo (Metro style): square accent tile, trackpad ring, square stick knob pushed up-right.
from PIL import Image, ImageDraw
import math, sys
S = 1024
TILE, INK = (0x86, 0x65, 0x9E, 255), (0xE6, 0xBE, 0xEE, 255)

def draw(size_hint):
    small = size_hint <= 32
    im = Image.new("RGBA", (S, S), TILE)
    d = ImageDraw.Draw(im)
    c = S / 2
    r = S * (0.33 if small else 0.31)
    w = int(S * (0.085 if small else 0.06))
    d.ellipse((c - r, c - r, c + r, c + r), outline=INK, width=w)
    ang = math.radians(-45)
    kd = r * 0.40
    kx, ky = c + kd * math.cos(ang), c + kd * math.sin(ang)
    sw = int(S * (0.075 if small else 0.055))
    d.line((c, c, kx, ky), fill=INK, width=sw)
    kr = S * (0.085 if small else 0.065)
    d.rectangle((kx - kr, ky - kr, kx + kr, ky + kr), fill=INK)
    return im

out = sys.argv[1]
draw(512).resize((512, 512), Image.LANCZOS).save(out + "/stick2pad.png")
sizes = [16, 24, 32, 48, 64, 128, 256]
imgs = [draw(s).resize((s, s), Image.LANCZOS) for s in sizes]
imgs[-1].save(out + "/stick2pad.ico", sizes=[(s, s) for s in sizes], append_images=imgs[:-1])
print("ok")
