# Clipeo

**Español** · [English](README.en.md)

Guarda los últimos segundos de tu partida en un `.mp4` con una tecla, como Medal, pero gastando menos en segundo plano. Para Windows 10 y 11 de 64 bits.

## Instalación

Bajá [Clipeo-Instalador.exe](https://github.com/Frickyy/Clipeo/releases/latest/download/Clipeo-Instalador.exe) y abrilo. No pide permisos de administrador. Si Windows muestra un aviso azul, es porque no está firmado: **Más información → Ejecutar de todas formas**. Ese mismo instalador también trae [Vistazo](https://github.com/Frickyy/Vistazo) y [Cortazo](https://github.com/Frickyy/Cortazo), por si los querés, y si ya tenés alguno en una versión anterior te ofrece actualizarlo. Después cada uno aparece en Inicio y se desinstala por separado desde **Configuración → Aplicaciones**. Si te falta ffmpeg, que es lo que graba, ofrece instalarlo.

### Sin instalador

1. Abrí PowerShell e instalá ffmpeg, que es lo que graba y codifica el video:

   ```powershell
   winget install Gyan.FFmpeg
   ```

2. Bajá `Clipeo.zip` de la [última versión](https://github.com/Frickyy/Clipeo/releases/latest) y descomprimilo en una carpeta propia, por ejemplo `C:\Clipeo`.
3. Abrí `Clipeo.exe`. Si Windows muestra un aviso azul, es porque el programa no está firmado: **Más información → Ejecutar de todas formas**.

Si Clipeo dice que no encuentra ffmpeg, copiá `ffmpeg.exe` en la misma carpeta que `Clipeo.exe`.

### Idioma

Si tu Windows está en español, Clipeo arranca en español; si no, en inglés. Para cambiarlo usá **Idioma**, arriba a la derecha de la ventana, y tocá **Aplicar cambios**. Los clips nuevos usan carpetas y nombres en ese idioma; los que ya tenés quedan donde están.

### Si dice «Grabando con el procesador»

Clipeo codifica el video con la placa si es NVIDIA o AMD, y así casi no gasta. En una notebook con dos placas alcanza con que una sea NVIDIA. Si no hay ninguna, o no puede, graba igual con el procesador, siempre en H.264, pero usa más de un núcleo. Dejá el mouse sobre ese texto para ver el motivo.

- **NVIDIA RTX y GTX 16:** actualizá el controlador. ffmpeg 9.1 pide el 610 o uno más nuevo.
- **NVIDIA GTX 900 y 1000:** el último controlador que tienen es el 580, así que necesitan un ffmpeg anterior:

  ```powershell
  winget uninstall Gyan.FFmpeg
  winget install Gyan.FFmpeg --version 8.1.1
  ```

### Actualizar

En el menú del ícono, junto al reloj, **Buscar versión nueva** te dice si hay una y abre la página de descarga. Clipeo no lo mira por su cuenta ni se conecta a internet para nada más.

Si usaste el instalador, abrí el nuevo: te pide permiso, cierra Clipeo, lo reemplaza y conserva tus ajustes. Con el `.zip`:

1. En el mismo menú, elegí **Salir**.
2. Descomprimí el `Clipeo.zip` nuevo encima de tu carpeta y aceptá reemplazar los archivos. Tus ajustes (`clipeo.ini`) y tu voz (`huella.txt`) no vienen en el zip, así que se conservan.
3. Abrí `Clipeo.exe`.

### Desinstalar

En la ventana, apagá **Iniciar con Windows** y los clips automáticos de los dos juegos, y tocá **Aplicar cambios**: así Clipeo saca su archivo de CS2 y vuelve a apagar los avisos de Rocket League. Después, si usaste el instalador, desinstalalo desde **Configuración → Aplicaciones**. Si no, elegí **Salir** en el menú del ícono y borrá la carpeta del programa. Tus clips quedan en la suya.

## Uso

Clipeo queda junto al reloj de Windows. Apretá **F8** para guardar un clip; si otro programa ya usa esa tecla, la primera vez elige otra y la ves en la ventana.

**Ver último clip**, en la ventana y en el menú del ícono, lo abre con el reproductor que uses en Windows.

Podés configurar:

- los segundos hacia atrás, la resolución, los FPS, los Mbps y el códec;
- la salida de audio y el micrófono, cada uno con su volumen en los clips (de 0 a 200 %, sin cambiar el de Windows);
- el atajo, la carpeta de los clips y el inicio con Windows.

En la sección **Clips automáticos y voz** elegís qué se guarda solo: las jugadas de cada juego, con sus segundos, y las frases.

Los clips van a una carpeta por juego, y los del escritorio a `Desktop`. Dejá el códec en **H.264**: se ve en cualquier PC. HEVC solo mejora la imagen con pocos Mbps (en 1080p a 60 FPS, con 12 o menos), y para verlo Windows puede pedir una extensión paga. La excepción son las pantallas de más de 4096 píxeles de ancho: con H.264 se graban achicadas a 4096, y con HEVC, enteras.

Si la carpeta elegida no se puede usar (disco lleno o desconectado, sin permiso), el clip va a `Videos\Clipeo` y un aviso dice por qué. Con el ícono junto al reloj en gris, Clipeo no está grabando.

## Clips automáticos en Counter-Strike 2

Guarda solo los aces, 4K, 3K, clutches, one taps y kills con cuchillo o Zeus, cada jugada en su carpeta. Elegís cuáles, y cuántos segundos agregar antes y después.

- Cada clip muestra todas tus kills de la ronda, de la primera a la última. Los de clutch siguen hasta el final de la ronda. Se guarda un solo clip por ronda.
- Un clutch con 3 o más kills en la ronda va a `Clutch 3K`, `Clutch 4K` o `Clutch Ace`; los demás, a `Clutch`.
- El nombre del clip cuenta los one taps y las kills: `One Tap x2 3K` son 3 kills, 2 de ellas one taps. Si hay ace, 4K o 3K queda así: `Ace + One Tap x2`.
- Si CS2 estaba abierto la primera vez que usás Clipeo, reinicialo una vez.
- Las kills llegan por Game State Integration, el sistema oficial de Valve. Clipeo no lee la memoria del juego ni lo modifica; solo agrega un archivo de configuración en su carpeta `cfg`.
- Los clutches se detectan leyendo en la imagen cuántos jugadores quedan vivos. Está probado en 1920×1080 con el marcador en su lugar normal, y no funciona en modo casual.
- No hace clips automáticos en calentamiento, deathmatch, carrera de armas ni mapas del workshop.
- Con CS2 abierto guarda unos 180 segundos en memoria para que entren rondas enteras. A 30 Mbps usa alrededor de 900 MB de RAM; con menos Mbps, menos.

## Clips automáticos en Rocket League

Guarda tus jugadas de las partidas en línea. Viene apagado: se activa en la ventana, y ahí elegís cuáles y cuántos segundos agregar antes y después.

| Jugada | Qué guarda | Carpeta |
| --- | --- | --- |
| Gol | todos tus goles | `Goles` |
| Hat-trick | tu tercer gol del partido | `Goles` |
| Tiempo extra | tu gol que define el partido en el tiempo extra | `Goles` |
| Asistencia | tu pase que termina en gol de un compañero | `Asistencias` |
| Atajada | todas tus atajadas | `Atajadas` |
| Atajada épica | la que saca una pelota que ya entraba | `Atajadas` |
| Demolición | cuando destruís a un rival | `Demoliciones` |

De fábrica están elegidas Gol, Hat-trick, Tiempo extra y Atajada épica: las demás pueden pasar muchas veces por partido. Si hacés dos jugadas casi seguidas, van juntas en un clip.

- Los avisos llegan por la [Stats API](https://www.rocketleague.com/en/developer/stats-api), el sistema oficial del juego, solo dentro de tu PC. Viene apagada: Clipeo la enciende cambiando `PacketSendRate` de 0 a 1 en `Documentos\My Games\Rocket League\TAGame\Config\TAStatsAPI.ini`. Al desactivar la función, lo vuelve a 0.
- Si el juego estaba abierto al activarla, reinicialo una vez.
- Las carpetas quedan dentro de `Rocket League`. No guarda clips en entrenamiento, contra bots ni en las repeticiones de los goles.

## Clips por voz

Guarda un clip al decir una frase, igual que con la tecla. Viene apagado: se activa en la ventana, y ahí elegís con cuáles funciona: «Clip that», «Clipeá eso», «Clip», «Clipeo» o «Sacá clip».

- Usa el micrófono elegido en Clipeo, aunque no lo grabes en los clips, y solo escucha mientras está grabando.
- Decí la frase sola, con una pausa antes y después. Dentro de una oración no cuenta.
- «Clip» es la más fácil de confundir con otras palabras, como «click». Si guarda clips de más, apagala.
- **Solo mi voz** ignora a los demás. La primera vez pide decir cada frase tres veces; con **Enseñar** se repite, por ejemplo si cambiás de micrófono.
- No es infalible: con mucho ruido puede no reconocerte, y una voz muy parecida puede pasar. No lo uses como medida de seguridad.
- La huella de tu voz queda en `huella.txt`, junto al programa. Son números, no grabaciones. No la compartas; para borrarla, borrá ese archivo.
- Usa el reconocimiento de voz de Windows. Funciona sin internet y no guarda lo que escucha. Con Clipeo en inglés, las frases pasan al inglés solo si Windows tiene ese reconocimiento; en ese caso hay que volver a enseñarle tu voz.

El modelo que compara voces, `voz.onnx`, es ResNet34-LM de [WeSpeaker](https://github.com/wenet-e2e/wespeaker), entrenado con VoxCeleb y convertido por [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx). Tiene que estar en la misma carpeta que `Clipeo.exe`.

## Donar

Clipeo es gratis. Si te sirve, podés apoyarlo en [Cafecito](https://cafecito.app/Fricky) o [Ko-fi](https://ko-fi.com/Frickyy).

## Compilar

No hace falta instalar nada, usa el compilador que trae Windows:

```powershell
powershell -ExecutionPolicy Bypass -File .\compilar.ps1
```

`instalador\armar.ps1` arma los instaladores de los tres programas con [Inno Setup 6](https://jrsoftware.org/isinfo.php).

`comparar.ps1` mide el consumo de Clipeo y de Medal al mismo tiempo.

## Licencia

El código de Clipeo es libre, con licencia [MIT](LICENSE). El modelo `voz.onnx` no es parte de esa licencia: es de WeSpeaker, que lo publica con [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
