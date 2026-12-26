using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Numerics;

namespace Glifomando;

/// <summary>
/// Busca botones de Xbox en una imagen BGRA.
/// 1) Divide la imagen en regiones de color casi uniforme.
/// 2) Se queda con las que tienen forma de disco/anillo (A B X Y), de placa (LB RB LT RT)
///    o que son directamente una letra del color correcto sobre fondo oscuro.
/// 3) Lee la letra comparándola con plantillas de todo el alfabeto, para descartar las demás.
/// </summary>
unsafe class Detector
{
    const int N = 20, Wide = 32; // alto de las plantillas; ancho de las de dos letras
    const int Strips = 2;        // núcleos que usa como mucho
    const int Tolerance = 12;    // diferencia máxima entre píxeles vecinos de una misma región
    const float Slack = 0.12f;   // margen por debajo del umbral que aún vale para mantener un icono
    const int MinDisc = 15, MaxDisc = 140;

    readonly int width, height;
    readonly int[] label, slot;
    readonly byte[] state; // segunda pasada: 0 neutro, Bright o Dark respecto a su entorno
    const byte Bright = 1, Dark = 2;
    int[] area = new int[4096], x0 = new int[4096], y0 = new int[4096], x1 = new int[4096], y1 = new int[4096], root = new int[4096];

    const string ViewIcon = "(view)", MenuIcon = "(menu)"; // iconos dibujados, no letras
    record Template(string C, float[] V, float Aspect);
    static readonly string[] Alphabet = [.. "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789?!+-<>".Select(c => c.ToString()), ViewIcon, MenuIcon];
    static readonly Template[] Letters = BuildTemplates(Alphabet, N);
    static readonly Template[] Faces = [.. Letters.Where(t => ToFace(t.C) != null)];
    // Con trazo fino, solo para letras claras con reborde: en el resto daría más falsos positivos.
    static readonly Template[] LightLetters = [.. Letters, .. BuildTemplates(Alphabet, N, thin: true)];
    static readonly Template[] LightFaces = [.. LightLetters.Where(t => ToFace(t.C) != null)];
    static readonly Template[] Shoulders = BuildTemplates(["LB", "RB", "LT", "RT", "LS", "RS"], Wide);
    static readonly Template[] Words = BuildTemplates(
        "LRDPBFIEHKUCOGTN".SelectMany(a => "BTSPDREIFKLVOHN1238".Select(b => $"{a}{b}")), Wide);

    public static bool Debug;
    public double SegmentMs { get; private set; }

    public Detector(int w, int h) { width = w; height = h; label = new int[w * h]; slot = new int[w * h]; state = new byte[w * h]; }

    public List<Hit> Detect(byte* px, int stride)
    {
        long t0 = Stopwatch.GetTimestamp();
        int regions = Segment(px, stride);
        SegmentMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        var hits = new List<Hit>();
        for (int i = 0; i < regions; i++)
        {
            int w = x1[i] - x0[i] + 1, h = y1[i] - y0[i] + 1;
            if (h < 9 || w < 6 || w > 240 || h > MaxDisc || area[i] < 20) continue;
            if (TryDisc(px, stride, i, w, h) is Hit d) hits.Add(d);
            else if (TryShoulder(px, stride, i, w, h) is Hit s) hits.Add(s);
            else if (TryBareLetter(px, stride, i, w, h) is Hit l) hits.Add(l);
        }
        int firstPass = hits.Count;
        // Segunda pasada para iconos pequeños o de aro fino, que la primera ve rotos en trozos.
        long t1 = Stopwatch.GetTimestamp();
        regions = SegmentContrast(px, stride);
        SegmentMs += Stopwatch.GetElapsedTime(t1).TotalMilliseconds;
        for (int i = 0; i < regions; i++)
        {
            int w = x1[i] - x0[i] + 1, h = y1[i] - y0[i] + 1;
            if (h < 12 || w < 12 || w > 170 || h > MaxDisc || area[i] < 20) continue;
            bool known = false; // ya reconocido en la primera pasada
            for (int k = 0; k < firstPass && !known; k++) known = !hits[k].Weak && hits[k].Box.Contains(x0[i] + w / 2f, y0[i] + h / 2f);
            if (known) continue;
            if (TryDisc(px, stride, i, w, h) is Hit d) hits.Add(d);
            else if (TryShoulder(px, stride, i, w, h, state[root[i]] == Bright ? 2 : 0) is Hit s) hits.Add(s);
        }
        // Si varios candidatos se solapan manda la primera pasada (el más grande: borde antes que relleno);
        // de la segunda, el más pequeño, porque puede incluir el halo de alrededor.
        static float Area(Hit h) => h.Box.Width * h.Box.Height;
        static bool Covers(RectangleF a, RectangleF b) => a.Contains(b.X + b.Width / 2, b.Y + b.Height / 2);
        var kept = new List<Hit>();
        foreach (var h in hits.Take(firstPass).OrderByDescending(Area).Concat(hits.Skip(firstPass).OrderBy(Area)).OrderBy(h => h.Weak))
            if (!kept.Any(k => Covers(k.Box, h.Box) || Covers(h.Box, k.Box))) kept.Add(h);
        return kept;
    }

