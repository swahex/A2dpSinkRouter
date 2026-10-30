using System.ComponentModel;
using System.Runtime.InteropServices;

namespace A2dpSinkRouter.UI;

internal sealed class ScrollViewport : Panel
{
    private int _wheelRemainder;
    public ScrollViewport()
    {
        DoubleBuffered = true; ResizeRedraw = true; AutoScroll = true;
    }
    internal void ScrollWheel(int delta)
    {
        _wheelRemainder += delta;
        int steps = _wheelRemainder / SystemInformation.MouseWheelScrollDelta;
        _wheelRemainder %= SystemInformation.MouseWheelScrollDelta;
        int lines = SystemInformation.MouseWheelScrollLines;
        if (steps == 0 || lines == 0) return;
        int distance = lines < 0 ? ClientSize.Height : lines * Font.Height;
        ScrollToY(-AutoScrollPosition.Y - steps * distance);
    }
    internal void ScrollToY(int y) => AutoScrollPosition = new Point(0,
        Math.Clamp(y, 0, Math.Max(0, AutoScrollMinSize.Height - ClientSize.Height)));
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        ScrollWheel(e.Delta);
        if (e is HandledMouseEventArgs handled) handled.Handled = true;
    }
    internal static void ForwardWheel(Control child, int delta)
    {
        for (Control? parent = child.Parent; parent is not null; parent = parent.Parent)
            if (parent is ScrollViewport viewport) { viewport.ScrollWheel(delta); return; }
    }
}

internal sealed class DeviceComboBox : ComboBox
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<object?, string> DisplayText { get; set; } = item => item?.ToString() ?? "";
    public DeviceComboBox()
    {
        DropDownStyle = ComboBoxStyle.DropDownList; DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat; IntegralHeight = false;
        Dock = DockStyle.Top; Margin = new(0, 2, 0, 6);
        UpdateMetrics();
    }
    private void UpdateMetrics()
    {
        ItemHeight = Math.Max(Font.Height + (int)(10 * DeviceDpi / 96f), (int)(30 * DeviceDpi / 96f));
        DropDownHeight = ItemHeight * 8 + 2;
    }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); UpdateMetrics(); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); UpdateMetrics(); }
    protected override void OnDropDown(EventArgs e)
    {
        // Fit long device names, but keep the list inside the current monitor.
        int desired = Items.Cast<object>().Select(item => TextRenderer.MeasureText(DisplayText(item), Font).Width +
            (int)(24 * DeviceDpi / 96f) + SystemInformation.VerticalScrollBarWidth).DefaultIfEmpty(Width).Max();
        DropDownWidth = Math.Min(Screen.FromControl(this).WorkingArea.Width, Math.Max(Width, desired));
        base.OnDropDown(e);
    }
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        bool selected = (e.State & DrawItemState.Selected) != 0;
        Color background = selected ? Theme.Hover : Theme.Surface;
        using var brush = new SolidBrush(background);
        e.Graphics.FillRectangle(brush, e.Bounds);
        var bounds = e.Bounds; bounds.Inflate(-(int)(8 * DeviceDpi / 96f), 0);
        string text = e.Index >= 0 ? DisplayText(Items[e.Index]) : Text;
        TextRenderer.DrawText(e.Graphics, text, Font, bounds, Enabled ? Theme.Ink : Theme.Muted, background,
            TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        if ((e.State & DrawItemState.Focus) != 0 && ShowFocusCues) e.DrawFocusRectangle();
    }
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x020A && !DroppedDown) // WM_MOUSEWHEEL: scroll the page, never change a closed selector.
        {
            ScrollViewport.ForwardWheel(this, (short)(m.WParam.ToInt64() >> 16));
            return;
        }
        base.WndProc(ref m);
    }
}

internal sealed class LogView : RichTextBox
{
    private bool _updating;
    public event Action? BrowseRequested;
    public LogView()
    {
        ReadOnly = true; DetectUrls = false; HideSelection = false; AutoWordSelection = false;
        BorderStyle = BorderStyle.None; Dock = DockStyle.Fill; WordWrap = true;
        ScrollBars = RichTextBoxScrollBars.Both;
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Point ScrollPosition
    {
        get { var point = new Point(); if (IsHandleCreated) SendPoint(Handle, 0x04DD, 0, ref point); return point; }
        set { if (IsHandleCreated) SendPoint(Handle, 0x04DE, 0, ref value); }
    }
    internal void AppendEntry(string text, bool follow)
    {
        int selection = SelectionStart, length = SelectionLength;
        Point scroll = ScrollPosition;
        bool redraw = IsHandleCreated && Visible;
        _updating = true;
        if (redraw) SendMessage(Handle, 0x000B, 0, 0); // WM_SETREDRAW
        try
        {
            int remove = 0;
            if (TextLength > 120_000)
            {
                string current = Text;
                remove = current.IndexOf('\n', TextLength - 80_000);
                remove = remove < 0 ? TextLength - 80_000 : remove + 1;
                int removedHeight = GetPositionFromCharIndex(remove).Y - GetPositionFromCharIndex(0).Y;
                scroll.Y = Math.Max(0, scroll.Y - removedHeight);
                // RichEdit honors read-only for SelectedText replacements, unlike
                // AppendText. Temporarily allow this internal, bounded deletion.
                bool readOnly = ReadOnly;
                try { ReadOnly = false; Select(0, remove); SelectedText = ""; }
                finally { ReadOnly = readOnly; }
            }
            AppendText(text);
            if (follow && length == 0) ShowLatest();
            else
            {
                int start = Math.Max(0, selection - remove);
                int end = Math.Max(start, selection + length - remove);
                Select(start, end - start);
                ScrollPosition = scroll;
            }
        }
        finally
        {
            _updating = false;
            if (redraw) { SendMessage(Handle, 0x000B, 1, 0); Invalidate(); }
        }
    }
    internal void ShowLatest()
    {
        Select(TextLength, 0); ScrollToCaret();
        // ScrollToCaret may preserve a previous horizontal offset on a long line.
        var scroll = ScrollPosition; scroll.X = 0; ScrollPosition = scroll;
    }
    protected override void OnSelectionChanged(EventArgs e)
    {
        base.OnSelectionChanged(e);
        if (!_updating && Focused && SelectionLength > 0) BrowseRequested?.Invoke();
    }
    protected override void WndProc(ref Message m)
    {
        bool browse = !_updating && (m.Msg is 0x0114 or 0x0115 or 0x020A or 0x020E ||
            m.Msg == 0x0100 && (Keys)m.WParam.ToInt32() is Keys.PageUp or Keys.Home or Keys.Up or Keys.Left);
        base.WndProc(ref m);
        if (browse) BrowseRequested?.Invoke();
    }
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendPoint(nint window, int message, nint wParam, ref Point point);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);
}
