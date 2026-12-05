using System.Globalization;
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
    private readonly string primaryLegend;
    private readonly string? secondaryLegend;
    private readonly CultureInfo culture;
    private int? pointer;
    private IReadOnlyList<DiagnosticSample> samples = [];
    private DateTimeOffset now;
    private TimeSpan window;

    internal DiagnosticChart(Func<DiagnosticCounters, double?> primary, Func<DiagnosticCounters, double?>? secondary,
        string unit, string empty, string primaryLegend, string? secondaryLegend, CultureInfo culture)
    {
        this.primary = primary;
        this.secondary = secondary;
        this.unit = unit;
        this.empty = empty;
        this.primaryLegend = primaryLegend;
        this.secondaryLegend = secondaryLegend;
        this.culture = culture;
        MouseMove += (_, e) => { pointer = e.X; Invalidate(); };
        MouseLeave += (_, _) => { pointer = null; Invalidate(); };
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
            var left = Math.Max(50, Math.Min(AppTypography.TextHeight(74), Width / 4));
            var top = AppTypography.TextHeight(13);
            var lineHeight = AppTypography.TextHeight(19);
            var footer = lineHeight * 3;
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
                if (i % 2 == 0) Text((maximum * (4 - i) / 4).ToString("N0", culture) + " " + unit, 0, y - lineHeight / 2, left - 6, lineHeight, ContentAlignment.MiddleRight);
            }
            if (!available || window <= TimeSpan.Zero)
            {
                Text(empty, left, top, width, height, ContentAlignment.MiddleCenter);
                return;
            }
            var primaryColor = AppUi.GetColor(AppThemeTokens.Accent);
            var secondaryColor = AppUi.GetColor(AppThemeTokens.Success);
            var axis = top + height;
            Line(primary, primaryColor);
            if (secondary is not null) Line(secondary, secondaryColor);
            Text((now - window).ToLocalTime().ToString("T", culture), left, axis, width / 2, lineHeight, ContentAlignment.MiddleLeft);
            Text(now.ToLocalTime().ToString("T", culture), left + width / 2, axis, width / 2, lineHeight, ContentAlignment.MiddleRight);
            var legendWidth = secondary is null ? width : width / 2;
            Legend(primaryLegend, left, primaryColor);
            if (secondaryLegend is { } other) Legend(other, left + legendWidth, secondaryColor);
            if (pointer is { } cursor && cursor >= left && cursor <= left + width)
            {
                var wanted = now - TimeSpan.FromSeconds(window.TotalSeconds * (1 - (cursor - left) / (double)width));
                var nearest = samples.MinBy(sample => Math.Abs((sample.Time - wanted).TotalMilliseconds));
                if (nearest is not null && Math.Abs((nearest.Time - wanted).TotalSeconds) <= (window > TimeSpan.FromMinutes(15) ? 45 : 5))
                {
                    var x = X(nearest.Time);
                    canvas.DrawLine(x, top, x, axis, grid);
                    var otherValue = secondary is null ? "" : "  /  " + Measure(secondary(nearest.Counters));
                    Text($"{nearest.Time.ToLocalTime().ToString("T", culture)}  ·  {Measure(primary(nearest.Counters))}{otherValue}",
                        left, axis + 2 * lineHeight, width, lineHeight, ContentAlignment.MiddleLeft);
                }
            }

            string Measure(double? value) => value is { } number ? $"{number.ToString("N1", culture)} {unit}" : "—";

            float X(DateTimeOffset time) => left + width * (float)Math.Clamp(1 - (now - time).TotalSeconds / window.TotalSeconds, 0, 1);

            void Legend(string label, int x, SKColor color)
            {
                using var swatch = new SKPaint { Color = color, IsAntialias = true };
                canvas.DrawCircle(x + 5, axis + lineHeight * 1.5f, 3, swatch);
                Text(label, x + 12, axis + lineHeight, legendWidth - 14, lineHeight, ContentAlignment.MiddleLeft);
            }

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
                    var x = X(sample.Time);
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
