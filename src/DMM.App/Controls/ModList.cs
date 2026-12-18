// Mod rows drawn as cards with switch, status, actions, thin scrollbar and smooth scrolling
using System.Drawing.Drawing2D;

namespace DMM.App;

internal sealed class ModRow
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public string Subtitle { get; init; } = "";
    public bool? Enabled { get; init; }
    /// <summary>Number shown before the title; 0 for no column, -1 for an empty column.</summary>
    public int Position { get; init; }
    public string? Badge { get; init; }
    public Tone BadgeTone { get; init; }
    public string? Action { get; init; }
    public bool AccentAction { get; init; }
    public Tone? CardTone { get; init; }
    public bool Dimmed { get; init; }
    public object? Tag { get; init; }
    public string? Tip { get; init; }

    public override string ToString() => Title;
}

internal sealed class ModList : Control
{
    private const string DragFormat = "DMM.ModRowKey";

    private readonly List<ModRow> items = [];
    private readonly HashSet<int> selectedIndices = [];
    private readonly ThemedToolTip tip = new();
    private readonly ThinScrollBar scrollBar = new();
    private readonly System.Windows.Forms.Timer scrollTimer = new() { Interval = 15 };

    private int activeIndex = -1;
    private int anchorIndex = -1;
    private double scrollY;
    private double targetScrollY;
    private string lastTip = "";
    private int hover = -1;
    private int dropInsert = -1;
    private Point dragFrom;
    private int collapseTo = -1; // a plain click on one of several selected rows: select only it on release, unless it became a drag
    private int dragIndex = -1;
    private int itemHeight;

    public bool AllowReorder
    {
        get => allowReorder;
        set
        {
            allowReorder = value;
            Invalidate();
        }
    }

    private bool allowReorder;

    /// <summary>Switches and reordering are shown but do nothing (work running, game not set up).</summary>
    public bool Locked
    {
        get => locked;
        set
        {
            if (locked == value)
                return;
            locked = value;
            Invalidate();
        }
    }

    private bool locked;
    private IReadOnlySet<string> linked = new HashSet<string>();
    public bool Refreshing { get; private set; }

    /// <summary>Rows outlined as related to the selected one (mods it shares files with).</summary>
    public IReadOnlySet<string> Linked
    {
        get => linked;
        set
        {
            if (linked.SetEquals(value))
                return;
            linked = value;
            Invalidate();
        }
    }

    /// <summary>Ctrl+click and Shift+click select several rows.</summary>
    public bool MultiSelect { get; init; }

    public event EventHandler? SelectedIndexChanged;
    public event Action<ModRow>? ToggleClicked;
    public event Action<ModRow>? ActionClicked;
    public event Action<ModRow>? RowActivated;
    public event Action<List<string>>? Reordered;
    public event Action<string[]>? FilesDropped;

