using System.Drawing.Drawing2D;
using IconResourceTool.Core;

namespace IconResourceTool.UI;

internal sealed class IconPreview : Control
{
    private IconAsset? asset;
    private bool darkBackground;
    public IconAsset? Asset { get => asset; set { asset = value; Invalidate(); } }
    public bool DarkBackground { get => darkBackground; set { darkBackground = value; Invalidate(); } }
    public string EmptyText { get; set; } = "选择一个图标以预览";

    public IconPreview()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
        Dock = DockStyle.Fill;
        MinimumSize = new Size(100, 120);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var grid = Math.Max(8, DeviceDpi / 12);
        using var light = new SolidBrush(darkBackground ? Color.FromArgb(57, 62, 70) : Color.FromArgb(250, 251, 253));
        using var shade = new SolidBrush(darkBackground ? Color.FromArgb(47, 51, 59) : Color.FromArgb(234, 237, 242));
        for (var y = 0; y < Height; y += grid)
            for (var x = 0; x < Width; x += grid)
                e.Graphics.FillRectangle(((x / grid + y / grid) & 1) == 0 ? light : shade, x, y, grid, grid);

        var textColor = darkBackground ? Color.Gainsboro : Color.FromArgb(100, 110, 124);
        if (asset == null)
        {
            TextRenderer.DrawText(e.Graphics, EmptyText, Font, ClientRectangle, textColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }

        var maxWidth = Math.Max(1, Width - 32);
        var maxHeight = Math.Max(1, Height - 70);
        var desiredScale = 5f * DeviceDpi / 96f;
        var scale = Math.Min(desiredScale, Math.Min(maxWidth / asset.Size.Width, maxHeight / asset.Size.Height));
        var width = Math.Max(1, (int)Math.Round(asset.Size.Width * scale));
        var height = Math.Max(1, (int)Math.Round(asset.Size.Height * scale));
        var target = new Rectangle((Width - width) / 2, (Height - 32 - height) / 2, width, height);
        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        e.Graphics.DrawImage(asset.Preview, target);
        TextRenderer.DrawText(e.Graphics, $"{asset.Size.Width:0.##} × {asset.Size.Height:0.##}  ·  放大预览", Font,
            new Rectangle(0, Height - 32, Width, 25), textColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}
