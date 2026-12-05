using ModernFormsNext;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Theming;
using SkiaSharp;

namespace ModernTubeDownloader.Views;

internal sealed class DiagnosticTimeline : Control
{
    private readonly string empty;
    private Span[] spans = [];
    private DateTimeOffset start, end;
    private Guid? selectedOperation;
    internal DiagnosticTimeline(string empty)
    {
        this.empty = empty;
        AppUi.BindBackground(this, AppThemeTokens.Surface);
        AppTypography.Bind(this, 9);
    }

    internal void Present(IReadOnlyList<DiagnosticRecord> chronological, Guid? selected = null)
    {
        selectedOperation = selected;
        var open = new Dictionary<(Guid?, DiagnosticStage), DiagnosticRecord>();
        var rows = new List<Span>();
        foreach (var row in chronological)
        {
            var key = (row.OperationId, row.Stage);
            if (row.Outcome == DiagnosticOutcome.Started) { open[key] = row; continue; }
            if (row.Outcome is not (DiagnosticOutcome.Completed or DiagnosticOutcome.Failed or DiagnosticOutcome.Cancelled or
                DiagnosticOutcome.Interrupted or DiagnosticOutcome.Denied)) continue;
            if (open.Remove(key, out var earlier)) rows.Add(new(row, earlier.Timestamp));
            else if (row.DurationMs is > 0 and < 86400000) rows.Add(new(row, row.Timestamp.AddMilliseconds(-row.DurationMs.Value)));
            else rows.Add(new(row, row.Timestamp));
        }
        foreach (var row in open.Values) rows.Add(new(row, row.Timestamp));
        spans = rows.OrderBy(value => value.Start).TakeLast(6).ToArray();
        if (spans.Length > 0)
        {
            start = spans.Min(value => value.Start);
            end = spans.Max(value => value.End.Timestamp);
        }
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs args)
    {
        base.OnPaint(args);
        var canvas = args.Canvas;
        canvas.Save();
        canvas.Scale((float)Scaling);
        try
        {
            if (spans.Length == 0) { Text(empty, 10, 8, Width - 20, Height - 16); return; }
            var rowHeight = Math.Max(24, AppTypography.TextHeight(25));
            var label = Math.Min(Width * 44 / 100, AppTypography.TextHeight(235));
            var area = Math.Max(1, Width - label - 26);
            var total = Math.Max(1, (end - start).TotalMilliseconds);
            using var track = new SKPaint { Color = AppUi.GetColor(AppThemeTokens.Border).WithAlpha(135), StrokeWidth = 4 };
            using var fill = new SKPaint { IsAntialias = true, StrokeWidth = 5 };
            for (var i = 0; i < spans.Length && 8 + i * rowHeight < Height - 15; i++)
            {
                var span = spans[i];
                var y = 8 + i * rowHeight;
                var indent = span.End.ParentOperationId == selectedOperation && selectedOperation.HasValue ? 17 : 10;
                Text($"{span.End.Module} · {span.End.Stage}", indent, y, label - indent - 4, rowHeight);
                var from = label + area * (float)((span.Start - start).TotalMilliseconds / total);
                var to = label + area * (float)((span.End.Timestamp - start).TotalMilliseconds / total);
                var middle = y + rowHeight / 2f;
                canvas.DrawLine(label, middle, label + area, middle, track);
                fill.Color = span.End.LogLevel >= DiagnosticLevel.Warn ? AppUi.GetColor(AppThemeTokens.Warning) : AppUi.GetColor(AppThemeTokens.Accent);
                if (to - from < 2) canvas.DrawCircle(from, middle, 3, fill);
                else canvas.DrawLine(from, middle, to, middle, fill);
            }
            Text("0 ms", label, Height - 21, area / 2, 20);
            Text(total.ToString("N0") + " ms", label + area / 2, Height - 21, area / 2, 20, ContentAlignment.MiddleRight);

            void Text(string text, int x, int y, int w, int h, ContentAlignment align = ContentAlignment.MiddleLeft) =>
                canvas.DrawText(text, CurrentStyle.GetFont(), CurrentStyle.GetFontSize(), new System.Drawing.Rectangle(x, y, Math.Max(1, w), Math.Max(1, h)),
                    AppUi.GetColor(AppThemeTokens.TextSecondary), align, maxLines: 1, ellipsis: true);
        }
        finally { canvas.Restore(); }
    }

    private sealed record Span(DiagnosticRecord End, DateTimeOffset Start);
}
