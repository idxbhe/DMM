// Activity page: modern card-based timeline feed with category badges, source chips and smooth scrolling
using System.Drawing.Drawing2D;
using System.Globalization;
using DMM.Core.Logging;

namespace DMM.App;

internal sealed record LogEntry(DateTime Time, LogLevel Level, string Tag, string Text, string Source = "GUI")
{
    private const string DateFormat = "dd/MM/yyyy HH:mm:ss.fff";

    /// <summary>Splits "[Apply] Done in 1.6 s" into its tag and text; lines without a tag get none.</summary>
    public static LogEntry From(LogLevel level, string message, string source = "GUI", DateTime? time = null)
    {
        int end = message.StartsWith('[') ? message.IndexOf("] ", StringComparison.Ordinal) : -1;
        return end > 1
            ? new(time ?? DateTime.Now, level, message[1..end], message[(end + 2)..], source)
            : new(time ?? DateTime.Now, level, "", message, source);
    }

    /// <summary>Parses a line written by Log.Write ("dd/MM/yyyy HH:mm:ss.fff INFO  [Tag] message"); skips DEBUG lines.</summary>
    public static LogEntry? TryParseFileLine(string line, string source)
    {
        if (line.Length < 31 || line[23] != ' ' || line[29] != ' ')
            return null;
        if (!DateTime.TryParseExact(line[..23], DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime time))
            return null;
        string levelText = line.Substring(24, 5).Trim();
        LogLevel? level = levelText switch
        {
            "INFO" => LogLevel.Info,
            "WARN" => LogLevel.Warning,
            "ERROR" => LogLevel.Error,
            _ => null,
        };
        if (level == null)
            return null;
        return From(level.Value, line[30..], source, time);
    }

    /// <summary>The line that ends a successful apply, setup, take over, or restore ("[Apply] Done in 587 ms ..."), shown in green.</summary>
    public bool Succeeded => Level == LogLevel.Info && Tag.Length > 0 && (Text.StartsWith("Done", StringComparison.Ordinal) || Text.StartsWith("Finished", StringComparison.Ordinal));

    /// <summary>User-facing changes vs low-level apply telemetry (e.g. "Archives indexed at ...").</summary>
    public bool IsChange => Level != LogLevel.Info || Succeeded || Tag is "Order" or "Library" or "Preset" or "Mods folder" or "Build" or "Setup" or "TakeOver" or "Restore" or "Launch";

    public bool IsCli => string.Equals(Source, "CLI", StringComparison.OrdinalIgnoreCase);

    public Tone Tone => Level switch
    {
        LogLevel.Error => Tone.Bad,
        LogLevel.Warning => Tone.Warning,
        _ when Succeeded => Tone.Good,
        _ when Tag is "Order" or "Preset" or "Build" or "Launch" => Tone.Accent,
        _ => Tone.Neutral,
    };

    public string Glyph => Level switch
    {
        LogLevel.Error => Theme.IconError,
        LogLevel.Warning => Theme.IconConflict,
        _ when Succeeded => Theme.IconCheck,
        _ => Tag switch
        {
            "Order" => Theme.IconList,
            "Library" or "Mods folder" => Theme.IconFolder,
            "Preset" => Theme.IconPresets,
            "Build" => Theme.IconBuild,
            "Launch" => Theme.IconPlay,
            "Apply" or "Setup" or "TakeOver" or "Restore" => Theme.IconUpdate,
            _ => Theme.IconInfo,
        },
    };

    public string Title
    {
        get
        {
            if (Level == LogLevel.Error)
                return Tag.Length > 0 ? $"{Tag} error" : "Error";
            if (Level == LogLevel.Warning)
                return Tag.Length > 0 ? $"{Tag} warning" : "Warning";
            return Tag switch
            {
                "Apply" when Succeeded => "Applied mods to game",
                "Apply" when Text.StartsWith("Applying:", StringComparison.Ordinal) => "Applying mods",
                "Apply" => "Apply step",
                "Setup" when Succeeded => "Game files prepared",
                "Setup" => "Game setup",
                "TakeOver" when Succeeded => "Took over SnakeBite install",
                "TakeOver" => "SnakeBite takeover",
                "Restore" => "Retail restore",
                "Library" when Text.StartsWith("Added ", StringComparison.Ordinal) => "Added mod",
                "Library" when Text.StartsWith("Updated ", StringComparison.Ordinal) => "Updated mod",
                "Library" when Text.StartsWith("Removed ", StringComparison.Ordinal) => "Removed mod",
                "Library" => "Mod library",
                "Order" => "Load order updated",
                "Preset" => "Preset updated",
                "Build" => "Built .mgsv package",
                "Mods folder" => "Mods folder",
                "Launch" => "MGSV game",
                "" => "Activity",
                _ => Tag,
            };
        }
    }

