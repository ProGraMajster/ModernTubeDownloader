using ModernFormsNext;
using ModernTubeDownloader.Infrastructure;
using ModernTubeDownloader.Organizer;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class OrganizerForm
{
    private sealed record ResultRow(Panel Panel, CheckBox Selected, Label Title, Label State,
        Label List, Label Source, Label Target, Label Size, Button Details);

    private static readonly OrganizerMatchStatus[] SummaryStatuses =
        [OrganizerMatchStatus.Found, OrganizerMatchStatus.Missing, OrganizerMatchStatus.Ambiguous,
         OrganizerMatchStatus.Conflict, OrganizerMatchStatus.AlreadyOrganized, OrganizerMatchStatus.Attention];
    private readonly Panel metrics = new(), tableHeader = new();
    private readonly Label listLabel = AppUi.Muted(), resultHeading = AppUi.Heading("", 15), scopeLabel = AppUi.Muted();
    private readonly ComboBox scopeChoice = new() { AccessibleAutomationId = "OrganizerSelectionScope" };
    private readonly Button applyScope = Button("OrganizerApplyScope"), clearSelection = Button("OrganizerClearSelection"),
        moveAll = Button("OrganizerMoveAllVerified"), missingMedia = Button("OrganizerMissingMedia");
    private readonly Button[] indicators = Enumerable.Range(0, 8).Select(i => Button("OrganizerIndicator" + i)).ToArray();
    private readonly Label[] columns = Enumerable.Range(0, 6).Select(_ => ResultLabel("")).ToArray();

    private void InitializeWorkspace()
    {
        setup.Controls.Add(listLabel);
        footer.Controls.Add(missingMedia);
        results.Controls.AddRange([resultHeading, metrics, scopeLabel, scopeChoice, applyScope, clearSelection, tableHeader]);
        DashboardVisual.Flat(metrics);
        DashboardVisual.Flat(tableHeader);
        footer.Controls.Add(moveAll);
        AppUi.Input(scopeChoice);
        foreach (var button in indicators.Concat([applyScope, clearSelection, moveAll])) ExperienceVisual.Action(button);
        ExperienceVisual.Action(missingMedia, true);
        foreach (var button in indicators) metrics.Controls.Add(button);
        foreach (var label in columns) tableHeader.Controls.Add(label);
        for (var index = 0; index <= SummaryStatuses.Length; index++)
        {
            var filterIndex = index == 0 ? 0 : (int)SummaryStatuses[index - 1] + 1;
            indicators[index].Click += (_, _) => filter.SelectedIndex = filterIndex;
        }
        applyScope.Click += (_, _) => ApplyBulkScope();
        clearSelection.Click += (_, _) =>
        {
            selection.Clear();
            if (plan is { } current) ReportSelection(current, -2);
            RenderRows();
        };
        scopeChoice.SelectedIndexChanged += (_, _) => RefreshWorkspace(operation is null);
        moveAll.Click += async (_, _) => await MoveAsync(all: true);
        missingMedia.Click += async (_, _) => await OpenMissingReviewAsync();
    }

    private static Label ResultLabel(string value)
    {
        var label = AppUi.Muted(value);
        label.AutoEllipsis = true;
        label.AccessibleName = value;
        AppTypography.Bind(label, 10.5f);
        return label;
    }

    private static Label LocationLabel(string? path, bool includeParent)
    {
        if (path is null) return ResultLabel("—");
        var name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path));
        if (includeParent && System.IO.Path.GetDirectoryName(path) is { } folder)
            name = System.IO.Path.Combine(System.IO.Path.GetFileName(folder), name);
        var label = ResultLabel(string.IsNullOrEmpty(name) ? path : name);
        label.AccessibleName = path;
        return label;
    }

    private void ApplyBulkScope()
    {
        if (operation is not null || plan is not { DestinationsCurrent: true } current || scopeChoice.SelectedIndex < 0) return;
        var scope = (OrganizerBulkScope)scopeChoice.SelectedIndex;
        OrganizerMatchStatus? statusFilter = filter.SelectedIndex <= 0 ? null : (OrganizerMatchStatus)(filter.SelectedIndex - 1);
        selection.UnionWith(OrganizerBulkReview.Eligible(current, scope, statusFilter, selectedList).Select(match => match.Id));
        ReportSelection(current, (int)scope);
        RenderRows();
    }

    private void ReportSelection(OrganizerPlan current, int scope)
        => services.Logger.Event(new(DiagnosticModule.Organizer, DiagnosticStage.Controls, DiagnosticOutcome.Completed,
            OperationId: Guid.NewGuid(), ParentOperationId: current.Id, Counts: new(Items: selection.Count, Context: scope)));

    private void RefreshWorkspace(bool idle)
    {
        var text = services.Localization;
        var counts = new int[Enum.GetValues<OrganizerMatchStatus>().Length];
        if (plan is { } current)
            foreach (var match in current.Matches) counts[(int)DisplayOutcome(match).Status]++;
        indicators[0].Text = text["Organizer.All"] + " · " + (plan?.Matches.Count ?? 0);
        for (var index = 0; index < SummaryStatuses.Length; index++)
            indicators[index + 1].Text = text["Organizer.Status." + SummaryStatuses[index]] + " · " + counts[(int)SummaryStatuses[index]];
        indicators[^1].Text = text.Get("Organizer.SelectedCount", selection.Count);
        indicators[^1].Enabled = false;
        for (var index = 0; index < indicators.Length - 1; index++) indicators[index].Enabled = idle && plan is not null;
        var ready = idle && plan is { DestinationsCurrent: true } && counts[(int)OrganizerMatchStatus.Found] > 0;
        moveAll.Enabled = ready;
        scopeChoice.Enabled = ready;
        applyScope.Enabled = ready && (scopeChoice.SelectedIndex != (int)OrganizerBulkScope.List || selectedList >= 0);
        clearSelection.Enabled = idle && selection.Count > 0;
        missingMedia.Enabled = idle && plan is { DestinationsCurrent: true } currentPlan && currentPlan.Matches.Count > 0;
    }

    private void LocalizeWorkspace()
    {
        var text = services.Localization;
        listLabel.Text = listChoice.AccessibleName = text["Organizer.Column.List"];
        resultHeading.Text = text["Organizer.Results"];
        scopeLabel.Text = scopeChoice.AccessibleName = text["Organizer.Scope"];
        applyScope.Text = text["Organizer.SelectScope"];
        clearSelection.Text = text["Batch.ClearSelection"];
        moveAll.Text = text["Organizer.MoveAll"];
        missingMedia.Text = text["Organizer.PrepareMissingAction"];
        missingMedia.AccessibleName = missingMedia.Text;
        var selectedScope = scopeChoice.SelectedIndex;
        scopeChoice.Items.Clear();
        foreach (var scope in Enum.GetValues<OrganizerBulkScope>()) scopeChoice.Items.Add(text["Organizer.Scope." + scope]);
        scopeChoice.SelectedIndex = Math.Max(0, selectedScope);
        var keys = new[] { "Title", "List", "Status", "Source", "Destination", "Size" };
        for (var index = 0; index < keys.Length; index++)
            columns[index].Text = text["Organizer.Column." + keys[index]];
    }

    private void Arrange()
    {
        if (arranging || disposed) return;
        arranging = true;
        try
        {
            var line = AppTypography.TextHeight(36);
            var shortLine = AppTypography.TextHeight(23);
            var footerColumns = surface.Width >= AppTypography.TextHeight(1150) ? 6 : 3;
            var statusHeight = AppTypography.TextHeight(36);
            var footerHeight = statusHeight + (footerColumns == 6 ? line : line * 2 + 6) + 34;
            footer.SetBounds(0, Math.Max(0, surface.Height - footerHeight), surface.Width, footerHeight);
            body.SetBounds(0, 0, surface.Width, footer.Top);
            var origin = body.DisplayRectangle.Location;
            var width = Math.Max(1, body.DisplayRectangle.Width - 32);
            var x = origin.X + 16;
            description.SetBounds(x, origin.Y + 8, width, DashboardVisual.LabelHeight(description, width, 3));
            setup.SetBounds(x, description.Bottom + 6, width, setup.Height);
            var inner = Math.Max(1, width - 28);
            var narrow = width < AppTypography.TextHeight(740);
            var half = narrow ? inner : (inner - 12) / 2;
            var smallButton = Math.Min(inner / 4, AppTypography.TextHeight(142));
            listLabel.SetBounds(14, 8, inner, shortLine);
            listChoice.SetBounds(14, listLabel.Bottom + 3, Math.Max(1, inner - smallButton * 2 - 16), line);
            add.SetBounds(listChoice.Right + 8, listChoice.Top, smallButton, line);
            remove.SetBounds(add.Right + 8, listChoice.Top, smallButton, line);
            sourceLabel.SetBounds(14, listChoice.Bottom + 9, half, shortLine);
            source.SetBounds(14, sourceLabel.Bottom + 3, Math.Max(1, half - smallButton - 6), line);
            browseSource.SetBounds(source.Right + 6, source.Top, smallButton, line);
            var targetX = narrow ? 14 : 14 + half + 12;
            destinationLabel.SetBounds(targetX, narrow ? source.Bottom + 10 : sourceLabel.Top, half, shortLine);
            destination.SetBounds(targetX, destinationLabel.Bottom + 3, Math.Max(1, half - smallButton - 6), line);
            browseDestination.SetBounds(destination.Right + 6, destination.Top, smallButton, line);
            recursive.SetBounds(14, destination.Bottom + 8, half, line);
            requireJson.SetBounds(targetX, narrow ? recursive.Bottom + 2 : recursive.Top, half, line);
            var analyzeWidth = Math.Min(inner, DashboardVisual.ActionWidth(planButton));
            planButton.SetBounds(14, requireJson.Bottom + 5, analyzeWidth, line);
            setup.Height = planButton.Bottom + 8;

            var split = width >= AppTypography.TextHeight(1470);
            var leftWidth = split ? (int)(width * .71) : width;
            results.SetBounds(x, setup.Bottom + 12, leftWidth, results.Height);
            var resultWidth = Math.Max(1, leftWidth - 28);
            resultHeading.SetBounds(14, 10, resultWidth, shortLine + 5);
            var tileColumns = leftWidth >= AppTypography.TextHeight(920) ? 4 : 2;
            var cellWidth = Math.Max(1, (resultWidth - (tileColumns - 1) * 6) / tileColumns);
            for (var index = 0; index < indicators.Length; index++)
                indicators[index].SetBounds(index % tileColumns * (cellWidth + 6), index / tileColumns * (line + 4), cellWidth, line);
            metrics.SetBounds(14, resultHeading.Bottom + 6, resultWidth, indicators[^1].Bottom);
            summary.SetBounds(14, metrics.Bottom + 5, resultWidth, shortLine + 10);
            var scanHeight = scanSummary.Visible ? DashboardVisual.LabelHeight(scanSummary, resultWidth, 4) : 0;
            scanSummary.SetBounds(14, summary.Bottom, resultWidth, scanHeight);
            var filterWidth = Math.Max(1, resultWidth * 46 / 100);
            filter.SetBounds(14, scanSummary.Bottom + 8, filterWidth, line);
            selectPage.SetBounds(filter.Right + 8, filter.Top, Math.Max(1, (resultWidth - filterWidth - 16) / 2), line);
            clearSelection.SetBounds(selectPage.Right + 8, filter.Top, Math.Max(1, leftWidth - 14 - selectPage.Right - 8), line);
            scopeLabel.SetBounds(14, filter.Bottom + 6, resultWidth, shortLine);
            scopeChoice.SetBounds(14, scopeLabel.Bottom + 4, filterWidth, line);
            applyScope.SetBounds(scopeChoice.Right + 8, scopeChoice.Top, Math.Max(1, resultWidth - filterWidth - 8), line);
            var tabular = resultWidth >= AppTypography.TextHeight(850);
            tableHeader.Visible = tabular;
            tableHeader.SetBounds(8, scopeChoice.Bottom + 6, leftWidth - 16, tabular ? shortLine : 0);
            rows.SetBounds(8, tableHeader.Bottom + 4, leftWidth - 16, AppTypography.TextHeight(322));
            previous.SetBounds(14, rows.Bottom + 7, 44, line);
            next.SetBounds(leftWidth - 58, previous.Top, 44, line);
            pageLabel.SetBounds(previous.Right + 8, previous.Top, Math.Max(1, next.Left - previous.Right - 16), line);
            results.Height = previous.Bottom + 12;
            inspector.SetBounds(split ? results.Right + 12 : x, split ? results.Top : results.Bottom + 12,
                split ? width - leftWidth - 12 : width, inspector.Height);
            var detailWidth = Math.Max(1, inspector.Width - 28);
            detailHeading.SetBounds(14, 12, detailWidth, shortLine + 4);
            details.SetBounds(14, detailHeading.Bottom + 6, detailWidth, AppTypography.TextHeight(172));
            candidateChoice.SetBounds(14, details.Bottom + 6, detailWidth, line);
            resolve.SetBounds(14, candidateChoice.Bottom + 6, detailWidth, line);
            journalLabel.SetBounds(14, resolve.Bottom + 9, detailWidth, shortLine);
            journals.SetBounds(14, journalLabel.Bottom + 4, detailWidth, line);
            var journalAction = Math.Max(1, (detailWidth - 12) / 3);
            refreshJournals.SetBounds(14, journals.Bottom + 8, journalAction, line);
            recover.SetBounds(refreshJournals.Right + 6, refreshJournals.Top, journalAction, line);
            undo.SetBounds(recover.Right + 6, refreshJournals.Top, journalAction, line);
            recoverBatch.SetBounds(14, undo.Bottom + 6, detailWidth, line);
            inspector.Height = recoverBatch.Bottom + 14;

            status.SetBounds(16, 8, Math.Max(1, footer.Width - 32), statusHeight);
            progress.SetBounds(16, status.Bottom + 4, Math.Max(1, footer.Width - 32), 8);
            var actions = new[] { missingMedia, move, moveAll, pause, cancel, close };
            var availableActions = footer.Width - 32 - (footerColumns - 1) * 8;
            var weights = new[] { 22, 18, 22, 12, 12, 14 };
            var actionLeft = 16;
            for (var index = 0; index < actions.Length; index++)
            {
                if (index % footerColumns == 0) actionLeft = 16;
                var actionWidth = Math.Max(1, footerColumns == 6 ? availableActions * weights[index] / 100 : availableActions / 3);
                actions[index].SetBounds(actionLeft, progress.Bottom + 9 + index / footerColumns * (line + 6), actionWidth, line);
                actionLeft += actionWidth + 8;
            }
            ArrangeRows();
        }
        finally { arranging = false; }
    }

    private static void PositionColumns(int width, int height, Label[] labels)
    {
        var space = width - 132;
        var widths = new[] { 22, 12, 19, 20, 20, 7 };
        var x = 35;
        for (var index = 0; index < labels.Length; index++)
        {
            var size = Math.Max(1, space * widths[index] / 100);
            labels[index].SetBounds(x, 0, Math.Max(1, size - 5), height);
            x += size;
        }
    }

    private void ArrangeRows()
    {
        if (arrangingRows || disposed) return;
        arrangingRows = true;
        rows.SuspendLayout();
        try
        {
            var origin = rows.DisplayRectangle.Location;
            var width = Math.Max(1, rows.DisplayRectangle.Width - 8);
            var line = AppTypography.TextHeight(24);
            var tabular = tableHeader.Visible;
            var rowHeight = tabular ? line + 8 : line * 3 + 10;
            if (tabular) PositionColumns(width, tableHeader.Height, columns);
            var y = origin.Y;
            foreach (var row in visibleRows)
            {
                row.Panel.SetBounds(origin.X, y, width, rowHeight);
                row.Selected.SetBounds(5, 2, 24, line + 4);
                var buttonWidth = Math.Min(92, width / 4);
                row.Details.SetBounds(width - buttonWidth - 5, 3, buttonWidth, line + 2);
                if (tabular)
                    PositionColumns(width, line + 8, [row.Title, row.List, row.State, row.Source, row.Target, row.Size]);
                else
                {
                    var content = Math.Max(1, width - 45);
                    var half = content / 2;
                    row.Title.SetBounds(34, 3, Math.Max(1, row.Details.Left - 40), line);
                    row.List.SetBounds(34, line + 3, content * 30 / 100, line);
                    row.State.SetBounds(row.List.Right, line + 3, content * 50 / 100, line);
                    row.Size.SetBounds(row.State.Right, line + 3, content * 20 / 100, line);
                    row.Source.SetBounds(34, line * 2 + 3, Math.Max(1, half - 4), line);
                    row.Target.SetBounds(34 + half, line * 2 + 3, Math.Max(1, half - 4), line);
                }
                y += rowHeight + 4;
            }
        }
        finally { rows.ResumeLayout(); arrangingRows = false; }
    }
}
