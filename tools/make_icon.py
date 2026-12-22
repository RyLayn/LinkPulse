"""Genera los iconos de Windows, del instalador y de Android a partir de assets/. Requiere Pillow."""
import pathlib
from PIL import Image

root = pathlib.Path(__file__).resolve().parent.parent
app = root / "src/Switch2Presence.App/Assets"


def square(name, margin):
    """Recorta el margen transparente y centra el dibujo en un cuadrado."""
    img = Image.open(root / "assets" / name).convert("RGBA")
    img = img.crop(img.getchannel("A").point(lambda a: 255 * (a > 4)).getbbox())
    side = round(max(img.size) * (1 + 2 * margin))
    out = Image.new("RGBA", (side, side))
    out.paste(img, ((side - img.width) // 2, (side - img.height) // 2))
    return out


def scale(img, n):
    return img.resize((n, n), Image.LANCZOS)


main, small = square("icon.png", 0), square("tray-icon.png", 0)
scale(main, 256).save(app / "app.png")
scale(main, 164).save(root / "installer/icono.png")
# Hasta 32 px (bandeja, barra de tareas y título) el dibujo detallado no se distingue: se usa el simplificado.
frames = [scale(small if n <= 32 else main, n) for n in (16, 20, 24, 32, 40, 48, 64, 128, 256)]
frames[-1].save(app / "app.ico", sizes=[f.size for f in frames], append_images=frames[:-1])

# Android: 432 px son los 108 dp del icono adaptable; el dibujo cabe en el círculo seguro de 66 dp.
fg = Image.new("RGBA", (432, 432))
art = scale(main, 240)
fg.paste(art, (96, 96))
fg.save(root / "android/app/src/main/res/drawable-nodpi/ic_launcher_fg.png")
