using ModernFormsNext;
using SkiaSharp;

namespace ModernTubeDownloader.Android;

internal sealed class MobileFlow : Panel
{
    private readonly Panel content = new();
    private readonly List<(Control Control, int Height)> rows = [];
    private float scale = 1;

    internal MobileFlow(SKColor background)
    {
        AutoScroll = true;
        BackColor = content.BackColor = background;
        Style.Border.Width = content.Style.Border.Width = 0;
        Controls.Add(content);
        SizeChanged += (_, _) => ArrangeRows();
    }

    internal void SetScale(float value)
    {
        var next = Math.Max(1f, value);
        if (scale == next) return;
        scale = next;
        ArrangeRows();
    }

    internal void Add(Control control, int height)
    {
        rows.Add((control, height));
        content.Controls.Add(control);
        control.VisibleChanged += (_, _) => ArrangeRows();
        ArrangeRows();
    }

    internal void AddPair(Control first, Control second, int height)
    {
        var pair = new Panel();
        pair.BackColor = BackColor;
        pair.Style.Border.Width = 0;
        pair.Controls.AddRange([first, second]);
        pair.SizeChanged += (_, _) =>
        {
            var firstWidth = Math.Clamp(pair.ClientSize.Width / 3, 80, 160);
            first.SetBounds(0, 0, firstWidth, pair.ClientSize.Height);
            second.SetBounds(firstWidth + 10, 0, Math.Max(0, pair.ClientSize.Width - firstWidth - 10), pair.ClientSize.Height);
        };
        Add(pair, height);
    }

    private void ArrangeRows()
    {
        var width = Math.Clamp(ClientSize.Width - 28, 0, 680);
        var top = 0;
        foreach (var (control, height) in rows)
        {
            if (!control.Visible) continue;
            var actualHeight = (int)Math.Ceiling(height * scale);
            control.SetBounds(0, top, width, actualHeight);
            top += actualHeight + 5;
        }
        content.SetBounds(Math.Max(14, (ClientSize.Width - width) / 2), 8 + DisplayRectangle.Y, width, top + 8);
    }
}
