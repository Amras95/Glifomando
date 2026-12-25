# Glifomando

**Español** · [English](README.en.md)

**Cambia en pantalla los botones de Xbox por los de DualSense (PS5).**

¿Juegas con un mando DualSense y el juego solo enseña botones de Xbox? Este programa mira la pantalla,
reconoce los botones de Xbox y dibuja encima los de PlayStation. No modifica el juego.

> [!IMPORTANT]
> **Hace falta .NET 10 Desktop Runtime (x64)**, gratuito y de Microsoft: **[Descargar .NET](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe)** ([página oficial](https://dotnet.microsoft.com/download/dotnet/10.0)).
> Sin él, el programa no se abre. A cambio, ocupa menos de 1 MB.

> [!WARNING]
> **No está probado a fondo con sistemas anti-cheat.** El programa no modifica el juego ni da ventaja, pero algún anti-cheat podría desconfiar de él. **Ciérralo antes de jugar online** (pausarlo no basta) y úsalo bajo tu responsabilidad.

![Antes y después](docs/ejemplo.png)

| Xbox | DualSense |
|---|---|
| A / B / X / Y | ✕ / ○ / □ / △ |
| LB / RB | L1 / R1 |
| LT / RT | L2 / R2 |
| LS / RS | L3 / R3 |
| View / Menu | Create / Options |

## Uso

1. Instala [.NET 10 Desktop Runtime (x64)](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe) si no lo tienes.
2. Descarga `Glifomando.exe` de [Releases](https://github.com/Amras95/Glifomando/releases/latest).
3. Pon el juego en **ventana sin bordes** y abre el programa.

Aparece un triángulo junto al reloj: con clic derecho puedes pausarlo, cambiar los símbolos a blanco o salir.
**Ctrl+Alt+P** también lo pausa.

El programa se muestra en español o en inglés, según el idioma de Windows.

Requiere Windows 10 (versión 2004) o posterior, de 64 bits.

## Compartir pantalla o grabar

Normalmente los símbolos solo los ves tú. Para que los vean los demás, haz clic derecho en el triángulo y activa
**Visible al compartir pantalla**. Después:

- **Discord:** comparte la **pantalla entera**, no solo el juego.
- **OBS:** usa **Captura de pantalla**, no «Captura de juego» ni «Captura de ventana».

Al compartir la pantalla entera también se ven tus notificaciones y chats. En Windows 10 puede aparecer un borde amarillo
alrededor del juego: lo pone Windows. La opción se apaga al salir; para arrancar con ella, usa `--compartir`.

## Juegos probados

| Juego | Estado |
|---|---|
| *Silver Palace* | ✅ Funciona |
| *Disgaea PC* | ✅ Funciona |
| *BLEACH Rebirth of Souls* | 🟡 A medias: a un usuario le sustituye bien los botones, pero falta probarlo a fondo. Usa Easy Anti-Cheat |

### ¿Lo pruebas en otro juego?

¡Toda ayuda es bienvenida! No podemos probar todos los juegos, así que si lo usas en otro, cuéntanos cómo va
[abriendo un aviso (issue)](https://github.com/Amras95/Glifomando/issues/new), funcione o no. Trataremos de solucionar los problemas. Ayuda mucho incluir:

- El nombre del juego y la versión de Glifomando.
- Una captura con **Win + Impr Pant** donde se vean los botones que no cambia.
- Si algo se cierra, el mensaje de error.

Los avisos son públicos: tapa tu nombre o identificador de jugador si sale en la captura.

## Limitaciones

- Ajustado con *Silver Palace* y *Disgaea PC* a 1920×1080. En otros juegos puede no reconocer algunos iconos.
- La cruceta y las direcciones de los sticks se dejan como están, porque se entienden igual en los dos mandos.
- Puede confundirse con letras sueltas o iconos parecidos fuera del juego: mejor pausarlo cuando no juegues.
- Los símbolos no salen en capturas ni grabaciones si no activas «Visible al compartir pantalla».

## Compilar

Con el SDK de .NET 10 instalado, haz doble clic en `compilar.bat`. El programa queda en `exe\Glifomando.exe`.

Opciones para probar:

```
Glifomando.exe --idioma en                    fuerza el idioma (es o en)
Glifomando.exe --monitor 2                    usa otro monitor
Glifomando.exe --compartir                    arranca visible al compartir pantalla
Glifomando.exe --imagen entrada.png sal.png   convierte una captura guardada
Glifomando.exe --parpadeo captura.png         mide la estabilidad de los iconos (añade opaco si el menú no es transparente)
Glifomando.exe --prueba carpeta               comprueba el detector con escenas generadas
```

## Cómo funciona

1. Captura el monitor (o solo la ventana del juego, si está visible al compartir) y lo divide en regiones de color parecido.
2. Se queda con las que tienen forma de disco, aro o placa.
3. Compara la letra de dentro con plantillas de todo el alfabeto, para descartar las que no son botones.
4. Dibuja el símbolo en una ventana transparente que deja pasar los clics.

## Apoya el proyecto

Si te ha servido, puedes invitarme a un café: [☕ ko-fi.com/amrasmithandir95](https://ko-fi.com/amrasmithandir95)

---

Proyecto de aficionado, sin relación con Microsoft, Xbox, Sony ni PlayStation. Hecho con ayuda de Claude.
