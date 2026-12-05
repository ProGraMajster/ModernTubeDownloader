using ModernFormsNext;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

/// <summary>A bounded, read-only view over a page of records with native grid semantics.</summary>
internal sealed class ReviewTable : DataGridView
{
    internal ReviewTable(string id, string name, params string[] headings)
    {
        AccessibleAutomationId = id;
        AccessibleName = name;
        ReadOnly = true;
        RowHeadersVisible = false;
        SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        AllowUserToResizeColumns = false;
        AllowUserToResizeRows = false;
        AppUi.BindBackground(this, AppThemeTokens.Surface);
        AppUi.BindBorder(this, AppThemeTokens.Border);
        AppTypography.Bind(this, 10);
        foreach (var heading in headings)
            Columns.Add(new DataGridViewColumn(heading) { Sortable = false });
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        ColumnHeadersDefaultCellStyle.BackgroundColor = AppUi.GetColor(AppThemeTokens.SurfaceSecondary);
        ColumnHeadersDefaultCellStyle.ForegroundColor = AppUi.GetColor(AppThemeTokens.TextSecondary);
        DefaultCellStyle.ForegroundColor = AppUi.GetColor(AppThemeTokens.TextPrimary);
        DefaultCellStyle.BackgroundColor = AppUi.GetColor(AppThemeTokens.Surface);
        AlternatingRowsDefaultCellStyle.BackgroundColor = AppUi.GetColor(AppThemeTokens.Background);
        ColumnHeadersDefaultCellStyle.FontSize = DefaultCellStyle.FontSize = CurrentStyle.GetFontSize();
        base.OnPaint(e);
    }

    internal void FitColumns(int fillColumn, params int[] preferred)
    {
        var available = Math.Max(1, ClientSize.Width - 20);
        var total = 0;
        RowHeight = AppTypography.TextHeight(30);
        ColumnHeadersHeight = AppTypography.TextHeight(29);
        for (var index = 0; index < preferred.Length; index++)
        {
            if (index == fillColumn || !Columns[index].Visible) continue;
            Columns[index].Width = AppTypography.TextHeight(preferred[index]);
            total += Columns[index].Width;
        }
        Columns[fillColumn].Width = Math.Max(AppTypography.TextHeight(130), available - total);
    }
}
