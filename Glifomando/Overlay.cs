using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Glifomando;

/// <summary>Copia el monitor a memoria con GDI. No toca el juego: solo lee lo que ya está en pantalla.</summary>
unsafe sealed class ScreenGrabber : IDisposable
{
    readonly Rectangle area;
    readonly nint dc, bitmap, old;
    public byte* Pixels { get; }
    public int Stride => area.Width * 4;
    public int Bytes => Stride * area.Height;

    public ScreenGrabber(Rectangle bounds)
    {
        area = bounds;
        dc = Native.CreateCompatibleDC(0);
        var bi = new Native.BITMAPINFOHEADER { biSize = sizeof(Native.BITMAPINFOHEADER), biWidth = bounds.Width, biHeight = -bounds.Height, biPlanes = 1, biBitCount = 32 };
        bitmap = Native.CreateDIBSection(dc, ref bi, 0, out nint bits, 0, 0);
        if (bitmap == 0) throw new InvalidOperationException("No se pudo reservar la imagen de captura.");
        old = Native.SelectObject(dc, bitmap);
        Pixels = (byte*)bits;
    }

    public bool Grab()
    {
        nint screen = Native.GetDC(0);
        bool ok = Native.BitBlt(dc, 0, 0, area.Width, area.Height, screen, area.X, area.Y, 0x00CC0020);
        Native.ReleaseDC(0, screen);
        Native.GdiFlush();
        return ok;
    }

    public void Dispose() { Native.SelectObject(dc, old); Native.DeleteObject(bitmap); Native.DeleteDC(dc); }
}

/// <summary>
/// Suaviza las detecciones para que no parpadeen: exige 2 lecturas seguras para aparecer, después se
/// conforma con lecturas dudosas, aguanta unos fotogramas sin verse e ignora cambios de tamaño pasajeros.
/// </summary>
class Tracker
{
    const int Hold = 4, Settle = 2; // en lecturas: unas tres décimas de segundo como mucho
    class Track { public Hit Hit; public int Seen, Missed, Moved; }
    readonly List<Track> tracks = new();

    public List<Hit> Update(List<Hit> hits)
    {
        foreach (var t in tracks) t.Missed++;
        foreach (var h in hits)
        {
            var t = tracks.Where(t => t.Missed > 0 && t.Hit.Button == h.Button && Distance(t.Hit, h) < h.Box.Width * 0.9f)
                          .MinBy(t => Distance(t.Hit, h));
            if (t == null)
            {
                if (!h.Weak) tracks.Add(new Track { Hit = h, Seen = 1 });
                continue;
            }
            if (!h.Weak || t.Seen >= 2) t.Seen++;
            t.Missed = 0;
            float moved = Distance(t.Hit, h);
            if (moved <= 1.2f && Math.Abs(t.Hit.Box.Width - h.Box.Width) <= 2) t.Moved = 0;
            else if (moved > 4 || ++t.Moved >= Settle) { t.Hit = h; t.Moved = 0; }
        }
        tracks.RemoveAll(t => t.Missed > (t.Seen < 2 ? 0 : Hold));
        return tracks.Where(t => t.Seen >= 2).Select(t => t.Hit).ToList();
    }

    /// <summary>¿Hay algún símbolo visto una sola vez, pendiente de confirmar?</summary>
    public bool Waiting => tracks.Any(t => t.Seen < 2);

    public void Clear() => tracks.Clear();

    static float Distance(Hit a, Hit b)
    {
        float dx = a.Box.X + a.Box.Width / 2 - b.Box.X - b.Box.Width / 2, dy = a.Box.Y + a.Box.Height / 2 - b.Box.Y - b.Box.Height / 2;
        return MathF.Sqrt(dx * dx + dy * dy);
    }
}

/// <summary>Ventana transparente, siempre encima y que deja pasar los clics.</summary>
unsafe class Overlay : Form
{
    // El juego va primero: unas 12 lecturas por segundo y, si una cuesta mucho, se descansa al menos lo mismo que ha tardado.
    // Cuando aparece un símbolo nuevo se mira otra vez enseguida, porque hacen falta dos lecturas para mostrarlo.
    const int FrameMs = 80, ConfirmMs = 25;
    readonly Rectangle area;
    readonly bool log;
    readonly NotifyIcon tray;
    readonly ToolStripMenuItem pauseItem, colourItem, shareItem;
    readonly CancellationTokenSource stop = new();
    readonly Icon icon;
    Bitmap? canvas;
    volatile bool paused, colour = true;
    volatile bool redraw;
    volatile bool share; // leer solo la ventana del juego, para que los demás programas vean los símbolos
    bool blank = true;

