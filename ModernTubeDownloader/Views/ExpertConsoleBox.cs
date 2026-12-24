using System.Text;
using ModernFormsNext;
using ModernFormsNext.Renderers;
using ModernTubeDownloader.Theming;
using Topten.RichTextKit;

namespace ModernTubeDownloader.Views;

internal sealed class ExpertConsoleBox : AppThemeTextBox
{
    static ExpertConsoleBox() => RenderManager.SetRenderer<ExpertConsoleBox>(new ConsoleRenderer());

    private TextDirection direction = TextDirection.Auto;
    private TextBlock? corrected;
    internal TextDirection Direction
    {
        get => direction;
        set
        {
            if (value == direction) return;
            direction = value;
            ConsoleRenderer.Block(this);
            Invalidate();
        }
    }

    // Keep the original result for export. Expose invisible terminal and BiDi controls in the view.
    internal static string VisibleText(string text)
    {
        StringBuilder? escaped = null;
        for (var index = 0; index < text.Length; index++)
        {
            var ch = text[index];
            if (ch is '\t' or '\r' or '\n' ||
                !char.IsControl(ch) && ch is not ('\u061c' or '\u200e' or '\u200f' or
                    >= '\u202a' and <= '\u202e' or >= '\u2066' and <= '\u2069'))
            {
                escaped?.Append(ch);
                continue;
            }
            escaped ??= new StringBuilder(text.Length).Append(text, 0, index);
            escaped.Append($"\\u{(int)ch:X4}");
        }
        return escaped?.ToString() ?? text;
    }

    // TextBoxDocument shares this block with hit testing, caret placement and scrolling.
    // Reapply direction after a font, text, DPI or size change rebuilds the block.
    internal sealed class ConsoleRenderer : TextBoxRenderer
    {
        public override Type Type => typeof(ExpertConsoleBox);

        internal static TextBlock Block(ExpertConsoleBox box)
        {
            var renderer = RenderManager.GetRenderer<ConsoleRenderer>(box)!;
            var block = renderer.GetTextBlock(box);
            if (box.corrected != block || block.BaseDirection != box.Direction)
            {
                block.BaseDirection = box.Direction;
                ExpertConsoleLayout.Correct(block, box.Text);
                box.corrected = block;
            }
            return block;
        }

        protected override void Render(TextBox control, PaintEventArgs e)
        {
            Block((ExpertConsoleBox)control);
            base.Render(control, e);
        }
    }
}
