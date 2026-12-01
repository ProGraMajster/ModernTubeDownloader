using ModernFormsNext;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Theming;
using SkiaSharp;

namespace ModernTubeDownloader.Views;

internal sealed class DiagnosticChart : Control
{
    private readonly Func<DiagnosticCounters, double?> primary;
    private readonly Func<DiagnosticCounters, double?>? secondary;
    private readonly string unit, empty;
    private readonly string? legend;
    private IReadOnlyList<DiagnosticSample> samples = [];
    private DateTimeOffset now;
    private TimeSpan window;

    internal DiagnosticChart(Func<DiagnosticCounters, double?> primary, Func<DiagnosticCounters, double?>? secondary,
        string unit, string empty, string? legend)
    {
        this.primary = primary;
        this.secondary = secondary;
        this.unit = unit;
        this.empty = empty;
        this.legend = legend;
        AppUi.BindBackground(this, AppThemeTokens.Surface);
        AppTypography.Bind(this, 9);
    }

    internal void Present(IReadOnlyList<DiagnosticSample> values, DateTimeOffset timestamp, TimeSpan span)
    {
        samples = values;
        now = timestamp;
        window = span;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var canvas = e.Canvas;
        canvas.Save();
        canvas.Scale((float)Scaling);
        try
        {
            const int left = 66, top = 12;
            var footer = AppTypography.TextHeight(24);
            var width = Math.Max(1, Width - left - 12);
            var height = Math.Max(1, Height - top - footer);
            var maximum = unit == "%" ? 100d : 1d;
            var available = false;
            foreach (var sample in samples)
            {
                var a = primary(sample.Counters);
                var b = secondary?.Invoke(sample.Counters);
                available |= a.HasValue || b.HasValue;
                if (unit != "%") maximum = Math.Max(maximum, Math.Max(a ?? 0, b ?? 0));
            }
            using var grid = new SKPaint { Color = AppUi.GetColor(AppThemeTokens.Border), StrokeWidth = 1 };
            for (var i = 0; i <= 4; i++)
            {
                var y = top + height * i / 4;
                canvas.DrawLine(left, y, left + width, y, grid);
                if (i % 2 == 0) Text((maximum * (4 - i) / 4).ToString("N0") + " " + unit, 0, y - 9, left - 6, 18, ContentAlignment.MiddleRight);
            }
            if (!available || window <= TimeSpan.Zero)
            {
                Text(empty, left, top, width, height, ContentAlignment.MiddleCenter);
                return;
            }
            Line(primary, AppUi.GetColor(AppThemeTokens.Accent));
            if (secondary is not null) Line(secondary, new SKColor(50, 165, 147));
            Text(legend ?? ("−" + window.TotalMinutes.ToString("N0") + " min"), left, top + height, width, footer, ContentAlignment.MiddleLeft);

            void Line(Func<DiagnosticCounters, double?> measure, SKColor color)
            {
                using var paint = new SKPaint { Color = color, StrokeWidth = 2, IsAntialias = true };
                SKPoint? former = null;
                DateTimeOffset previous = default;
                var maxGap = window > TimeSpan.FromMinutes(15) ? 95 : 12;
                foreach (var sample in samples)
                {
                    if (measure(sample.Counters) is not { } value || !double.IsFinite(value))
                    { former = null; continue; }
                    var x = left + width * (float)Math.Clamp(1 - (now - sample.Time).TotalSeconds / window.TotalSeconds, 0, 1);
                    var y = top + height * (float)(1 - Math.Clamp(value / maximum, 0, 1));
                    var point = new SKPoint(x, y);
                    if (former is { } before && (sample.Time - previous).TotalSeconds <= maxGap)
                        canvas.DrawLine(before, point, paint);
                    else canvas.DrawCircle(point, 1.7f, paint);
                    previous = sample.Time;
                    former = point;
                }
            }

            void Text(string text, int x, int y, int w, int h, ContentAlignment align) =>
                canvas.DrawText(text, CurrentStyle.GetFont(), CurrentStyle.GetFontSize(), new System.Drawing.Rectangle(x, y, w, h),
                    AppUi.GetColor(AppThemeTokens.TextSecondary), align, maxLines: 1, ellipsis: true);
        }
        finally { canvas.Restore(); }
    }
}
