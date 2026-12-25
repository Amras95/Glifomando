using System.Runtime.InteropServices;
using System.Text;

namespace Glifomando;

/// <summary>
/// Lee una sola ventana (la del juego) con Windows.Graphics.Capture. Así nuestros símbolos no salen en la
/// lectura y no hace falta ocultarlos a los demás programas. Se llama a Windows directamente, sin su
/// librería de .NET, porque esa añade unos 25 MB al exe. Usar siempre desde el mismo hilo.
/// </summary>
unsafe sealed class WindowCapture : IDisposable
{
    readonly Rectangle area;
    readonly nint monitor;
    nint device, context, winrtDevice;          // Direct3D
    nint item, pool, session, staging;          // captura en curso
    nint target, failed;
    Size size, stagingSize;
    Point placed;
    bool hasFrame;

    public WindowCapture(Rectangle bounds)
    {
        area = bounds;
        monitor = MonitorFromPoint(new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2), 2);
        try
        {
            Check(D3D11CreateDevice(0, 1, 0, 0x20 /* BGRA */, null, 0, 7, out device, out _, out context));
            nint threads = Query(device, "9B7E4E00-342C-4106-A19F-4F2704F689F0");
            ((delegate* unmanaged<nint, int, int>)Slot(threads, 5))(threads, 1); // la captura usa el dispositivo desde sus hilos
            Marshal.Release(threads);
            nint dxgi = Query(device, "54EC77FA-1377-44E6-8C32-88FD5F44C84C"), inspectable = 0;
            try
            {
                Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable));
                winrtDevice = Query(inspectable, "A37624AB-8D5F-4650-9D3E-9EAE3D9BC670");
            }
            finally { Free(ref dxgi); Free(ref inspectable); }
            nint f = Factory("Windows.Graphics.Capture.GraphicsCaptureItem", ItemInterop); Free(ref f);
            f = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", PoolStatics2); Free(ref f);
        }
        catch { Dispose(); throw; }
    }

    /// <summary>Deja en <paramref name="pixels"/> (del tamaño del monitor) la ventana activa, y el resto en negro.</summary>
    public void Grab(byte* pixels, int stride)
    {
        nint wanted = PickTarget();
        if (wanted != target)
        {
            Stop();
            target = wanted; failed = 0;
            new Span<byte>(pixels, stride * area.Height).Clear();
        }
        if (target == 0 || target == failed) return;
        try
        {
            if (session == 0) Start();
            bool fresh = NextFrame();
            if (!hasFrame) return;
            DwmGetWindowAttribute(target, 9, out RECT r, sizeof(RECT)); // borde real, sin la sombra
            var at = new Point(r.Left - area.X, r.Top - area.Y);
            if (at != placed) new Span<byte>(pixels, stride * area.Height).Clear();
            else if (!fresh) return;
            placed = at;
            Copy(pixels, stride);
        }
        catch (COMException)
        {
            // Hay ventanas que Windows no deja leer: esperamos a que se active otra.
            Stop();
            failed = target;
            new Span<byte>(pixels, stride * area.Height).Clear();
        }
    }

    /// <summary>La ventana activa de este monitor; si la activa no sirve (barra de tareas, otro monitor...), se queda la anterior.</summary>
    nint PickTarget()
    {
        nint w = GetForegroundWindow();
        if (w != target && w != 0 && IsWindowVisible(w) && !IsIconic(w) && MonitorFromWindow(w, 0) == monitor)
        {
            GetWindowThreadProcessId(w, out int pid);
            var name = new StringBuilder(64);
            GetClassName(w, name, name.Capacity);
            if (pid != Environment.ProcessId && name.ToString() is not ("Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
                or "Windows.UI.Core.CoreWindow" or "XamlExplorerHostIslandWindow" or "TopLevelWindowForOverflowXamlIsland" or "NotifyIconOverflowWindow" or "ForegroundStaging")) return w;
        }
        return target != 0 && IsWindow(target) && IsWindowVisible(target) && !IsIconic(target) && MonitorFromWindow(target, 0) == monitor ? target : 0;
    }

    void Start()
    {
        nint factory = Factory("Windows.Graphics.Capture.GraphicsCaptureItem", ItemInterop);
        try
        {
            var iid = new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760");
            nint created;
            Check(((delegate* unmanaged<nint, nint, Guid*, nint*, int>)Slot(factory, 3))(factory, target, &iid, &created));
            item = created;
        }
        finally { Free(ref factory); }
        Size s;
        Check(((delegate* unmanaged<nint, Size*, int>)Slot(item, 7))(item, &s));
        size = s;

        factory = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", PoolStatics2);
        try
        {
            nint created;
            Check(((delegate* unmanaged<nint, nint, int, int, Size, nint*, int>)Slot(factory, 6))(factory, winrtDevice, 87 /* BGRA */, 2, size, &created));
            pool = created;
        }
        finally { Free(ref factory); }
        nint started;
        Check(((delegate* unmanaged<nint, nint, nint*, int>)Slot(pool, 10))(pool, item, &started));
        session = started;
        TurnOff("2C39AE40-7D2E-5044-804E-8B6799D4CF9E"); // el cursor
        TurnOff("F2CDD966-22AE-5EA1-9596-3A289344C3BE"); // el borde amarillo (solo se puede en Windows 11)
        Check(((delegate* unmanaged<nint, int>)Slot(session, 6))(session));
        placed = new Point(int.MinValue, 0);
    }

    void TurnOff(string iid)
    {
        var id = new Guid(iid);
        if (Marshal.QueryInterface(session, in id, out nint p) < 0) return;
        ((delegate* unmanaged<nint, byte, int>)Slot(p, 7))(p, 0);
        Marshal.Release(p);
    }

    /// <summary>Copia el fotograma más reciente a memoria legible. Devuelve false si no hay ninguno nuevo.</summary>
    bool NextFrame()
    {
        nint frame = 0;
        while (true) // solo interesa el último
        {
            nint next;
            Check(((delegate* unmanaged<nint, nint*, int>)Slot(pool, 7))(pool, &next));
            if (next == 0) break;
            Close(ref frame);
            frame = next;
        }
        if (frame == 0) return false;
        nint surface = 0, access = 0, texture = 0;
        try
        {
            Size content;
            Check(((delegate* unmanaged<nint, Size*, int>)Slot(frame, 8))(frame, &content));
            if (content != size)
            {
                Close(ref frame);
                Stop(); // ha cambiado de tamaño: se vuelve a empezar en la próxima lectura
                return false;
            }
            Check(((delegate* unmanaged<nint, nint*, int>)Slot(frame, 6))(frame, &surface));
            access = Query(surface, "A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1");
            var iid = new Guid("6F15AAF2-D208-4E89-9AB4-489535D34F9C");
            Check(((delegate* unmanaged<nint, Guid*, nint*, int>)Slot(access, 3))(access, &iid, &texture));
            if (staging == 0 || stagingSize != size)
            {
                Free(ref staging);
                TEXTURE2D d;
                ((delegate* unmanaged<nint, TEXTURE2D*, void>)Slot(texture, 10))(texture, &d);
                d.Usage = 3; d.BindFlags = 0; d.CPUAccessFlags = 0x20000; d.MiscFlags = 0; // copia que puede leer la CPU
                nint made;
                Check(((delegate* unmanaged<nint, TEXTURE2D*, nint, nint*, int>)Slot(device, 5))(device, &d, 0, &made));
                staging = made; stagingSize = size;
            }
            ((delegate* unmanaged<nint, nint, nint, void>)Slot(context, 47))(context, staging, texture);
            return hasFrame = true;
        }
        finally { Free(ref texture); Free(ref access); Free(ref surface); Close(ref frame); }
    }

    void Copy(byte* pixels, int stride)
    {
        MAPPED m;
        Check(((delegate* unmanaged<nint, nint, uint, int, uint, MAPPED*, int>)Slot(context, 14))(context, staging, 0, 1, 0, &m));
        int left = Math.Max(0, placed.X), right = Math.Min(area.Width, placed.X + size.Width);
        int top = Math.Max(0, placed.Y), bottom = Math.Min(area.Height, placed.Y + size.Height);
        int bytes = (right - left) * 4;
        if (bytes > 0)
            for (int y = top; y < bottom; y++)
                Buffer.MemoryCopy(m.Data + (long)(y - placed.Y) * m.RowPitch + (left - placed.X) * 4L, pixels + (long)y * stride + left * 4L, bytes, bytes);
        ((delegate* unmanaged<nint, nint, uint, void>)Slot(context, 15))(context, staging, 0);
    }

    void Stop()
    {
        Close(ref session); Close(ref pool); Free(ref item); Free(ref staging);
        hasFrame = false;
    }

    public void Dispose() { Stop(); Free(ref winrtDevice); Free(ref context); Free(ref device); }

    const string ItemInterop = "3628E81B-3CAC-4C60-B7F4-23CE0E0C3356", PoolStatics2 = "589B103F-6BBC-5DF5-A991-02E28B3B66D5";

    static void* Slot(nint obj, int n) => (*(void***)obj)[n];
    static void Check(int hr) { if (hr < 0) throw new COMException("Captura de ventana", hr); }
    static nint Query(nint obj, string iid) { var id = new Guid(iid); Check(Marshal.QueryInterface(obj, in id, out nint p)); return p; }
    static void Free(ref nint p) { if (p != 0) Marshal.Release(p); p = 0; }
    static void Close(ref nint p)
    {
        if (p == 0) return;
        var id = new Guid("30D5A829-7FA4-4026-83BB-D75BAE4EA99E"); // IClosable
        if (Marshal.QueryInterface(p, in id, out nint c) >= 0) { ((delegate* unmanaged<nint, int>)Slot(c, 6))(c); Marshal.Release(c); }
        Free(ref p);
    }
    static nint Factory(string name, string iid)
    {
        Check(WindowsCreateString(name, name.Length, out nint s));
        try { var id = new Guid(iid); Check(RoGetActivationFactory(s, ref id, out nint f)); return f; }
        finally { WindowsDeleteString(s); }
    }

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct TEXTURE2D { public int Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CPUAccessFlags, MiscFlags; }
    [StructLayout(LayoutKind.Sequential)] struct MAPPED { public byte* Data; public uint RowPitch, DepthPitch; }
    [DllImport("d3d11")] static extern int D3D11CreateDevice(nint adapter, int driver, nint software, uint flags, int* levels, uint count, uint sdk, out nint device, out int level, out nint context);
    [DllImport("d3d11")] static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);
    [DllImport("combase", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int length, out nint h);
    [DllImport("combase")] static extern int WindowsDeleteString(nint h);
    [DllImport("combase")] static extern int RoGetActivationFactory(nint name, ref Guid iid, out nint factory);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint w, int attribute, out RECT r, int size);
    [DllImport("user32")] static extern nint GetForegroundWindow();
    [DllImport("user32")] static extern bool IsWindow(nint w);
    [DllImport("user32")] static extern bool IsWindowVisible(nint w);
    [DllImport("user32")] static extern bool IsIconic(nint w);
    [DllImport("user32")] static extern nint MonitorFromWindow(nint w, uint flags);
    [DllImport("user32")] static extern nint MonitorFromPoint(Point p, uint flags);
    [DllImport("user32")] static extern int GetWindowThreadProcessId(nint w, out int pid);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(nint w, StringBuilder name, int max);
}
