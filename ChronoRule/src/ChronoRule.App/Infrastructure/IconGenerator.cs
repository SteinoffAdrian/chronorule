using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ChronoRule.App.Infrastructure;

public static class IconGenerator
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(nint hIcon);

    public static Icon CreateTrayIcon(bool monitoringActive, bool automationActive)
    {
        using var bmp = RenderEmblemBitmap(48, monitoringActive, automationActive);
        nint hIcon = bmp.GetHicon();
        return Icon.FromHandle(hIcon);
    }

    public static ImageSource CreateWindowIcon()
    {
        using var bmp = RenderEmblemBitmap(64, monitoringActive: true, automationActive: true);
        nint hIcon = bmp.GetHicon();
        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static Bitmap RenderEmblemBitmap(int size, bool monitoringActive, bool automationActive)
    {
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(System.Drawing.Color.Transparent);

        float s = size;
        float pad = s * 0.06f;
        float outer = s - (pad * 2f);

        // 1. Dark squircle / rounded geometric housing
        using var housingPath = CreateRoundedRectPath(pad, pad, outer, outer, s * 0.24f);
        var topGrad = monitoringActive
            ? System.Drawing.Color.FromArgb(20, 27, 52)
            : System.Drawing.Color.FromArgb(30, 35, 48);
        var botGrad = monitoringActive
            ? System.Drawing.Color.FromArgb(9, 13, 28)
            : System.Drawing.Color.FromArgb(18, 22, 32);

        using (var fillBrush = new LinearGradientBrush(
                   new RectangleF(pad, pad, outer, outer),
                   topGrad,
                   botGrad,
                   LinearGradientMode.ForwardDiagonal))
        {
            g.FillPath(fillBrush, housingPath);
        }

        // Outer metallic bezel stroke
        var bezelColor = monitoringActive
            ? System.Drawing.Color.FromArgb(140, 129, 140, 248)
            : System.Drawing.Color.FromArgb(110, 148, 163, 184);
        using (var bezelPen = new System.Drawing.Pen(bezelColor, Math.Max(1.2f, s * 0.03f)))
        {
            g.DrawPath(bezelPen, housingPath);
        }

        // 2. Subtle inner dial track
        float ringInset = s * 0.21f;
        var ringRect = new RectangleF(ringInset, ringInset, s - (ringInset * 2f), s - (ringInset * 2f));
        using (var trackPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(55, 148, 163, 184), Math.Max(1.6f, s * 0.055f)))
        {
            g.DrawEllipse(trackPen, ringRect);
        }

        // 3. Dynamic precision dual-arc chrono progress
        var arcStart = monitoringActive
            ? System.Drawing.Color.FromArgb(56, 189, 248) // Cyan
            : System.Drawing.Color.FromArgb(148, 163, 184);
        var arcEnd = monitoringActive
            ? System.Drawing.Color.FromArgb(129, 140, 248) // Electric Indigo
            : System.Drawing.Color.FromArgb(100, 116, 139);

        using (var arcBrush = new LinearGradientBrush(ringRect, arcStart, arcEnd, LinearGradientMode.ForwardDiagonal))
        using (var arcPen = new System.Drawing.Pen(arcBrush, Math.Max(2.2f, s * 0.075f)))
        {
            arcPen.StartCap = LineCap.Round;
            arcPen.EndCap = LineCap.Round;
            g.DrawArc(arcPen, ringRect, -90f, 245f);
        }

        // 4. Precision clock hands + rule pivot
        float cx = s * 0.5f;
        float cy = s * 0.5f;
        using (var handPen = new System.Drawing.Pen(System.Drawing.Color.FromArgb(248, 250, 252), Math.Max(1.8f, s * 0.062f)))
        {
            handPen.StartCap = LineCap.Round;
            handPen.EndCap = LineCap.Round;
            g.DrawLine(handPen, cx, cy, cx, s * 0.30f);
            g.DrawLine(handPen, cx, cy, s * 0.67f, s * 0.57f);
        }

        // Pivot accent node
        float pivotR = s * 0.058f;
        using (var pivotBrush = new SolidBrush(monitoringActive
                   ? System.Drawing.Color.FromArgb(56, 189, 248)
                   : System.Drawing.Color.FromArgb(148, 163, 184)))
        {
            g.FillEllipse(pivotBrush, cx - pivotR, cy - pivotR, pivotR * 2f, pivotR * 2f);
        }

        // 5. Crisp automation status diamond/dot in bottom-right corner
        float badgeSize = s * 0.24f;
        float bx = s - pad - badgeSize + (s * 0.02f);
        float by = s - pad - badgeSize + (s * 0.02f);
        var statusColor = automationActive
            ? System.Drawing.Color.FromArgb(34, 197, 94)
            : System.Drawing.Color.FromArgb(245, 158, 11);

        using (var statusBrush = new SolidBrush(statusColor))
        using (var statusBorder = new System.Drawing.Pen(System.Drawing.Color.FromArgb(12, 17, 30), Math.Max(1.4f, s * 0.045f)))
        {
            g.FillEllipse(statusBrush, bx, by, badgeSize, badgeSize);
            g.DrawEllipse(statusBorder, bx, by, badgeSize, badgeSize);
        }

        return bmp;
    }

    private static GraphicsPath CreateRoundedRectPath(float x, float y, float width, float height, float radius)
    {
        float d = radius * 2f;
        var path = new GraphicsPath();
        path.AddArc(x, y, d, d, 180, 90);
        path.AddArc(x + width - d, y, d, d, 270, 90);
        path.AddArc(x + width - d, y + height - d, d, d, 0, 90);
        path.AddArc(x, y + height - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
