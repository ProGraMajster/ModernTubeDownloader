using System.Runtime.InteropServices;
using Topten.RichTextKit;

namespace ModernTubeDownloader.Views;

// ModernFormsNext #864. RichTextKit 0.4.167 shapes each run correctly but can
// flatten nested numeric levels during horizontal placement. Resolve levels on
// the original paragraph and move complete runs together with their hit boxes.
internal static class ExpertConsoleLayout
{
    internal static void Correct(TextBlock block, string text)
    {
        if (text.Length == 0 || !block.FontRuns.Any(r => r.Direction == TextDirection.RTL)) return;
        try
        {
            var bidi = ubidi_open();
            if (bidi == 0) return;
            var pinned = default(GCHandle);
            try
            {
                pinned = GCHandle.Alloc(text, GCHandleType.Pinned);
                var error = 0;
                byte paragraph = block.BaseDirection switch { TextDirection.LTR => 0, TextDirection.RTL => 1, _ => 0xfe };
                ubidi_setPara(bidi, pinned.AddrOfPinnedObject(), text.Length, paragraph, 0, ref error);
                if (error > 0) return;
                var levels = ubidi_getLevels(bidi, ref error);
                if (levels == 0 || error > 0) return;

                // ICU uses UTF-16 offsets. RichTextKit counts Unicode scalars.
                // Keep the original layout if the display text has been transformed.
                var offset = 0;
                foreach (var line in block.Lines)
                {
                    var runs = line.Runs;
                    var nested = runs.Count > 1 && runs.Any(r => r.Direction == TextDirection.RTL);
                    var resolved = nested ? new byte[runs.Count] : [];
                    for (int i = 0; i < runs.Count; i++)
                    {
                        var run = runs[i];
                        if (offset >= text.Length || run.Length == 0) return;
                        var level = Marshal.ReadByte(levels, offset);
                        if (nested) resolved[i] = level;
                        var points = run.CodePoints;
                        for (var j = 0; j < run.Length; j++)
                        {
                            if (offset >= text.Length || !System.Text.Rune.TryGetRuneAt(text, offset, out var rune)
                                || rune.Value != points[j]) return;
                            if (nested && Marshal.ReadByte(levels, offset) != level) nested = false;
                            offset += rune.Utf16SequenceLength;
                        }
                        if (((level & 1) != 0) != (run.Direction == TextDirection.RTL)) nested = false;
                    }
                    if (!nested || !resolved.Any(l => l >= 2)) continue;

                    var x = runs.Min(r => r.XCoord);
                    foreach (var index in VisualOrder(resolved))
                    {
                        var run = runs[index];
                        run.MoveGlyphs(x - run.XCoord, 0);
                        run.XCoord = x;
                        x += run.Width;
                    }
                }
            }
            finally
            {
                ubidi_close(bidi);
                if (pinned.IsAllocated) pinned.Free();
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Older Windows without system ICU retains the native RichTextKit layout.
        }
    }

    // UAX #9 L2. Higher-level reversals stay inside the next lower span.
    internal static int[] VisualOrder(byte[] levels)
    {
        var order = Enumerable.Range(0, levels.Length).ToArray();
        if (order.Length < 2) return order;
        var lowestOdd = levels.Where(l => (l & 1) != 0).DefaultIfEmpty(byte.MaxValue).Min();
        for (int level = levels.Max(); level >= lowestOdd; level--)
        {
            var i = 0;
            while (i < levels.Length)
            {
                if (levels[i] < level) { i++; continue; }
                var start = i++;
                while (i < levels.Length && levels[i] >= level) i++;
                Array.Reverse(order, start, i - start);
            }
        }
        return order;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("icu.dll", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint ubidi_open();
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("icu.dll", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    private static extern void ubidi_close(nint bidi);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("icu.dll", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    private static extern void ubidi_setPara(nint bidi, nint text, int length, byte level, nint embeddings, ref int error);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("icu.dll", ExactSpelling = true, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint ubidi_getLevels(nint bidi, ref int error);
}
