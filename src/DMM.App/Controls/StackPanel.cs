// Vertical layout giving each child full width, with thin scrollbar and smooth scrolling
using System.Drawing.Drawing2D;

namespace DMM.App;

internal sealed class StackPanel : Panel
{
    private readonly bool scrollable;
    private readonly ThinScrollBar scrollBar = new();
    private readonly System.Windows.Forms.Timer scrollTimer = new() { Interval = 15 };
    private bool laying;
    private int contentHeight;
    private int renderedScrollY;
    private double scrollY;
    private double targetScrollY;

    /// <summary>Resize to the height of the content (for panels docked to the top).</summary>
    public bool FitHeight { get; init; }

    public bool CanScroll => scrollable && contentHeight > ClientSize.Height;

    public int ScrollOffset
    {
        get => (int)Math.Round(scrollY);
        set => SetScrollImmediate(value);
    }

    public StackPanel(bool scroll = true)
    {
        scrollable = scroll;
        AutoScroll = false;
        DoubleBuffered = true;
        scrollTimer.Tick += OnScrollTick;
    }

    public void Add(params Control[] controls)
    {
        SuspendLayout();
        foreach (Control control in controls)
        {
            Controls.Add(control);
            control.Resize += OnChildResize;
            control.TextChanged += OnChildResize;
        }
        ResumeLayout(true);
    }

    public void ScrollBy(double deltaPixels)
    {
        if (!scrollable)
            return;
        int max = MaxScroll;
        if (max <= 0)
            return;
        targetScrollY = Math.Clamp(targetScrollY + deltaPixels, 0, max);
        if (!scrollTimer.Enabled)
            scrollTimer.Start();
    }

    private int MaxScroll => Math.Max(0, contentHeight - ClientSize.Height);

    private void SetScrollImmediate(double value)
    {
        double clamped = Math.Clamp(value, 0, MaxScroll);
        scrollTimer.Stop();
        if (Math.Abs(scrollY - clamped) < 0.01 && Math.Abs(targetScrollY - clamped) < 0.01)
            return;
        scrollY = targetScrollY = clamped;
        ApplyScroll();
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
        ApplyScroll();
    }

    private void ApplyScroll()
    {
        int next = (int)Math.Round(scrollY);
        int delta = next - renderedScrollY;
        if (delta != 0)
        {
            laying = true;
            SuspendLayout();
            try
            {
                foreach (Control child in Controls)
                    if (child.Visible)
                        child.Top -= delta;
                renderedScrollY = next;
            }
            finally
            {
                ResumeLayout(false);
                laying = false;
            }
        }
        Invalidate();
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        int width = proposedSize.Width > 0 ? proposedSize.Width : Width;
        return new Size(width, Measure(width - Padding.Horizontal));
    }

    private int Measure(int width)
    {
        int y = Padding.Vertical;
        foreach (Control child in Controls)
        {
            if (!child.Visible)
                continue;
            int w = Math.Max(1, width - child.Margin.Horizontal);
            y += child.Margin.Vertical + child.GetPreferredSize(new Size(w, 0)).Height;
        }
        return y;
    }

    // a child changing its own height (a description finishing layout) needs the rest moved
    private void OnChildResize(object? sender, EventArgs e)
    {
        if (!laying)
            PerformLayout();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        if (laying)
            return;
        laying = true;
        try
        {
            int bar = 0;
            int total = 0;
            for (int pass = 0; pass < 2; pass++)
            {
                int width = Math.Max(1, ClientSize.Width - bar);
                total = Measure(width - Padding.Horizontal);
                int nextBar = scrollable && total > ClientSize.Height ? scrollBar.TrackWidth(this) + Theme.Scale(this, 2) : 0;
                if (nextBar == bar)
                    break;
                bar = nextBar;
            }
            contentHeight = total;
            scrollY = Math.Clamp(scrollY, 0, MaxScroll);
            targetScrollY = Math.Clamp(targetScrollY, 0, MaxScroll);
            int finalWidth = Math.Max(1, ClientSize.Width - bar);
            Place(finalWidth);
            if (FitHeight && Height != total)
                Height = total;
        }
        finally
        {
            laying = false;
        }
        Invalidate();
    }

    private void Place(int clientWidth)
    {
        int width = Math.Max(1, clientWidth - Padding.Horizontal);
        renderedScrollY = (int)Math.Round(scrollY);
        int y = Padding.Top - renderedScrollY;
        int x = Padding.Left;
        foreach (Control child in Controls)
        {
            if (!child.Visible)
                continue;
            int w = Math.Max(1, width - child.Margin.Horizontal);
            int h = child.GetPreferredSize(new Size(w, 0)).Height;
            child.SetBounds(x + child.Margin.Left, y + child.Margin.Top, w, h);
            y += child.Margin.Vertical + h;
        }
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        PerformLayout();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!scrollable)
            return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        scrollBar.Paint(e.Graphics, this, contentHeight, ClientSize.Height, scrollY);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (scrollable && MaxScroll > 0)
        {
            ScrollBy(-e.Delta * 0.75);
            if (e is HandledMouseEventArgs handled)
                handled.Handled = true;
            return;
        }
        base.OnMouseWheel(e);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (scrollable && e.Button == MouseButtons.Left)
            scrollBar.OnMouseDown(this, e.Location, contentHeight, ClientSize.Height, scrollY, SetScrollImmediate);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (scrollable)
            scrollBar.OnMouseMove(this, e.Location, contentHeight, ClientSize.Height, SetScrollImmediate);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (scrollable)
            scrollBar.OnMouseUp(this);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (scrollable)
            scrollBar.OnMouseLeave(this);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            scrollTimer.Dispose();
        base.Dispose(disposing);
    }
}