    public Overlay(Rectangle bounds, bool log, bool share)
    {
        area = bounds; this.log = log; this.share = share;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        Text = "Glifomando";

        pauseItem = new ToolStripMenuItem(Texts.Pause, null, (_, _) => TogglePause());
        colourItem = new ToolStripMenuItem(Texts.Colours, null, (_, _) => { colour = !colour; colourItem!.Checked = colour; redraw = true; }) { Checked = true };
        shareItem = new ToolStripMenuItem(Texts.Share, null, (_, _) => ToggleShare()) { Checked = share };
        var menu = new ContextMenuStrip();
        menu.Items.AddRange([pauseItem, colourItem, shareItem, new ToolStripSeparator(), new ToolStripMenuItem(Texts.Exit, null, (_, _) => Close())]);
        icon = MakeIcon();
        tray = new NotifyIcon { Icon = icon, Text = "Glifomando", ContextMenuStrip = menu, Visible = true };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x80000 | 0x20 | 0x80 | 0x8 | 0x8000000; // LAYERED, TRANSPARENT, TOOLWINDOW, TOPMOST, NOACTIVATE
            return p;
        }
    }
    protected override bool ShowWithoutActivation => true;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        // Imprescindible: si la captura viera nuestros símbolos, taparían los de Xbox y parpadearía.
        if (!Native.SetWindowDisplayAffinity(Handle, 0x11))
        {
            tray.Visible = false;
            MessageBox.Show(Texts.OldWindows, Text);
            Close();
            return;
        }
        Native.RegisterHotKey(Handle, 1, 0x4003, (uint)Keys.P); // Ctrl+Alt+P
        Render([]);
        new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
        tray.ShowBalloonTip(3000, Text, Texts.Started, ToolTipIcon.None);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x312) TogglePause();
        base.WndProc(ref m);
    }

    /// <summary>Solo para pruebas: congela lo dibujado y lo hace visible en capturas de pantalla.</summary>
    public void FreezeForScreenshot() { stop.Cancel(); Native.SetWindowDisplayAffinity(Handle, 0); }

    void TogglePause()
    {
        paused = !paused;
        pauseItem.Checked = paused;
        if (paused) Render([]);
        else redraw = true;
    }

    void ToggleShare()
    {
        share = !share;
        shareItem.Checked = share;
        // Al activarlo, los símbolos se muestran cuando el hilo de lectura ya mira solo la ventana (ver Loop).
        if (!share) Native.SetWindowDisplayAffinity(Handle, 0x11);
    }

    void ShareFailed()
    {
        share = false;
        shareItem.Checked = false;
        MessageBox.Show(Texts.ShareFailed, Text);
    }

    void Loop()
    {
        WindowCapture? window = null;
        try
        {
            using var grab = new ScreenGrabber(area);
            var detector = new Detector(area.Width, area.Height);
            var tracker = new Tracker();
            var previous = new byte[grab.Bytes];
            List<Hit> raw = [], shown = [];
            var clock = new Stopwatch();
            int frame = 0;
            bool hurried = false; // solo una lectura rápida seguida: un falso positivo que va y viene no acelera el resto
            while (!stop.IsCancellationRequested)
            {
                if (paused) { tracker.Clear(); shown = []; Thread.Sleep(100); continue; }
                clock.Restart();
                if (share && window == null)
                {
                    try { window = new WindowCapture(area); }
                    catch (Exception e) when (e is System.Runtime.InteropServices.COMException or EntryPointNotFoundException or DllNotFoundException)
                    {
                        share = false;
                        BeginInvoke(ShareFailed);
                        continue;
                    }
                    new Span<byte>(grab.Pixels, grab.Bytes).Clear();
                    BeginInvoke(() => { if (share) Native.SetWindowDisplayAffinity(Handle, 0); });
                }
                else if (!share && window != null)
                {
                    window.Dispose();
                    window = null;
                    Thread.Sleep(60); // que a Windows le dé tiempo a ocultar los símbolos antes de volver a leer la pantalla
                }
                if (window != null) window.Grab(grab.Pixels, grab.Stride);
                if (window != null || grab.Grab())
                {
                    var now = new ReadOnlySpan<byte>(grab.Pixels, grab.Bytes);
                    if (!now.SequenceEqual(previous))
                    {
                        raw = detector.Detect(grab.Pixels, grab.Stride);
                        now.CopyTo(previous);
                    }
                    var next = tracker.Update(raw);
                    if (redraw || !next.SequenceEqual(shown))
                    {
                        redraw = false;
                        shown = next;
                        BeginInvoke(() => { if (!paused) Render(next); });
                        if (log) Console.WriteLine($"{clock.ElapsedMilliseconds} ms  " + string.Join(" ", next.Select(h => $"{h.Button}@{h.Box.X:0},{h.Box.Y:0}")));
                    }
                }
                // Algunos juegos se ponen encima al coger el foco: volvemos a subir.
                if (frame++ % 12 == 0) BeginInvoke(() => Native.SetWindowPos(Handle, -1, 0, 0, 0, 0, 0x13));
                hurried = !hurried && tracker.Waiting;
                int spent = (int)clock.ElapsedMilliseconds;
                Thread.Sleep(Math.Max(hurried ? 2 : spent, (hurried ? ConfirmMs : FrameMs) - spent));
            }
        }
        catch (InvalidOperationException) when (stop.IsCancellationRequested || IsDisposed) { }
        finally { window?.Dispose(); }
    }

    void Render(List<Hit> hits)
    {
        if (hits.Count == 0 && blank && canvas != null) return;
        blank = hits.Count == 0;
        canvas ??= new Bitmap(area.Width, area.Height, PixelFormat.Format32bppPArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.Transparent);
            foreach (var h in hits) Glyphs.Draw(g, h, colour);
        }
        nint screen = Native.GetDC(0), mem = Native.CreateCompatibleDC(screen), bmp = canvas.GetHbitmap(Color.FromArgb(0)), old = Native.SelectObject(mem, bmp);
        var pos = area.Location; var size = area.Size; var src = Point.Empty;
        var blend = new Native.BLENDFUNCTION { SourceConstantAlpha = 255, AlphaFormat = 1 };
        Native.UpdateLayeredWindow(Handle, screen, ref pos, ref size, mem, ref src, 0, ref blend, 2);
        Native.SelectObject(mem, old); Native.DeleteObject(bmp); Native.DeleteDC(mem); Native.ReleaseDC(0, screen);
    }

    static Icon MakeIcon()
    {
        using var b = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(b)) Glyphs.Draw(g, new Hit(Button.Y, new RectangleF(2, 2, 28, 28), 1), true);
        return Icon.FromHandle(b.GetHicon());
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        stop.Cancel();
        tray.Visible = false;
        tray.Dispose();
        Native.UnregisterHotKey(Handle, 1);
        base.OnFormClosed(e);
    }
}

static unsafe class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public short biPlanes, biBitCount; public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }
    [DllImport("gdi32")] public static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] public static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] public static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32")] public static extern bool DeleteObject(nint o);
    [DllImport("gdi32")] public static extern bool GdiFlush();
    [DllImport("gdi32")] public static extern nint CreateDIBSection(nint dc, ref BITMAPINFOHEADER bi, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32")] public static extern bool BitBlt(nint d, int x, int y, int w, int h, nint s, int sx, int sy, uint rop);
    [DllImport("user32")] public static extern nint GetDC(nint w);
    [DllImport("user32")] public static extern int ReleaseDC(nint w, nint dc);
    [DllImport("user32")] public static extern bool SetWindowDisplayAffinity(nint w, uint a);
    [DllImport("user32")] public static extern bool SetWindowPos(nint w, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32")] public static extern bool RegisterHotKey(nint w, int id, uint mod, uint vk);
    [DllImport("user32")] public static extern bool UnregisterHotKey(nint w, int id);
    [DllImport("user32")] public static extern bool UpdateLayeredWindow(nint w, nint dst, ref Point pos, ref Size size, nint src, ref Point srcPos, int key, ref BLENDFUNCTION blend, int flags);
}
