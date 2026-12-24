using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// Native reminder surface. Palette and spacing follow the main panel; no WebView startup on a timed alert.
internal static class BubbleTheme
{
    public static Color Surface { get { return SystemInformation.HighContrast ? SystemColors.Window : Color.FromArgb(255, 252, 245); } }
    public static Color Text { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(67, 54, 43); } }
    public static Color Secondary { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(119, 103, 87); } }
    public static Color Accent { get { return SystemInformation.HighContrast ? SystemColors.Highlight : Color.FromArgb(33, 133, 119); } }
    public static Color Border { get { return SystemInformation.HighContrast ? SystemColors.WindowText : Color.FromArgb(224, 203, 177); } }
    public static Color Tint { get { return SystemInformation.HighContrast ? SystemColors.Highlight : Color.FromArgb(230, 244, 241); } }
}

// Shared by social speech and timed reminders. Tail position follows the visible
// pet, even when the card is clamped against a monitor edge.
internal static class PetBubbleChrome
{
    internal static Point Place(Size size, Rectangle pet, Rectangle screen, int gap, int margin,
        out bool tailOnBottom, out int anchorX)
    {
        int above = pet.Top - size.Height - gap, below = pet.Bottom + gap;
        tailOnBottom = above >= screen.Top + margin
            || (below + size.Height > screen.Bottom - margin && pet.Top - screen.Top >= screen.Bottom - pet.Bottom);
        int x = pet.Left + pet.Width / 2 - size.Width / 2;
        x = Math.Max(screen.Left + margin, Math.Min(screen.Right - size.Width - margin, x));
        int y = Math.Max(screen.Top + margin, Math.Min(screen.Bottom - size.Height - margin, tailOnBottom ? above : below));
        anchorX = Math.Max(28, Math.Min(size.Width - 28, pet.Left + pet.Width / 2 - x));
        return new Point(x, y);
    }
    internal static GraphicsPath Path(Size size, bool tailOnBottom, float anchorX, float scale)
    {
        float left = 1, right = size.Width - 1, top = tailOnBottom ? 1 : 12 * scale,
            bottom = tailOnBottom ? size.Height - 12 * scale : size.Height - 1;
        float r = Math.Min(23 * scale, (bottom - top) / 2), d = r * 2;
        float x = Math.Max(left + r + 8 * scale, Math.Min(right - r - 8 * scale, anchorX)), spread = 9 * scale;
        var p = new GraphicsPath();
        p.AddArc(left, top, d, d, 180, 90);
        if (!tailOnBottom)
        {
            p.AddLine(left + r, top, x - spread, top);
            p.AddBezier(x - spread, top, x - 3 * scale, top, x - 3 * scale, 4 * scale, x + 3 * scale, 1);
            p.AddBezier(x + 3 * scale, 1, x + 2 * scale, 7 * scale, x + 4 * scale, top, x + spread, top);
        }
        p.AddLine(!tailOnBottom ? x + spread : left + r, top, right - r, top);
        p.AddArc(right - d, top, d, d, 270, 90);
        p.AddLine(right, top + r, right, bottom - r);
        p.AddArc(right - d, bottom - d, d, d, 0, 90);
        if (tailOnBottom)
        {
            p.AddLine(right - r, bottom, x + spread, bottom);
            p.AddBezier(x + spread, bottom, x + 4 * scale, bottom, x + 2 * scale, size.Height - 7 * scale, x + 3 * scale, size.Height - 1);
            p.AddBezier(x + 3 * scale, size.Height - 1, x - 3 * scale, size.Height - 4 * scale, x - 3 * scale, bottom, x - spread, bottom);
        }
        p.AddLine(tailOnBottom ? x - spread : right - r, bottom, left + r, bottom);
        p.AddArc(left, bottom - d, d, d, 90, 90);
        p.AddLine(left, bottom - r, left, top + r); p.CloseFigure(); return p;
    }
    internal static void Paw(Graphics g, float x, float y, float scale)
    {
        using (var brush = new SolidBrush(BubbleTheme.Accent))
        {
            g.FillEllipse(brush, x + 3 * scale, y + 8 * scale, 10 * scale, 7 * scale);
            g.FillEllipse(brush, x, y + 4 * scale, 4 * scale, 5 * scale);
            g.FillEllipse(brush, x + 4 * scale, y, 4 * scale, 6 * scale);
            g.FillEllipse(brush, x + 9 * scale, y, 4 * scale, 6 * scale);
            g.FillEllipse(brush, x + 13 * scale, y + 4 * scale, 4 * scale, 5 * scale);
        }
    }
}

