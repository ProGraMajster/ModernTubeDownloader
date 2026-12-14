using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using ModernFormsNext;
using ModernFormsNext.Virtualization;
using ModernFormsNext.WindowKit.Backend.Android;
using Size = System.Drawing.Size;

namespace ModernTubeDownloader.Android;

internal sealed partial class AlphaForm
{
    private sealed class AlphaHistory : Panel
    {
        private readonly AlphaForm form;
        private readonly Label title, notice, measurement;
        private readonly SearchBar search;
        private readonly CollectionView view;
        private readonly Button[] sizes;
        private readonly Button exercise;
        private ObservableCollection<string>? rows;
        private int sourceCount;
        private bool exercising;

        internal AlphaHistory(AlphaForm form)
        {
            this.form = form;
            BackColor = form.Surface;
            title = form.Caption(form.L("History", "Historia"), 22, bold: true);
            notice = form.Caption(form.L("No completed downloads. Choose a size to load synthetic rows.",
                "Brak zakończonych pobrań. Wybierz rozmiar, aby załadować dane testowe."), muted: true, wrap: true);
            measurement = form.Caption("", 10, muted: true, wrap: true);
            measurement.AccessibleAutomationId = "HistoryMeasurements";
            search = new SearchBar
            {
                Placeholder = form.L("Search history", "Szukaj w historii"),
                AccessibleName = form.L("Search history", "Szukaj w historii"), AccessibleAutomationId = "HistorySearch",
                SearchButtonText = form.L("Search", "Szukaj"),
                ClearButtonText = form.L("Clear", "Wyczyść"),
                IsHistoryEnabled = false
            };
            form.StyleEntry(search);
            view = new CollectionView { ItemSize = new Size(240, 46), CacheItemCount = 2,
                ItemsSource = Array.Empty<string>(), AccessibleAutomationId = "HistoryCollection",
                AccessibleName = form.L("History rows", "Pozycje historii"), BackColor = form.Card };
            view.ItemTemplate = new Rows(view, form);
            search.SearchRequested += (_, _) => { if (sourceCount > 0) Bind(sourceCount, search.Text); };
            view.ItemInvoked += (_, args) =>
                SetLabel(measurement, form.L("Selected synthetic row", "Wybrany wiersz testowy") + $" {args.Index + 1:N0}");
            sizes = [LoadButton(100), LoadButton(1000), LoadButton(10000)];
            exercise = form.ActionButton(form.L("Measure", "Pomiar"), "MeasureRows");
            exercise.Enabled = false;
            exercise.Click += async (_, _) => await MeasureUpdatesAsync();
            Controls.AddRange([title, notice, search, .. sizes, exercise, measurement, view]);
            SizeChanged += (_, _) => ArrangeHistory();
            ArrangeHistory();
        }

        private Button LoadButton(int count)
        {
            var button = form.ActionButton(Grouped(count), $"Synthetic{count}");
            button.AccessibleName = form.L($"Load {count} synthetic rows", $"Wczytaj {count} wierszy testowych");
            button.Click += (_, _) => Bind(count, "");
            return button;
        }