    // ---------- Segmentación ----------

    int Segment(byte* px, int stride)
    {
        // Primera pasada en franjas paralelas; después se cosen las fronteras.
        Parallel.For(0, Strips, new ParallelOptions { MaxDegreeOfParallelism = Strips }, k => LabelStrip(px, stride, height * k / Strips, height * (k + 1) / Strips));
        fixed (int* lab = label)
        {
            for (int k = 1; k < Strips; k++)
            {
                int y = height * k / Strips;
                byte* p = px + (long)y * stride;
                for (int x = 0, i = y * width; x < width; x++, i++, p += 4)
                    if (Near(p, p - stride)) Union(lab, i, i - width);
            }
        }
        return Measure();
    }

    /// <summary>Numera las regiones y calcula su tamaño y posición.</summary>
    int Measure()
    {
        fixed (int* lab = label)
        {
            int count = 0;
            for (int i = 0, y = 0; y < height; y++)
                for (int x = 0; x < width; x++, i++)
                {
                    int r = lab[i];
                    if (r < 0) continue;
                    if (r != i) { r = lab[r]; lab[i] = r; } // las raíces siempre van antes: basta un salto
                    int s;
                    if (r == i)
                    {
                        s = count++;
                        if (s == area.Length) Grow();
                        slot[i] = s; root[s] = i; area[s] = 0; x0[s] = x1[s] = x; y0[s] = y;
                    }
                    else s = slot[r];
                    area[s]++;
                    if (x < x0[s]) x0[s] = x;
                    if (x > x1[s]) x1[s] = x;
                    y1[s] = y;
                }
            return count;
        }
    }

    void LabelStrip(byte* px, int stride, int from, int to)
    {
        fixed (int* lab = label)
            for (int y = from; y < to; y++)
            {
                byte* p = px + (long)y * stride;
                int i = y * width;
                for (int x = 0; x < width; x++, i++, p += 4)
                {
                    int me = i;
                    if (x > 0 && Near(p, p - 4)) me = lab[i - 1];
                    if (y > from && Near(p, p - stride))
                    {
                        int up = lab[i - width];
                        if (me == i) me = up;
                        else if (up != me) me = Union(lab, me, up);
                    }
                    lab[i] = me;
                }
            }
    }

    /// <summary>Regiones de píxeles más claros, o más oscuros, que la media de su entorno (en 8 direcciones).</summary>
    int SegmentContrast(byte* px, int stride)
    {
        const int Rad = 10, Side = 2 * Rad + 1, Delta = 22;
        var opt = new ParallelOptions { MaxDegreeOfParallelism = Strips };
        Parallel.For(0, Strips, opt, k =>
        {
            int from = height * k / Strips, to = height * (k + 1) / Strips;
            int w = width;
            var cols = new int[w];
            int Row(int y) => Math.Clamp(y, 0, height - 1);
            void Add(int y, int sign)
            {
                byte* p = px + (long)Row(y) * stride;
                for (int x = 0; x < w; x++, p += 4) cols[x] += sign * (p[0] + 2 * p[1] + p[2]);
            }
            for (int y = from - Rad; y <= from + Rad; y++) Add(y, 1);
            fixed (int* lab = label) fixed (byte* st = state)
                for (int y = from; y < to; y++)
                {
                    if (y > from) { Add(y + Rad, 1); Add(y - Rad - 1, -1); }
                    byte* p = px + (long)y * stride;
                    int i = y * w, sum = 0;
                    for (int x = -Rad; x < Rad; x++) sum += cols[Math.Clamp(x, 0, w - 1)];
                    for (int x = 0; x < w; x++, i++, p += 4)
                    {
                        sum += cols[Math.Min(w - 1, x + Rad)];
                        int diff = (p[0] + 2 * p[1] + p[2]) * (Side * Side) - sum;
                        sum -= cols[Math.Max(0, x - Rad)];
                        byte me = diff > 4 * Delta * Side * Side ? Bright : diff < -4 * Delta * Side * Side ? Dark : (byte)0;
                        st[i] = me;
                        if (me == 0) { lab[i] = -1; continue; }
                        int id = i;
                        if (x > 0 && st[i - 1] == me) id = lab[i - 1];
                        if (y > from) id = JoinUp(lab, st, i, x, me, id);
                        lab[i] = id;
                    }
                }
        });
        fixed (int* lab = label) fixed (byte* st = state)
            for (int k = 1; k < Strips; k++)
                for (int x = 0, i = height * k / Strips * width; x < width; x++, i++)
                    if (st[i] != 0) JoinUp(lab, st, i, x, st[i], lab[i]);
        return Measure();
    }

