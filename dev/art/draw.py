#!/usr/bin/env python3
"""Draws every picture the mod uses. Needs only Python itself.

    python3 dev/art/draw.py            writes 1.7/Textures and About
    python3 dev/art/draw.py sheet.png  also puts them all in one picture to look at
"""
import math
import os
import struct
import sys
import zlib

ROOT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..")

INK = (28, 30, 34)
STEEL_LIGHT, STEEL, STEEL_DARK = (150, 156, 163), (112, 118, 126), (78, 83, 91)
PANEL, SLOT = (56, 60, 67), (36, 39, 45)
CYAN, CYAN_DARK = (104, 224, 236), (32, 108, 124)
ORANGE, GREEN, GOLD, ICE = (236, 150, 62), (120, 220, 130), (222, 184, 92), (190, 238, 255)


class Canvas:
    def __init__(self, width, height=None):
        self.w, self.h = width, height or width
        self.px = [[0.0, 0.0, 0.0, 0.0] for _ in range(self.w * self.h)]

    def blend(self, i, color, alpha):
        if alpha <= 0:
            return
        p = self.px[i]
        out = alpha + p[3] * (1 - alpha)
        for k in range(3):
            p[k] = (color[k] * alpha + p[k] * p[3] * (1 - alpha)) / out
        p[3] = out

    def shape(self, distance, box, fill, outline=0.0, ink=INK, alpha=1.0):
        """Fills where distance(x, y) is negative. fill is a color, or two for a gradient from top to bottom.
        The outline lies inside the shape."""
        x0, y0, x1, y1 = box
        top, bottom = fill if isinstance(fill[0], tuple) else (fill, fill)
        for y in range(max(0, int(y0) - 1), min(self.h, int(y1) + 2)):
            t = min(1.0, max(0.0, (y + 0.5 - y0) / max(1.0, y1 - y0)))
            color = tuple(a + (b - a) * t for a, b in zip(top, bottom))
            for x in range(max(0, int(x0) - 1), min(self.w, int(x1) + 2)):
                d = distance(x + 0.5, y + 0.5)
                cover = min(1.0, max(0.0, 0.5 - d))
                if cover == 0:
                    continue
                c = color
                if outline:
                    line = min(1.0, max(0.0, d + outline + 0.5))
                    c = tuple(a + (b - a) * line for a, b in zip(color, ink))
                self.blend(y * self.w + x, c, cover * alpha)

    def rect(self, x0, y0, x1, y1, fill, radius=0.0, outline=0.0, ink=INK, alpha=1.0):
        cx, cy, hw, hh = (x0 + x1) / 2, (y0 + y1) / 2, (x1 - x0) / 2 - radius, (y1 - y0) / 2 - radius

        def distance(x, y):
            dx, dy = abs(x - cx) - hw, abs(y - cy) - hh
            return math.hypot(max(dx, 0), max(dy, 0)) + min(max(dx, dy), 0) - radius
        self.shape(distance, (x0, y0, x1, y1), fill, outline, ink, alpha)

    def circle(self, cx, cy, r, fill, outline=0.0, ink=INK, alpha=1.0):
        self.shape(lambda x, y: math.hypot(x - cx, y - cy) - r, (cx - r, cy - r, cx + r, cy + r), fill, outline, ink, alpha)

    def poly(self, points, fill, outline=0.0, ink=INK, alpha=1.0):
        edges = list(zip(points, points[1:] + points[:1]))

        def distance(x, y):
            best, inside = 1e9, False
            for (ax, ay), (bx, by) in edges:
                ex, ey = bx - ax, by - ay
                t = min(1.0, max(0.0, ((x - ax) * ex + (y - ay) * ey) / (ex * ex + ey * ey)))
                best = min(best, math.hypot(x - ax - t * ex, y - ay - t * ey))
                if (ay > y) != (by > y) and x < ex * (y - ay) / ey + ax:
                    inside = not inside
            return -best if inside else best
        xs, ys = [p[0] for p in points], [p[1] for p in points]
        self.shape(distance, (min(xs), min(ys), max(xs), max(ys)), fill, outline, ink, alpha)

    def glow(self, cx, cy, r, color, strength=0.5):
        for y in range(max(0, int(cy - r)), min(self.h, int(cy + r) + 1)):
            for x in range(max(0, int(cx - r)), min(self.w, int(cx + r) + 1)):
                d = math.hypot(x + 0.5 - cx, y + 0.5 - cy) / r
                i = y * self.w + x
                # Only lights up what is already drawn, so sprites keep clean edges.
                if d < 1 and self.px[i][3] > 0.99:
                    self.blend(i, color, strength * (1 - d) ** 2)

    def paste(self, other, x0, y0, scale=1.0):
        """Scales down by averaging, which is all it's used for."""
        for y in range(int(other.h * scale)):
            for x in range(int(other.w * scale)):
                ax, bx = int(x / scale), max(int(x / scale) + 1, int((x + 1) / scale))
                ay, by = int(y / scale), max(int(y / scale) + 1, int((y + 1) / scale))
                cells = [other.px[j * other.w + i] for j in range(ay, min(by, other.h)) for i in range(ax, min(bx, other.w))]
                a = sum(p[3] for p in cells)
                tx, ty = int(x0) + x, int(y0) + y
                if a and 0 <= tx < self.w and 0 <= ty < self.h:
                    self.blend(ty * self.w + tx, tuple(sum(p[k] * p[3] for p in cells) / a for k in range(3)), a / len(cells))

    def save(self, path):
        full = os.path.join(ROOT, path)
        os.makedirs(os.path.dirname(full), exist_ok=True)
        rows = bytearray()
        for y in range(self.h):
            rows.append(0)
            for p in self.px[y * self.w:(y + 1) * self.w]:
                rows += bytes(min(255, max(0, round(v))) for v in (p[0], p[1], p[2], p[3] * 255))

        def chunk(kind, data):
            return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))
        with open(full, "wb") as f:
            f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">2I5B", self.w, self.h, 8, 6, 0, 0, 0))
                    + chunk(b"IDAT", zlib.compress(bytes(rows), 9)) + chunk(b"IEND", b""))


