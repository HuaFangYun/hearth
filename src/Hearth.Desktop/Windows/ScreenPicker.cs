using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.Versioning;
using Hearth.Core.Services;
using static Hearth.Desktop.Windows.Native;

namespace Hearth.Desktop.Windows;

/// <summary>
/// Freezes the screen (every monitor), dims it, and lets the user drag over the part to ask about. A click or Enter takes
/// the whole screen the pointer is on; Esc, a right click or switching to another app cancels. Nothing is kept unless an
/// area is picked. Runs on the tray thread, which has the message loop.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class ScreenPicker : IDisposable
{
    private const string ClassName = "HearthScreenPicker";
    private const string Help = "Drag over what you want to ask about  ·  Click for the whole screen  ·  Esc to cancel";
    private const int VK_ESCAPE = 0x1B, VK_RETURN = 0x0D;
    /// <summary>A smaller drag than this counts as a click.</summary>
    private const int MinDrag = 6;
    private static readonly Color Flame = Color.FromArgb(0xFA, 0x7D, 0x10);

    private static readonly WndProc Proc = Handle;
    private static bool _registered;
    private static ScreenPicker? _open;

    /// <summary>All monitors together, in real pixels.</summary>
    private readonly Rectangle _screen;
    private readonly Bitmap _shot;
    private readonly Action<Bitmap?> _done;
    private readonly nint _hwnd, _bright, _dim, _back, _cursor;
    private readonly List<nint> _bitmaps = [];
    private readonly Rectangle _help;
    private readonly float _scale;
    private Point? _start;
    private Rectangle _area;
    private bool _finished;

    /// <summary>Starts picking; <paramref name="done"/> gets the picked part, or null when it was cancelled.</summary>
    public static void Open(Action<Bitmap?> done)
    {
        if (_open is { } already) { already.Finish(null); return; } // the shortcut again: never mind
        _open = new ScreenPicker(done);
        ShowWindow(_open._hwnd, SW_SHOW);
        SetForegroundWindow(_open._hwnd);
    }

    private ScreenPicker(Action<Bitmap?> done)
    {
        _done = done;
        _screen = new Rectangle(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
        _shot = new Bitmap(_screen.Width, _screen.Height, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(_shot)) g.CopyFromScreen(_screen.Location, Point.Empty, _screen.Size);

        // The help text goes at the top of the screen the pointer is on.
        var here = MonitorUnderPointer(out _scale);
        _help = new Rectangle(here.X - _screen.X, here.Y - _screen.Y + (int)(40 * _scale), here.Width, (int)(44 * _scale));

        var dc = GetDC(0);
        try
        {
            _bright = Dc(dc, _shot.GetHbitmap());
            using (var dimmed = new Bitmap(_shot))
            {
                using (var g = Graphics.FromImage(dimmed))
                using (var shade = new SolidBrush(Color.FromArgb(115, 0, 0, 0))) g.FillRectangle(shade, 0, 0, dimmed.Width, dimmed.Height);
                _dim = Dc(dc, dimmed.GetHbitmap());
            }
            _back = Dc(dc, CreateCompatibleBitmap(dc, _screen.Width, _screen.Height));
        }
        finally { ReleaseDC(0, dc); }
        _cursor = LoadCursorW(0, 32515); // cross

        if (!_registered) { RegisterClass(ClassName, Proc); _registered = true; }
        // The title is what a screen reader says when this opens.
        _hwnd = CreateWindowExW(WS_EX_TOPMOST | WS_EX_TOOLWINDOW, ClassName,
            "Ask Hearth about the screen. Press Enter for the whole screen, or Escape to cancel.",
            WS_POPUP, _screen.X, _screen.Y, _screen.Width, _screen.Height, 0, 0, 0, 0);
        if (_hwnd == 0) { Dispose(); throw new InvalidOperationException("Windows couldn't open the screen picker."); }
    }

    private nint Dc(nint screen, nint bitmap)
    {
        var dc = CreateCompatibleDC(screen);
        SelectObject(dc, bitmap);
        _bitmaps.Add(bitmap);
        return dc;
    }

    private static Rectangle MonitorUnderPointer(out float scale)
    {
        GetCursorPos(out var p);
        var monitor = MonitorFromPoint(p, 2); // the nearest
        var info = new MONITORINFO { Size = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        GetMonitorInfoW(monitor, ref info);
        scale = GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 ? dpi / 96f : 1f;
        return Rectangle.FromLTRB(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom);
    }

    private static nint Handle(nint hwnd, uint msg, nint w, nint l)
    {
        if (_open is { } picker && picker._hwnd == hwnd)
        {
            try { if (picker.On(msg, w, l) is { } result) return result; }
            catch { picker.Finish(null); return 0; } // never take Hearth down over a picture
        }
        return DefWindowProcW(hwnd, msg, w, l);
    }

    private nint? On(uint msg, nint w, nint l)
    {
        switch (msg)
        {
            case WM_ERASEBKGND: return 1;
            case WM_DPICHANGED: return 0; // it already covers every monitor in real pixels
            case WM_SETCURSOR: SetCursor(_cursor); return 1;
            case WM_PAINT: Paint(); return 0;
            case WM_LBUTTONDOWN:
                _start = At(l);
                SetCapture(_hwnd);
                return 0;
            case WM_MOUSEMOVE when _start is { } from:
                Select(Between(from, At(l)));
                return 0;
            case WM_LBUTTONUP when _start is { } from:
                var area = Rectangle.Intersect(Between(from, At(l)), new Rectangle(Point.Empty, _screen.Size));
                ReleaseCapture();
                if (area.Width < MinDrag || area.Height < MinDrag) TakeWholeScreen();
                else Take(area);
                return 0;
            case WM_KEYDOWN when w == VK_RETURN: TakeWholeScreen(); return 0;
            case WM_KEYDOWN when w == VK_ESCAPE:
            case WM_RBUTTONUP:
            case WM_CLOSE:
                Finish(null);
                return 0;
            case WM_ACTIVATE when (w & 0xFFFF) == 0: // switched to another app
                Finish(null);
                return 0;
            default: return null;
        }
    }

    private static Point At(nint l) { var (x, y) = Native.Coordinates(l); return new Point(x, y); }

    private static Rectangle Between(Point a, Point b) =>
        Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

    private void Select(Rectangle area)
    {
        if (_area.IsEmpty) Redraw(_help); // the help text goes once there's a selection
        Redraw(_area);
        _area = area;
        Redraw(_area);
    }

    private void Redraw(Rectangle r)
    {
        if (r.IsEmpty) return;
        var edge = (int)(4 * _scale) + 1;
        var rect = new RECT { Left = r.Left - edge, Top = r.Top - edge, Right = r.Right + edge, Bottom = r.Bottom + edge };
        InvalidateRect(_hwnd, ref rect, false);
    }

    private void Paint()
    {
        var dc = BeginPaint(_hwnd, out var ps);
        try
        {
            var r = Rectangle.FromLTRB(ps.Paint.Left, ps.Paint.Top, ps.Paint.Right, ps.Paint.Bottom);
            if (r.Width <= 0 || r.Height <= 0) return;
            BitBlt(_back, r.X, r.Y, r.Width, r.Height, _dim, r.X, r.Y, SRCCOPY);
            using (var g = Graphics.FromHdc(_back))
            {
                g.SetClip(r);
                if (_area.IsEmpty) DrawHelp(g);
                else
                {
                    var lit = Rectangle.Intersect(_area, r);
                    if (!lit.IsEmpty) BitBlt(_back, lit.X, lit.Y, lit.Width, lit.Height, _bright, lit.X, lit.Y, SRCCOPY);
                    using var pen = new Pen(Flame, Math.Max(2, 2 * _scale));
                    g.DrawRectangle(pen, _area);
                }
            }
            BitBlt(dc, r.X, r.Y, r.Width, r.Height, _back, r.X, r.Y, SRCCOPY);
        }
        finally { EndPaint(_hwnd, ref ps); }
    }

    private void DrawHelp(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        using var font = new Font("Segoe UI", 15 * _scale, FontStyle.Regular, GraphicsUnit.Pixel);
        var text = g.MeasureString(Help, font);
        var width = Math.Min(_help.Width, text.Width + 36 * _scale);
        var pill = new RectangleF(_help.X + (_help.Width - width) / 2, _help.Y, width, _help.Height);
        using var shape = new GraphicsPath();
        shape.AddArc(pill.X, pill.Y, pill.Height, pill.Height, 90, 180);
        shape.AddArc(pill.Right - pill.Height, pill.Y, pill.Height, pill.Height, 270, 180);
        shape.CloseFigure();
        using var fill = new SolidBrush(Color.FromArgb(235, 28, 25, 23));
        using var middle = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.FillPath(fill, shape);
        g.DrawString(Help, font, Brushes.White, pill, middle);
    }

    private void TakeWholeScreen()
    {
        var here = MonitorUnderPointer(out _);
        here.Offset(-_screen.X, -_screen.Y);
        Take(Rectangle.Intersect(here, new Rectangle(Point.Empty, _screen.Size)));
    }

    private void Take(Rectangle area) => Finish(area.Width < 1 || area.Height < 1 ? null : _shot.Clone(area, PixelFormat.Format24bppRgb));

    private void Finish(Bitmap? picked)
    {
        if (_finished) return;
        _finished = true;
        Dispose();
        _done(picked);
    }

    public void Dispose()
    {
        _finished = true;
        if (_open == this) _open = null;
        if (_hwnd != 0) DestroyWindow(_hwnd);
        foreach (var dc in new[] { _bright, _dim, _back }) if (dc != 0) DeleteDC(dc);
        foreach (var bitmap in _bitmaps) DeleteObject(bitmap);
        _bitmaps.Clear();
        _shot.Dispose();
    }

    /// <summary>The picked part as a model gets it (at most <paramref name="longest"/> pixels on its long side), and at full size.</summary>
    public static ScreenPicture ToPicture(Bitmap picked, int longest = 1600)
    {
        using var full = new MemoryStream();
        picked.Save(full, ImageFormat.Png);
        var scale = Math.Min(1.0, longest / (double)Math.Max(picked.Width, picked.Height));
        using var sized = new Bitmap(Math.Max(1, (int)(picked.Width * scale)), Math.Max(1, (int)(picked.Height * scale)), PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(sized))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(picked, 0, 0, sized.Width, sized.Height);
        }
        using var jpeg = new MemoryStream();
        using (var quality = new EncoderParameters(1))
        {
            quality.Param[0] = new EncoderParameter(Encoder.Quality, 90L); // screenshots are mostly text: keep it crisp
            sized.Save(jpeg, ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid), quality);
        }
        return new ScreenPicture($"screen-{DateTime.Now:HHmmss}.jpg", jpeg.ToArray(), full.ToArray());
    }
}