    int JoinUp(int* lab, byte* st, int i, int x, byte me, int id)
    {
        for (int dx = -1; dx <= 1; dx++)
        {
            if (x + dx < 0 || x + dx >= width || st[i - width + dx] != me) continue;
            int up = lab[i - width + dx];
            if (id == i) id = up;
            else if (up != id) id = Union(lab, id, up);
        }
        return id;
    }

    static int Union(int* lab, int a, int b)
    {
        a = Find(lab, a); b = Find(lab, b);
        if (a < b) { lab[b] = a; return a; }
        lab[a] = b; return b;
    }

    void Grow()
    {
        int n = area.Length * 2;
        Array.Resize(ref area, n); Array.Resize(ref root, n);
        Array.Resize(ref x0, n); Array.Resize(ref x1, n); Array.Resize(ref y0, n); Array.Resize(ref y1, n);
    }

    static bool Near(byte* a, byte* b) =>
        (uint)(a[0] - b[0] + Tolerance) <= 2 * Tolerance &&
        (uint)(a[1] - b[1] + Tolerance) <= 2 * Tolerance &&
        (uint)(a[2] - b[2] + Tolerance) <= 2 * Tolerance;

    static int Find(int* lab, int i)
    {
        while (lab[i] != i) { lab[i] = lab[lab[i]]; i = lab[i]; }
        return i;
    }

    /// <summary>Primera y última columna de la región en una fila; false si la fila está vacía.</summary>
    bool RowSpan(int i, int row, out int l, out int r)
    {
        int id = root[i], start = (y0[i] + row) * width;
        l = x0[i]; r = x1[i];
        while (l <= r && label[start + l] != id) l++;
        while (r > l && label[start + r] != id) r--;
        l -= x0[i]; r -= x0[i];
        return l <= r;
    }

    // ---------- Formas ----------

    Hit? TryDisc(byte* px, int stride, int i, int w, int h)
    {
        if (w < MinDisc || h < MinDisc || w > MaxDisc) return null;
        float ratio = w / (float)h;
        if (ratio < 0.87f || ratio > 1.15f) return null;
        float dev = 0, limit = (0.045f * w + 0.5f) * 2 * h;
        for (int y = 0; y < h; y++)
        {
            if (!RowSpan(i, y, out int l, out int r)) return null;
            float dy = (y + 0.5f - h / 2f) / (h / 2f), half = MathF.Sqrt(Math.Max(0, 1 - dy * dy)) * w / 2f;
            dev += Math.Abs(l - (w / 2f - half)) + Math.Abs(r + 1 - (w / 2f + half));
            if (dev > limit) return null;
        }

        float cx = x0[i] + w / 2f, cy = y0[i] + h / 2f, R = (w + h) / 4f;
        // El fondo se mide en un anillo alrededor de la letra. Según el icono, a esa distancia
        // puede haber borde o puntas de la letra, así que se prueban varias.
        Hit? best = null;
        foreach (var (ring, inner) in DiscRadii)
            if (ReadDisc(px, stride, new RectangleF(x0[i], y0[i], w, h), ring, inner) is Hit hit && (best is not { } o || hit.Score > o.Score)) best = hit;
        if (best is { Weak: false } found) return found with { Box = GrowToRim(px, stride, found.Box, true) };

        // Aros muy finos: la letra llega casi hasta el borde y no queda sitio para medir el fondo
        // en un anillo, así que se toma el color más común del interior.
        var box = new RectangleF(x0[i], y0[i], w, h);
        if (R > 30 || InnerColour(px, stride, cx, cy, R * 0.8f) is not { } bg) return best is { } weak ? weak with { Box = GrowToRim(px, stride, weak.Box, true) } : null;
        foreach (float inner in new[] { 0.84f, 0.97f })
            if (ReadDisc(px, stride, box, 0, inner, bg) is Hit hit && (best is not { } o || hit.Score > o.Score)) best = hit;
        if (best is { Weak: false } thin) return thin with { Box = GrowToRim(px, stride, box, true) };

        // Letras claras con reborde oscuro: se cuenta solo lo más claro que el fondo, para dejar fuera el reborde.
        foreach (float inner in new[] { 0.72f, 0.84f })
            if (ReadDisc(px, stride, box, 0, inner, bg, light: true) is Hit hit && (best is not { } o || hit.Score > o.Score)) best = hit;
        return best is { } lit ? lit with { Box = GrowToRim(px, stride, box, true) } : null;
    }