internal sealed class OverlayForm : Form
{
    private readonly ReminderContext app;
    private readonly Label appLabel, timeLabel, titleLabel, messageLabel;
    private readonly BubbleButton confirmButton, snoozeButton;
    private readonly ContextMenuStrip snoozeMenu;
    private bool tailOnBottom = true;
    private int tailAnchorX = 142;
    private bool regionRight;
    private int regionAnchor = -1;
    private Size regionSize;
    private float uiScale = 1;
    private string pendingTitle = L10n.T("起来活动一下");
    private string pendingMessage = L10n.T("换个姿势，让身体放松一下。");
    private string pendingAction = L10n.T("我站起来了");

    public OverlayForm(ReminderContext app)
    {
        this.app = app;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        ClientSize = new Size(284, 152);
        FormBorderStyle = FormBorderStyle.None;
        TopMost = true;
        ShowInTaskbar = false;
        BackColor = BubbleTheme.Surface;
        Text = L10n.T("起身啦 · 起身提醒");
        AccessibleName = L10n.T("起身啦提醒");
        MaximizeBox = MinimizeBox = false;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);

        appLabel = MakeLabel(11, false, BubbleTheme.Accent);
        appLabel.Text = L10n.T("起身提醒");
        timeLabel = MakeLabel(11, false, BubbleTheme.Secondary);
        timeLabel.TextAlign = ContentAlignment.MiddleRight;
        titleLabel = MakeLabel(17, true, BubbleTheme.Text);
        messageLabel = MakeLabel(12, false, BubbleTheme.Secondary);
        confirmButton = new BubbleButton { Text = pendingAction, TabIndex = 0 };
        snoozeButton = new BubbleButton { Text = L10n.T("稍后提醒"), IsQuiet = true, ShowChevron = true, TabIndex = 1 };
        confirmButton.Click += (_, __) => { if (app != null) app.ConfirmCurrentPhaseAction(); };
        snoozeMenu = new ContextMenuStrip
        {
            ShowImageMargin = false, ShowCheckMargin = false, Padding = new Padding(4),
            BackColor = BubbleTheme.Surface, ForeColor = BubbleTheme.Text,
            Font = new Font("Microsoft YaHei UI", 13, FontStyle.Regular, GraphicsUnit.Pixel),
            Renderer = new BubbleMenuRenderer(), AccessibleName = L10n.T("选择稍后提醒时间")
        };
        foreach (int value in new[] { 2, 5, 10 })
        {
            int minutes = value;
            var item = new ToolStripMenuItem(minutes + L10n.T(" 分钟后提醒")) { AutoSize = false, Size = new Size(154, 34) };
            item.Click += (_, __) => { if (app != null) app.Snooze(minutes); };
            snoozeMenu.Items.Add(item);
        }
        snoozeButton.Click += (_, __) =>
        {
            if (snoozeMenu.Visible) { snoozeMenu.Close(); return; }
            Rectangle area = Screen.FromControl(this).WorkingArea;
            Point below = snoozeButton.PointToScreen(new Point(0, snoozeButton.Height + S(5)));
            Size menuSize = snoozeMenu.GetPreferredSize(Size.Empty);
            int menuHeight = menuSize.Height;
            Point origin = below.Y + menuHeight <= area.Bottom - S(8) ? below
                : snoozeButton.PointToScreen(new Point(0, -menuHeight - S(5)));
            origin.X = Math.Max(area.Left + 8, Math.Min(area.Right - menuSize.Width - S(8), origin.X));
            snoozeMenu.Show(origin);
        };
        Controls.AddRange(new Control[] { appLabel, timeLabel, titleLabel, messageLabel, confirmButton, snoozeButton });
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape && app != null) { e.Handled = true; app.SnoozeTwoMinutes(); } };
        VisibleChanged += (_, __) => { if (!Visible) snoozeMenu.Close(); };
        titleLabel.Text = pendingTitle;
        messageLabel.Text = pendingMessage;
        LayoutControls();
        ApplyWindowRegion();
    }

    private Label MakeLabel(float size, bool bold, Color color)
    {
        return new Label { AutoSize = false, UseMnemonic = false, TabStop = false,
            BackColor = BubbleTheme.Surface, ForeColor = color,
            Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel) };
    }
    private int S(float value) { return (int)Math.Round(value * uiScale); }
    protected override bool ShowWithoutActivation { get { return true; } }
    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams p = base.CreateParams;
            p.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE: preserve the user's typing focus.
            p.ClassStyle |= 0x00020000; // Native shadow outside the region, without a color-key fringe.
            return p;
        }
    }

    // All dimensions and fonts share one scale; useful for DPI changes and visual verification.
    internal void SetVisualScale(float scale)
    {
        uiScale = Math.Max(1, Math.Min(3, scale));
        ClientSize = new Size(S(284), S(152));
        Label[] labels = { appLabel, timeLabel, titleLabel, messageLabel };
        float[] sizes = { 11, 11, 17, 12 };
        for (int i = 0; i < labels.Length; i++)
        {
            Font old = labels[i].Font;
            if (Math.Abs(old.Size - sizes[i] * uiScale) > .01f)
            {
                labels[i].Font = new Font("Microsoft YaHei UI", sizes[i] * uiScale, i == 2 ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
                old.Dispose();
            }
        }
        confirmButton.SetVisualScale(uiScale); snoozeButton.SetVisualScale(uiScale);
        if (snoozeMenu != null)
        {
            Font previous = snoozeMenu.Font;
            if (Math.Abs(previous.Size - 13 * uiScale) > .01f)
            {
                snoozeMenu.Font = new Font("Microsoft YaHei UI", 13 * uiScale, FontStyle.Regular, GraphicsUnit.Pixel);
                previous.Dispose();
            }
            snoozeMenu.Padding = new Padding(S(4));
            foreach (ToolStripItem item in snoozeMenu.Items) item.Size = new Size(S(154), S(34));
        }
        tailAnchorX = Width / 2;
        LayoutControls(); ApplyWindowRegion(); Invalidate();
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (appLabel != null && Math.Abs(uiScale - DeviceDpi / 96f) > .01f) SetVisualScale(DeviceDpi / 96f);
    }
    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        SetVisualScale(e.DeviceDpiNew / 96f);
    }

    public void PlaceNear(Rectangle companionBounds)
    {
        PlaceWithin(companionBounds, Screen.FromRectangle(companionBounds).WorkingArea);
    }
    internal void PlaceWithin(Rectangle companionBounds, Rectangle screen)
    {
        Point location = PetBubbleChrome.Place(Size, companionBounds, screen, S(4), S(8), out tailOnBottom, out tailAnchorX);
        if (Location != location) Location = location;
        LayoutControls(); ApplyWindowRegion();
    }

    public void UpdateDisplay(ReminderSnapshot snapshot)
    {
        if (snapshot == null) return;
        BackColor = BubbleTheme.Surface;
        foreach (Control control in Controls) control.BackColor = BubbleTheme.Surface;
        appLabel.ForeColor = BubbleTheme.Accent;
        timeLabel.ForeColor = messageLabel.ForeColor = BubbleTheme.Secondary;
        titleLabel.ForeColor = BubbleTheme.Text;
        bool sitting = snapshot.Phase == ReminderPhase.Sitting;
        pendingTitle = sitting ? L10n.T("起来活动一下") : L10n.T("可以坐下啦");
        pendingMessage = sitting ? L10n.T("换个姿势，让身体放松一下。") : L10n.T("慢慢坐下，继续手头的事情。");
        pendingAction = sitting ? L10n.T("我站起来了") : L10n.T("我坐下了");
        appLabel.Text = sitting ? L10n.T("起身提醒") : L10n.T("坐下提醒");
        timeLabel.Text = (L10n.English ? "" : L10n.T("本轮")) + (sitting ? L10n.T("久坐 ") : L10n.T("站立 "))
            + Math.Floor(((sitting ? snapshot.SittingSeconds : snapshot.StandingSeconds) + snapshot.OverdueSeconds) / 60).ToString("0") + L10n.T(" 分钟");
        titleLabel.Text = pendingTitle;
        messageLabel.Text = pendingMessage;
        confirmButton.Text = pendingAction;
        snoozeButton.Text = L10n.T("稍后提醒");
        int[] delays = { 2, 5, 10 };
        for (int i = 0; i < snoozeMenu.Items.Count; i++) snoozeMenu.Items[i].Text = delays[i] + L10n.T(" 分钟后提醒");
        confirmButton.AccessibleName = pendingAction;
        Text = L10n.T("起身啦 · ") + appLabel.Text;
        AccessibleDescription = pendingTitle + "。" + pendingMessage;
    }

    private void LayoutControls()
    {
        int left = S(18), top = tailOnBottom ? 0 : S(11);
        appLabel.SetBounds(left + S(24), top + S(12), S(76), S(17));
        timeLabel.SetBounds(left + S(100), top + S(12), S(148), S(17));
        titleLabel.SetBounds(left, top + S(34), S(248), S(24));
        messageLabel.SetBounds(left, top + S(61), S(248), S(32));
        confirmButton.SetBounds(left, top + S(98), S(134), S(34));
        snoozeButton.SetBounds(left + S(144), top + S(98), S(104), S(34));
    }
    private void ApplyWindowRegion()
    {
        if (regionAnchor == tailAnchorX && regionRight == tailOnBottom && regionSize == ClientSize) return;
        using (GraphicsPath path = CreateBubblePath())
        {
            Region old = Region;
            Region = new Region(path);
            if (old != null) old.Dispose();
        }
        regionAnchor = tailAnchorX; regionRight = tailOnBottom; regionSize = ClientSize;
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(BubbleTheme.Surface);
        using (GraphicsPath path = CreateBubblePath())
        using (var brush = new SolidBrush(BubbleTheme.Surface))
        using (var pen = new Pen(BubbleTheme.Border, 1.5f * uiScale))
        {
            e.Graphics.FillPath(brush, path); e.Graphics.DrawPath(pen, path);
        }
        PetBubbleChrome.Paw(e.Graphics, S(18), (tailOnBottom ? 0 : S(11)) + S(12), uiScale);
    }
    private GraphicsPath CreateBubblePath()
    {
        return PetBubbleChrome.Path(ClientSize, tailOnBottom, tailAnchorX, uiScale);
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (snoozeMenu != null) { Font font = snoozeMenu.Font; snoozeMenu.Dispose(); font.Dispose(); }
            foreach (Control control in Controls) if (control is Label) control.Font.Dispose();
        }
        base.Dispose(disposing);
    }
}

