using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Glifomando;

/// <summary>Prueba con escenas inventadas. Usa fuentes que NO están entre las plantillas del detector.</summary>
static class SelfTest
{
    static readonly string[] Fonts = ["Calibri", "Franklin Gothic Medium", "Corbel", "Candara"];
    static readonly string[] Styles = ["disco oscuro, letra color", "disco color, letra blanca", "disco blanco, letra negra", "anillo blanco", "letra suelta sobre negro"];
    static readonly Color[] Colours = [Color.FromArgb(96, 187, 70), Color.FromArgb(222, 52, 46), Color.FromArgb(40, 130, 222), Color.FromArgb(240, 186, 30)];

    public static int Run(string folder)
    {
        Directory.CreateDirectory(folder);
        var rnd = new Random(7);
        var shared = new Detector(1920, 1080);
        var misses = new SortedDictionary<string, int>();
        int falsePositives = 0;
        double ms = 0; int scenes = 0;
        var ok = new Dictionary<string, (int ok, int total)>();
        for (int bgKind = 0; bgKind < 4; bgKind++)
            foreach (var font in Fonts)
            {
                using var bmp = new Bitmap(1920, 1080, PixelFormat.Format32bppArgb);
                var truth = new List<(Button b, RectangleF box, string key)>();
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    Background(g, bgKind, rnd);
                    int y = 40;
                    foreach (int d in new[] { 22, 28, 36, 48, 64, 90 })
                    {
                        for (int s = 0; s < Styles.Length; s++)
                            for (int b = 0; b < 4; b++)
                            {
                                var box = new RectangleF(40 + (s * 4 + b) * 92 + rnd.NextSingle(), y + rnd.NextSingle(), d, d);
                                Face(g, (Button)b, s, box, font);
                                truth.Add(((Button)b, box, $"{Styles[s]}"));
                            }
                        y += d + 24;
                    }
                    foreach (int h in new[] { 20, 28, 40 })
                    {
                        for (int b = 4; b < 8; b++)
                        {
                            var box = new RectangleF(60 + (b - 4) * 140, y, h * 1.7f, h);
                            using var p = Glyphs.RoundRect(box, h * 0.25f);
                            g.FillPath(Brushes.WhiteSmoke, p);
                            Text(g, ((Button)b).ToString(), font, Color.FromArgb(20, 20, 20), box, 0.55f);
                            truth.Add(((Button)b, box, "LB RB LT RT"));
                        }
                        // Señuelos: otras letras en discos y placas, que NO deben cambiarse.
                        string decoys = "CDEGHKMNOPQRSVWZ48";
                        for (int k = 0; k < decoys.Length; k++)
                        {
                            var box = new RectangleF(680 + k * 60, y, h, h);
                            g.FillEllipse(Brushes.WhiteSmoke, box);
                            Text(g, decoys[k].ToString(), font, Color.Black, box, 0.55f);
                        }
                        y += h + 24;
                    }
                    using var tf = new Font(font, 20, FontStyle.Bold, GraphicsUnit.Pixel);
                    g.FillRectangle(Brushes.Black, 40, y, 1500, 40);
                    g.DrawString("ABXY: PULSA A PARA BUSCAR, X O Y PARA VOLVER. BABY AXY BAY", tf, Brushes.Red, 50, y + 8);
                    g.DrawString("A B X Y  BOTONES  A 1 B 2 X 3 Y 4", tf, Brushes.LimeGreen, 850, y + 8);
                }
                if (scenes == 0) for (int k = 0; k < 30; k++) Detect(bmp, shared); // calentamiento
                var watch = Stopwatch.StartNew();
                var hits = Detect(bmp, shared);
                if (scenes++ > 0) ms += watch.Elapsed.TotalMilliseconds;
                if (font == Fonts[^1]) Console.WriteLine($"fondo {bgKind}: {watch.Elapsed.TotalMilliseconds:0.0} ms, de ellos {shared.SegmentMs:0.0} en dividir en regiones");
                foreach (var t in truth)
                {
                    int i = hits.FindIndex(h => h.Button == t.b && Overlap(h.Box, t.box) > 0.6f);
                    if (i >= 0) hits.RemoveAt(i);
                    if (i < 0) { string mk = $"{t.key} | {t.b} | {t.box.Height:0}px"; misses[mk] = misses.GetValueOrDefault(mk) + 1; }
                    ok.TryGetValue(t.key, out var v);
                    ok[t.key] = (v.ok + (i >= 0 ? 1 : 0), v.total + 1);
                }
                falsePositives += hits.Count;
                foreach (var h in hits) Console.WriteLine($"  sobra: fondo {bgKind} {font}: {h}");
                if (font == Fonts[0])
                {
                    bmp.Save(Path.Combine(folder, $"escena{bgKind}_antes.png"));
                    Annotate(bmp, Detect(bmp));
                    bmp.Save(Path.Combine(folder, $"escena{bgKind}_despues.png"));
                }
            }
        foreach (var (k, v) in ok) Console.WriteLine($"{k,-28} {v.ok}/{v.total}  ({100.0 * v.ok / v.total:0.0} %)");
        Console.WriteLine("Fallos: " + string.Join("; ", misses.Select(m => $"{m.Key} x{m.Value}")));
        Console.WriteLine($"Falsos positivos: {falsePositives} en {scenes} escenas");
        Console.WriteLine($"Tiempo medio por fotograma 1920x1080: {ms / (scenes - 1):0.0} ms");
        return 0;
    }

    public static unsafe List<Hit> Detect(Bitmap bmp, Detector? detector = null)
    {
        var d = bmp.LockBits(new Rectangle(Point.Empty, bmp.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try { return (detector ?? new Detector(bmp.Width, bmp.Height)).Detect((byte*)d.Scan0, d.Stride).Where(h => !h.Weak).ToList(); }
        finally { bmp.UnlockBits(d); }
    }

    /// <summary>Simula vídeo a partir de una captura (ruido y cambios de luz) y cuenta apariciones, cortes y saltos.</summary>
    public static unsafe int Flicker(Bitmap image, bool opaque)
    {
        const int Frames = 120;
        float ghost = opaque ? 0 : 0.2f, pulse = opaque ? 0.1f : 0.25f; // opaque: menús sin transparencia, con menos ruido
        int grain = opaque ? 2 : 7;
        var rnd = new Random(3);
        var detector = new Detector(image.Width, image.Height);
        var tracker = new Tracker();
        var last = new Dictionary<string, RectangleF>();
        var stats = new SortedDictionary<string, (int seen, int cuts, int jumps)>();
        var scores = new SortedDictionary<string, (float min, int strong)>();
        var noise = new sbyte[100003];
        for (int i = 0; i < noise.Length; i++) noise[i] = (sbyte)rnd.Next(-grain, grain + 1);
        using var original = (Bitmap)image.Clone();
        var clean = original.LockBits(new Rectangle(Point.Empty, original.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        for (int f = 0; f < Frames; f++)
        {
            using var frame = (Bitmap)image.Clone();
            var d = frame.LockBits(new Rectangle(Point.Empty, frame.Size), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            float light = 1 + pulse * MathF.Sin(f * 0.21f);
            byte* src = (byte*)clean.Scan0; // otra zona de la imagen que se desplaza por detrás, como si el icono fuera translúcido
            int shift = (300 + f * 7) * 4 + (200 + f * 3) * d.Stride, total = d.Stride * d.Height;
            byte* p = (byte*)d.Scan0;
            for (int i = 0; i < total; i++)
                if (i % 4 != 3) p[i] = (byte)Math.Clamp(p[i] * light + ghost * (src[(i + shift) % total] - 40) + noise[(i + f * 7919) % noise.Length], 0, 255);
            var raw = detector.Detect(p, d.Stride);
            foreach (var h in raw)
            {
                string b = h.Button.ToString();
                var v = scores.GetValueOrDefault(b, (1f, 0));
                scores[b] = (Math.Min(v.Item1, h.Score), v.Item2 + (h.Weak ? 0 : 1));
            }
            var now = tracker.Update(raw);
            frame.UnlockBits(d);
            var current = new Dictionary<string, RectangleF>();
            foreach (var h in now) current[$"{h.Button} ({(int)(h.Box.X + h.Box.Width / 2) / 24 * 24},{(int)(h.Box.Y + h.Box.Height / 2) / 24 * 24})"] = h.Box;
            foreach (var (k, box) in current)
            {
                var v = stats.GetValueOrDefault(k);
                stats[k] = (v.seen + 1, v.cuts, v.jumps + (last.TryGetValue(k, out var old) && old != box ? 1 : 0));
            }
            foreach (var k in last.Keys.Where(k => !current.ContainsKey(k))) { var v = stats[k]; stats[k] = (v.seen, v.cuts + 1, v.jumps); }
            last = current;
        }
        original.UnlockBits(clean);
        foreach (var (k, v) in scores) Console.WriteLine($"{k,-5} lecturas seguras {v.strong}/{Frames}, puntuación mínima {v.min:0.00}");
        foreach (var (k, v) in stats) Console.WriteLine($"{k,-20} visible {v.seen}/{Frames}  cortes {v.cuts}  saltos {v.jumps}");
        return 0;
    }

    public static void Annotate(Bitmap bmp, List<Hit> hits)
    {
        using var g = Graphics.FromImage(bmp);
        foreach (var h in hits) Glyphs.Draw(g, h, true);
    }

    static float Overlap(RectangleF a, RectangleF b)
    {
        var i = RectangleF.Intersect(a, b);
        float s = i.Width * i.Height;
        return s / (a.Width * a.Height + b.Width * b.Height - s);
    }

    static void Background(Graphics g, int kind, Random rnd)
    {
        if (kind == 0) { g.Clear(Color.FromArgb(38, 44, 58)); return; }
        using var grad = new LinearGradientBrush(new Rectangle(0, 0, 1920, 1080), Color.FromArgb(70, 110, 160), Color.FromArgb(170, 140, 90), 60f);
        g.FillRectangle(grad, 0, 0, 1920, 1080);
        if (kind == 1) return;
        for (int i = 0; i < (kind == 2 ? 600 : 9000); i++)
        {
            using var b = new SolidBrush(Color.FromArgb(rnd.Next(60, 255), rnd.Next(256), rnd.Next(256), rnd.Next(256)));
            float s = kind == 2 ? rnd.Next(20, 160) : rnd.Next(3, 30);
            float x = rnd.Next(1920), y = rnd.Next(1080);
            if (rnd.Next(2) == 0) g.FillEllipse(b, x, y, s, s); else g.FillRectangle(b, x, y, s, s * 0.7f);
        }
    }

    static void Face(Graphics g, Button b, int style, RectangleF box, string font)
    {
        var colour = Colours[(int)b];
        using var dark = new SolidBrush(Color.FromArgb(22, 22, 24));
        using var fill = new SolidBrush(colour);
        switch (style)
        {
            case 0: g.FillEllipse(dark, box); Text(g, b.ToString(), font, colour, box, 0.55f); break;
            case 1: g.FillEllipse(fill, box); Text(g, b.ToString(), font, Color.White, box, 0.55f); break;
            case 2: g.FillEllipse(Brushes.White, box); Text(g, b.ToString(), font, Color.Black, box, 0.55f); break;
            case 3:
                g.FillEllipse(dark, box);
                float t = Math.Max(2.5f, box.Width * 0.08f);
                using (var pen = new Pen(Color.White, t)) g.DrawEllipse(pen, RectangleF.Inflate(box, -t / 2, -t / 2));
                Text(g, b.ToString(), font, Color.White, box, 0.48f);
                break;
            case 4:
                g.FillRectangle(Brushes.Black, RectangleF.Inflate(box, 1, 6));
                Text(g, b.ToString(), font, colour, box, 0.57f);
                break;
        }
    }

    static void Text(Graphics g, string text, string font, Color c, RectangleF box, float height)
    {
        using var p = new GraphicsPath();
        using var fam = new FontFamily(font);
        p.AddString(text, fam, (int)FontStyle.Bold, 100, PointF.Empty, StringFormat.GenericTypographic);
        var b = p.GetBounds();
        float s = box.Height * height / b.Height;
        using var m = new Matrix();
        m.Translate(box.X + box.Width / 2, box.Y + box.Height / 2);
        m.Scale(s, s);
        m.Translate(-b.X - b.Width / 2, -b.Y - b.Height / 2);
        p.Transform(m);
        using var br = new SolidBrush(c);
        g.FillPath(br, p);
    }
}