    /// <summary>Color mediano dentro de un círculo.</summary>
    (int b, int g, int r)? InnerColour(byte* px, int stride, float cx, float cy, float rad)
    {
        if (cx - rad < 1 || cy - rad < 1 || cx + rad >= width - 1 || cy + rad >= height - 1) return null;
        List<byte> b = new(), g = new(), r = new();
        for (int y = (int)(cy - rad); y <= cy + rad; y++)
            for (int x = (int)(cx - rad); x <= cx + rad; x++)
            {
                float dx = x + 0.5f - cx, dy = y + 0.5f - cy;
                if (dx * dx + dy * dy > rad * rad) continue;
                byte* p = px + (long)y * stride + x * 4;
                b.Add(p[0]); g.Add(p[1]); r.Add(p[2]);
            }
        b.Sort(); g.Sort(); r.Sort();
        return (b[b.Count / 2], g[g.Count / 2], r[r.Count / 2]);
    }

    /// <summary>Si justo por fuera hay un aro fino, amplía el rectángulo para taparlo también.</summary>
    RectangleF GrowToRim(byte* px, int stride, RectangleF box, bool round)
    {
        const int n = 32;
        Span<int> diff = stackalloc int[n];
        Span<byte> bs = stackalloc byte[n], gs = stackalloc byte[n], rs = stackalloc byte[n];
        float cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2, peak = 0;
        (int b, int g, int r) bg = default;
        for (float grow = -1.5f; grow <= 2.5f + box.Height * 0.12f; grow += 0.5f)
        {
            float rx = box.Width / 2 + grow, ry = box.Height / 2 + grow;
            if (cx - rx < 1 || cy - ry < 1 || cx + rx >= width - 1 || cy + ry >= height - 1) return box;
            for (int pass = grow == -1.5f ? 0 : 1; pass < 2; pass++)
            {
                for (int k = 0; k < n; k++)
                {
                    float dx, dy;
                    if (round) { float a = k * MathF.Tau / n; dx = MathF.Cos(a); dy = MathF.Sin(a); }
                    else { float t = (k / 4 + 0.5f) / 8 * 1.2f - 0.6f; (dx, dy) = (k % 4) switch { 0 => (t, -1f), 1 => (t, 1f), 2 => (-1f, t), _ => (1f, t) }; }
                    byte* p = px + (long)(int)(cy + ry * dy) * stride + (int)(cx + rx * dx) * 4;
                    bs[k] = p[0]; gs[k] = p[1]; rs[k] = p[2];
                    diff[k] = Math.Max(Math.Abs(p[0] - bg.b), Math.Max(Math.Abs(p[1] - bg.g), Math.Abs(p[2] - bg.r)));
                }
                if (pass == 0) { bs.Sort(); gs.Sort(); rs.Sort(); bg = (bs[n / 2], gs[n / 2], rs[n / 2]); }
            }
            diff.Sort();
            float c = diff[n / 2];
            if (c > peak) peak = c;
            else if (peak > 50 && c < peak * 0.55f) return RectangleF.Inflate(box, Math.Max(0, grow), Math.Max(0, grow));
        }
        return box;
    }

    static readonly (float ring, float inner)[] DiscRadii = [(0.74f, 0.72f), (0.80f, 0.78f), (0.66f, 0.68f)];

