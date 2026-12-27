# Dibuja las piezas de la ventana del instalador con los colores de las apps, en cada escala de Windows. Necesita Pillow.
import os
from PIL import Image, ImageDraw, ImageFont
AQUI = os.path.dirname(os.path.abspath(__file__)); OUT = os.path.join(AQUI, 'imagenes')
BACK, CARD, FIELD, TEXT, DIM, ACCENT, ON = (20, 22, 26), (29, 32, 38), (42, 46, 54), (236, 238, 242), (156, 163, 175), (255, 107, 74), (28, 12, 8)
Q = 4

def pieza(nombre, s, w, h, fondo, dibujo):
    W, H = round(w * s / 100), round(h * s / 100)
    im = Image.new('RGB', (W * Q, H * Q), fondo); dibujo(ImageDraw.Draw(im), W * Q, H * Q, s / 100 * Q)
    im.resize((W, H), Image.LANCZOS).save(os.path.join(OUT, '%s-%d.png' % (nombre, s)), optimize=True)

def boton(texto, color, letra):
    def d(g, W, H, k):
        g.rounded_rectangle((0, 0, W - 1, H - 1), 7 * k, fill=color)
        f = ImageFont.truetype('C:/Windows/Fonts/seguisb.ttf', round(13.5 * k)); g.text((W / 2, H / 2 - 0.5 * k), texto, font=f, fill=letra, anchor='mm')
    return d

def llave(on):
    def d(g, W, H, k):
        g.rounded_rectangle((0, 0, W - 1, H - 1), H / 2, fill=ACCENT if on else FIELD); r = H - 6 * k; x = W - r - 3 * k if on else 3 * k
        g.ellipse((x, 3 * k, x + r, 3 * k + r), fill=ON if on else DIM)
    return d

os.makedirs(OUT, exist_ok=True)
for s in (100, 125, 150, 175, 200):
    pieza('tarjeta', s, 504, 76, BACK, lambda g, W, H, k: g.rounded_rectangle((0, 0, W - 1, H - 1), 9 * k, fill=CARD))
    for on in (0, 1):
        pieza('llave%d' % on, s, 38, 20, CARD, llave(on)); pieza('opcion%d' % on, s, 38, 20, BACK, llave(on))
    for n, t, w in (('instalar', 'Instalar', 130), ('actualizar', 'Actualizar', 130), ('listo', 'Listo', 130), ('cerrar', 'Cerrar', 130), ('instalar_en', 'Install', 130), ('actualizar_en', 'Update', 130), ('listo_en', 'Done', 130), ('cerrar_en', 'Close', 130)): pieza(n, s, w, 38, BACK, boton(t, ACCENT, ON))
    for n, t, w in (('cancelar', 'Cancelar', 110), ('ahorano', 'Ahora no', 110), ('cancelar_en', 'Cancel', 110), ('ahorano_en', 'Not now', 110), ('cafecito', 'Cafecito', 92), ('kofi', 'Ko-fi', 70)): pieza(n, s, w, 38, BACK, boton(t, FIELD, TEXT))
    for n in ('Clipeo', 'Vistazo', 'Cortazo'):
        ico = Image.open(os.path.join(AQUI, n + '.ico')); ico.size = max(ico.info['sizes']); ico = ico.convert('RGBA'); t = round(44 * s / 100)
        ico = ico.resize((t, t), Image.LANCZOS)
        b = Image.new('RGB', (t, t), CARD); b.paste(ico, (0, 0), ico); b.save(os.path.join(OUT, '%s-%d.png' % (n, s)), optimize=True)
