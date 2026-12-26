namespace Glifomando;

static class Program
{
    /// <summary>
    /// Sin argumentos: arranca el overlay en el monitor principal.
    ///   --idioma es|en               fuerza el idioma (por defecto, el de Windows)
    ///   --monitor N                  usa otro monitor (1, 2, ...)
    ///   --compartir                  arranca con los símbolos visibles al compartir pantalla
    ///   --imagen entrada salida      convierte una captura guardada
    ///   --prueba carpeta             comprueba el detector
    ///   --diagnostico                mira la pantalla una vez y escribe lo que reconoce
    ///   --parpadeo captura [opaco]   mide la estabilidad de los iconos con una captura (opaco: menús sin transparencia)
    ///   --log                        escribe lo que detecta
    /// </summary>
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args is ["--prueba", var folder]) return SelfTest.Run(folder);
        if (args is ["--imagen", var input, var output])
        {
            using var file = new Bitmap(input);
            using var bmp = file.Clone(new Rectangle(Point.Empty, file.Size), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var detector = new Detector(bmp.Width, bmp.Height);
            for (int i = 0; i < 40; i++) SelfTest.Detect(bmp, detector); // calentamiento
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var hits = SelfTest.Detect(bmp, detector);
            Console.WriteLine($"{watch.Elapsed.TotalMilliseconds:0.0} ms ({detector.SegmentMs:0.0} en dividir en regiones)");
            Detector.Debug = Environment.GetEnvironmentVariable("GLIFOMANDO_DEBUG") == "1";
            if (Detector.Debug) SelfTest.Detect(bmp, detector);
            foreach (var h in hits) Console.WriteLine(h);
            SelfTest.Annotate(bmp, hits);
            bmp.Save(output);
            return 0;
        }

        if (args is ["--parpadeo", var still, ..])
        {
            using var file = new Bitmap(still);
            using var bmp = file.Clone(new Rectangle(Point.Empty, file.Size), System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            return SelfTest.Flicker(bmp, args.Contains("opaco"));
        }
        if (args is ["--diagnostico"]) return Diagnose();

        int lang = Array.IndexOf(args, "--idioma");
        if (lang >= 0 && lang + 1 < args.Length) Texts.Spanish = args[lang + 1] != "en";

        using var single = new Mutex(true, "Glifomando", out bool first);
        if (!first) { MessageBox.Show(Texts.AlreadyRunning, "Glifomando"); return 1; }

        // Todo el programa, también los hilos auxiliares, cede el paso al juego.
        System.Diagnostics.Process.GetCurrentProcess().PriorityClass = System.Diagnostics.ProcessPriorityClass.BelowNormal;

        var screen = Screen.PrimaryScreen!;
        int m = Array.IndexOf(args, "--monitor");
        if (m >= 0 && m + 1 < args.Length && int.TryParse(args[m + 1], out int n) && n >= 1 && n <= Screen.AllScreens.Length)
            screen = Screen.AllScreens[n - 1];
        var overlay = new Overlay(screen.Bounds, args.Contains("--log"), args.Contains("--compartir"));
        if (args.Contains("--congelar")) // pruebas: a los 5 s se congela y a los 9 s se cierra
        {
            var t = new System.Windows.Forms.Timer { Interval = 5000 };
            t.Tick += (_, _) => { if (t.Interval == 5000) { overlay.FreezeForScreenshot(); t.Interval = 4000; } else overlay.Close(); };
            t.Start();
        }
        Application.Run(overlay);
        return 0;
    }

    static unsafe int Diagnose()
    {
        var area = Screen.PrimaryScreen!.Bounds;
        using var grab = new ScreenGrabber(area);
        bool ok = grab.Grab();
        long sum = 0;
        for (int i = 0; i < grab.Bytes; i += 404) sum += grab.Pixels[i];
        Console.WriteLine($"Captura {area.Width}x{area.Height}: {(ok ? "correcta" : "fallida")}, brillo medio {sum / (grab.Bytes / 404)}");
        var hits = new Detector(area.Width, area.Height).Detect(grab.Pixels, grab.Stride).Where(h => !h.Weak).ToList();
        foreach (var h in hits) Console.WriteLine(h);
        if (hits.Count == 0) return 0;
        // Recortes ampliados de lo reconocido (nada más de la pantalla) para poder comprobarlo.
        using var shot = new Bitmap(area.Width, area.Height, grab.Stride, System.Drawing.Imaging.PixelFormat.Format32bppRgb, (nint)grab.Pixels);
        using var sheet = new Bitmap(200 * hits.Count, 200);
        using (var g = Graphics.FromImage(sheet))
        {
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.NearestNeighbor;
            for (int i = 0; i < hits.Count; i++) g.DrawImage(shot, new RectangleF(i * 200, 0, 195, 200), RectangleF.Inflate(hits[i].Box, 8, 8), GraphicsUnit.Pixel);
        }
        sheet.Save("diagnostico.png");
        return 0;
    }
}