    Hit? ReadDisc(byte* px, int stride, RectangleF disc, float ring, float inner, (int b, int g, int r)? colour = null, bool light = false)
    {
        float cx = disc.X + disc.Width / 2, cy = disc.Y + disc.Height / 2, R = (disc.Width + disc.Height) / 4, lim = R * R * inner * inner;
        if ((colour ?? Ring(px, stride, cx, cy, R * ring, 32)) is not { } bg) return null;
        int side = (int)(R * 2 * inner) | 1, ox = (int)MathF.Round(cx - side / 2f), oy = (int)MathF.Round(cy - side / 2f);
        var mask = InkMask(px, stride, ox, oy, side, side, bg, (x, y) =>
        {
            float dx = ox + x + 0.5f - cx, dy = oy + y + 0.5f - cy;
            return dx * dx + dy * dy < lim;
        }, light);
        if (mask == null) return null;
        if (InkBox(mask, side, 0, side) is not { } b) return null;
        if (b.Height < 0.5f * R || b.Height > (colour == null ? 1.42f : 1.7f) * R) return null;
        if (Math.Abs(ox + b.X + b.Width / 2f - cx) > 0.2f * R || Math.Abs(oy + b.Y + b.Height / 2f - cy) > 0.22f * R) return null;
        // Primero solo los botones; el alfabeto entero, únicamente si se parece a alguno.
        if (Classify(mask, side, b, light ? LightFaces : Faces, N).Item2 < 0.80f - Slack) return null;
        var (c, score) = Classify(mask, side, b, light ? LightLetters : Letters, N);
        if (Debug) Console.WriteLine($"  disco{(light ? " claro" : "")} {disc} tinta {b} -> {c} {score:0.00}");
        if (score < 0.80f - Slack || ToFace(c) is not { } button) return null;
        if (light && button is (Button.View or Button.Menu)) return null; // tres rayas tenues aparecen en cualquier fondo
        return new Hit(button, disc, score, score < 0.80f);
    }

    Hit? TryShoulder(byte* px, int stride, int i, int w, int h, int rim = 0)
    {
        var plain = ReadShoulder(px, stride, i, w, h, rim, false);
        if (plain is { Weak: false } || h < 26) return plain; // más pequeño puede ser texto con reborde (el "IT" de "HIT" parece LT)
        return ReadShoulder(px, stride, i, w, h, 2, true) is { } lit && (plain is not { } p || lit.Score > p.Score) ? lit : plain;
    }

    Hit? ReadShoulder(byte* px, int stride, int i, int w, int h, int rim, bool light)
    {
        if (w < 18 || h < 12 || w > 2.9f * h || w < 0.85f * h || h > 90) return null;
        int covered = 0;
        for (int y = 0; y < h; y++)
        {
            if (!RowSpan(i, y, out int l, out int r)) return null;
            covered += r - l + 1;
        }
        // RS y LS a veces van en una placa con forma de T, que llena menos el rectángulo.
        RowSpan(i, h / 4, out int topL, out int topR);
        RowSpan(i, h * 3 / 4, out int lowL, out int lowR);
        bool plate = lowR - lowL > 0.8f * (topR - topL);
        if (covered < (plate ? 0.78f : 0.6f) * w * h) return null;

        int mx = Math.Max(2, (int)(w * 0.10f)), my = Math.Max(2, (int)(h * 0.12f)), iw = w - 2 * mx, ih = h - 2 * my;
        int ox = x0[i] + mx, oy = y0[i] + my;
        if (iw < 10 || ih < 7) return null;
        var bg = Median(px, stride, ox, oy, iw, ih);
        if (light && Math.Max(bg.b, Math.Max(bg.g, bg.r)) > 150) return null; // sobre claro no hay letra más clara que leer
        // Solo cuenta lo que queda dentro de la silueta (fuera están el borde y el fondo).
        var left = new int[h]; var right = new int[h];
        for (int y = 0; y < h; y++) RowSpan(i, y, out left[y], out right[y]);
        if (!plate) // forma de T: el texto va en la columna central
        {
            var ls = left[(h * 3 / 5)..(h * 9 / 10)]; var rs = right[(h * 3 / 5)..(h * 9 / 10)];
            Array.Sort(ls); Array.Sort(rs);
            Array.Fill(left, ls[ls.Length / 2]); Array.Fill(right, rs[rs.Length / 2]);
        }
        var mask = InkMask(px, stride, ox, oy, iw, ih, bg, (x, y) =>
        {
            int l = int.MaxValue, r = -1;
            for (int k = Math.Max(0, my + y - 2); k <= Math.Min(h - 1, my + y + 2); k++) { l = Math.Min(l, left[k]); r = Math.Max(r, right[k]); }
            return x + mx >= l + rim && x + mx <= r - rim;
        }, light);
        if (mask == null) return null;
        if (InkBox(mask, iw, 0, iw) is not { } t || t.Height < 0.28f * h || t.Width < 0.9f * t.Height) return null;

        if (Debug) Console.WriteLine($"  placa{(light ? " clara" : "")} {x0[i]},{y0[i]} {w}x{h} tinta {t} -> {Classify(mask, iw, t, Shoulders, Wide)}");
        // Se lee la palabra entera: en "LT" las letras se solapan y no se pueden separar.
        // Primero solo las que interesan; el resto (muchas) sirve para confirmar que no es otra.
        float need = plate ? 0.72f : 0.62f; // la forma de T ya es una pista fuerte
        if (Classify(mask, iw, t, Shoulders, Wide).Item2 < need - Slack) return null;
        var (word, score) = Classify(mask, iw, t, Words, Wide);
        return score >= need - Slack && Enum.TryParse<Button>(word, out var button) && (plate || button is Button.LS or Button.RS)
            ? new Hit(button, GrowToRim(px, stride, new RectangleF(x0[i], y0[i], w, h), false), score, score < need) : null;
    }

