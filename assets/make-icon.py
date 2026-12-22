"""Draws app.ico from the logo geometry (64-unit space). Needs Pillow; run only when the logo changes."""
import pathlib
from PIL import Image, ImageDraw
S = 16  # 1024 px master
def draw(small):
    im = Image.new("RGBA", (64 * S, 64 * S)); d = ImageDraw.Draw(im)
    box = lambda x, y, w, h, r, c: d.rounded_rectangle([x * S, y * S, (x + w) * S - 1, (y + h) * S - 1], r * S, fill=c)
    box(0, 0, 64, 64, 13, "#1d2030")
    t = 8 if small else 6
    d.line([(20 * S, 20 * S), (44 * S, 20 * S), (44 * S, 44 * S)], fill="#ff7a59", width=t * S, joint="curve")
    g = 2 if small else 0
    box(9 - g, 11 - g, 18 + g, 18 + g, 4, "#f4f1ea"); box(35, 36, 18 + g, 18 + g, 4, "#f4f1ea")
    return im
sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
images = [draw(s <= 24).resize((s, s), Image.LANCZOS) for s in sizes]
images[-1].save(pathlib.Path(__file__).parent.parent / "src/FlowDesk.App/app.ico", append_images=images[:-1], sizes=[(s, s) for s in sizes])