def cabinet(c, x0, y0, x1, y1, top):
    """A box seen from the front and above: a light lid above a darker front."""
    c.rect(x0, y0, x1, y1, (STEEL, STEEL_DARK), 10, 5)
    c.rect(x0, y0, x1, y0 + top, (STEEL_LIGHT, (134, 140, 148)), 10, 5)
    c.rect(x0 + 5, y0 + top - 5, x1 - 5, y0 + top, INK)


def vents(c, x0, y0, x1, count, step):
    for i in range(count):
        c.rect(x0, y0 + i * step, x1, y0 + i * step + step * 0.45, SLOT, 2)


def rack(side):
    c = Canvas(256)
    x0, x1 = (40, 216) if side != "east" else (52, 204)
    cabinet(c, x0, 22, x1, 232, 46)
    if side == "south":
        c.rect(54, 78, 202, 220, SLOT, 6, 3)
        for i in range(4):
            y = 84 + i * 33
            c.rect(60, y, 196, y + 28, ((96, 102, 110), (72, 77, 85)), 4, 3)
            c.rect(68, y + 10, 140, y + 18, PANEL, 3)
            c.rect(152, y + 9, 186, y + 19, CYAN, 3)
            c.glow(169, y + 14, 26, CYAN, 0.55)
    elif side == "north":
        c.rect(58, 82, 198, 218, ((92, 97, 105), (70, 75, 83)), 5, 3)
        vents(c, 74, 96, 182, 5, 15)
        c.rect(108, 184, 148, 206, SLOT, 4, 3)
        c.circle(128, 195, 5, CYAN)
    else:
        c.rect(66, 82, 190, 218, ((98, 103, 111), (74, 79, 87)), 5, 3)
        vents(c, 82, 98, 174, 3, 15)
        c.rect(196, 84, 201, 214, CYAN_DARK, 2)
    c.rect(x0 + 18, 34, x1 - 18, 38, (170, 176, 182), 2)
    return c


