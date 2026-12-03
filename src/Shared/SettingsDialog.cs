using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

internal sealed class SettingsDialogOptions
{
    public string ClientLabelEn { get; set; }
    public string ClientLabelZh { get; set; }
    public string DetectedClientPath { get; set; }
    public bool ShowCliPath { get; set; }
    public string DetectedCliPath { get; set; }
    public bool ShowCustomLauncher { get; set; }
}

internal static class SettingsDialog
{
    public static bool Show(Window owner, SettingsStore store, SettingsDialogOptions options)
    {
        var draft = store.Current.Clone();
        var dlg = CommonDialogs.CreateDialogShell(owner, I18n.T("Settings", "设置"), 550);
        dlg.MaxHeight = Math.Max(460, SystemParameters.WorkArea.Height - 40);

        var outer = new Grid { Margin = new Thickness(22, 18, 22, 18) };
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new TextBlock
        {
            Text = I18n.T("Switcher Settings", "切换器设置"),
            FontSize = 15.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiTheme.InkPrimary,
            Margin = new Thickness(0, 0, 0, 12)
        };
        Grid.SetRow(header, 0);
        outer.Children.Add(header);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 210),
            Padding = new Thickness(0, 0, 4, 0)
        };
        var root = new StackPanel();

        // Row 1: Language & Proxy Mode side by side
        var topRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var langPanel = new StackPanel();
        langPanel.Children.Add(MakeLabel(I18n.T("Interface Language", "界面语言")));
        var langCombo = new ComboBox { Height = 32, FontSize = 12.5, Padding = new Thickness(8, 4, 8, 4) };
        langCombo.Items.Add(I18n.T("Auto (System Language)", "自动跟随系统"));
        langCombo.Items.Add("English");
        langCombo.Items.Add("简体中文");
        UiLanguage curLang = I18n.ParseLanguage(draft.Language);
        langCombo.SelectedIndex = curLang == UiLanguage.English ? 1 : (curLang == UiLanguage.Chinese ? 2 : 0);
        langPanel.Children.Add(langCombo);
        Grid.SetColumn(langPanel, 0);
        topRow.Children.Add(langPanel);

        var proxyModePanel = new StackPanel();
        proxyModePanel.Children.Add(MakeLabel(I18n.T("Network Proxy Mode", "网络代理模式")));
        var proxyCombo = new ComboBox { Height = 32, FontSize = 12.5, Padding = new Thickness(8, 4, 8, 4) };
        proxyCombo.Items.Add(I18n.T("Direct (No Proxy)", "直连（无代理）"));
        proxyCombo.Items.Add(I18n.T("System / Env Proxy", "跟随系统/环境代理"));
        proxyCombo.Items.Add(I18n.T("Custom HTTP/HTTPS Proxy", "自定义 HTTP/HTTPS 代理"));
        ProxyMode curProxy = SettingsStore.ParseProxyMode(draft.ProxyMode);
        proxyCombo.SelectedIndex = curProxy == ProxyMode.System ? 1 : (curProxy == ProxyMode.Custom ? 2 : 0);
        proxyModePanel.Children.Add(proxyCombo);
        Grid.SetColumn(proxyModePanel, 2);
        topRow.Children.Add(proxyModePanel);

        root.Children.Add(topRow);

        // Custom proxy URL
        root.Children.Add(MakeLabel(I18n.T("Custom Proxy URL (http/https only, no user:pass@)", "自定义代理地址（仅 http/https，不含账号密码）")));
        var proxyBox = MakeInput(draft.CustomProxyUrl);
        proxyBox.IsEnabled = proxyCombo.SelectedIndex == 2;
        proxyBox.Margin = new Thickness(0, 0, 0, 12);
        proxyCombo.SelectionChanged += (s, e) => { proxyBox.IsEnabled = proxyCombo.SelectedIndex == 2; };
        root.Children.Add(proxyBox);

        // Client executable override
        string clientTitle = I18n.T(
            (options.ClientLabelEn ?? "Client Executable") + " (Optional override)",
            (options.ClientLabelZh ?? "客户端可执行文件") + "（留空自动探测）");
        root.Children.Add(MakeLabel(clientTitle));
        TextBox clientBox;
        root.Children.Add(MakeBrowseRow(draft.ClientExecutablePath, "Executable (*.exe)|*.exe|All Files (*.*)|*.*", out clientBox));
        string detectedClient = String.IsNullOrEmpty(options.DetectedClientPath)
            ? I18n.T("Auto-detected: Not found yet", "自动探测：暂未检测到默认路径")
            : I18n.T("Auto-detected: ", "自动探测：") + options.DetectedClientPath;
        root.Children.Add(MakeHint(detectedClient));

        // Optional Codex CLI path override
        TextBox cliBox = null;
        if (options.ShowCliPath)
        {
            root.Children.Add(MakeLabel(I18n.T("Codex CLI Path (codex.exe, optional override)", "Codex CLI 路径（codex.exe，留空自动探测）")));
            root.Children.Add(MakeBrowseRow(draft.CliExecutablePath, "codex.exe|codex.exe|Executable (*.exe)|*.exe|All Files (*.*)|*.*", out cliBox));
            string detectedCli = String.IsNullOrEmpty(options.DetectedCliPath)
                ? I18n.T("Auto-detected: Not found yet", "自动探测：暂未检测到默认路径")
                : I18n.T("Auto-detected: ", "自动探测：") + options.DetectedCliPath;
            root.Children.Add(MakeHint(detectedCli));
        }

        // Optional Custom Launcher
        TextBox launcherBox = null;
        TextBox launcherArgsBox = null;
        if (options.ShowCustomLauncher)
        {
            root.Children.Add(MakeLabel(I18n.T("Custom Launcher Script / EXE (Optional, overrides direct launch)", "自定义启动器 / 脚本（可选，填写后优先调用）")));
            root.Children.Add(MakeBrowseRow(draft.CustomLauncherPath, "Launchers (*.exe;*.ps1;*.cmd;*.bat)|*.exe;*.ps1;*.cmd;*.bat|All Files (*.*)|*.*", out launcherBox));
            launcherArgsBox = MakeInput(draft.CustomLauncherArgs);
            launcherArgsBox.ToolTip = I18n.T("Optional arguments passed to the custom launcher (.cmd/.bat uses cmd.exe semantics)", "传给自定义启动器的可选命令行参数（.cmd/.bat 按 cmd.exe 规则解析）");
            launcherArgsBox.Margin = new Thickness(0, 0, 0, 10);
            root.Children.Add(MakeSubLabel(I18n.T("Custom Launcher Arguments (Optional)", "自定义启动器参数（可选）")));
            root.Children.Add(launcherArgsBox);
        }

        // Optional Post-Launch Hook
        root.Children.Add(MakeLabel(I18n.T("Post-Launch Hook (Optional absolute file path, runs after client starts)", "启动后自定义命令（可选完整文件路径，客户端启动后执行）")));
        TextBox hookBox;
        root.Children.Add(MakeBrowseRow(draft.PostLaunchCommand, "Executables & Scripts (*.exe;*.ps1;*.cmd;*.bat;*.vbs)|*.exe;*.ps1;*.cmd;*.bat;*.vbs|All Files (*.*)|*.*", out hookBox));
        root.Children.Add(MakeSubLabel(I18n.T("Post-Launch Hook Arguments (Optional)", "启动后命令参数（可选）")));
        var hookArgsBox = MakeInput(draft.PostLaunchArgs);
        hookArgsBox.Margin = new Thickness(0, 0, 0, 6);
        root.Children.Add(hookArgsBox);

        scroll.Content = root;
        Grid.SetRow(scroll, 1);
        outer.Children.Add(scroll);

        // Pinned footer: error + buttons
        var footerPanel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var errText = new TextBlock
        {
            FontSize = 11.8,
            Foreground = UiTheme.DangerText,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 8)
        };
        if (store.HasLoadError)
        {
            errText.Text = store.LoadError;
            errText.Visibility = Visibility.Visible;
        }
        footerPanel.Children.Add(errText);

        var footerRow = new Grid();
        footerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var resetBtn = UiTheme.MakeSecondaryButton(I18n.T("Reset Defaults", "恢复默认"), 32, 12);
        resetBtn.HorizontalAlignment = HorizontalAlignment.Left;
        resetBtn.Click += (s, e) =>
        {
            langCombo.SelectedIndex = 0;
            proxyCombo.SelectedIndex = 0;
            proxyBox.Text = "";
            clientBox.Text = "";
            if (cliBox != null) cliBox.Text = "";
            if (launcherBox != null) launcherBox.Text = "";
            if (launcherArgsBox != null) launcherArgsBox.Text = "";
            hookBox.Text = "";
            hookArgsBox.Text = "";
            errText.Visibility = Visibility.Collapsed;
        };
        Grid.SetColumn(resetBtn, 0);
        footerRow.Children.Add(resetBtn);

        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        var cancelBtn = UiTheme.MakeSecondaryButton(I18n.T("Cancel", "取消"), 32, 15);
        cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        cancelBtn.IsCancel = true;
        cancelBtn.Click += (s, e) => { dlg.DialogResult = false; };

        var saveBtn = UiTheme.MakePrimaryButton(I18n.T("Save Settings", "保存设置"), 32, 16);
        saveBtn.IsDefault = true;
        saveBtn.Click += (s, e) =>
        {
            var next = new SwitcherSettings
            {
                Language = langCombo.SelectedIndex == 1 ? "en" : (langCombo.SelectedIndex == 2 ? "zh" : "auto"),
                ProxyMode = proxyCombo.SelectedIndex == 1 ? "system" : (proxyCombo.SelectedIndex == 2 ? "custom" : "none"),
                CustomProxyUrl = proxyBox.Text,
                ClientExecutablePath = clientBox.Text,
                CliExecutablePath = cliBox == null ? "" : cliBox.Text,
                CustomLauncherPath = launcherBox == null ? "" : launcherBox.Text,
                CustomLauncherArgs = launcherArgsBox == null ? "" : launcherArgsBox.Text,
                PostLaunchCommand = hookBox.Text,
                PostLaunchArgs = hookArgsBox.Text
            };
            try
            {
                store.Save(next);
                I18n.SetLanguage(store.Current.Language);
                dlg.DialogResult = true;
            }
            catch (SwitchError ex)
            {
                errText.Text = ex.Message;
                errText.Visibility = Visibility.Visible;
            }
            catch (Exception)
            {
                errText.Text = I18n.T("Failed to save settings.", "保存设置失败。");
                errText.Visibility = Visibility.Visible;
            }
        };
        actions.Children.Add(cancelBtn);
        actions.Children.Add(saveBtn);
        Grid.SetColumn(actions, 1);
        footerRow.Children.Add(actions);

        footerPanel.Children.Add(footerRow);
        Grid.SetRow(footerPanel, 2);
        outer.Children.Add(footerPanel);

        dlg.Content = outer;
        return dlg.ShowDialog() == true;
    }

    private static TextBlock MakeLabel(string text)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Foreground = UiTheme.InkPrimary,
            Margin = new Thickness(0, 0, 0, 4)
        };
    }

    private static TextBlock MakeSubLabel(string text)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = 11.2,
            Foreground = UiTheme.InkSecondary,
            Margin = new Thickness(0, 4, 0, 3)
        };
    }

    private static TextBlock MakeHint(string text)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = 11,
            Foreground = UiTheme.InkMuted,
            TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = text,
            Margin = new Thickness(0, 3, 0, 10)
        };
    }

    private static TextBox MakeInput(string initial)
    {
        return new TextBox
        {
            Text = initial ?? "",
            Height = 31,
            FontSize = 12.2,
            Padding = new Thickness(8, 4, 8, 4),
            BorderBrush = UiTheme.StrongBorder,
            BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center
        };
    }

    private static UIElement MakeBrowseRow(string initial, string filter, out TextBox box)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var input = MakeInput(initial);
        Grid.SetColumn(input, 0);
        grid.Children.Add(input);

        var browse = UiTheme.MakeSecondaryButton(I18n.T("Browse…", "浏览…"), 31, 10);
        browse.Margin = new Thickness(7, 0, 0, 0);
        browse.Click += (s, e) =>
        {
            var ofd = new OpenFileDialog
            {
                Filter = filter,
                CheckFileExists = true
            };
            try
            {
                if (!String.IsNullOrWhiteSpace(input.Text) && Directory.Exists(Path.GetDirectoryName(input.Text)))
                    ofd.InitialDirectory = Path.GetDirectoryName(input.Text);
            }
            catch { }
            if (ofd.ShowDialog() == true)
                input.Text = ofd.FileName;
        };
        Grid.SetColumn(browse, 1);
        grid.Children.Add(browse);

        box = input;
        return grid;
    }
}