        private void Bind(int count, string query)
        {
            if (exercising) return;
            sourceCount = count;
            var timer = Stopwatch.StartNew();
            var next = Enumerable.Range(1, count).Select(number => $"{form.L("Synthetic entry", "Dane testowe")} {number:00000}")
                .Where(text => text.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToArray();
            var data = new ObservableCollection<string>(next);
            rows = data;
            view.ItemsSource = data;
            view.SelectedIndex = -1;
            if (data.Count > 0) view.ScrollToItem(0);
            SetLabel(notice, form.L($"Synthetic history · {Grouped(data.Count)} rows", $"Historia testowa · {Grouped(data.Count)} pozycji"));
            exercise.Enabled = data.Count > 0;
            AndroidWindowKit.Current.Dispatcher.Post(() =>
            {
                if (!Disposing && ReferenceEquals(rows, data)) Display("bind", timer.Elapsed, data.Count);
            });
        }

        private async Task MeasureUpdatesAsync()
        {
            if (rows is not { Count: > 0 } data || exercising) return;
            exercising = true;
            exercise.Enabled = false;
            var timer = Stopwatch.StartNew();
            try
            {
                foreach (var target in new[] { data.Count / 4, data.Count / 2, data.Count - 1 })
                {
                    await Task.Delay(60, form.lifetime.Token).ConfigureAwait(false);
                    await AndroidWindowKit.Current.Dispatcher.InvokeAsync(() =>
                    {
                        if (Disposing || !ReferenceEquals(rows, data)) return;
                        view.ScrollToItem(target);
                        view.SelectedIndex = target;
                    }, form.lifetime.Token).ConfigureAwait(false);
                }
                for (var index = 1; index <= 16; index++)
                {
                    var value = index;
                    await Task.Delay(18, form.lifetime.Token).ConfigureAwait(false);
                    await AndroidWindowKit.Current.Dispatcher.InvokeAsync(() =>
                    {
                        if (Disposing || !ReferenceEquals(rows, data)) return;
                        data[^1] = $"{form.L("Synthetic update", "Aktualizacja testowa")} {value * 100 / 16}%";
                    }, form.lifetime.Token).ConfigureAwait(false);
                }
                await AndroidWindowKit.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (!Disposing) Display("updates", timer.Elapsed, data.Count);
                }, form.lifetime.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            finally
            {
                await AndroidWindowKit.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (Disposing || !ReferenceEquals(rows, data)) return;
                    exercising = false;
                    exercise.Enabled = true;
                }).ConfigureAwait(false);
            }
        }

        private void Display(string phase, TimeSpan elapsed, int count)
        {
            var snapshot = view.GetVirtualizationSnapshot();
            SetLabel(measurement, form.L($"Active row controls: {snapshot.RealizedContainerCount} · created: {snapshot.CreatedContainerCount}",
                $"Aktywne kontrolki wierszy: {snapshot.RealizedContainerCount} · utworzone: {snapshot.CreatedContainerCount}"));
            global::Android.Util.Log.Info("MTDAlpha", string.Create(CultureInfo.InvariantCulture,
                $"HISTORY_CASE phase={phase} rows={count} elapsedMs={elapsed.TotalMilliseconds:F1} realized={snapshot.RealizedContainerCount} created={snapshot.CreatedContainerCount} reused={snapshot.ReusedContainerCount} recycled={snapshot.RecycledContainerCount} layout={snapshot.LastLayoutDuration}"));
        }

        private string Grouped(int count) => count.ToString("N0", form.polish ? CultureInfo.GetCultureInfo("pl-PL") :
            CultureInfo.GetCultureInfo("en-US"));

        private void ArrangeHistory()
        {
            var width = Math.Clamp(ClientSize.Width - 36, 0, 720);
            var left = Math.Max(18, (ClientSize.Width - width) / 2);
            var compact = ClientSize.Height < 400;
            title.SetBounds(left, 6, width, compact ? 37 : 50);
            notice.SetBounds(left, compact ? 43 : 56, width, compact ? 34 : 51);
            var searchTop = compact ? 79 : 112;
            search.SetBounds(left, searchTop, width, 49);
            var cells = sizes.Append(exercise).ToArray();
            for (var index = 0; index < cells.Length; index++)
            {
                var start = index * width / cells.Length;
                cells[index].SetBounds(left + start, searchTop + 54, Math.Max(0, width / cells.Length - 5), 46);
            }
            measurement.SetBounds(left, searchTop + 103, width, 31);
            var listTop = searchTop + 136;
            view.SetBounds(left, listTop, width, Math.Max(0, ClientSize.Height - listTop - 8));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                var count = rows?.Count ?? 0;
                rows = null;
                view.ItemsSource = Array.Empty<string>();
                global::Android.Util.Log.Info("MTDAlpha", $"HISTORY_DISPOSED rows={count}");
            }
            base.Dispose(disposing);
        }

        private sealed class Rows(CollectionView view, AlphaForm form) : IItemContainerFactory<Control>
        {
            public Control CreateContainer() => form.Caption("", 11);
            public void PrepareContainer(Control row, int index) => row.AccessibleName = row.Text = view.ItemsSource![index]?.ToString() ?? "";
            public void ClearContainer(Control row, int previousIndex) => row.AccessibleName = row.Text = "";
            public void DiscardContainer(Control row) => row.Dispose();
        }
    }
}
