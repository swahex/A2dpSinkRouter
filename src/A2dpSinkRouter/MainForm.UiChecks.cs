using System.Runtime.InteropServices;
using System.Text.Json;

namespace A2dpSinkRouter;

internal sealed partial class MainForm
{
    // Explicit, device-free preview checks. Never run in the user's live session.
    internal void CheckPreviewInteraction(string path)
    {
        if (!_preview) throw new InvalidOperationException("UI checks require preview mode.");
        var checks = new List<string>();
        void Require(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            checks.Add(name);
        }
        Size original = Size;
        SetPage(false); Size = new(1024, 720); Application.DoEvents(); LayoutCards();
        Require(!_viewport.VerticalScroll.Visible && !_viewport.HorizontalScroll.Visible &&
            _cards.All(c => c.Bottom <= _viewport.ClientSize.Height),
            $"The full routing page fits in a 1024 by 720 window without scrolling (viewport={_viewport.ClientSize}, extent={_viewport.AutoScrollMinSize}, header={_header.Height}, footer={_footer.Height}, cards={string.Join(';', _cards.Select(c => c.Bounds))})");
        SetPage(false); Size = new(480, 560); Application.DoEvents(); LayoutCards();
        Require(Width == 480 && _twoColumns == false && _cards.All(c => c.Width <= S(520)) && !_viewport.HorizontalScroll.Visible,
            "Single-column mode supports a 480-wide window without horizontal scrolling");
        Require(!_footerHint.Bounds.IntersectsWith(_action.Bounds),
            "Narrow footer stacks its hint above the routing action button");
        Require(_helpMenu.Bounds.Right <= _topBar.Items[^1].Bounds.Left,
            "Top bar menus fit beside the status badge at 480 px width");
        _viewport.ScrollToY(0);
        int selected = _phones.SelectedIndex;
        SendUiMessage(_phones.Handle, 0x020A, (nint)(-120 << 16), 0);
        Require(_phones.SelectedIndex == selected && _viewport.AutoScrollPosition.Y < 0,
            "Closed device selector forwards the wheel to the page without changing selection");
        _viewport.ScrollToY(int.MaxValue);
        Require(_cards[^1].Bottom <= _viewport.ClientSize.Height + 1,
            "Vertical scrolling reaches the complete final card");
        foreach (int width in new[] { 1120, 480, 640, 720, 980, 1400, 760 })
        {
            Size = new(width, 600); Application.DoEvents(); LayoutCards();
            int y = -_viewport.AutoScrollPosition.Y;
            Require(!_viewport.HorizontalScroll.Visible && y >= 0 &&
                y <= Math.Max(0, _viewport.AutoScrollMinSize.Height - _viewport.ClientSize.Height),
                $"Scrolled layout remains within its new bounds after resizing to {width}");
        }

        Size = new(480, 560); SetPage(true); Application.DoEvents();
        Require(_log.ClientSize.Height >= 60, "Narrow log page retains a usable reading area");
        _logWrap.Checked = false; _logFollow.Checked = false;
        string longLine = new('W', 240);
        _log.Text = string.Join(Environment.NewLine, Enumerable.Range(0, 400).Select(i => $"[{i:D4}] 中文 / Audio diagnostics: {longLine}"));
        _log.Select(_log.GetFirstCharIndexFromLine(20) + 4, 12);
        _log.ScrollPosition = new(160, 200);
        Application.DoEvents();
        var before = _log.ScrollPosition;
        int selectionStart = _log.SelectionStart, selectionLength = _log.SelectionLength;
        string selectedText = _log.SelectedText;
        Require(before.X > 0 && before.Y > 0, "Unwrapped logs support horizontal and vertical scrolling");
        _log.AppendEntry(Environment.NewLine + "An incoming entry must not interrupt reading.", false);
        Require(_log.ScrollPosition == before && _log.SelectionStart == selectionStart &&
            _log.SelectionLength == selectionLength && _log.SelectedText == selectedText,
            "Appending while paused preserves both scroll axes and the selected text");
        _log.AppendEntry(Environment.NewLine + "A selection takes priority over follow mode.", true);
        Require(_log.SelectedText == selectedText && _log.ScrollPosition == before,
            "Incoming entries preserve a text selection even when follow was enabled");
        _logFollow.Checked = true;
        Require(_log.SelectionStart == _log.TextLength && _log.SelectionLength == 0 && _log.ScrollPosition.X == 0,
            "Re-enabling Follow latest reaches the tail and resets horizontal scrolling");
        SendUiMessage(_log.Handle, 0x020A, (nint)(120 << 16), 0);
        Require(!_logFollow.Checked, "Manual log scrolling pauses follow mode");
        _logWrap.Checked = true;
        Require(_log.WordWrap && _log.ScrollPosition.X == 0, "Wrapping restores a readable width without horizontal scrolling");

        _log.Text = string.Join(Environment.NewLine, Enumerable.Range(0, 1000).Select(i => $"[{i:D4}] {longLine}"));
        _log.Select(_log.TextLength - 100, 20);
        selectedText = _log.SelectedText;
        _log.AppendEntry(Environment.NewLine + "After bounded log trimming", false);
        Require(_log.TextLength < 85_000 && _log.SelectedText == selectedText && _log.ReadOnly,
            $"Bounded log trimming preserves a surviving text selection (length={_log.TextLength}, selection={_log.SelectionStart}/{_log.SelectionLength}, expected={selectedText.Length}, actual={_log.SelectedText.Length})");

        Size = original; _logWrap.Checked = true; _logFollow.Checked = true;
        PopulatePreview(); SetPage(false); Application.DoEvents(); LayoutCards();
        File.WriteAllText(path, JsonSerializer.Serialize(new { Checks = checks }, new JsonSerializerOptions { WriteIndented = true }));
    }
    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendUiMessage(nint window, int message, nint wParam, nint lParam);
}