def terminal(side):
    c = Canvas(256)
    if side == "south":
        cabinet(c, 48, 132, 208, 232, 38)
        c.rect(66, 182, 190, 220, PANEL, 5, 3)
        c.rect(78, 196, 150, 206, SLOT, 3)
        c.circle(172, 201, 6, ORANGE, 2)
        c.rect(112, 112, 144, 146, STEEL_DARK, 2, 4)
        c.rect(44, 24, 212, 126, (STEEL, STEEL_DARK), 12, 5)
        c.rect(56, 36, 200, 114, ((22, 66, 78), (14, 40, 50)), 5, 3)
        for i in range(4):  # a list of items with their amounts
            y = 46 + i * 16
            c.rect(66, y, 76, y + 10, (GOLD, CYAN, GREEN, ORANGE)[i], 2)
            c.rect(84, y + 2, 84 + (60, 44, 70, 36)[i], y + 8, CYAN, 2, alpha=0.75)
            c.rect(172, y + 2, 190, y + 8, CYAN, 2, alpha=0.45)
        c.glow(128, 75, 100, CYAN, 0.2)
        c.poly([(70, 142), (186, 142), (194, 162), (62, 162)], PANEL, 3)
        for i in range(8):
            c.rect(74 + i * 14, 147, 83 + i * 14, 156, STEEL_LIGHT, 2)
    elif side == "north":
        cabinet(c, 48, 104, 208, 232, 38)
        vents(c, 74, 160, 182, 4, 15)
        c.rect(44, 24, 212, 122, (STEEL, STEEL_DARK), 12, 5)
        c.rect(64, 42, 192, 104, ((92, 97, 105), (72, 77, 85)), 8, 3)
        c.circle(128, 73, 13, CYAN_DARK, 3)
        c.circle(128, 73, 6, CYAN)
    else:
        cabinet(c, 56, 132, 200, 232, 38)
        c.rect(76, 184, 180, 218, ((98, 103, 111), (74, 79, 87)), 5, 3)
        c.rect(86, 108, 118, 146, STEEL_DARK, 2, 4)
        c.poly([(74, 30), (112, 24), (134, 122), (92, 128)], (STEEL, STEEL_DARK), 5)
        c.poly([(112, 24), (122, 28), (143, 118), (134, 122)], ((66, 160, 172), CYAN_DARK), 3)
        c.poly([(148, 144), (192, 148), (192, 160), (148, 158)], STEEL_LIGHT, 3)
    return c


def controller():
    c = Canvas(512)
    cabinet(c, 44, 40, 468, 478, 250)
    c.rect(70, 64, 442, 266, ((118, 124, 132), (100, 106, 114)), 14, 4)
    for x in (100, 412):
        for y in (90, 240):
            c.circle(x, y, 8, STEEL_DARK, 3)
    c.circle(256, 165, 90, (STEEL_DARK, SLOT), 6)
    for i in range(12):
        a = i * math.pi / 6
        dx, dy = math.cos(a), math.sin(a)
        nx, ny = -dy * 5, dx * 5
        c.poly([(256 + dx * 58 + nx, 165 + dy * 58 + ny), (256 + dx * 80 + nx, 165 + dy * 80 + ny),
                (256 + dx * 80 - nx, 165 + dy * 80 - ny), (256 + dx * 58 - nx, 165 + dy * 58 - ny)], CYAN_DARK)
    c.circle(256, 165, 48, ((150, 240, 248), (56, 160, 178)), 5)
    c.circle(256, 165, 24, (228, 254, 255))
    c.glow(256, 165, 150, CYAN, 0.45)
    c.rect(72, 312, 214, 452, SLOT, 8, 4)
    for i in range(5):
        y = 322 + i * 25
        c.rect(82, y, 204, y + 20, ((96, 102, 110), (72, 77, 85)), 4, 3)
        c.circle(98, y + 10, 4, GREEN if i != 2 else ORANGE)
        c.rect(112, y + 7, 192, y + 13, PANEL, 2)
    c.rect(240, 312, 440, 392, ((22, 66, 78), (14, 40, 50)), 8, 5)
    points = [(254, 372), (284, 350), (314, 360), (344, 334), (374, 346), (426, 326)]
    for (ax, ay), (bx, by) in zip(points, points[1:]):
        c.poly([(ax, ay - 3), (bx, by - 3), (bx, by + 3), (ax, ay + 3)], CYAN)
    c.glow(340, 352, 100, CYAN, 0.2)
    vents(c, 246, 410, 434, 3, 15)
    return c


