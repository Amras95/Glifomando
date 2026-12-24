using System.Drawing.Drawing2D;

namespace XboxADualSense;

enum Button { A, B, X, Y, LB, RB, LT, RT, LS, RS, View, Menu }

/// <summary>
/// Un botón de Xbox localizado en pantalla (rectángulo en píxeles del monitor).
/// Weak: se lee con poca seguridad; sirve para mantener un icono ya visible, no para que aparezca.
/// </summary>
record struct Hit(Button Button, RectangleF Box, float Score, bool Weak = false);

/// <summary>Dibuja los símbolos de DualSense.</summary>
static class Glyphs
{
    static readonly Color Disc = Color.FromArgb(255, 24, 26, 32);
    static readonly Color Rim = Color.FromArgb(255, 88, 92, 104);

    public static void Draw(Graphics g, Hit hit, bool colour)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        var box = RectangleF.Inflate(hit.Box, 1.5f, 1.5f); // tapa también el borde suavizado
        if (hit.Button is <= Button.Y or Button.View or Button.Menu) DrawFace(g, hit.Button, box, colour);
        else if (hit.Button is Button.LS or Button.RS) DrawStick(g, hit.Button, box);
        else DrawShoulder(g, hit.Button, box);
    }

    static void DrawFace(Graphics g, Button b, RectangleF box, bool colour)
    {
        float d = Math.Max(box.Width, box.Height), cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;
        using (var fill = new SolidBrush(Disc)) g.FillEllipse(fill, cx - d / 2, cy - d / 2, d, d);
        using (var rim = new Pen(Rim, Math.Max(1, d * 0.035f)))
            g.DrawEllipse(rim, cx - d / 2 + rim.Width / 2, cy - d / 2 + rim.Width / 2, d - rim.Width, d - rim.Width);

        var c = !colour ? Color.White : b switch
        {
            Button.A => Color.FromArgb(124, 178, 232),
            Button.B => Color.FromArgb(255, 102, 102),
            Button.X => Color.FromArgb(255, 145, 200),
            Button.Y => Color.FromArgb(64, 226, 160),
            _ => Color.White,
        };
        using var pen = new Pen(c, Math.Max(1.6f, d * 0.085f)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        float r = d * 0.25f;
        switch (b)
        {
            case Button.A: // cruz
                r = d * 0.21f;
                g.DrawLine(pen, cx - r, cy - r, cx + r, cy + r);
                g.DrawLine(pen, cx - r, cy + r, cx + r, cy - r);
                break;
            case Button.B: // círculo
                g.DrawEllipse(pen, cx - r, cy - r, 2 * r, 2 * r);
                break;
            case Button.X: // cuadrado
                r = d * 0.21f;
                g.DrawRectangle(pen, cx - r, cy - r, 2 * r, 2 * r);
                break;
            case Button.Menu: // Options: tres rayas
                for (int k = -1; k <= 1; k++) g.DrawLine(pen, cx - r, cy + k * d * 0.17f, cx + r, cy + k * d * 0.17f);
                break;
            case Button.View: // Create: tres rayitas en abanico
                g.DrawLine(pen, cx, cy + d * 0.12f, cx, cy - d * 0.24f);
                g.DrawLine(pen, cx - d * 0.13f, cy + d * 0.16f, cx - d * 0.27f, cy - d * 0.12f);
                g.DrawLine(pen, cx + d * 0.13f, cy + d * 0.16f, cx + d * 0.27f, cy - d * 0.12f);
                break;
            case Button.Y: // triángulo
                r = d * 0.285f;
                float oy = cy + d * 0.04f;
                g.DrawPolygon(pen, new PointF[] { new(cx, oy - r), new(cx + r * 0.88f, oy + r * 0.52f), new(cx - r * 0.88f, oy + r * 0.52f) });
                break;
        }
    }

    static void DrawShoulder(Graphics g, Button b, RectangleF box)
    {
        using var path = RoundRect(box, Math.Min(box.Width, box.Height) * 0.28f);
        using (var fill = new SolidBrush(Disc)) g.FillPath(fill, path);
        using (var rim = new Pen(Rim, 1.2f)) g.DrawPath(rim, path);
        DrawText(g, b switch { Button.LB => "L1", Button.RB => "R1", Button.LT => "L2", _ => "R2" }, box);
    }

    /// <summary>Joystick visto desde arriba: base oscura, borde de goma y el centro hundido con el texto.</summary>
    static void DrawStick(Graphics g, Button b, RectangleF box)
    {
        float d = MathF.Sqrt(box.Width * box.Width + box.Height * box.Height) * 0.97f; // lo justo para tapar las esquinas
        float cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;
        RectangleF Circle(float k) => new(cx - d * k / 2, cy - d * k / 2, d * k, d * k);
        using (var fill = new SolidBrush(Disc)) g.FillEllipse(fill, Circle(1));
        using (var rim = new Pen(Rim, 1.2f)) g.DrawEllipse(rim, Circle(0.97f));
        var cap = Circle(0.86f);
        using (var rubber = new LinearGradientBrush(RectangleF.Inflate(cap, 1, 1), Color.FromArgb(150, 155, 168), Color.FromArgb(70, 74, 86), 90f)) g.FillEllipse(rubber, cap);
        var dish = Circle(0.70f);
        using (var hollow = new LinearGradientBrush(RectangleF.Inflate(dish, 1, 1), Color.FromArgb(28, 30, 37), Color.FromArgb(52, 55, 66), 90f)) g.FillEllipse(hollow, dish);
        DrawText(g, b == Button.LS ? "L3" : "R3", Circle(0.74f));
    }

    static void DrawText(Graphics g, string text, RectangleF box)
    {
        using var tp = new GraphicsPath();
        using var fam = new FontFamily("Segoe UI");
        tp.AddString(text, fam, (int)FontStyle.Bold, 100, PointF.Empty, StringFormat.GenericTypographic);
        var tb = tp.GetBounds();
        float s = Math.Min(box.Width * 0.68f / tb.Width, box.Height * 0.56f / tb.Height);
        using var m = new Matrix();
        m.Translate(box.X + box.Width / 2, box.Y + box.Height / 2);
        m.Scale(s, s);
        m.Translate(-tb.X - tb.Width / 2, -tb.Y - tb.Height / 2);
        tp.Transform(m);
        g.FillPath(Brushes.White, tp);
    }

    public static GraphicsPath RoundRect(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