    /// <summary>Letra de color sobre negro, cuando el borde del disco no se distingue del fondo.</summary>
    Hit? TryBareLetter(byte* px, int stride, int i, int w, int h)
    {
        if (h > 80 || w > 1.35f * h || w < 0.5f * h) return null;
        byte* p = px + (long)(root[i] / width) * stride + root[i] % width * 4;
        int max = Math.Max(p[0], Math.Max(p[1], p[2])), min = Math.Min(p[0], Math.Min(p[1], p[2]));
        if (max < 110 || max - min < 0.4f * max) return null;
        float hue = Color.FromArgb(p[2], p[1], p[0]).GetHue();
        char expected = hue is < 18 or > 342 ? 'B' : hue is > 35 and < 66 ? 'Y' : hue is > 75 and < 160 ? 'A' : hue is > 190 and < 235 ? 'X' : '\0';
        if (expected == '\0') return null;

        float cx = x0[i] + w / 2f, cy = y0[i] + h / 2f;
        // Alrededor solo puede haber fondo oscuro y liso (así no salta con texto normal).
        foreach (float k in new[] { 0.72f, 0.82f })
            if (Ring(px, stride, cx, cy, h * k, 32, strict: true) is not { } c || Math.Max(c.b, Math.Max(c.g, c.r)) > 80) return null;
        var bg = Ring(px, stride, cx, cy, h * 0.82f, 32)!.Value;
        int side = h + 4, ox = (int)(cx - side / 2f), oy = y0[i] - 2;
        if (w + 4 > side) { side = w + 4; ox = x0[i] - 2; }
        var mask = InkMask(px, stride, ox, oy, side, side, bg, null);
        if (mask == null || InkBox(mask, side, 0, side) is not { } b) return null;
        var (ch, score) = Classify(mask, side, b, Letters, N);
        if (ch != expected.ToString() || score < 0.82f) return null;
        float d = h * 1.75f;
        return new Hit(ToFace(ch)!.Value, new RectangleF(cx - d / 2, cy - d / 2, d, d), score);
    }

    static Button? ToFace(string c) => c switch { "A" => Button.A, "B" => Button.B, "X" => Button.X, "Y" => Button.Y, ViewIcon => Button.View, MenuIcon => Button.Menu, _ => null };

    // ---------- Medidas de color ----------

    /// <summary>Color mediano en una circunferencia; null si se sale de la imagen o no es uniforme.</summary>
    (int b, int g, int r)? Ring(byte* px, int stride, float cx, float cy, float rad, int n, bool strict = false)
    {
        if (cx - rad < 1 || cy - rad < 1 || cx + rad >= width - 1 || cy + rad >= height - 1) return null;
        Span<byte> b = stackalloc byte[n], g = stackalloc byte[n], r = stackalloc byte[n];
        for (int k = 0; k < n; k++)
        {
            float a = k * MathF.Tau / n;
            byte* p = px + (long)(int)(cy + rad * MathF.Sin(a)) * stride + (int)(cx + rad * MathF.Cos(a)) * 4;
            b[k] = p[0]; g[k] = p[1]; r[k] = p[2];
        }
        b.Sort(); g.Sort(); r.Sort();
        int lo = strict ? 0 : n * 3 / 10, hi = n - 1 - lo, tol = strict ? 30 : 45;
        if (b[hi] - b[lo] > tol || g[hi] - g[lo] > tol || r[hi] - r[lo] > tol) return null;
        return (b[n / 2], g[n / 2], r[n / 2]);
    }

