"""Turns `Octo.exe --render preview` output into the README screenshots in docs/screens/.

    Octo.exe --render preview
    python docs/make-screens.py

Settings pages get a Windows 11 style dark title bar (DrawToBitmap draws the classic frame),
everything gets rounded corners and a soft shadow on a transparent background, so the
images sit well on GitHub's light and dark themes. Needs Pillow and the Segoe fonts.
"""
import os
from PIL import Image, ImageDraw, ImageFilter, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, 'preview')
OUT = os.path.join(ROOT, 'docs', 'screens')
FONTS = os.path.join(os.environ.get('WINDIR', r'C:\Windows'), 'Fonts')

BG = (30, 30, 32)            # Theme.Mac.Window: the caption colour Octo sets
TEXT = (240, 240, 245)
DIM = (160, 160, 172)
CLIENT = (920, 680)          # SettingsWindow.ClientSize at 96 dpi


def font(name, size):
    return ImageFont.truetype(os.path.join(FONTS, name), size)


def rounded_mask(size, r):
    m = Image.new('L', size, 0)
    ImageDraw.Draw(m).rounded_rectangle((0, 0, size[0] - 1, size[1] - 1), r, fill=255)
    return m


def framed(img, radius=10, margin=36, shadow=110, border=(255, 255, 255, 26)):
    """img on a transparent canvas: rounded corners, hairline border, soft drop shadow."""
    img = img.convert('RGBA')
    w, h = img.size
    canvas = Image.new('RGBA', (w + 2 * margin, h + 2 * margin), (0, 0, 0, 0))
    sh = Image.new('RGBA', canvas.size, (0, 0, 0, 0))
    ImageDraw.Draw(sh).rounded_rectangle((margin, margin + 10, margin + w, margin + h + 10), radius + 4, fill=(0, 0, 0, shadow))
    sh = sh.filter(ImageFilter.GaussianBlur(18))
    canvas.alpha_composite(sh)
    mask = rounded_mask((w, h), radius)
    piece = Image.new('RGBA', (w, h), (0, 0, 0, 0))
    piece.paste(img, (0, 0), mask)
    canvas.alpha_composite(piece, (margin, margin))
    ImageDraw.Draw(canvas).rounded_rectangle((margin, margin, margin + w - 1, margin + h - 1), radius, outline=border, width=1)
    return canvas


def settings_window(path):
    """Crop DrawToBitmap's classic frame and draw the dark Windows 11 caption Octo really has.
    Works at any render scale: the window is CLIENT (96-dpi units) times the screen's scale."""
    im = Image.open(path).convert('RGB')
    W, H = im.size
    k = round(W / (CLIENT[0] + 16) * 4) / 4          # 1, 1.25, 1.5, 2 ...
    cw, ch = round(CLIENT[0] * k), round(CLIENT[1] * k)
    bx = (W - cw) // 2
    top = H - ch - bx
    client = im.crop((bx, top, bx + cw, top + ch))
    cap = round(34 * k)
    win = Image.new('RGB', (cw, ch + cap), BG)
    win.paste(client, (0, cap))
    d = ImageDraw.Draw(win)
    icon = Image.open(os.path.join(ROOT, 'brand', 'out', 'octo-dictation-32.png')).convert('RGBA')
    isz = round(20 * k)
    icon = icon.resize((isz, isz), Image.LANCZOS)
    win.paste(icon, (round(12 * k), (cap - isz) // 2), icon)
    d.text((round(40 * k), cap // 2), 'Octo settings', font=font('segoeui.ttf', round(12 * k)), fill=DIM, anchor='lm')
    glyphs = font('SegoeIcons.ttf', round(10 * k))
    for i, g in enumerate(['\ue921', '\ue922', '\ue8bb']):          # minimise, maximise, close
        x = cw - round(46 * k) * (3 - i) + round(23 * k)
        d.text((x, cap // 2), g, font=glyphs, fill=TEXT, anchor='mm')
    return framed(win, radius=round(8 * k), margin=round(36 * k))


def save(img, name, width=None):
    os.makedirs(OUT, exist_ok=True)
    if width and img.width > width:
        img = img.resize((width, round(img.height * width / img.width)), Image.LANCZOS)
    img.save(os.path.join(OUT, name), optimize=True)
    print('wrote', name, img.size)


def main():
    for f, name in [('settings-1-mouse.png', 'settings-mouse.png'), ('settings-2-gamepad.png', 'settings-gamepad.png'),
                    ('settings-3-pad-buttons.png', 'settings-pad-buttons.png'), ('settings-4-general.png', 'settings-general.png')]:
        # Settings draws its own top bar now (tabs + window buttons), so no fake caption.
        save(framed(Image.open(os.path.join(SRC, f)), radius=12), name)
    for f in ['tray-menu.png', 'tray-menu-mouse.png', 'tray-menu-gamepad.png', 'tray-menu-mouse-always.png']:
        save(framed(Image.open(os.path.join(SRC, f)), radius=12), f)
    for f in ['keyboard-petals.png', 'keyboard-spiral.png', 'keyboard-qwerty.png', 'quick-menu.png', 'pointer-ring.png']:
        save(framed(Image.open(os.path.join(SRC, f)), radius=12), f)


if __name__ == '__main__':
    main()
