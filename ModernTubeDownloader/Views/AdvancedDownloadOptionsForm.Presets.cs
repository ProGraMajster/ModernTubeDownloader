using System.Globalization;
using ModernFormsNext;
using ModernTubeDownloader.Localization;
using ModernTubeDownloader.Core.YtDlp;
using ModernTubeDownloader.Services;
using ModernTubeDownloader.Theming;

namespace ModernTubeDownloader.Views;

internal sealed partial class AdvancedDownloadOptionsForm
{
    private sealed record PresetReview(string Name, string Digest, YtDlpMediaIntent? Before, YtDlpMediaIntent After);

    private void InitializePresets(ToolManager tools)
    {
        var top = WorkflowControlsBottom;
        workflowCategories.Add((top, "Expert.PresetTitle", false));
        var picker = Combo(top + 20, "BuiltInPreset");
        foreach (var name in YtDlpBuiltInPresets.Names) picker.Items.Add(name);
        picker.SelectedIndex = 0;
        AddMediaControl("Expert.PresetTitle", top, picker);
        var review = new Button { Text = text["Expert.ReviewConfig"], AccessibleAutomationId = "BuiltInReview" };
        var confirm = new Button { Text = text["Advanced.Apply"], AccessibleAutomationId = "BuiltInConfirm", Enabled = false };
        var preview = new AppThemeTextBox { ReadOnly = true, MultiLine = true, ScrollBars = ScrollBars.Both,
            AccessibleName = text["Expert.Preview"], AccessibleAutomationId = "BuiltInDiff", Text = text["Expert.PresetScope"] };
        AppUi.Secondary(review);
        AppUi.Primary(confirm);
        AppUi.Input(preview);
        review.SetBounds(20, top + 65, 160, 36);
        confirm.SetBounds(193, top + 65, 160, 36);
        preview.SetBounds(20, top + 110, 590, 220);
        content.Controls.AddRange([review, confirm, preview]);
        WorkflowControlsBottom = top + 350;

        PresetReview? pending = null;
        var busy = false;
        var closed = false;
        Closed += (_, _) => closed = true;
        Disposed += (_, _) => closed = true;
        picker.SelectedIndexChanged += (_, _) =>
        {
            pending = null;
            confirm.Enabled = false;
            preview.Text = text["Expert.PresetScope"];
        };
        review.Click += async (_, _) => await ReviewAsync(false);
        confirm.Click += async (_, _) => await ReviewAsync(true);

        async Task ReviewAsync(bool apply)
        {
            if (busy || closed || picker.SelectedItem is not string name || apply && pending is null) return;
            var approval = pending;
            pending = null;
            busy = true;
            picker.Enabled = review.Enabled = confirm.Enabled = accept.Enabled = false;
            try
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                var plan = await tools.ReviewPresetAsync(name, limit.Token);
                if (closed) return;
                var before = ReadMedia();
                var after = plan.ForVideo(before);
                var (subs, sponsor) = ValidateOptions(after);
                YtDlpPostprocessPolicy.ValidateJob(after, Models.MediaTimeRange.Full, subs, sponsor);
                _ = YtDlpJobOptions.Capture(subs, YtDlpConfigurationLevel.Job, settings.LegacyArguments, after,
                    target: outputMetadataPreview is { } video ? new Models.DownloadQueueItem { VideoId = video.Id, SourceUrl = video.WebpageUrl } : null);
                var candidate = new PresetReview(name, plan.Release.Sha256, before, after);
                if (picker.SelectedItem as string != name || apply && approval != candidate)
                    throw new ArgumentException("Expert.PresetChanged");
                if (apply)
                {
                    ApplyPresetValues(before, after);
                    preview.Text = $"✓ {name}\n" + text["Expert.PresetScope"] + "\n" +
                        PresetPresentation.Compare(before, after, text);
                    feedback.Text = "✓ " + name;
                }
                else
                {
                    preview.Text = text["Expert.PresetScope"] + "\n" + PresetPresentation.Compare(before, after, text) +
                        "\n" + PresetPresentation.Describe(plan, text);
                    pending = candidate;
                }
            }
            catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or
                InvalidOperationException or InvalidDataException or OperationCanceledException)
            {
                if (closed) return;
                var key = error switch
                {
                    YtDlpJobOptionException job => job.MessageKey,
                    ArgumentException when text.GetKeys("en").Contains(error.Message) => error.Message,
                    _ => "Expert.RuntimeUnavailable"
                };
                preview.Text = text[key];
            }
            finally
            {
                busy = false;
                if (!closed)
                {
                    picker.Enabled = review.Enabled = accept.Enabled = true;
                    confirm.Enabled = pending is not null;
                }
            }
        }
    }

    private void ApplyPresetValues(YtDlpMediaIntent? before, YtDlpMediaIntent after)
    {
        var previous = before ?? YtDlpMediaIntent.Default;
        var undo = new Stack<Action>();
        try
        {
            if (previous.Mode != after.Mode) SetChoice<YtDlpFormatMode>(mediaMode, after.Mode);
            if (previous.Format != after.Format) SetText(mediaFormat, after.Format);
            if (previous.SortProgram != after.SortProgram) SetText(mediaSort, after.SortProgram);
            if (previous.Merge != after.Merge) SetChoice(mediaMerge, after.Merge);
            if (previous.Remux != after.Remux) SetChoice(mediaRemux, after.Remux);
            if (previous.Audio != after.Audio) SetChoice(mediaAudio, after.Audio);
            var prior = previous.Workflow?.Network;
            var next = after.Workflow?.Network;
            SetDelay(sleepRequests, prior?.SleepRequests, next?.SleepRequests);
            SetDelay(sleepDownload, prior?.SleepDownload, next?.SleepDownload);
            SetDelay(maxSleepDownload, prior?.MaxSleepDownload, next?.MaxSleepDownload);
            SetDelay(sleepSubtitles, prior?.SleepSubtitles, next?.SleepSubtitles);
            if (ReadMedia() != after) throw new ArgumentException("Expert.PresetChanged");
        }
        catch
        {
            while (undo.TryPop(out var restore)) restore();
            throw;
        }

        void SetChoice<T>(ComboBox box, T? value) where T : struct
        {
            var index = box.SelectedIndex;
            undo.Push(() => box.SelectedIndex = index);
            Select(box, item => item is LocalizedOption<T?> choice && EqualityComparer<T?>.Default.Equals(choice.Value, value));
        }
        void SetText(TextBox box, string? value)
        {
            var original = box.Text;
            undo.Push(() => box.Text = original);
            box.Text = value ?? "";
        }
        void SetDelay(TextBox field, decimal? oldValue, decimal? value)
        {
            if (value != oldValue) SetText(field, value?.ToString(CultureInfo.InvariantCulture));
        }
    }
}