internal sealed class BubbleMenuRenderer : ToolStripProfessionalRenderer
{
    public BubbleMenuRenderer() { RoundedEdges = true; }
    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    { e.Graphics.Clear(BubbleTheme.Surface); }
    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    { using (var pen = new Pen(BubbleTheme.Border)) e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1); }
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (GraphicsPath path = BubbleButton.RoundRect(new Rectangle(1, 1, e.Item.Width - 2, e.Item.Height - 2), 8))
        using (var brush = new SolidBrush(BubbleTheme.Tint)) e.Graphics.FillPath(brush, path);
    }
    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = e.Item.Selected && SystemInformation.HighContrast ? SystemColors.HighlightText : BubbleTheme.Text;
        base.OnRenderItemText(e);
    }
}

internal sealed class BubbleButton : Control
{
    public bool IsQuiet { get; set; }
    public bool ShowChevron { get; set; }
    private bool hovering, pressing;
    private float scale = 1;
    public BubbleButton()
    {
        BackColor = BubbleTheme.Surface;
        Font = new Font("Microsoft YaHei UI", 13, FontStyle.Bold, GraphicsUnit.Pixel);
        Cursor = Cursors.Hand;
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
    }
    public void SetVisualScale(float value)
    {
        scale = value;
        Font old = Font;
        if (Math.Abs(old.Size - 13 * scale) > .01f)
        {
            Font = new Font("Microsoft YaHei UI", 13 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            old.Dispose();
        }
        Invalidate();
    }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BubbleTheme.Surface);
        int inset = pressing ? Math.Max(1, (int)scale) : 0;
        Rectangle rect = new Rectangle(inset, inset, Width - 1 - inset * 2, Height - 1 - inset * 2);
        Color fill = IsQuiet ? (hovering || pressing ? BubbleTheme.Tint : BubbleTheme.Surface) : BubbleTheme.Accent;
        if (pressing && !IsQuiet && !SystemInformation.HighContrast) fill = Color.FromArgb(23, 110, 99);
        else if (hovering && !IsQuiet && !SystemInformation.HighContrast) fill = Color.FromArgb(27, 120, 108);
        using (GraphicsPath path = RoundRect(rect, (int)(17 * scale)))
        using (var brush = new SolidBrush(fill))
        {
            g.FillPath(brush, path);
            if (SystemInformation.HighContrast) using (var border = new Pen(SystemColors.WindowText)) g.DrawPath(border, path);
        }
        Color text = IsQuiet ? BubbleTheme.Secondary : SystemInformation.HighContrast ? SystemColors.HighlightText : Color.White;
        if (SystemInformation.HighContrast && IsQuiet && (hovering || pressing)) text = SystemColors.HighlightText;
        Rectangle textRect = rect;
        if (ShowChevron) textRect.Width -= (int)(14 * scale);
        TextRenderer.DrawText(g, Text, Font, textRect, text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        if (ShowChevron)
        {
            float x = Width - 16 * scale, y = Height / 2f - scale;
            using (var pen = new Pen(text, 1.4f * scale)) g.DrawLines(pen, new[] { new PointF(x - 3 * scale, y), new PointF(x, y + 3 * scale), new PointF(x + 3 * scale, y) });
        }
    }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hovering = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovering = pressing = false; Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { pressing = true; Invalidate(); } }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); pressing = false; Invalidate(); }
    protected override void OnMouseCaptureChanged(EventArgs e) { base.OnMouseCaptureChanged(e); pressing = false; Invalidate(); }
    protected override bool IsInputKey(Keys keyData) { return (keyData & Keys.KeyCode) == Keys.Space || (keyData & Keys.KeyCode) == Keys.Enter || base.IsInputKey(keyData); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { pressing = true; e.Handled = true; Invalidate(); } }
    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { bool click = pressing; pressing = false; e.Handled = true; Invalidate(); if (click) OnClick(EventArgs.Empty); }
    }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); pressing = false; Invalidate(); }
    protected override void Dispose(bool disposing) { if (disposing) Font.Dispose(); base.Dispose(disposing); }
    internal static GraphicsPath RoundRect(Rectangle rect, int radius)
    {
        int d = Math.Min(radius * 2, Math.Min(rect.Width, rect.Height));
        var p = new GraphicsPath();
        p.AddArc(rect.Left, rect.Top, d, d, 180, 90); p.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
        p.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90); p.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
        p.CloseFigure(); return p;
    }
}
