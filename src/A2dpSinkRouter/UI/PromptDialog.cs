using System.Runtime.InteropServices;

namespace A2dpSinkRouter.UI;

internal sealed record PromptAction(string Id, string Text, ButtonTone Tone = ButtonTone.Secondary, bool IsDefault = false, bool IsCancel = false);

internal sealed class PromptDialog : Form
{
    public string? SelectedActionId { get; private set; }

    private PromptDialog(string windowTitle, string heading, string message, PromptAction[] actions)
    {
        Text = windowTitle;
        AutoScaleDimensions = new(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Font = new("Segoe UI", 10);
        BackColor = Theme.Surface;
        ForeColor = Theme.Ink;

        int S(int value) => (int)Math.Round(value * DeviceDpi / 96f);
        int contentWidth = S(420);

        var root = new TableLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new(S(24)),
            BackColor = Theme.Surface
        };
        root.ColumnStyles.Add(new(SizeType.Absolute, contentWidth));

        var headingLabel = new Label
        {
            Text = heading,
            AutoSize = true,
            MaximumSize = new(contentWidth, 0),
            Font = new("Segoe UI", 12, FontStyle.Bold),
            ForeColor = Theme.Ink,
            Margin = new(0, 0, 0, S(10))
        };
        var bodyLabel = new Label
        {
            Text = message,
            AutoSize = true,
            MaximumSize = new(contentWidth, 0),
            Font = new("Segoe UI", 9.5f),
            ForeColor = Theme.Muted,
            Margin = new(0, 0, 0, S(20))
        };
        var buttonFlow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Dock = DockStyle.Top,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = true,
            Margin = Padding.Empty
        };

        // Add in reverse so RightToLeft shows primary action on the far right (or first in reading order on left).
        foreach (var action in actions)
        {
            var button = new AppButton
            {
                Text = action.Text,
                Tone = action.Tone,
                Margin = new(S(8), 0, 0, S(4))
            };
            button.Click += (_, _) =>
            {
                SelectedActionId = action.Id;
                DialogResult = DialogResult.OK;
                Close();
            };
            buttonFlow.Controls.Add(button);
            if (action.IsDefault) AcceptButton = button;
            if (action.IsCancel) CancelButton = button;
        }

        root.Controls.Add(headingLabel, 0, 0);
        root.Controls.Add(bodyLabel, 0, 1);
        root.Controls.Add(buttonFlow, 0, 2);
        Controls.Add(root);

        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;

        using var stream = typeof(PromptDialog).Assembly.GetManifestResourceStream("App.Icon")!;
        using var icon = new Icon(stream);
        Icon = (Icon)icon.Clone();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = Theme.Dark ? 1 : 0;
        if (DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)) != 0)
            DwmSetWindowAttribute(Handle, 19, ref dark, sizeof(int));
    }

    public static string? ShowPrompt(IWin32Window owner, string windowTitle, string heading, string message, params PromptAction[] actions)
    {
        using var dialog = new PromptDialog(windowTitle, heading, message, actions);
        dialog.ShowDialog(owner);
        return dialog.SelectedActionId;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
