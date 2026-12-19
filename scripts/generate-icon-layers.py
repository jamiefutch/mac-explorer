#!/usr/bin/env python3
"""Generate crisp, zero-dependency 1024x1024 PNG icon assets for Mac Explorer.

Outputs:
  - src/MacExplorer/Assets/AppIcon/MacExplorer.icon/Assets/folder-glyph.png
      Transparent foreground dual-pane folder mark for Icon Composer / Liquid Glass.
  - src/MacExplorer/Assets/AppIcon/master-1024.png
      macOS 14-15 HIG-grid icon (824x824 continuous squircle centered on 1024x1024).
"""

import math
import os
import struct
import zlib

SIZE = 1024


def clamp(v, lo=0.0, hi=1.0):
    return lo if v < lo else hi if v > hi else v


def lerp(a, b, t):
    return a + (b - a) * t


def smoothstep(edge0, edge1, x):
    t = clamp((x - edge0) / (edge1 - edge0))
    return t * t * (3.0 - 2.0 * t)


def sd_rounded_rect(x, y, cx, cy, hw, hh, r):
    dx = abs(x - cx) - (hw - r)
    dy = abs(y - cy) - (hh - r)
    ox = max(dx, 0.0)
    oy = max(dy, 0.0)
    return math.hypot(ox, oy) + min(max(dx, dy), 0.0) - r


def sd_superellipse(x, y, cx, cy, half_size, n=5.0):
    # macOS continuous-curvature squircle approximation (n ~= 5.0)
    nx = abs(x - cx) / half_size
    ny = abs(y - cy) / half_size
    if nx == 0.0 and ny == 0.0:
        return -half_size
    d = (nx ** n + ny ** n) ** (1.0 / n) - 1.0
    return d * half_size


def sd_folder_glyph(x, y):
    # Main folder body: left=222, right=802, top=344, bottom=736
    body = sd_rounded_rect(x, y, 512.0, 540.0, 290.0, 196.0, 48.0)
    # Left tab aligned flush with body's left edge (222), top=286, extending deep into body
    tab = sd_rounded_rect(x, y, 356.0, 386.0, 134.0, 100.0, 36.0)
    # Hard union keeps the left edge perfectly straight; inner shoulder stays smooth
    if x < 460.0:
        return min(body, tab)
    k = 20.0
    h = clamp(0.5 + 0.5 * (tab - body) / k)
    return lerp(tab, body, h) - k * h * (1.0 - h)


def blend_over(dst, src):
    sr, sg, sb, sa = src
    dr, dg, db, da = dst
    out_a = sa + da * (1.0 - sa)
    if out_a <= 1e-6:
        return (0.0, 0.0, 0.0, 0.0)
    out_r = (sr * sa + dr * da * (1.0 - sa)) / out_a
    out_g = (sg * sa + dg * da * (1.0 - sa)) / out_a
    out_b = (sb * sa + db * da * (1.0 - sa)) / out_a
    return (out_r, out_g, out_b, out_a)


def alpha_from_sd(sd, feather=1.5):
    return clamp(0.5 - sd / feather)


def write_png(path, width, height, pixels):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    raw = bytearray()
    for y in range(height):
        raw.append(0)  # filter type 0 (None)
        row_start = y * width * 4
        raw.extend(pixels[row_start : row_start + width * 4])

    def chunk(ctype, data):
        c = ctype + data
        return struct.pack(">I", len(data)) + c + struct.pack(">I", zlib.crc32(c) & 0xFFFFFFFF)

    ihdr = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)
    idat = zlib.compress(bytes(raw), level=6)
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n")
        f.write(chunk(b"IHDR", ihdr))
        f.write(chunk(b"IDAT", idat))
        f.write(chunk(b"IEND", b""))


def shade_folder_pixel(x, y):
    c = (0.0, 0.0, 0.0, 0.0)
    folder_sd = sd_folder_glyph(x, y)
    folder_a = alpha_from_sd(folder_sd, 1.8)
    if folder_a <= 0.0:
        return c

    # Soft icy-white gradient folder body matching macOS Tahoe clarity
    t = clamp((y - 290.0) / 450.0)
    fr = lerp(0.98, 0.87, t)
    fg = lerp(0.99, 0.92, t)
    fb = lerp(1.00, 0.99, t)
    c = (fr, fg, fb, folder_a)

    # Subtle top bevel highlight inside folder
    bevel = smoothstep(-5.0, -1.0, folder_sd) * clamp(1.0 - (y - 290.0) / 260.0)
    c = blend_over(c, (1.0, 1.0, 1.0, bevel * 0.45 * folder_a))

    # Left pane (cool white/blue card)
    lp_sd = sd_rounded_rect(x, y, 382.0, 566.0, 118.0, 134.0, 28.0)
    lp_shadow_a = alpha_from_sd(sd_rounded_rect(x, y - 4.0, 382.0, 566.0, 118.0, 134.0, 28.0), 10.0) * 0.12
    c = blend_over(c, (0.08, 0.22, 0.48, lp_shadow_a * folder_a))
    lp_a = alpha_from_sd(lp_sd, 1.6) * folder_a
    if lp_a > 0.0:
        lt = clamp((y - 432.0) / 268.0)
        c = blend_over(c, (lerp(1.0, 0.94, lt), lerp(1.0, 0.97, lt), 1.0, lp_a))
        # Left pane header accent bar
        bar_sd = sd_rounded_rect(x, y, 382.0, 474.0, 82.0, 8.5, 8.5)
        c = blend_over(c, (0.48, 0.69, 0.96, alpha_from_sd(bar_sd, 1.4) * lp_a))
        # Two subtle file-row lines inside left pane
        for ry, rw in ((530.0, 74.0), (576.0, 56.0)):
            row_sd = sd_rounded_rect(x, y, 300.0 + rw, ry, rw, 5.0, 5.0)
            c = blend_over(c, (0.76, 0.84, 0.94, alpha_from_sd(row_sd, 1.4) * lp_a * 0.7))

    # Right pane (warm cream/gold card)
    rp_sd = sd_rounded_rect(x, y, 642.0, 566.0, 118.0, 134.0, 28.0)
    rp_shadow_a = alpha_from_sd(sd_rounded_rect(x, y - 4.0, 642.0, 566.0, 118.0, 134.0, 28.0), 10.0) * 0.12
    c = blend_over(c, (0.30, 0.20, 0.05, rp_shadow_a * folder_a))
    rp_a = alpha_from_sd(rp_sd, 1.6) * folder_a
    if rp_a > 0.0:
        rt = clamp((y - 432.0) / 268.0)
        c = blend_over(c, (lerp(1.0, 1.0, rt), lerp(0.95, 0.89, rt), lerp(0.82, 0.68, rt), rp_a))
        # Right pane header accent bar
        bar_sd = sd_rounded_rect(x, y, 642.0, 474.0, 82.0, 8.5, 8.5)
        c = blend_over(c, (0.93, 0.72, 0.31, alpha_from_sd(bar_sd, 1.4) * rp_a))
        # Two subtle file-row lines inside right pane
        for ry, rw in ((530.0, 74.0), (576.0, 56.0)):
            row_sd = sd_rounded_rect(x, y, 560.0 + rw, ry, rw, 5.0, 5.0)
            c = blend_over(c, (0.90, 0.77, 0.50, alpha_from_sd(row_sd, 1.4) * rp_a * 0.7))

    return c