    static (int b, int g, int r) Median(byte* px, int stride, int ox, int oy, int w, int h)
    {
        int step = Math.Max(1, (int)Math.Sqrt(w * h / 400.0));
        List<byte> b = new(), g = new(), r = new();
        for (int y = 0; y < h; y += step)
            for (int x = 0; x < w; x += step)
            {
                byte* p = px + (long)(oy + y) * stride + (ox + x) * 4;
                b.Add(p[0]); g.Add(p[1]); r.Add(p[2]);
            }
        b.Sort(); g.Sort(); r.Sort();
        return (b[b.Count / 2], g[g.Count / 2], r[r.Count / 2]);
    }

    /// <summary>Cuánto se diferencia cada píxel del fondo (o, con light, cuánto más claro es), de 0 a 1. null si no hay contraste.</summary>
    float[]? InkMask(byte* px, int stride, int ox, int oy, int w, int h, (int b, int g, int r) bg, Func<int, int, bool>? inside, bool light = false)
    {
        if (ox < 0 || oy < 0 || ox + w > width || oy + h > height) return null;
        var m = new float[w * h];
        int bgTop = Math.Max(bg.b, Math.Max(bg.g, bg.r)); // el canal más intenso: el naranja sobre rojo apenas cambia de luminosidad
        Span<int> histogram = stackalloc int[256];
        histogram.Clear();
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                if (inside != null && !inside(x, y)) continue;
                byte* p = px + (long)(oy + y) * stride + (ox + x) * 4;
                int d = light ? Math.Max(0, Math.Max(p[0], Math.Max(p[1], p[2])) - bgTop) : Math.Max(Math.Abs(p[0] - bg.b), Math.Max(Math.Abs(p[1] - bg.g), Math.Abs(p[2] - bg.r)));
                m[y * w + x] = d;
                histogram[d]++;
            }
        int top = 255; // percentil 95: el color pleno de la letra
        for (int left = m.Length / 20; top > 0 && (left -= histogram[top]) >= 0;) top--;
        if (top < (light ? 36 : 55)) return null;
        for (int i = 0; i < m.Length; i++) m[i] = Math.Min(1, m[i] / (float)top);
        return m;
    }

    static Rectangle? InkBox(float[] m, int w, int from, int to)
    {
        int h = m.Length / w, l = to, r = -1, t = h, b = -1;
        for (int y = 0; y < h; y++)
            for (int x = from; x < to; x++)
                if (m[y * w + x] > 0.5f) { l = Math.Min(l, x); r = Math.Max(r, x); t = Math.Min(t, y); b = Math.Max(b, y); }
        return r - l < 2 || b - t < 5 ? null : Rectangle.FromLTRB(l, t, r + 1, b + 1);
    }

    // ---------- Lectura de letras ----------

    static (string, float) Classify(float[] mask, int w, Rectangle box, Template[] templates, int cols)
    {
        var v = Normalise(mask, w, box, cols);
        float aspect = box.Width / (float)box.Height;
        string best = ""; float score = -1;
        foreach (var t in templates)
        {
            float dot = 0;
            float shape = 0.25f * Math.Abs(MathF.Log(aspect / t.Aspect)); // penaliza proporciones distintas
            if (1 - shape <= score || shape > 0.2f) continue;
            for (int i = 0; i < v.Length; i += Vector<float>.Count) dot += Vector.Dot(new Vector<float>(v, i), new Vector<float>(t.V, i));
            dot -= shape;
            if (dot > score) { score = dot; best = t.C; }
        }
        return (best, score);
    }

    /// <summary>Reescala a cols×N por área y normaliza, de modo que el producto escalar sea la correlación.</summary>
    static float[] Normalise(float[] m, int w, Rectangle box, int cols)
    {
        var v = new float[cols * N];
        float sx = box.Width / (float)cols, sy = box.Height / (float)N, mean = 0;
        for (int j = 0; j < N; j++)
            for (int i = 0; i < cols; i++)
            {
                float sum = 0, wt = 0, fx0 = i * sx, fx1 = fx0 + sx, fy0 = j * sy, fy1 = fy0 + sy;
                for (int y = (int)fy0; y < box.Height && y < fy1; y++)
                {
                    float wy = Math.Min(fy1, y + 1) - Math.Max(fy0, y);
                    for (int x = (int)fx0; x < box.Width && x < fx1; x++)
                    {
                        float k = wy * (Math.Min(fx1, x + 1) - Math.Max(fx0, x));
                        if (k <= 0) continue;
                        sum += k * m[(box.Y + y) * w + box.X + x]; wt += k;
                    }
                }
                v[j * cols + i] = wt > 0 ? sum / wt : 0;
                mean += v[j * cols + i];
            }
        mean /= v.Length;
        float norm = 0;
        for (int i = 0; i < v.Length; i++) { v[i] -= mean; norm += v[i] * v[i]; }
        norm = MathF.Sqrt(norm) + 1e-6f;
        for (int i = 0; i < v.Length; i++) v[i] /= norm;
        return v;
    }

    /// <summary>Reduce una imagen cuadrada haciendo la media de bloques de k×k.</summary>
    static float[] Shrink(float[] m, int side, int k)
    {
        int n = side / k;
        var r = new float[n * n];
        for (int y = 0; y < n * k; y++)
            for (int x = 0; x < n * k; x++) r[y / k * n + x / k] += m[y * side + x] / (k * k);
        return r;
    }

    static void DrawView(Graphics g)
    {
        using var pen = new Pen(Color.White, 15);
        g.DrawRectangle(pen, 18, 18, 86, 74);
        g.FillRectangle(Brushes.Black, 50, 50, 90, 70);
        g.DrawRectangle(pen, 58, 58, 82, 62);
    }

    static Template[] BuildTemplates(IEnumerable<string> texts, int cols, bool thin = false)
    {
        var list = new List<Template>();
        (string, FontStyle)[] fonts = thin ? [("Segoe UI", FontStyle.Regular), ("Arial", FontStyle.Regular)] :
        [
            ("Segoe UI", FontStyle.Bold), ("Segoe UI Semibold", FontStyle.Regular), ("Arial", FontStyle.Bold),
            ("Bahnschrift", FontStyle.Regular), ("Verdana", FontStyle.Bold), ("Tahoma", FontStyle.Bold), ("Trebuchet MS", FontStyle.Bold),
            ("Georgia", FontStyle.Bold), ("Times New Roman", FontStyle.Bold), ("Cambria", FontStyle.Bold), // con serifa
            ("Georgia", FontStyle.Regular), ("Times New Roman", FontStyle.Regular), ("Constantia", FontStyle.Regular)
        ];
        const int S = 170;
        using var bmp = new Bitmap(S, S, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var (name, style) in fonts)
        {
            using var font = new Font(name, 72, style, GraphicsUnit.Pixel);
            if (font.Name != name) continue; // no instalada
            foreach (string c in texts)
            {
                g.Clear(Color.Black);
                using var path = new GraphicsPath();
                if (c == ViewIcon) DrawView(g);
                else if (c == MenuIcon) for (int k = 0; k < 3; k++) g.FillRectangle(Brushes.White, 10, 10 + k * 32, 96, 17);
                else path.AddString(c, font.FontFamily, (int)style, 72, new PointF(15, 10), StringFormat.GenericTypographic);
                g.FillPath(Brushes.White, path);
                var d = bmp.LockBits(new Rectangle(0, 0, S, S), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                var m = new float[S * S];
                for (int y = 0; y < S; y++)
                    for (int x = 0; x < S; x++) m[y * S + x] = ((byte*)d.Scan0)[y * d.Stride + x * 4] / 255f;
                bmp.UnlockBits(d);
                if (InkBox(m, S, 0, S) is not { } b) continue;
                list.Add(new Template(c, Normalise(m, S, b, cols), b.Width / (float)b.Height));
                // La misma letra a 9-10 píxeles de alto: así es como se ve en iconos pequeños.
                var small = Shrink(m, S, Math.Max(1, (int)MathF.Round(b.Height / 9.5f)));
                int sw = (int)MathF.Sqrt(small.Length);
                if (InkBox(small, sw, 0, sw) is { } sb) list.Add(new Template(c, Normalise(small, sw, sb, cols), sb.Width / (float)sb.Height));
            }
        }
        return [.. list];
    }
}
