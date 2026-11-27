using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace TskBattle.TurnOverlay;

/// <summary>
/// True per-pixel alpha transparent click-through topmost window backed by Win32 UpdateLayeredWindow.
/// Never steals focus, passes all mouse/keyboard input through to the game, and renders anti-aliased graphics without flicker.
/// </summary>
internal sealed class LayeredOverlayWindow : Form
{
    private const int WsExLayered = 0x00080000;
    private const int WsExTransparent = 0x00000020;
    private const int WsExTopMost = 0x00000008;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WmNcHitTest = 0x0084;
    private const int HtTransparent = -1;
    private const int SwShowNoActivate = 4;
    private const int SwHide = 0;
    private const uint UlwAlpha = 0x00000002;
    private const byte AcSrcOver = 0x00;
    private const byte AcSrcAlpha = 0x01;
    private static readonly nint HwndTopMost = new(-1);
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;

    private Bitmap? surface;
    private bool overlayShown;

    public LayeredOverlayWindow()
    {
        Text = "TwinkleStarKnight Note Overlay";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = false;
        Size = new Size(1, 1);
        Location = new Point(-32000, -32000);
        // Create the native handle upfront without showing or activating the window.
        _ = Handle;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WsExLayered | WsExTransparent | WsExTopMost | WsExToolWindow | WsExNoActivate;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmNcHitTest)
        {
            m.Result = new nint(HtTransparent);
            return;
        }

        base.WndProc(ref m);
    }

    public void RenderFrame(int screenX, int screenY, int width, int height, Action<Graphics> draw)
    {
        if (width <= 0 || height <= 0 || IsDisposed)
        {
            HideOverlay();
            return;
        }

        if (surface is null || surface.Width != width || surface.Height != height)
        {
            surface?.Dispose();
            surface = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        }

        using (var g = Graphics.FromImage(surface))
        {
            g.CompositingMode = CompositingMode.SourceCopy;
            g.Clear(Color.Transparent);
            g.CompositingMode = CompositingMode.SourceOver;
            g.CompositingQuality = CompositingQuality.HighQuality;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            draw(g);
        }

        if (!overlayShown)
        {
            Native.ShowWindow(Handle, SwShowNoActivate);
            overlayShown = true;
        }

        CommitLayeredBitmap(surface, screenX, screenY);
        Native.SetWindowPos(Handle, HwndTopMost, 0, 0, 0, 0, SwpNoActivate | SwpNoMove | SwpNoSize);
    }

    public void HideOverlay()
    {
        if (!overlayShown || IsDisposed)
        {
            return;
        }

        Native.ShowWindow(Handle, SwHide);
        overlayShown = false;
    }

    private void CommitLayeredBitmap(Bitmap bitmap, int screenX, int screenY)
    {
        nint screenDc = Native.GetDC(0);
        if (screenDc == 0)
        {
            return;
        }

        nint memDc = 0;
        nint hBitmap = 0;
        nint oldBitmap = 0;
        try
        {
            memDc = Native.CreateCompatibleDC(screenDc);
            hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
            oldBitmap = Native.SelectObject(memDc, hBitmap);

            var size = new NativeSize { Cx = bitmap.Width, Cy = bitmap.Height };
            var srcPoint = new NativePoint { X = 0, Y = 0 };
            var dstPoint = new NativePoint { X = screenX, Y = screenY };
            var blend = new BlendFunction
            {
                BlendOp = AcSrcOver,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = AcSrcAlpha
            };

            Native.UpdateLayeredWindow(Handle, screenDc, ref dstPoint, ref size, memDc, ref srcPoint, 0, ref blend, UlwAlpha);
        }
        finally
        {
            if (oldBitmap != 0 && memDc != 0)
            {
                Native.SelectObject(memDc, oldBitmap);
            }

            if (hBitmap != 0)
            {
                Native.DeleteObject(hBitmap);
            }

            if (memDc != 0)
            {
                Native.DeleteDC(memDc);
            }

            Native.ReleaseDC(0, screenDc);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            surface?.Dispose();
            surface = null;
        }

        base.Dispose(disposing);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Cx;
        public int Cy;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BlendFunction
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    private static class Native
    {
        [DllImport("user32.dll")]
        public static extern bool ShowWindow(nint hwnd, int cmdShow);

        [DllImport("user32.dll")]
        public static extern bool SetWindowPos(nint hwnd, nint hwndInsertAfter, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        public static extern nint GetDC(nint hwnd);

        [DllImport("user32.dll")]
        public static extern int ReleaseDC(nint hwnd, nint hdc);

        [DllImport("gdi32.dll")]
        public static extern nint CreateCompatibleDC(nint hdc);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteDC(nint hdc);

        [DllImport("gdi32.dll")]
        public static extern nint SelectObject(nint hdc, nint hObject);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(nint hObject);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UpdateLayeredWindow(
            nint hwnd,
            nint hdcDst,
            ref NativePoint pptDst,
            ref NativeSize psize,
            nint hdcSrc,
            ref NativePoint pptSrc,
            int crKey,
            ref BlendFunction pblend,
            uint dwFlags);
    }
}
