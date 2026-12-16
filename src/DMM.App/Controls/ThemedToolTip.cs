// Theme-matched tooltip with a capped width and long-word wrapping
namespace DMM.App;

internal sealed class ThemedToolTip : ToolTip
{
    private const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;
    private const TextFormatFlags MeasureSingle = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    private string cachedRaw = "";
    private string cachedWrapped = "";
    private int cachedMaxWidth;

    public int MaxWidth { get; set; } = 360;

    public ThemedToolTip()
    {
        OwnerDraw = true;
        AutoPopDelay = 12000;
        InitialDelay = 450;
        ReshowDelay = 150;
        Popup += OnPopup;
        Draw += OnDraw;
    }

    private void OnPopup(object? sender, PopupEventArgs e)
    {
        Control? control = e.AssociatedControl;
        if (control == null)
            return;
        string text = GetToolTip(control) ?? "";
        if (text.Length == 0)
            return;

        int padX = Theme.Scale(control, 10);
        int padY = Theme.Scale(control, 6);
        int maxTextWidth = Math.Max(Theme.Scale(control, 120), Theme.Scale(control, MaxWidth) - padX * 2);
        string wrapped = Wrap(text, Theme.Small, maxTextWidth);
        Size size = TextRenderer.MeasureText(wrapped, Theme.Small, new Size(maxTextWidth, 0), Flags);
        e.ToolTipSize = new Size(Math.Min(size.Width, maxTextWidth) + padX * 2, size.Height + padY * 2);
    }

    private void OnDraw(object? sender, DrawToolTipEventArgs e)
    {
        Control? control = e.AssociatedControl;
        int padX = control != null ? Theme.Scale(control, 10) : 10;
        int padY = control != null ? Theme.Scale(control, 6) : 6;
        int maxTextWidth = Math.Max(60, e.Bounds.Width - padX * 2);

        using (var back = new SolidBrush(Theme.Surface))
            e.Graphics.FillRectangle(back, e.Bounds);
        using (var border = new Pen(Theme.Border))
            e.Graphics.DrawRectangle(border, e.Bounds.X, e.Bounds.Y, e.Bounds.Width - 1, e.Bounds.Height - 1);

        string wrapped = Wrap(e.ToolTipText ?? "", Theme.Small, maxTextWidth);
        var textBounds = new Rectangle(e.Bounds.X + padX, e.Bounds.Y + padY, maxTextWidth, Math.Max(0, e.Bounds.Height - padY * 2));
        TextRenderer.DrawText(e.Graphics, wrapped, Theme.Small, textBounds, Theme.Text, Flags);
    }

    private string Wrap(string text, Font font, int maxWidth)
    {
        if (text == cachedRaw && maxWidth == cachedMaxWidth)
            return cachedWrapped;

        string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        bool changed = false;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (line.Length == 0 || TextRenderer.MeasureText(line, font, Size.Empty, MeasureSingle).Width <= maxWidth)
                continue;

            string[] words = line.Split(' ');
            bool lineChanged = false;
            for (int w = 0; w < words.Length; w++)
            {
                if (words[w].Length <= 1 || TextRenderer.MeasureText(words[w], font, Size.Empty, MeasureSingle).Width <= maxWidth)
                    continue;
                words[w] = BreakWord(words[w], font, maxWidth);
                lineChanged = true;
            }
            if (lineChanged)
            {
                lines[i] = string.Join(' ', words);
                changed = true;
            }
        }

        cachedRaw = text;
        cachedMaxWidth = maxWidth;
        cachedWrapped = changed ? string.Join('\n', lines) : text;
        return cachedWrapped;
    }

    private static string BreakWord(string word, Font font, int maxWidth)
    {
        var parts = new List<string>();
        int start = 0;
        while (start < word.Length)
        {
            int lo = 1, hi = word.Length - start;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                if (TextRenderer.MeasureText(word.AsSpan(start, mid), font, Size.Empty, MeasureSingle).Width <= maxWidth)
                    lo = mid;
                else
                    hi = mid - 1;
            }
            parts.Add(word.Substring(start, lo));
            start += lo;
        }
        return string.Join('\n', parts);
    }
}
