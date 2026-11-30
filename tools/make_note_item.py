# Builds Assets/note_item.png: the page of the Slender note in the UV layout of the game's paper items
# (1024x1024, front of the sheet at x 0..800, back strip at x 800..1024).
import random, math, sys
from PIL import Image, ImageDraw, ImageFont, ImageFilter, ImageChops

S, FRONT = 1024, 800
rnd = random.Random(11)
out = sys.argv[1] if len(sys.argv) > 1 else "note_item.png"
font_file = sys.argv[2] if len(sys.argv) > 2 else "C:/Windows/Fonts/Inkfree.ttf"


def noise(scale, amp):
    small = Image.new("L", (max(2, S // scale), max(2, S // scale)))
    small.putdata([rnd.randint(128 - amp, 128 + amp) for _ in range(small.size[0] * small.size[1])])
    return small.resize((S, S), Image.BICUBIC)


crumple = ImageChops.add(noise(64, 26), noise(16, 22), 1, -128)
crumple = ImageChops.add(crumple, noise(4, 14), 1, -128)
creases = Image.new("L", (S, S), 128)
cd = ImageDraw.Draw(creases)
for _ in range(14):
    x0, y0 = rnd.randint(-200, S), rnd.randint(-200, S)
    a = rnd.uniform(0, math.pi)
    l = rnd.randint(250, 900)
    x1, y1 = x0 + math.cos(a) * l, y0 + math.sin(a) * l
    cd.line([(x0, y0), (x1, y1)], fill=175, width=2)
    cd.line([(x0 + 2, y0 + 2), (x1 + 2, y1 + 2)], fill=85, width=2)
creases = creases.filter(ImageFilter.GaussianBlur(1.4))
shade = ImageChops.add(crumple, creases, 1, -128)

base = (206, 178, 132)
paper = Image.new("RGB", (S, S), base)
px, sh = paper.load(), shade.load()
for y in range(S):
    for x in range(S):
        fx = x if x < FRONT else x - FRONT
        w = FRONT if x < FRONT else S - FRONT
        e = min(fx, y, w - 1 - fx, S - 1 - y)
        edge = max(0, 60 - e) * 0.9
        k = (sh[x, y] - 128) * 0.42 + rnd.randint(-4, 4) - edge
        px[x, y] = (int(base[0] + k), int(base[1] + k * 1.05), int(base[2] + k * 1.2))

stain = Image.new("L", (S, S), 0)
sd = ImageDraw.Draw(stain)
for _ in range(12):
    cx, cy, rr = rnd.randint(0, S), rnd.randint(0, S), rnd.randint(25, 110)
    sd.ellipse((cx - rr, cy - rr * 0.8, cx + rr, cy + rr * 0.8), fill=rnd.randint(20, 55))
for _ in range(3):
    cx, cy, rr = rnd.randint(60, FRONT - 60), rnd.randint(60, S - 60), rnd.randint(40, 70)
    sd.ellipse((cx - rr, cy - rr, cx + rr, cy + rr), outline=rnd.randint(50, 80), width=5)
stain = stain.filter(ImageFilter.GaussianBlur(14))
paper = Image.composite(Image.new("RGB", (S, S), (132, 96, 58)), paper, stain)

lines = Image.new("L", (S, S), 0)
ld = ImageDraw.Draw(lines)
for y in range(118, S - 30, 36):
    ld.line([(0, y), (S, y)], fill=120, width=2)
ld.line([(72, 0), (72, S)], fill=90, width=2)
lines = lines.filter(ImageFilter.GaussianBlur(0.6))
paper = Image.composite(Image.new("RGB", (S, S), (96, 120, 132)), paper, lines)

ink = Image.new("L", (S, S), 0)
idraw = ImageDraw.Draw(ink)


def scribble(x0, x1, y, rows=3):
    for r in range(rows):
        yy = y + r * 9
        pts, x = [], x0
        while x < x1:
            pts.append((x, yy + rnd.randint(-11, 11)))
            x += rnd.randint(7, 14)
        idraw.line(pts, fill=rnd.randint(215, 245), width=rnd.randint(4, 6))


def write(text, x, y, size, rot=1.6):
    f = ImageFont.truetype(font_file, size)
    layer = Image.new("L", (FRONT, size + 30), 0)
    ImageDraw.Draw(layer).text((x, 8), text, font=f, fill=rnd.randint(235, 255), stroke_width=2, stroke_fill=225)
    layer = layer.rotate(rnd.uniform(-rot, rot), resample=Image.BICUBIC)
    ink.paste(layer, (0, y), layer)
    return ImageDraw.Draw(Image.new("L", (1, 1))).textlength(text, font=f)


scribble(96, 700, 70)
scribble(96, 520, 96, 2)
y = 140
for t, size in [("HE WAS HERE BEFORE US.", 46), ("TALL.  NO FACE.", 46), ("THE STATIC COMES", 46), ("WHEN HE IS NEAR.", 46)]:
    write(t, 96 + rnd.randint(-6, 10), y, size)
    y += 58
y += 4
w = write("DON'T LOOK AT HIM", 92, y, 62, 1.0)
idraw.line([(96, y + 82), (96 + w, y + 78)], fill=240, width=6)
idraw.line([(110, y + 92), (90 + w, y + 90)], fill=230, width=4)
y += 104
for t in ["HE TAKES THEM UP", "INTO THE TREES."]:
    write(t, 96 + rnd.randint(-6, 10), y, 46)
    y += 58
scribble(96, 430, y + 16, 2)
w = write("HURT HIM AND HE WILL HUNT YOU", 96, y + 40, 40)

gy = S - 46
for i in range(11):
    x = 110 + i * 62 + rnd.randint(-12, 12)
    if 390 < x < 470:
        continue
    top = gy - rnd.randint(140, 190)
    for k in range(3):
        idraw.line([(x + k, gy), (x + rnd.randint(-3, 3), top)], fill=rnd.randint(170, 220), width=3)
    for b in range(7):
        by = top + 16 + b * 22
        idraw.line([(x, by), (x - 18 + b, by + 15)], fill=180, width=2)
        idraw.line([(x, by), (x + 18 - b, by + 15)], fill=180, width=2)
fx, fy = 430, gy
idraw.line([(fx - 8, fy), (fx - 3, fy - 112)], fill=250, width=6)
idraw.line([(fx + 8, fy), (fx + 3, fy - 112)], fill=250, width=6)
idraw.rectangle((fx - 12, fy - 192, fx + 12, fy - 108), fill=250)
idraw.ellipse((fx - 13, fy - 224, fx + 13, fy - 190), outline=250, width=5)
for s_ in (-1, 1):
    idraw.line([(fx + s_ * 11, fy - 186), (fx + s_ * 38, fy - 112), (fx + s_ * 48, fy - 44)], fill=245, width=5)
    for k in range(4):
        idraw.line([(fx + s_ * 48, fy - 44), (fx + s_ * (50 + k * 5), fy - 24 + k * 2)], fill=235, width=2)
for k in range(44):
    a = rnd.uniform(0, math.tau)
    r = rnd.uniform(30, 54)
    idraw.line([(fx + math.cos(a) * r, fy - 207 + math.sin(a) * r), (fx + math.cos(a) * (r + 8), fy - 207 + math.sin(a) * (r + 8))], fill=150, width=2)
sx = 250
idraw.ellipse((sx - 9, gy - 70, sx + 9, gy - 52), outline=225, width=3)
idraw.line([(sx, gy - 52), (sx, gy - 24)], fill=225, width=3)
idraw.line([(sx, gy - 24), (sx - 9, gy)], fill=225, width=3)
idraw.line([(sx, gy - 24), (sx + 9, gy)], fill=225, width=3)
idraw.line([(sx - 13, gy - 44), (sx + 13, gy - 44)], fill=225, width=3)

ink = ink.crop((0, 0, FRONT, S)).filter(ImageFilter.GaussianBlur(0.8))
full = Image.new("L", (S, S), 0)
full.paste(ink, (0, 0))
paper = Image.composite(Image.new("RGB", (S, S), (22, 40, 52)), paper, full)
paper.save(out)
print("ok", out)
