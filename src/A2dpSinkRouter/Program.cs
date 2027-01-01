namespace A2dpSinkRouter;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] is "--render-preview" or "--render-language-preview")
        {
            // Preview checks run without the normal message loop/error dialog.
            // Let UI callback exceptions reach this boundary as test failures too.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            try
            {
                ApplicationConfiguration.Initialize();
                RenderPreview(args);
            }
            catch (Exception ex)
            {
                Environment.ExitCode = 1;
                Console.Error.WriteLine(ex);
                try
                {
                    if (args.Length >= 2) File.WriteAllText(Path.GetFullPath(args[1]) + ".error.txt", ex.ToString());
                }
                catch (Exception reportError) { Console.Error.WriteLine($"Could not write preview error report: {reportError.Message}"); }
            }
            return;
        }
        ApplicationConfiguration.Initialize();
        RunApplication();
    }

    private static void RenderPreview(string[] args)
    {
        if (args.Length < 2) throw new ArgumentException("Preview mode requires an output image path.");
        if (args[0] == "--render-language-preview")
        {
            using var language = new UI.LanguageDialog { Opacity = 0, ShowInTaskbar = false };
            language.Show(); Application.DoEvents();
            using var bitmap = new Bitmap(language.Width, language.Height);
            language.DrawToBitmap(bitmap, new Rectangle(Point.Empty, language.Size));
            bitmap.Save(Path.GetFullPath(args[1]), System.Drawing.Imaging.ImageFormat.Png);
            return;
        }
        if (args[0] == "--render-preview")
        {
            string language = args.Length > 2 ? args[2] : "zh-CN";
            int width = args.Length > 3 ? int.Parse(args[3]) : 1024;
            int height = args.Length > 4 ? int.Parse(args[4]) : 720;
            string? titleOverride = null;
            Size? canvasSize = null;
            for (int i = 5; i < args.Length; i++)
            {
                if (args[i] == "--title" && i + 1 < args.Length) { titleOverride = args[++i]; }
                else if (args[i] == "--canvas" && i + 2 < args.Length)
                {
                    canvasSize = new Size(int.Parse(args[++i]), int.Parse(args[++i]));
                }
            }
            using var preview = new MainForm(true, language) { ShowInTaskbar = false, Opacity = 0, StartPosition = FormStartPosition.Manual, Location = new(-20000, -20000), Size = new(width, height) };
            try
            {
                preview.Show(); Application.DoEvents();
                if (!string.IsNullOrWhiteSpace(titleOverride)) preview.SetPreviewTitle(titleOverride);
                if (args.Contains("--dark")) preview.ChangeAppearance(true);
                if (args.Contains("--switch-theme")) { preview.ChangeAppearance(!UI.Theme.Dark); preview.ChangeAppearance(!UI.Theme.Dark); }
                if (args.Contains("--switch-language")) preview.SwitchPreviewLanguage(language == "en-US" ? "zh-CN" : "en-US");
                if (args.Contains("--live")) preview.ApplyLivePreviewState();
                if (args.Contains("--lock-selectors")) preview.LockSelectorsForPreview();
                if (args.Contains("--resize-check")) preview.CheckPreviewResize(Path.GetFullPath(args[1]) + ".resize.json");
                if (args.Contains("--interaction-check")) preview.CheckPreviewInteraction(Path.GetFullPath(args[1]) + ".interaction.json");
                preview.RenderPreview(Path.GetFullPath(args[1]), args.Contains("--logs"), args.Contains("--bottom"), canvasSize);
            }
            finally { preview.DisposePreview(); }
        }
    }

    private static void RunApplication()
    {
        try { Infrastructure.UiText.Language = Infrastructure.Settings.Load().Language; } catch { }
        using var singleton = new Mutex(true, @"Local\A2dpSinkRouter", out bool first);
        if (!first)
        {
            MessageBox.Show(Infrastructure.UiText.T("程序已在运行，请从系统托盘打开。", "The app is already running. Open it from the system tray."), "A2DP Sink Router");
            return;
        }
        if (!File.Exists(Path.Combine(Infrastructure.Settings.DirectoryPath, "settings.json")))
        {
            using var language = new UI.LanguageDialog();
            if (language.ShowDialog() != DialogResult.OK) return;
            var settings = new Infrastructure.Settings { Language = language.SelectedLanguage };
            try { settings.Save(); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "A2DP Sink Router"); return; }
            Infrastructure.UiText.Language = settings.Language;
        }
        Application.ThreadException += (_, e) => MessageBox.Show(Infrastructure.UiText.Engine(e.Exception.Message), Infrastructure.UiText.T("操作失败", "Operation failed"));
        Application.Run(new MainForm());
    }
}
