using System.Globalization;

namespace Glifomando;

/// <summary>Textos en español o inglés, según el idioma de Windows (o --idioma es|en).</summary>
static class Texts
{
    public static bool Spanish = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "es" or "ca" or "gl" or "eu";

    static string Pick(string es, string en) => Spanish ? es : en;

    public static string Pause => Pick("Pausar  (Ctrl+Alt+P)", "Pause  (Ctrl+Alt+P)");
    public static string Colours => Pick("Símbolos de colores", "Coloured symbols");
    public static string Share => Pick("Visible al compartir pantalla", "Visible when sharing the screen");
    public static string ShareFailed => Pick("Este equipo no permite leer solo la ventana del juego. Los símbolos seguirán ocultos al compartir.", "This PC cannot read just the game window. The symbols will stay hidden when sharing.");
    public static string Exit => Pick("Salir", "Exit");
    public static string Started => Pick("En marcha. Ctrl+Alt+P para pausar.", "Running. Press Ctrl+Alt+P to pause.");
    public static string AlreadyRunning => Pick("Ya está en marcha: mira junto al reloj.", "Already running: look next to the clock.");
    public static string OldWindows => Pick("Hace falta Windows 10 versión 2004 o posterior.", "Windows 10 version 2004 or later is required.");
}