    public string Category => Tag.Length > 0 ? Tag : Level switch
    {
        LogLevel.Error => "Error",
        LogLevel.Warning => "Warning",
        _ => "Info",
    };

    public override string ToString() =>
        $"{Time:HH:mm:ss}  [{Source}]  {(Level == LogLevel.Info ? "" : Level.ToString().ToUpperInvariant() + "  ")}{(Tag.Length > 0 ? $"[{Tag}] " : "")}{Text}";
}

internal sealed class LogView : Control
{
    private readonly List<LogEntry> items = [];
    private readonly List<int> heights = [];
    private readonly List<int> offsets = [];
    private readonly HashSet<int> selectedIndices = [];
    private readonly ThinScrollBar scrollBar = new();
    private readonly System.Windows.Forms.Timer scrollTimer = new() { Interval = 15 };

    private int totalHeight;
    private int measuredWidth;
    private double scrollY;
    private double targetScrollY;
    private int hover = -1;
    private int activeIndex = -1;
    private int anchorIndex = -1;

    private const TextFormatFlags WrapFlags = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl;
    private const TextFormatFlags SingleFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

    public LogView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = Theme.Content;
        ForeColor = Theme.Text;
        Font = Theme.Body;
        scrollTimer.Tick += OnScrollTick;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            scrollTimer.Dispose();
        base.Dispose(disposing);
    }

    public int ItemCount => items.Count;

    public string FormatAllText() => string.Join(Environment.NewLine, items);

    public string FormatSelectedOrAllText() => selectedIndices.Count > 0
        ? string.Join(Environment.NewLine, selectedIndices.Order().Where(i => i >= 0 && i < items.Count).Select(i => items[i]))
        : FormatAllText();

    public void SetEntries(IReadOnlyList<LogEntry> entries, bool resetScroll = false)
    {
        bool atTop = resetScroll || scrollY <= 2;
        items.Clear();
        items.AddRange(entries);
        selectedIndices.Clear();
        activeIndex = anchorIndex = hover = -1;
        RemeasureAll();
        if (atTop)
            SetScrollImmediate(0);
        else
            SetScrollImmediate(Math.Clamp(scrollY, 0, MaxScroll));
        Invalidate();
    }

    private int Gap => Theme.Scale(this, Theme.Compact ? 6 : 8);
    private int ContentWidth => Math.Max(120, ClientSize.Width - (scrollBar.IsVisible(totalHeight, ClientSize.Height) ? scrollBar.TrackWidth(this) : 0));
    private int MaxScroll => Math.Max(0, totalHeight - ClientSize.Height);

    private void RemeasureAll()
    {
        heights.Clear();
        offsets.Clear();
        totalHeight = 0;
        if (items.Count == 0)
            return;

        int padX = Theme.Scale(this, Theme.Compact ? 12 : 14);
        int padY = Theme.Scale(this, Theme.Compact ? 8 : 11);
        int iconBox = Theme.Scale(this, Theme.Compact ? 26 : 32);
        int gapX = Theme.Scale(this, Theme.Compact ? 10 : 12);
        int accentW = Theme.Scale(this, 3);
        int cardPadRight = Theme.Scale(this, 6);
        int width = Math.Max(160, ClientSize.Width - scrollBar.TrackWidth(this) - cardPadRight);
        int textWidth = Math.Max(100, width - accentW - padX * 2 - iconBox - gapX);
        int headerH = Math.Max(Theme.Strong.Height, Theme.Small.Height + Theme.Scale(this, 6));
        int titleGap = Theme.Scale(this, Theme.Compact ? 3 : 4);

        measuredWidth = ClientSize.Width;
        int y = Theme.Scale(this, 2);
        foreach (LogEntry entry in items)
        {
            offsets.Add(y);
            int bodyH = TextRenderer.MeasureText(entry.Text, Theme.Body, new Size(textWidth, 0), WrapFlags).Height;
            int contentH = Math.Max(iconBox, headerH + titleGap + bodyH);
            int cardH = contentH + padY * 2;
            heights.Add(cardH);
            y += cardH + Gap;
        }
        totalHeight = Math.Max(0, y - Gap + Theme.Scale(this, 6));
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (ClientSize.Width != measuredWidth && items.Count > 0)
            RemeasureAll();
        scrollY = Math.Clamp(scrollY, 0, MaxScroll);
        targetScrollY = Math.Clamp(targetScrollY, 0, MaxScroll);
        Invalidate();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        RemeasureAll();
        SetScrollImmediate(targetScrollY);
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End || base.IsInputKey(keyData);

    private void SetScrollImmediate(double value)
    {
        double clamped = Math.Clamp(value, 0, MaxScroll);
        scrollTimer.Stop();
        scrollY = targetScrollY = clamped;
        Invalidate();
    }

    private void ScrollBySmooth(double deltaPixels)
    {
        int max = MaxScroll;
        if (max <= 0)
            return;
        targetScrollY = Math.Clamp(targetScrollY + deltaPixels, 0, max);
        if (!scrollTimer.Enabled)
            scrollTimer.Start();
    }

    private void OnScrollTick(object? sender, EventArgs e)
    {
        double diff = targetScrollY - scrollY;
        if (Math.Abs(diff) < 0.6)
        {
            scrollY = targetScrollY;
            scrollTimer.Stop();
        }
        else
        {
            scrollY += diff * 0.3;
        }
        Invalidate();
    }

    private int HitIndex(Point p)
    {
        if (p.X < 0 || p.X >= ContentWidth || p.Y < 0 || p.Y >= ClientSize.Height || items.Count == 0)
            return -1;
        int y = p.Y + (int)Math.Round(scrollY);
        for (int i = 0; i < items.Count; i++)
        {
            if (y >= offsets[i] && y < offsets[i] + heights[i])
                return i;
            if (offsets[i] > y)
                break;
        }
        return -1;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var back = new SolidBrush(BackColor))
            g.FillRectangle(back, ClientRectangle);

        if (items.Count > 0 && ClientSize.Width != measuredWidth)
            RemeasureAll();

        int scroll = (int)Math.Round(scrollY);
        int cardWidth = ContentWidth - Theme.Scale(this, 6);
        for (int i = 0; i < items.Count; i++)
        {
            int top = offsets[i] - scroll;
            int h = heights[i];
            if (top + h < 0)
                continue;
            if (top > ClientSize.Height)
                break;
            DrawCard(g, new Rectangle(0, top, cardWidth, h), items[i], selectedIndices.Contains(i), i == hover);
        }

        scrollBar.Paint(g, this, totalHeight, ClientSize.Height, scrollY);
    }

    private void DrawCard(Graphics g, Rectangle card, LogEntry entry, bool selected, bool hovered)
    {
        if (card.Width <= 0 || card.Height <= 0)
            return;

        float radius = Theme.Scale(this, Theme.Compact ? 6 : 8);
        Color accent = entry.Tone == Tone.Neutral ? Theme.Border : Theme.Fore(entry.Tone);
        Color fill = selected ? Theme.Selected : hovered ? Theme.Hover : Theme.Surface;
        Color border = selected ? Theme.Accent : entry.Tone is Tone.Warning or Tone.Bad ? Theme.Mix(accent, Theme.Border, 0.55f) : Theme.Border;

        Theme.FillRounded(g, fill, card, radius);
        Theme.DrawRounded(g, border, RectangleF.Inflate(card, -0.5f, -0.5f), radius);

        // Left tone accent strip
        int stripW = Theme.Scale(this, 3);
        int stripInset = Theme.Scale(this, 8);
        if (entry.Tone != Tone.Neutral)
        {
            var strip = new RectangleF(card.X + Theme.Scale(this, 1), card.Y + stripInset, stripW, Math.Max(4, card.Height - stripInset * 2));
            Theme.FillRounded(g, accent, strip, stripW / 2f);
        }

        int padX = Theme.Scale(this, Theme.Compact ? 12 : 14);
        int padY = Theme.Scale(this, Theme.Compact ? 8 : 11);
        int iconBox = Theme.Scale(this, Theme.Compact ? 26 : 32);
        int gapX = Theme.Scale(this, Theme.Compact ? 10 : 12);

        // Icon badge circle
        var circle = new RectangleF(card.X + stripW + padX, card.Y + padY, iconBox, iconBox);
        using (var brush = new SolidBrush(Theme.Tint(entry.Tone)))
            g.FillEllipse(brush, circle);
        TextRenderer.DrawText(g, entry.Glyph, Theme.Compact ? Theme.IconsSmall : Theme.Icons, Rectangle.Round(circle), Theme.Fore(entry.Tone),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        int textLeft = (int)circle.Right + gapX;
        int right = card.Right - padX;
        int headerH = Math.Max(Theme.Strong.Height, Theme.Small.Height + Theme.Scale(this, 6));
        int headerCenterY = card.Y + padY + headerH / 2;

        // Right side of header: timestamp, category pill, optional CLI source chip
        string timeText = entry.Time.Date == DateTime.Today ? entry.Time.ToString("HH:mm:ss") : entry.Time.ToString("dd/MM HH:mm");
        int timeW = TextRenderer.MeasureText(g, timeText, Theme.Small, Size.Empty, TextFormatFlags.NoPadding).Width;
        TextRenderer.DrawText(g, timeText, Theme.Small, new Rectangle(right - timeW, card.Y + padY, timeW, headerH), Theme.Faint,
            TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPadding);
        right -= timeW + Theme.Scale(this, 8);

        right -= Theme.DrawPill(g, this, entry.Category, entry.Tone, right, headerCenterY) + Theme.Scale(this, 6);
        if (entry.IsCli)
            right -= Theme.DrawPill(g, this, "CLI", Tone.Accent, right, headerCenterY) + Theme.Scale(this, 6);

        // Title
        Color titleColor = entry.Level switch
        {
            LogLevel.Error => Theme.Bad,
            LogLevel.Warning => Theme.Warning,
            _ => Theme.Text,
        };
        int titleW = Math.Max(40, right - textLeft);
        TextRenderer.DrawText(g, entry.Title, Theme.Strong, new Rectangle(textLeft, card.Y + padY, titleW, headerH), titleColor,
            SingleFlags | TextFormatFlags.VerticalCenter);

        // Wrapped message body
        int bodyTop = card.Y + padY + headerH + Theme.Scale(this, Theme.Compact ? 3 : 4);
        int bodyW = Math.Max(80, card.Right - padX - textLeft);
        Color bodyColor = entry.Level == LogLevel.Info ? Theme.Muted : Theme.Text;
        TextRenderer.DrawText(g, entry.Text, Theme.Body, new Rectangle(textLeft, bodyTop, bodyW, Math.Max(16, card.Bottom - padY - bodyTop + 2)), bodyColor, WrapFlags);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int lines = SystemInformation.MouseWheelScrollLines;
        double step = lines > 0 ? Theme.Scale(this, 36) * Math.Min(lines, 3) : ClientSize.Height * 0.75;
        ScrollBySmooth(-e.Delta / 120.0 * step);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (scrollBar.OnMouseMove(this, e.Location, totalHeight, ClientSize.Height, SetScrollImmediate))
            return;
        int idx = HitIndex(e.Location);
        if (idx != hover)
        {
            hover = idx;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        scrollBar.OnMouseLeave(this);
        if (hover != -1)
        {
            hover = -1;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (e.Button != MouseButtons.Left)
            return;
        if (scrollBar.OnMouseDown(this, e.Location, totalHeight, ClientSize.Height, scrollY, SetScrollImmediate))
            return;
        int idx = HitIndex(e.Location);
        if (idx < 0)
        {
            selectedIndices.Clear();
            activeIndex = anchorIndex = -1;
            Invalidate();
            return;
        }
        bool ctrl = (ModifierKeys & Keys.Control) != 0;
        bool shift = (ModifierKeys & Keys.Shift) != 0;
        if (shift && anchorIndex >= 0 && anchorIndex < items.Count)
        {
            if (!ctrl)
                selectedIndices.Clear();
            for (int i = Math.Min(anchorIndex, idx); i <= Math.Max(anchorIndex, idx); i++)
                selectedIndices.Add(i);
            activeIndex = idx;
        }
        else if (ctrl)
        {
            if (!selectedIndices.Remove(idx))
                selectedIndices.Add(idx);
            activeIndex = idx;
            anchorIndex = idx;
        }
        else
        {
            selectedIndices.Clear();
            selectedIndices.Add(idx);
            activeIndex = anchorIndex = idx;
        }
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        scrollBar.OnMouseUp(this);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Control && e.KeyCode == Keys.A)
        {
            selectedIndices.Clear();
            for (int i = 0; i < items.Count; i++)
                selectedIndices.Add(i);
            Invalidate();
            e.Handled = e.SuppressKeyPress = true;
        }
        else if (e.Control && e.KeyCode == Keys.C && selectedIndices.Count > 0)
        {
            try { Clipboard.SetText(FormatSelectedOrAllText()); }
            catch (System.Runtime.InteropServices.ExternalException) { }
            e.Handled = e.SuppressKeyPress = true;
        }
        else if (e.KeyCode == Keys.PageDown)
        {
            ScrollBySmooth(ClientSize.Height * 0.85);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.PageUp)
        {
            ScrollBySmooth(-ClientSize.Height * 0.85);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.Home)
        {
            SetScrollImmediate(0);
            e.Handled = true;
        }
        else if (e.KeyCode == Keys.End)
        {
            SetScrollImmediate(MaxScroll);
            e.Handled = true;
        }
    }
}
