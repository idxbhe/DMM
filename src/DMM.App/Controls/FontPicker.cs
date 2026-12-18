// Flat rounded dropdown picker matching UiButton and Theme colours
using System.Drawing.Drawing2D;

namespace DMM.App;

internal sealed class FontPicker : Control
{
    private readonly (string Id, string Label)[] options;
    private int selected;
    private bool hover;
    private bool pressed;

    public event Action<string>? SelectedChanged;

    public FontPicker((string Id, string Label)[] options)
    {
        this.options = options;
        Font = Theme.Body;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Size = GetPreferredSize(Size.Empty);
    }

    public string SelectedId
    {
        get => options[selected].Id;
        set
        {
            int idx = Array.FindIndex(options, o => o.Id == value);
            if (idx < 0 || idx == selected)
                return;
            selected = idx;
            Invalidate();
        }
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        int height = Theme.Scale(this, Theme.Compact ? 28 : 32);
        int maxText = options.Max(o => TextRenderer.MeasureText(o.Label, Font, Size.Empty, TextFormatFlags.NoPadding).Width);
        int width = maxText + Theme.Scale(this, Theme.Compact ? 38 : 44);
        return new Size(width, height);
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Size = GetPreferredSize(Size.Empty); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); Size = GetPreferredSize(Size.Empty); }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && Enabled)
        {
            pressed = true;
            Invalidate();
            ShowMenu();
        }
        base.OnMouseDown(e);
    }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Enabled && e.KeyCode is Keys.Space or Keys.Enter or Keys.Down)
        {
            ShowMenu();
            e.Handled = true;
        }
    }

    private void ShowMenu()
    {
        var menu = new ContextMenuStrip
        {
            ShowImageMargin = false,
            ShowCheckMargin = true,
            Font = Theme.Body,
            BackColor = Theme.Surface,
            ForeColor = Theme.Text,
            Renderer = new PickerMenuRenderer(),
        };
        for (int i = 0; i < options.Length; i++)
        {
            int index = i;
            var item = new ToolStripMenuItem(options[i].Label)
            {
                Checked = i == selected,
                ForeColor = i == selected ? Theme.Accent : Theme.Text,
                BackColor = Theme.Surface,
            };
            item.Click += (_, _) =>
            {
                if (index == selected)
                    return;
                selected = index;
                Invalidate();
                SelectedChanged?.Invoke(options[index].Id);
            };
            menu.Items.Add(item);
        }
        menu.Closed += (_, _) =>
        {
            pressed = false;
            Invalidate();
            BeginInvoke(menu.Dispose);
        };
        menu.Show(this, new Point(0, Height + Theme.Scale(this, 2)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Surface);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        float radius = Theme.Scale(this, 5);

        Color fill = (hover || pressed) && Enabled ? Theme.Hover : Theme.Surface;
        Theme.FillRounded(g, fill, r, radius);
        Theme.DrawRounded(g, pressed && Enabled ? Theme.Accent : Theme.Border, r, radius);

        Color fore = Enabled ? Theme.Text : Theme.Faint;
        int pad = Theme.Scale(this, Theme.Compact ? 10 : 12);
        int chevronW = Theme.Scale(this, 16);
        var textRect = new Rectangle(pad, 0, Math.Max(0, Width - pad * 2 - chevronW), Height);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, options[selected].Label, Font, textRect, fore, flags);

        var chevronRect = new Rectangle(Width - pad - chevronW + Theme.Scale(this, 2), 0, chevronW, Height);
        TextRenderer.DrawText(g, Theme.IconDown, Theme.IconsSmall, chevronRect, Enabled ? Theme.Muted : Theme.Faint,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
    }

    private sealed class PickerMenuRenderer : ToolStripProfessionalRenderer
    {
        public PickerMenuRenderer() : base(new PickerColorTable()) => RoundedEdges = false;

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            Color fill = e.Item.Selected ? Theme.Hover : Theme.Surface;
            using var brush = new SolidBrush(fill);
            e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            TextRenderer.DrawText(e.Graphics, Theme.IconCheck, Theme.IconsSmall, e.ImageRectangle, Theme.Accent,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
        }
    }

    private sealed class PickerColorTable : ProfessionalColorTable
    {
        public override Color MenuBorder => Theme.Border;
        public override Color MenuItemBorder => Color.Transparent;
        public override Color MenuItemSelected => Theme.Hover;
        public override Color ToolStripDropDownBackground => Theme.Surface;
        public override Color ImageMarginGradientBegin => Theme.Surface;
        public override Color ImageMarginGradientMiddle => Theme.Surface;
        public override Color ImageMarginGradientEnd => Theme.Surface;
    }
}
