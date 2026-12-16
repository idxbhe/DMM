// Thin custom vertical scrollbar drawn inside a control
using System.Drawing.Drawing2D;

namespace DMM.App;

internal sealed class ThinScrollBar
{
    private bool hover;
    private bool dragging;
    private int dragStartY;
    private double dragStartScroll;

    public bool IsDragging => dragging;

    public int TrackWidth(Control owner) => Theme.Scale(owner, 10);

    public bool IsVisible(int contentHeight, int viewportHeight) => contentHeight > viewportHeight && viewportHeight > 0;

    public Rectangle TrackBounds(Control owner, int contentHeight, int viewportHeight)
    {
        if (!IsVisible(contentHeight, viewportHeight))
            return Rectangle.Empty;
        int w = TrackWidth(owner);
        return new Rectangle(owner.ClientSize.Width - w, 0, w, viewportHeight);
    }

    public Rectangle ThumbBounds(Control owner, int contentHeight, int viewportHeight, double scrollY)
    {
        Rectangle track = TrackBounds(owner, contentHeight, viewportHeight);
        if (track.IsEmpty)
            return Rectangle.Empty;
        int padY = Theme.Scale(owner, 3);
        int usable = Math.Max(1, track.Height - padY * 2);
        int minThumb = Math.Min(usable, Theme.Scale(owner, 28));
        int thumbH = Math.Clamp((int)Math.Round((double)viewportHeight * usable / contentHeight), minThumb, usable);
        double maxScroll = Math.Max(1, contentHeight - viewportHeight);
        double ratio = Math.Clamp(scrollY / maxScroll, 0, 1);
        int thumbY = padY + (int)Math.Round(ratio * (usable - thumbH));
        int thumbW = Theme.Scale(owner, hover || dragging ? 6 : 4);
        int thumbX = track.Right - thumbW - Theme.Scale(owner, 2);
        return new Rectangle(thumbX, thumbY, thumbW, thumbH);
    }

    public void Paint(Graphics g, Control owner, int contentHeight, int viewportHeight, double scrollY)
    {
        Rectangle thumb = ThumbBounds(owner, contentHeight, viewportHeight, scrollY);
        if (thumb.IsEmpty)
            return;
        Color color = dragging ? Theme.Muted : hover ? Theme.Mix(Theme.Faint, Theme.Muted, 0.5f) : Theme.Mix(Theme.Border, Theme.Faint, 0.55f);
        Theme.FillRounded(g, color, thumb, thumb.Width / 2f);
    }

    public bool OnMouseMove(Control owner, Point location, int contentHeight, int viewportHeight, Action<double> setScroll)
    {
        if (dragging)
        {
            Rectangle track = TrackBounds(owner, contentHeight, viewportHeight);
            int padY = Theme.Scale(owner, 3);
            int usable = Math.Max(1, track.Height - padY * 2);
            int minThumb = Math.Min(usable, Theme.Scale(owner, 28));
            int thumbH = Math.Clamp((int)Math.Round((double)viewportHeight * usable / contentHeight), minThumb, usable);
            int travel = Math.Max(1, usable - thumbH);
            double maxScroll = Math.Max(0, contentHeight - viewportHeight);
            double next = Math.Clamp(dragStartScroll + (location.Y - dragStartY) * maxScroll / travel, 0, maxScroll);
            setScroll(next);
            return true;
        }
        bool over = TrackBounds(owner, contentHeight, viewportHeight).Contains(location);
        if (over != hover)
        {
            hover = over;
            owner.Invalidate();
        }
        return over;
    }

    public bool OnMouseDown(Control owner, Point location, int contentHeight, int viewportHeight, double scrollY, Action<double> setScroll)
    {
        Rectangle track = TrackBounds(owner, contentHeight, viewportHeight);
        if (track.IsEmpty || !track.Contains(location))
            return false;
        Rectangle thumb = ThumbBounds(owner, contentHeight, viewportHeight, scrollY);
        if (thumb.Contains(location) || Math.Abs(location.Y - (thumb.Top + thumb.Height / 2)) <= thumb.Height / 2)
        {
            dragging = true;
            dragStartY = location.Y;
            dragStartScroll = scrollY;
        }
        else
        {
            int padY = Theme.Scale(owner, 3);
            int usable = Math.Max(1, track.Height - padY * 2);
            int travel = Math.Max(1, usable - thumb.Height);
            double ratio = Math.Clamp((location.Y - padY - thumb.Height / 2.0) / travel, 0, 1);
            double maxScroll = Math.Max(0, contentHeight - viewportHeight);
            double next = ratio * maxScroll;
            setScroll(next);
            dragging = true;
            dragStartY = location.Y;
            dragStartScroll = next;
        }
        hover = true;
        owner.Capture = true;
        owner.Invalidate();
        return true;
    }

    public bool OnMouseUp(Control owner)
    {
        if (!dragging)
            return false;
        dragging = false;
        owner.Capture = false;
        owner.Invalidate();
        return true;
    }

    public void OnMouseLeave(Control owner)
    {
        if (!dragging && hover)
        {
            hover = false;
            owner.Invalidate();
        }
    }
}