    public ModList()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        AllowDrop = true;
        TabStop = true;
        BackColor = Theme.Surface;
        ForeColor = Theme.Text;
        Font = Theme.Body;
        itemHeight = RowHeight();
        scrollTimer.Tick += OnScrollTick;
    }

    private int RowHeight() => Math.Min(255, Theme.Scale(this, Theme.Compact ? 34 : 60));
    private int ContentHeight => items.Count * itemHeight;
    private int MaxScroll => Math.Max(0, ContentHeight - ClientSize.Height);
    private int ContentWidth => Math.Max(0, ClientSize.Width - (scrollBar.IsVisible(ContentHeight, ClientSize.Height) ? scrollBar.TrackWidth(this) : 0));

    public ModRow? SelectedRow => activeIndex >= 0 && activeIndex < items.Count && selectedIndices.Contains(activeIndex)
        ? items[activeIndex]
        : selectedIndices.Count > 0 ? items[selectedIndices.Min()] : null;

    public List<ModRow> SelectedRows => selectedIndices.Order().Where(i => i >= 0 && i < items.Count).Select(i => items[i]).ToList();
    public IEnumerable<ModRow> Rows => items;

    public void SetRows(IReadOnlyList<ModRow> rows, string? selectKey, IReadOnlySet<string>? alsoSelect = null)
    {
        // nothing changed (a rescan, a refresh after another page's change): leave the list alone, so it does not repaint
        if (Unchanged(rows, selectKey, alsoSelect))
            return;
        Refreshing = true;
        try
        {
            double keepScroll = targetScrollY;
            items.Clear();
            items.AddRange(rows);
            selectedIndices.Clear();
            activeIndex = selectKey == null ? -1 : items.FindIndex(r => r.Key == selectKey);
            if (activeIndex >= 0)
                selectedIndices.Add(activeIndex);
            if (MultiSelect && alsoSelect != null)
            {
                for (int i = 0; i < items.Count; i++)
                    if (alsoSelect.Contains(items[i].Key))
                        selectedIndices.Add(i);
            }
            if (activeIndex < 0 && selectedIndices.Count > 0)
                activeIndex = selectedIndices.Min();
            anchorIndex = activeIndex;
            if (hover >= items.Count)
                hover = -1;
            scrollY = targetScrollY = Math.Clamp(keepScroll, 0, MaxScroll);
            scrollTimer.Stop();
            Invalidate();
        }
        finally
        {
            Refreshing = false;
        }
    }

    private bool Unchanged(IReadOnlyList<ModRow> rows, string? selectKey, IReadOnlySet<string>? alsoSelect)
    {
        if (rows.Count != items.Count || SelectedRow?.Key != (selectKey != null && rows.Any(r => r.Key == selectKey) ? selectKey : null))
            return false;
        for (int i = 0; i < rows.Count; i++)
            if (!Same(items[i], rows[i]))
                return false;
        if (!MultiSelect)
            return true;
        var wanted = rows.Where(r => r.Key == selectKey || alsoSelect?.Contains(r.Key) == true).Select(r => r.Key).ToHashSet();
        return wanted.SetEquals(SelectedRows.Select(r => r.Key));
    }

    private static bool Same(ModRow a, ModRow b) =>
        a.Key == b.Key && a.Title == b.Title && a.Subtitle == b.Subtitle && a.Enabled == b.Enabled && a.Position == b.Position && a.Badge == b.Badge
        && a.BadgeTone == b.BadgeTone && a.Action == b.Action && a.AccentAction == b.AccentAction && a.CardTone == b.CardTone && a.Dimmed == b.Dimmed && a.Tip == b.Tip && Equals(a.Tag, b.Tag);

    public void SelectKey(string key)
    {
        int index = items.FindIndex(r => r.Key == key);
        if (index >= 0)
        {
            SelectOnly(index, ensureVisible: true);
        }
    }

    private void SelectOnly(int index, bool ensureVisible)
    {
        bool changed = selectedIndices.Count != 1 || !selectedIndices.Contains(index) || activeIndex != index;
        selectedIndices.Clear();
        if (index >= 0 && index < items.Count)
            selectedIndices.Add(index);
        activeIndex = anchorIndex = index;
        if (ensureVisible)
            EnsureVisible(index);
        Invalidate();
        if (changed)
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
    }

    private void EnsureVisible(int index)
    {
        if (index < 0 || index >= items.Count || ClientSize.Height <= 0)
            return;
        int top = index * itemHeight;
        int bottom = top + itemHeight;
        if (top < targetScrollY)
            SetScrollImmediate(top);
        else if (bottom > targetScrollY + ClientSize.Height)
            SetScrollImmediate(bottom - ClientSize.Height);
    }

    private void SetScrollImmediate(double value)
    {
        double clamped = Math.Clamp(value, 0, MaxScroll);
        scrollTimer.Stop();
        if (Math.Abs(scrollY - clamped) < 0.01 && Math.Abs(targetScrollY - clamped) < 0.01)
            return;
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
        if (!scrollBar.IsDragging)
        {
            Point cursor = PointToClient(Cursor.Position);
            if (ClientRectangle.Contains(cursor))
                UpdateHover(Hit(cursor).Index, invalidate: false);
        }
        Invalidate();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        itemHeight = RowHeight();
        SetScrollImmediate(targetScrollY);
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        scrollY = Math.Clamp(scrollY, 0, MaxScroll);
        targetScrollY = Math.Clamp(targetScrollY, 0, MaxScroll);
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End || base.IsInputKey(keyData);

    // row geometry
    private int Inset => Theme.Scale(this, Theme.Compact ? 4 : 6);
    private Rectangle RowBounds(int index) => new(0, index * itemHeight - (int)Math.Round(scrollY), ContentWidth, itemHeight);
    private Rectangle Card(Rectangle item) => Theme.Compact
        ? new(item.X + Inset, item.Y + Theme.Scale(this, 1), Math.Max(0, item.Width - Inset * 2), item.Height - Theme.Scale(this, 2))
        : new(item.X + Inset, item.Y + Theme.Scale(this, 2), Math.Max(0, item.Width - Inset * 2), item.Height - Theme.Scale(this, 4));
    private int GripWidth => AllowReorder ? Theme.Scale(this, Theme.Compact ? 16 : 20) : 0;

    private RectangleF SwitchBounds(Rectangle card)
    {
        int w = Theme.Scale(this, Theme.Compact ? 32 : 38);
        int h = Theme.Scale(this, Theme.Compact ? 16 : 20);
        return new(card.X + Theme.Scale(this, Theme.Compact ? 6 : 8) + GripWidth, card.Y + (card.Height - h) / 2f, w, h);
    }

    private Rectangle ActionBounds(Rectangle card, ModRow row, Graphics? g = null)
    {
        if (row.Action == null)
            return Rectangle.Empty;
        Font font = Theme.Compact ? Theme.Small : Theme.Body;
        int width = (g != null ? TextRenderer.MeasureText(g, row.Action, font, Size.Empty, TextFormatFlags.NoPadding) : TextRenderer.MeasureText(row.Action, font, Size.Empty, TextFormatFlags.NoPadding)).Width
                    + Theme.Scale(this, Theme.Compact ? 32 : 40);
        int height = Theme.Scale(this, Theme.Compact ? 22 : 28);
        return new Rectangle(card.Right - Theme.Scale(this, Theme.Compact ? 6 : 10) - width, card.Y + (card.Height - height) / 2, width, height);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var back = new SolidBrush(BackColor))
            g.FillRectangle(back, ClientRectangle);

        if (items.Count > 0 && itemHeight > 0)
        {
            int first = Math.Max(0, (int)(scrollY / itemHeight));
            int last = Math.Min(items.Count - 1, (int)((scrollY + ClientSize.Height) / itemHeight) + 1);
            for (int i = first; i <= last; i++)
                DrawRow(g, RowBounds(i), i, selectedIndices.Contains(i), items[i]);
        }

        scrollBar.Paint(g, this, ContentHeight, ClientSize.Height, scrollY);
    }

    private void DrawRow(Graphics g, Rectangle bounds, int index, bool selected, ModRow row)
    {
        Rectangle card = Card(bounds);
        if (card.Width <= 0 || card.Height <= 0)
            return;
        float radius = Theme.Scale(this, Theme.Compact ? 4 : 6);
        if (row.CardTone is Tone cardTone)
        {
            Color fill = selected ? Theme.Mix(Theme.Tint(cardTone), Theme.Selected, 0.35f)
                : index == hover ? Theme.Mix(Theme.Tint(cardTone), Theme.Hover, 0.35f)
                : Theme.Tint(cardTone);
            Theme.FillRounded(g, fill, card, radius);
            if (!linked.Contains(row.Key))
            {
                Color frame = Theme.Mix(Theme.Fore(cardTone), Theme.Border, selected ? 0.25f : 0.55f);
                Theme.DrawRounded(g, frame, RectangleF.Inflate(card, -0.5f, -0.5f), radius);
            }
        }
        else if (selected)
            Theme.FillRounded(g, Theme.Selected, card, radius);
        else if (index == hover)
            Theme.FillRounded(g, Theme.Hover, card, radius);
        if (linked.Contains(row.Key))
        {
            using var pen = new Pen(Theme.Accent, Math.Max(1.5f, Theme.Scale(this, 2)));
            using GraphicsPath path = Theme.Rounded(RectangleF.Inflate(card, -1, -1), radius);
            g.DrawPath(pen, path);
        }

        var line = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        int x = card.X + Theme.Scale(this, Theme.Compact ? 6 : 8);
        if (AllowReorder)
        {
            Color grip = index == hover || selected ? Theme.Muted : Theme.Border;
            TextRenderer.DrawText(g, Theme.IconGrip, Theme.IconsSmall, new Rectangle(x - Theme.Scale(this, Theme.Compact ? 3 : 4), card.Y, GripWidth, card.Height), grip,
                line | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        }
        if (row.Enabled is bool on)
        {
            RectangleF sw = SwitchBounds(card);
            ToggleSwitch.DrawSwitch(g, this, sw, on, !locked);
            x = (int)sw.Right + Theme.Scale(this, Theme.Compact ? 10 : 14);
        }
        else
        {
            x += GripWidth + Theme.Scale(this, Theme.Compact ? 4 : 6);
        }
        // -1 keeps the number column empty so titles line up with numbered rows
        if (row.Position != 0)
        {
            int numberWidth = Theme.Scale(this, Theme.Compact ? 22 : 26);
            if (row.Position > 0)
                TextRenderer.DrawText(g, row.Position.ToString(), Theme.Small, new Rectangle(x, card.Y, numberWidth, card.Height), Theme.Faint,
                    line | TextFormatFlags.VerticalCenter);
            x += numberWidth;
        }

        int right = card.Right - Theme.Scale(this, Theme.Compact ? 8 : 12);
        Rectangle action = ActionBounds(card, row, g);
        if (row.Action != null)
        {
            float actionRadius = Theme.Scale(this, Theme.Compact ? 4 : 5);
            Color actionFill = row.AccentAction ? (locked ? Theme.Hover : index == hover ? Theme.AccentHover : Theme.Accent) : Theme.Surface;
            Color glyphColor = row.AccentAction ? (locked ? Theme.Faint : Theme.AccentText) : Theme.Accent;
            Color textColor = row.AccentAction ? (locked ? Theme.Faint : Theme.AccentText) : Theme.Text;
            Theme.FillRounded(g, actionFill, action, actionRadius);
            if (!row.AccentAction)
                Theme.DrawRounded(g, Theme.Border, action, actionRadius);
            int gx = action.X + Theme.Scale(this, Theme.Compact ? 8 : 12);
            TextRenderer.DrawText(g, Theme.IconAdd, Theme.IconsSmall, new Rectangle(gx, action.Y, Theme.Scale(this, 12), action.Height), glyphColor,
                line | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, row.Action, Theme.Compact ? Theme.Small : Theme.Body, new Rectangle(gx + Theme.Scale(this, Theme.Compact ? 15 : 18), action.Y, action.Width, action.Height), textColor,
                line | TextFormatFlags.VerticalCenter);
            right = action.X - Theme.Scale(this, Theme.Compact ? 6 : 10);
        }
        if (row.Badge != null)
            right -= Theme.DrawPill(g, this, row.Badge, row.BadgeTone, right, card.Y + card.Height / 2) + Theme.Scale(this, Theme.Compact ? 6 : 10);

        // switched-off names stay readable; the grey switch already says they are off
        Color titleColor = row.Dimmed ? Theme.Mix(Theme.Text, Theme.Muted, 0.35f) : Theme.Text;
        if (Theme.Compact)
        {
            int avail = right - x;
            if (avail > 0)
            {
                if (row.Subtitle.Length > 0)
                {
                    int gap = Theme.Scale(this, 8);
                    int titleWidth = TextRenderer.MeasureText(g, row.Title, Theme.Strong, Size.Empty, TextFormatFlags.NoPadding).Width;
                    int subAvail = avail - titleWidth - gap;
                    if (subAvail >= Theme.Scale(this, 48))
                    {
                        TextRenderer.DrawText(g, row.Title, Theme.Strong, new Rectangle(x, card.Y, titleWidth, card.Height), titleColor, line | TextFormatFlags.VerticalCenter);
                        TextRenderer.DrawText(g, row.Subtitle, Theme.Small, new Rectangle(x + titleWidth + gap, card.Y, subAvail, card.Height), Theme.Muted, line | TextFormatFlags.VerticalCenter);
                    }
                    else
                    {
                        TextRenderer.DrawText(g, row.Title, Theme.Strong, new Rectangle(x, card.Y, avail, card.Height), titleColor, line | TextFormatFlags.VerticalCenter);
                    }
                }
                else
                {
                    TextRenderer.DrawText(g, row.Title, Theme.Strong, new Rectangle(x, card.Y, avail, card.Height), titleColor, line | TextFormatFlags.VerticalCenter);
                }
            }
        }
        else
        {
            int titleHeight = Theme.Strong.Height, subHeight = Theme.Small.Height;
            int top = card.Y + (card.Height - titleHeight - subHeight - Theme.Scale(this, 2)) / 2;
            TextRenderer.DrawText(g, row.Title, Theme.Strong, new Rectangle(x, top, right - x, titleHeight), titleColor, line);
            if (row.Subtitle.Length > 0)
                TextRenderer.DrawText(g, row.Subtitle, Theme.Small, new Rectangle(x, top + titleHeight + Theme.Scale(this, 2), right - x, subHeight), Theme.Muted, line);
        }

        if (dropInsert == index || (dropInsert == items.Count && index == items.Count - 1))
        {
            int y = dropInsert == index ? bounds.Top : bounds.Bottom - Theme.Scale(this, 3);
            Theme.FillRounded(g, Theme.Accent, new RectangleF(card.X, y, card.Width, Theme.Scale(this, 3)), Theme.Scale(this, 2));
        }
    }

    private static string RowTip(ModRow row)
    {
        if (!Theme.Compact)
            return row.Tip ?? "";
        string header = row.Subtitle.Length > 0 ? $"{row.Title}\n{row.Subtitle}" : row.Title;
        return string.IsNullOrEmpty(row.Tip) ? header : $"{header}\n\n{row.Tip}";
    }

    private (int Index, Rectangle Card) Hit(Point p)
    {
        if (p.X < 0 || p.X >= ContentWidth || p.Y < 0 || p.Y >= ClientSize.Height || itemHeight <= 0)
            return (-1, Rectangle.Empty);
        int index = (int)Math.Floor((p.Y + scrollY) / itemHeight);
        if (index < 0 || index >= items.Count)
            return (-1, Rectangle.Empty);
        return (index, Card(RowBounds(index)));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int lines = SystemInformation.MouseWheelScrollLines;
        double step = lines > 0 ? itemHeight * Math.Min(lines, 3) : ClientSize.Height * 0.85;
        ScrollBySmooth(-e.Delta / 120.0 * step);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        dragIndex = -1;
        collapseTo = -1;
        if (e.Button != MouseButtons.Left)
            return;
        if (scrollBar.OnMouseDown(this, e.Location, ContentHeight, ClientSize.Height, scrollY, SetScrollImmediate))
            return;

        (int index, Rectangle card) = Hit(e.Location);
        if (index < 0)
            return;
        ModRow row = items[index];
        bool onSwitch = row.Enabled != null && RectangleF.Inflate(SwitchBounds(card), 4, 6).Contains(e.Location);
        bool onAction = row.Action != null && ActionBounds(card, row).Contains(e.Location);

        if (onSwitch)
        {
            if (!(MultiSelect && ModifierKeys == Keys.None && selectedIndices.Count > 1 && selectedIndices.Contains(index)))
                SelectOnly(index, ensureVisible: false);
            if (!locked)
                ToggleClicked?.Invoke(row);
            return;
        }
        if (onAction)
        {
            SelectOnly(index, ensureVisible: false);
            if (!locked)
                ActionClicked?.Invoke(row);
            return;
        }

        bool ctrl = (ModifierKeys & Keys.Control) != 0;
        bool shift = (ModifierKeys & Keys.Shift) != 0;
        if (MultiSelect && !ctrl && !shift && selectedIndices.Count > 1 && selectedIndices.Contains(index))
        {
            // hold back collapsing multi-selection so the whole selection can be dragged
            Capture = true;
            dragIndex = collapseTo = index;
            dragFrom = e.Location;
            return;
        }

        if (MultiSelect && shift && anchorIndex >= 0 && anchorIndex < items.Count)
        {
            if (!ctrl)
                selectedIndices.Clear();
            int start = Math.Min(anchorIndex, index), end = Math.Max(anchorIndex, index);
            for (int i = start; i <= end; i++)
                selectedIndices.Add(i);
            activeIndex = index;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (MultiSelect && ctrl)
        {
            if (!selectedIndices.Remove(index))
                selectedIndices.Add(index);
            activeIndex = selectedIndices.Contains(index) ? index : (selectedIndices.Count > 0 ? selectedIndices.Min() : -1);
            anchorIndex = index;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            SelectOnly(index, ensureVisible: false);
        }

        dragIndex = index;
        dragFrom = e.Location;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (scrollBar.OnMouseUp(this))
            return;
        dragIndex = -1;
        if (collapseTo >= 0 && collapseTo < items.Count)
            SelectOnly(collapseTo, ensureVisible: false);
        collapseTo = -1;
        Capture = false;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button != MouseButtons.Left)
            return;
        (int index, Rectangle card) = Hit(e.Location);
        if (index < 0)
            return;
        ModRow row = items[index];
        bool onControl = (row.Enabled != null && RectangleF.Inflate(SwitchBounds(card), 4, 6).Contains(e.Location))
                         || (row.Action != null && ActionBounds(card, row).Contains(e.Location));
        if (!onControl)
            RowActivated?.Invoke(row);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (scrollBar.OnMouseMove(this, e.Location, ContentHeight, ClientSize.Height, SetScrollImmediate))
        {
            UpdateHover(-1);
            return;
        }
        UpdateHover(Hit(e.Location).Index);
        if (AllowReorder && !locked && dragIndex >= 0 && e.Button == MouseButtons.Left &&
            (Math.Abs(e.X - dragFrom.X) > SystemInformation.DragSize.Width || Math.Abs(e.Y - dragFrom.Y) > SystemInformation.DragSize.Height))
        {
            ModRow row = items[dragIndex];
            int sourceIndex = dragIndex;
            dragIndex = collapseTo = -1;
            Capture = false;
            UpdateTip("");
            // a selected row drags the whole selection, in list order
            IEnumerable<string> keys = selectedIndices.Contains(sourceIndex) ? SelectedRows.Select(r => r.Key) : [row.Key];
            var data = new DataObject();
            data.SetData(DragFormat, string.Join("\n", keys));
            DoDragDrop(data, DragDropEffects.Move);
            SetDropInsert(-1);
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        scrollBar.OnMouseLeave(this);
        UpdateHover(-1);
    }

    private void UpdateHover(int index, bool invalidate = true)
    {
        if (index == hover)
            return;
        hover = index;
        if (invalidate)
            Invalidate();
        UpdateTip(index >= 0 && index < items.Count ? RowTip(items[index]) : "");
    }

    private void UpdateTip(string text)
    {
        if (text == lastTip)
            return;
        lastTip = text;
        tip.Hide(this);
        tip.SetToolTip(this, text);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled)
            return;
        if (e.KeyCode == Keys.Space && !locked && SelectedRow is { Enabled: not null } row)
        {
            ToggleClicked?.Invoke(row);
            e.Handled = true;
            return;
        }
        if (e.KeyCode == Keys.Enter && SelectedRow is { } selected)
        {
            RowActivated?.Invoke(selected);
            e.Handled = true;
            return;
        }
        if (items.Count == 0)
            return;
        if (e.Control && e.KeyCode == Keys.A && MultiSelect)
        {
            selectedIndices.Clear();
            for (int i = 0; i < items.Count; i++)
                selectedIndices.Add(i);
            if (activeIndex < 0)
                activeIndex = 0;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
            return;
        }

        int pageStep = Math.Max(1, ClientSize.Height / Math.Max(1, itemHeight) - 1);
        int current = activeIndex >= 0 ? activeIndex : 0;
        int next = e.KeyCode switch
        {
            Keys.Up => Math.Max(0, current - 1),
            Keys.Down => Math.Min(items.Count - 1, current + 1),
            Keys.PageUp => Math.Max(0, current - pageStep),
            Keys.PageDown => Math.Min(items.Count - 1, current + pageStep),
            Keys.Home => 0,
            Keys.End => items.Count - 1,
            _ => -1,
        };
        if (next < 0)
            return;
        if (MultiSelect && e.Shift)
        {
            if (anchorIndex < 0)
                anchorIndex = current;
            selectedIndices.Clear();
            int start = Math.Min(anchorIndex, next), end = Math.Max(anchorIndex, next);
            for (int i = start; i <= end; i++)
                selectedIndices.Add(i);
            activeIndex = next;
            EnsureVisible(next);
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
        else
        {
            SelectOnly(next, ensureVisible: true);
        }
        e.Handled = true;
    }

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        e.Effect = Effect(e);
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        base.OnDragOver(e);
        e.Effect = Effect(e);
        if (e.Effect != DragDropEffects.Move)
            return;
        Point p = PointToClient(new Point(e.X, e.Y));
        int insert = items.Count;
        if (items.Count > 0 && itemHeight > 0)
        {
            double docY = p.Y + scrollY;
            int index = (int)Math.Floor(docY / itemHeight);
            if (index < 0)
                insert = 0;
            else if (index < items.Count)
                insert = docY - index * itemHeight > itemHeight / 2.0 ? index + 1 : index;
        }
        // scroll while dragging near the edges
        int edge = itemHeight / 2;
        if (p.Y < edge && scrollY > 0)
            SetScrollImmediate(scrollY - itemHeight * 0.5);
        else if (p.Y > ClientSize.Height - edge && scrollY < MaxScroll)
            SetScrollImmediate(scrollY + itemHeight * 0.5);
        SetDropInsert(insert);
    }

    protected override void OnDragLeave(EventArgs e)
    {
        base.OnDragLeave(e);
        SetDropInsert(-1);
    }

    protected override void OnDragDrop(DragEventArgs e)
    {
        base.OnDragDrop(e);
        int insert = dropInsert;
        SetDropInsert(-1);
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] files)
        {
            string[] mods = files.Where(DMM.Core.Mgsv.ModSources.IsModFile).ToArray();
            if (mods.Length > 0)
                FilesDropped?.Invoke(mods);
            return;
        }
        if (e.Data?.GetData(DragFormat) is not string keys || insert < 0)
            return;
        var moving = keys.Split('\n').ToHashSet();
        List<string> before = Rows.Select(r => r.Key).ToList();
        // the block goes where the marker is, counted among the rows that stay
        int at = before.Take(insert).Count(k => !moving.Contains(k));
        List<string> order = before.Where(k => !moving.Contains(k)).ToList();
        order.InsertRange(Math.Clamp(at, 0, order.Count), before.Where(moving.Contains));
        if (!order.SequenceEqual(before))
            Reordered?.Invoke(order);
    }

    private DragDropEffects Effect(DragEventArgs e)
    {
        if (e.Data?.GetData(DragFormat) is string keys)
            return AllowReorder && !locked && keys.Split('\n').All(k => Rows.Any(r => r.Key == k)) ? DragDropEffects.Move : DragDropEffects.None;
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] files && files.Any(DMM.Core.Mgsv.ModSources.IsModFile))
            return DragDropEffects.Copy;
        return DragDropEffects.None;
    }

    private void SetDropInsert(int insert)
    {
        if (insert == dropInsert)
            return;
        dropInsert = insert;
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            scrollTimer.Dispose();
            tip.Dispose();
        }
        base.Dispose(disposing);
    }
}