def pack_rgba(c):
    return (
        int(clamp(c[0]) * 255.0 + 0.5),
        int(clamp(c[1]) * 255.0 + 0.5),
        int(clamp(c[2]) * 255.0 + 0.5),
        int(clamp(c[3]) * 255.0 + 0.5),
    )


def main():
    repo_root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    glyph_path = os.path.join(repo_root, "src/MacExplorer/Assets/AppIcon/MacExplorer.icon/Assets/folder-glyph.png")
    master_path = os.path.join(repo_root, "src/MacExplorer/Assets/AppIcon/master-1024.png")

    glyph_pixels = bytearray(SIZE * SIZE * 4)
    master_pixels = bytearray(SIZE * SIZE * 4)

    # macOS 14-15 HIG icon grid: 824x824 squircle centered on 1024x1024 canvas
    squircle_half = 412.0

    for y in range(SIZE):
        row_offset = y * SIZE * 4
        # Background vertical gradient t
        bg_t = clamp((y - 100.0) / 824.0)
        for x in range(SIZE):
            idx = row_offset + x * 4

            # Foreground glyph layer (transparent canvas)
            g = shade_folder_pixel(float(x), float(y))
            gr, gg, gb, ga = pack_rgba(g)
            glyph_pixels[idx] = gr
            glyph_pixels[idx + 1] = gg
            glyph_pixels[idx + 2] = gb
            glyph_pixels[idx + 3] = ga

            # Full macOS 14-15 master icon (squircle + soft drop shadow + folder)
            m = (0.0, 0.0, 0.0, 0.0)
            # Soft ambient shadow beneath squircle
            sh_sd = sd_superellipse(float(x), float(y) - 10.0, 512.0, 512.0, squircle_half + 4.0)
            if sh_sd < 32.0:
                sh_a = clamp((1.0 - smoothstep(-6.0, 32.0, sh_sd))) * 0.24
                m = (0.02, 0.06, 0.14, sh_a)

            sq_sd = sd_superellipse(float(x), float(y), 512.0, 512.0, squircle_half)
            sq_a = alpha_from_sd(sq_sd, 1.8)
            if sq_a > 0.0:
                # Diagonal rich macOS blue gradient
                diag = clamp(bg_t * 0.72 + ((x - 100.0) / 824.0) * 0.28)
                br = lerp(0.32, 0.11, diag)
                bg = lerp(0.62, 0.36, diag)
                bb = lerp(0.99, 0.85, diag)
                m = blend_over(m, (br, bg, bb, sq_a))

                # Subtle inner specular rim
                rim = smoothstep(-10.0, -2.5, sq_sd) * (1.0 - smoothstep(-2.5, 0.0, sq_sd))
                m = blend_over(m, (1.0, 1.0, 1.0, rim * 0.28 * sq_a))

                # Soft drop shadow under folder glyph inside squircle
                fsh_sd = sd_folder_glyph(float(x), float(y) - 18.0)
                if fsh_sd < 30.0:
                    fsh_a = (1.0 - smoothstep(-6.0, 30.0, fsh_sd)) * 0.24 * sq_a
                    m = blend_over(m, (0.04, 0.14, 0.36, fsh_a))

                # Composite folder glyph over squircle background
                if g[3] > 0.0:
                    m = blend_over(m, (g[0], g[1], g[2], g[3] * sq_a))

            mr, mg, mb, ma = pack_rgba(m)
            master_pixels[idx] = mr
            master_pixels[idx + 1] = mg
            master_pixels[idx + 2] = mb
            master_pixels[idx + 3] = ma

    write_png(glyph_path, SIZE, SIZE, glyph_pixels)
    write_png(master_path, SIZE, SIZE, master_pixels)
    print(f"Wrote {glyph_path}")
    print(f"Wrote {master_path}")


if __name__ == "__main__":
    main()