def bench_link(side):
    c = Canvas(256)
    x0, x1 = (48, 208) if side != "east" else (60, 196)
    cabinet(c, x0, 70, x1, 226, 62)
    if side == "south":
        c.rect(66, 144, 190, 212, PANEL, 6, 3)
        c.poly([(80, 170), (112, 170), (112, 158), (134, 178), (112, 198), (112, 186), (80, 186)], CYAN, 2)
        c.rect(146, 158, 178, 198, SLOT, 4, 3)
        c.rect(154, 168, 170, 174, GOLD, 1)
        c.rect(154, 182, 170, 188, GOLD, 1)
        c.glow(108, 178, 40, CYAN, 0.3)
    elif side == "north":
        vents(c, 76, 150, 180, 4, 14)
    else:
        c.rect(76, 146, 180, 210, ((98, 103, 111), (74, 79, 87)), 5, 3)
    middle = (x0 + x1) / 2
    c.circle(middle, 98, 20, STEEL_DARK, 4)
    c.circle(middle, 98, 9, CYAN)
    c.glow(middle, 98, 36, CYAN, 0.4)
    return c


def relay():
    c = Canvas(256)
    cabinet(c, 56, 128, 200, 232, 40)
    c.rect(76, 182, 180, 218, ((98, 103, 111), (74, 79, 87)), 5, 3)
    for i in range(4):
        c.circle(94 + i * 23, 200, 5, CYAN if i < 3 else ORANGE, 2)
    c.rect(119, 70, 137, 152, (STEEL_LIGHT, STEEL_DARK), 3, 4)
    for r, alpha in ((74, 0.35), (56, 0.6)):  # waves on both sides of the mast
        for side in (-1, 1):
            for i in range(-6, 7):
                a = i * 0.11
                c.circle(128 + side * math.cos(a) * r, 62 + math.sin(a) * r, 4, CYAN, alpha=alpha)
    c.circle(128, 62, 30, (STEEL_LIGHT, STEEL_DARK), 5)
    c.circle(128, 62, 13, CYAN, 3)
    c.glow(128, 62, 34, CYAN, 0.4)
    return c


def machine(kind):
    """An automated machine: the same body for all, with a window that shows what it makes."""
    accent = {"Refinery": ORANGE, "Kitchen": (240, 200, 110), "Fabricator": CYAN, "Tailor": (214, 130, 190), "DrugLab": GREEN}[kind]
    c = Canvas(512)
    cabinet(c, 40, 44, 472, 478, 300)
    c.rect(66, 68, 446, 318, (PANEL, SLOT), 14, 6)
    c.glow(256, 193, 210, accent, 0.35)
    if kind == "Refinery":
        c.poly([(150, 96), (362, 96), (334, 214), (178, 214)], (STEEL_LIGHT, STEEL_DARK), 6)
        c.rect(166, 100, 346, 120, ((255, 226, 130), (246, 140, 50)), 6, 4)
        c.rect(244, 214, 268, 262, ((255, 206, 100), (240, 110, 40)), 3)
        c.rect(176, 256, 336, 296, ((120, 124, 130), (80, 84, 92)), 6, 5)
        c.rect(196, 262, 316, 278, (246, 140, 50), 4, 3)
    elif kind == "Kitchen":
        c.circle(256, 196, 96, (STEEL_LIGHT, STEEL), 6)
        c.circle(256, 196, 74, ((206, 120, 62), (160, 78, 40)), 5)
        for x, y, r, color in ((230, 176, 17, (240, 200, 110)), (282, 184, 15, (150, 190, 90)), (250, 222, 16, (226, 90, 66)), (290, 220, 11, (240, 200, 110))):
            c.circle(x, y, r, color, 4)
        c.rect(344, 184, 430, 208, (STEEL_DARK, SLOT), 8, 5)
    elif kind == "Fabricator":
        c.rect(96, 262, 416, 292, ((98, 103, 111), (74, 79, 87)), 6, 5)
        c.poly([(112, 262), (152, 262), (176, 146), (146, 140)], (STEEL_LIGHT, STEEL), 6)
        c.poly([(150, 132), (166, 160), (276, 128), (268, 100)], (STEEL_LIGHT, STEEL), 6)
        c.circle(160, 146, 21, GOLD, 5)
        c.circle(272, 114, 16, GOLD, 5)
        c.poly([(260, 126), (284, 126), (276, 188), (268, 188)], (STEEL, STEEL_DARK), 4)
        c.rect(222, 222, 322, 262, (STEEL_LIGHT, STEEL_DARK), 5, 5)
        c.circle(272, 204, 15, CYAN)
        c.glow(272, 208, 70, CYAN, 0.7)
    elif kind == "Tailor":
        for x, color in ((112, (190, 78, 88)), (190, (80, 130, 190))):
            c.rect(x, 126, x + 54, 262, (color, tuple(v * 0.65 for v in color)), 6, 5)
            for y in range(142, 256, 16):
                c.rect(x + 6, y, x + 48, y + 3, INK, alpha=0.35)
            for y in (106, 256):
                c.rect(x - 8, y, x + 62, y + 24, ((196, 150, 96), (140, 98, 58)), 6, 5)
        c.poly([(290, 122), (326, 100), (376, 100), (412, 122), (398, 164), (380, 156), (380, 286), (322, 286), (322, 156), (304, 164)], ((226, 160, 206), (160, 90, 142)), 6)
    else:
        c.poly([(196, 98), (244, 98), (244, 168), (300, 280), (140, 280), (196, 168)], (206, 226, 230), 6, alpha=0.9)
        c.poly([(186, 204), (254, 204), (288, 272), (152, 272)], ((150, 240, 150), (70, 170, 90)))
        for x, y, r in ((200, 238, 9), (232, 252, 7), (222, 222, 6)):
            c.circle(x, y, r, (226, 255, 226))
        c.rect(188, 88, 252, 106, STEEL_LIGHT, 5, 4)
        for x in (326, 374):
            c.rect(x, 130, x + 30, 280, (206, 226, 230), 14, 5)
            c.rect(x + 7, 200, x + 23, 272, (240, 170, 80) if x == 326 else (130, 180, 240), 8)
    c.rect(66, 362, 232, 452, SLOT, 8, 4)
    for i in range(3):
        c.rect(78, 374 + i * 24, 220, 392 + i * 24, ((96, 102, 110), (72, 77, 85)), 4, 3)
        c.circle(92, 383 + i * 24, 4, GREEN if i else accent)
    c.rect(256, 366, 446, 398, accent, 6, 4)
    vents(c, 262, 414, 440, 3, 14)
    return c


def processor():
    c = Canvas(256)
    cabinet(c, 40, 22, 216, 232, 46)
    c.rect(56, 78, 200, 176, ((22, 66, 78), (14, 40, 50)), 8, 5)
    for x, y in ((92, 146), (128, 146), (164, 146)):  # parts that become one item
        c.poly([(126, 108), (130, 108), (x + 2, y), (x - 2, y)], CYAN_DARK)
        c.rect(x - 11, y - 9, x + 11, y + 11, (GREEN if x != 164 else ORANGE), 4, 3)
    c.rect(112, 90, 144, 118, CYAN, 5, 3)
    c.glow(128, 104, 60, CYAN, 0.35)
    for i in range(3):
        c.circle(72 + i * 18, 204, 5, (GREEN, CYAN, GOLD)[i], 2)
    vents(c, 130, 192, 196, 3, 10)
    return c


def quantum():
    purple, dark = (196, 130, 255), (92, 58, 134)
    c = Canvas(256)
    c.rect(20, 24, 236, 238, (STEEL_LIGHT, STEEL_DARK), 16, 6)
    c.rect(34, 192, 222, 224, ((98, 103, 111), (74, 79, 87)), 5, 3)
    c.circle(128, 110, 74, ((58, 54, 70), (32, 29, 42)), 5)
    c.circle(128, 110, 60, dark)
    c.circle(128, 110, 52, (24, 20, 34))
    for i in range(3):  # arms of a spiral
        for k in range(22):
            a, r = i * 2 * math.pi / 3 + k * 0.13, 8 + k * 1.9
            c.circle(128 + math.cos(a) * r, 110 + math.sin(a) * r, 5 - k * 0.14, purple, alpha=1 - k * 0.03)
    c.circle(128, 110, 11, (240, 226, 255), 2)
    c.glow(128, 110, 70, purple, 0.45)
    for a in range(4):
        x, y = 128 + math.cos(math.pi / 4 + a * math.pi / 2) * 82, 110 + math.sin(math.pi / 4 + a * math.pi / 2) * 82
        c.circle(x, y, 8, GOLD, 3)
    for i in range(5):
        c.circle(54 + i * 20, 208, 5, purple if i < 4 else GREEN, 2)
    return c


def drone():
    c = Canvas(128)
    for dx in (-1, 1):
        for dy in (-1, 1):
            c.poly([(64, 60), (64, 68), (64 + dx * 36, 64 + dy * 34 + 4), (64 + dx * 36, 64 + dy * 34 - 4)], STEEL_DARK, 3)
            c.circle(64 + dx * 36, 64 + dy * 34, 20, STEEL_LIGHT, 2, alpha=0.55)
            c.circle(64 + dx * 36, 64 + dy * 34, 5, STEEL_DARK, 2)
    c.rect(44, 42, 84, 88, (STEEL_LIGHT, STEEL_DARK), 10, 4)
    c.circle(64, 60, 8, CYAN, 3)
    c.glow(64, 60, 22, CYAN, 0.4)
    c.rect(54, 76, 74, 81, ORANGE, 2, 1)
    return c


def dock():
    c = Canvas(256)
    c.rect(18, 22, 238, 238, (STEEL_LIGHT, STEEL_DARK), 14, 6)
    c.rect(32, 36, 224, 180, ((62, 67, 75), (46, 50, 57)), 8, 4)
    for x in (80, 176):
        c.circle(x, 108, 42, ORANGE)
        c.circle(x, 108, 37, (54, 59, 66))
        c.circle(x, 108, 7, CYAN, 2)
    c.rect(32, 194, 224, 222, ((98, 103, 111), (74, 79, 87)), 5, 3)
    for i in range(5):
        c.circle(52 + i * 20, 208, 5, CYAN if i < 3 else GREEN, 2)
    vents(c, 164, 210, 200, 3, 7)
    return c


def quality_module():
    c = Canvas(128)
    for i in range(4):
        for x0, x1 in ((8, 26), (102, 120)):
            c.rect(x0, 32 + i * 18, x1, 41 + i * 18, GOLD, 2, 2)
    c.rect(22, 20, 106, 110, ((70, 100, 84), (38, 60, 50)), 8, 4)
    points = []
    for i in range(10):
        r, a = (30 if i % 2 == 0 else 13), -math.pi / 2 + i * math.pi / 5
        points.append((64 + math.cos(a) * r, 66 + math.sin(a) * r))
    c.poly(points, ((255, 224, 130), GOLD), 3)
    return c


def cable(blueprint):
    """All 16 ways to connect. The number counts north 1, east 2, south 4, west 8, from the bottom left tile."""
    c = Canvas(256)
    outer, inner = ((255, 255, 255), None) if blueprint else (INK, (44, 122, 138))
    for n in range(16):
        cx, cy = n % 4 * 64 + 32, (3 - n // 4) * 64 + 32
        arms = [(n & 1, (0, -1)), (n & 2, (1, 0)), (n & 4, (0, 1)), (n & 8, (-1, 0))]
        for width, color in ((5.5, outer), (3, inner)):
            if color is None:
                continue
            for on, (dx, dy) in arms:
                if on:  # to the very edge of the tile, since neighbors must meet
                    c.rect(min(cx - width * abs(dy), cx + dx * 32), min(cy - width * abs(dx), cy + dy * 32),
                           max(cx + width * abs(dy), cx + dx * 32), max(cy + width * abs(dx), cy + dy * 32), color)
            straight = n in (5, 10)
            c.circle(cx, cy, width if straight else width + 3, color)
        if not blueprint:
            if not straight:
                c.circle(cx, cy, 3, CYAN)
            for on, (dx, dy) in arms:
                if on:
                    c.rect(min(cx - abs(dy), cx + dx * 32), min(cy - abs(dx), cy + dy * 32),
                           max(cx + abs(dy), cx + dx * 32), max(cy + abs(dx), cy + dy * 32), CYAN, alpha=0.8)
    return c


def cable_icon():
    c = Canvas(128)
    for width, color in ((15, INK), (10, (44, 122, 138)), (3, CYAN)):
        for a, b, d, e in ((24, 34, 64, 34), (64, 34, 64, 94), (64, 94, 104, 94)):
            c.rect(a - width, b - width, d + width, e + width, color, width)
    for x, y in ((18, 34), (110, 94)):
        c.rect(x - 16, y - 20, x + 16, y + 20, (STEEL_LIGHT, STEEL_DARK), 5, 4)
    return c


def cell(body, light, bars):
    c = Canvas(128)
    c.rect(22, 16, 106, 112, body, 10, 5)
    c.rect(34, 26, 94, 74, SLOT, 5, 3)
    for i in range(bars):
        gap = 48 / bars
        c.rect(40 + i * gap, 34, 40 + i * gap + gap - 5, 66, light, 2)
    c.glow(64, 50, 40, light, 0.35)
    for i in range(5):
        c.rect(36 + i * 12, 88, 43 + i * 12, 106, GOLD, 1)
    return c


def arrow_icon(out):
    c = Canvas(128)
    c.paste(cell((STEEL_LIGHT, STEEL_DARK), CYAN, 3), 10, 0 if out else 34, 0.72)
    color = ORANGE if out else GREEN
    points = [(92, 120), (92, 92), (78, 92), (101, 64), (124, 92), (110, 92), (110, 120)] if out else \
             [(92, 6), (92, 34), (78, 34), (101, 62), (124, 34), (110, 34), (110, 6)]
    c.poly(points, color, 4)
    return c


def preview(sprites):
    c = Canvas(640, 360)
    c.rect(0, 0, 640, 360, ((52, 60, 66), (30, 34, 39)))
    for x in range(0, 640, 80):
        c.rect(x, 0, x + 2, 360, (68, 77, 84), alpha=0.5)
    for y in range(20, 360, 80):
        c.rect(0, y, 640, y + 2, (68, 77, 84), alpha=0.5)
    for width, color in ((8, INK), (5, (44, 122, 138)), (1.5, CYAN)):
        c.rect(70, 300 - width, 570, 300 + width, color)
        c.rect(320 - width, 200, 320 + width, 300, color)
    c.paste(sprites["NS_Controller"], 205, 40, 0.45)
    for x, name in ((20, "NS_Rack_south"), (120, "NS_Rack_south"), (392, "NS_Terminal_south"), (492, "NS_BenchLink_south")):
        c.paste(sprites[name], x, 172, 0.5)
    for i, name in enumerate(("NS_CellBasic", "NS_CellAdvanced", "NS_CellStasis")):
        c.paste(sprites[name], 460 + i * 56, 60, 0.42)
    return c


def main():
    sprites = {f"{name}_{side}": draw(side) for name, draw in (("NS_Rack", rack), ("NS_Terminal", terminal), ("NS_BenchLink", bench_link))
               for side in ("north", "east", "south")}
    sprites["NS_Controller"] = controller()
    sprites["NS_CellBasic"] = cell((STEEL_LIGHT, STEEL_DARK), CYAN, 2)
    sprites["NS_CellAdvanced"] = cell(((92, 112, 150), (48, 60, 92)), GOLD, 4)
    sprites["NS_CellStasis"] = cell(((214, 226, 234), (128, 148, 164)), ICE, 1)
    sprites["NS_CellSpacer"] = cell(((62, 58, 74), (30, 28, 40)), (196, 130, 255), 6)
    sprites["NS_Relay"] = relay()
    for kind in ("Refinery", "Kitchen", "Fabricator", "Tailor", "DrugLab"):
        sprites[f"NS_Auto{kind}"] = machine(kind)
    sprites["NS_QualityModule"] = quality_module()
    sprites["NS_CraftingProcessor"] = processor()
    sprites["NS_DroneDock"] = dock()
    sprites["NS_QuantumLink"] = quantum()
    sprites["NS_DeliveryDrone"] = drone()
    sprites["NS_DataCable_Atlas"] = cable(False)
    sprites["NS_DataCable_Blueprint_Atlas"] = cable(True)
    sprites["NS_DataCable_MenuIcon"] = cable_icon()
    for name, c in sprites.items():
        c.save(f"1.7/Textures/Things/NetworkedStockpiles/{name}.png")
    icons = {"InstallCell": arrow_icon(False), "RemoveCell": arrow_icon(True)}
    category = Canvas(64)
    category.paste(sprites["NS_CellBasic"], 0, 0, 0.5)
    icons["StorageCells"] = category
    icons["Channel"] = Canvas(128)
    icons["Channel"].paste(sprites["NS_Relay"], 0, 0, 0.5)
    for name, c in icons.items():
        c.save(f"1.7/Textures/UI/NetworkedStockpiles/{name}.png")
    picture = preview(sprites)
    picture.save("About/Preview.png")
    category.save("About/ModIcon.png")

    if len(sys.argv) > 1:
        sheet = Canvas(1280, 1300)
        sheet.rect(0, 0, 1280, 1300, (122, 112, 92))
        for i, c in enumerate(list(sprites.values()) + list(icons.values())):
            sheet.paste(c, i % 7 * 182, i // 7 * 182, 176 / max(c.w, 176))
        sheet.paste(picture, 0, 920)
        sheet.save(os.path.abspath(sys.argv[1]))


main()
