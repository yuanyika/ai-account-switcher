using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

internal sealed class MainWindow : Window
{
    private readonly AccountVault vault;
    private readonly SettingsStore settings;
    private readonly CodexLocal codex;
    private readonly DispatcherTimer pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };

    private readonly Dictionary<string, AccountMetadata> metadataByKey = new Dictionary<string, AccountMetadata>(StringComparer.Ordinal);
    private readonly Dictionary<string, string> quotaErrorByKey = new Dictionary<string, string>(StringComparer.Ordinal);
    private readonly HashSet<string> queryingKeys = new HashSet<string>(StringComparer.Ordinal);

    private readonly TextBlock headerTitleText = new TextBlock();
    private readonly TextBlock currentAccountText = new TextBlock();
    private readonly Border clientStatusPill = new Border();
    private readonly Ellipse clientStatusDot = new Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
    private readonly TextBlock clientStatusLabel = new TextBlock { FontSize = 12, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button clientQuickActionBtn;
    private readonly Button settingsBtn;

    private readonly Border settingsErrorBanner = new Border();
    private readonly TextBlock settingsErrorText = new TextBlock();
    private readonly Border unsavedBanner = new Border();
    private readonly TextBlock unsavedBannerText = new TextBlock();
    private readonly Button saveNowBtn;
    private readonly Border recoveryBanner = new Border();
    private readonly TextBlock recoveryBannerText = new TextBlock();
    private readonly TextBlock recoverySubText = new TextBlock();
    private readonly Button rollbackBtn;
    private readonly Button dismissBtn;
    private readonly Border busyBanner = new Border();
    private readonly TextBlock busyBannerText = new TextBlock();
    private readonly Button busyCancelBtn;

    private readonly TextBlock accountsHeaderText = new TextBlock();
    private readonly TextBlock toolbarHintText = new TextBlock();
    private readonly Button queryAllBtn;
    private readonly Button addAccountBtn;
    private readonly Button saveCurrentBtn;
    private readonly Button refreshBtn;

    private readonly StackPanel cardsPanel = new StackPanel();
    private readonly TextBlock footerStatusText = new TextBlock();
    private readonly TextBlock securityNoteText = new TextBlock();

    private CancellationTokenSource activeOperation;
    private bool busy;
    private bool closeRequested;
    private bool pollingInFlight;
    private int stateGeneration;
    private bool previewMode;
    private Account activeAccount;
    private string activeReadError;
    private PendingSwitch pendingSwitch;
    private ClientStatus clientStatus = new ClientStatus();
    private List<Account> savedAccounts = new List<Account>();
    private DateTime observedAuthWrite;
    private DateTime observedRecoveryWrite;
    private string activeKey { get { return activeAccount == null ? null : activeAccount.Key; } }

    public MainWindow(AccountVault accountVault, SettingsStore settingsStore, bool isPreview = false)
    {
        UiTheme.UseEmeraldPalette();
        vault = accountVault;
        settings = settingsStore;
        codex = new CodexLocal(vault, settings);
        previewMode = isPreview;

        Width = 840;
        Height = 650;
        MinWidth = 760;
        MinHeight = 520;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = UiTheme.CanvasBg;
        FontFamily = UiTheme.DefaultFont;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
        TryLoadWindowIcon();

        clientQuickActionBtn = UiTheme.MakeTintedButton("", UiTheme.SurfaceBg, UiTheme.SubtleBg, UiTheme.StrongBorder, UiTheme.InkPrimary, 28, 10);
        clientQuickActionBtn.FontSize = 11.5;
        clientQuickActionBtn.Margin = new Thickness(8, 0, 0, 0);
        clientQuickActionBtn.Click += (s, e) => OnClientQuickAction();

        settingsBtn = UiTheme.MakeSecondaryButton("", 28, 10);
        settingsBtn.FontSize = 11.5;
        settingsBtn.Margin = new Thickness(8, 0, 0, 0);
        settingsBtn.Click += (s, e) => OnOpenSettings();

        saveNowBtn = UiTheme.MakeTintedButton("", UiTheme.SurfaceBg, UiTheme.InfoBg, UiTheme.InfoBorder, UiTheme.InfoText, 27, 12);
        saveNowBtn.FontSize = 11.5;
        saveNowBtn.Margin = new Thickness(10, 0, 0, 0);
        saveNowBtn.Click += (s, e) => RunOperation(I18n.T("Saving active login…", "正在保存当前登录…"), SaveCurrentAsync, false);

        rollbackBtn = UiTheme.MakeTintedButton("", UiTheme.SurfaceBg, UiTheme.AccentSoftBg, UiTheme.AccentSoftBorder, UiTheme.Accent, 26, 10);
        rollbackBtn.FontSize = 11.5;
        rollbackBtn.Click += (s, e) => RunOperation(I18n.T("Rolling back last switch…", "正在撤回上次切换…"), RestoreLastSwitchAsync, true);

        dismissBtn = UiTheme.MakeTintedButton("", UiTheme.AccentSoftBg, UiTheme.SurfaceBg, UiTheme.AccentSoftBorder, UiTheme.InkSecondary, 26, 9);
        dismissBtn.FontSize = 11.5;
        dismissBtn.Margin = new Thickness(6, 0, 0, 0);
        dismissBtn.Click += (s, e) => RunOperation(I18n.T("Dismissing backup notice…", "正在清除备份提示…"), DismissRecoveryAsync, false);

        busyCancelBtn = UiTheme.MakeSecondaryButton("", 26, 12);
        busyCancelBtn.FontSize = 11.5;
        busyCancelBtn.Click += (s, e) =>
        {
            if (activeOperation != null)
            {
                busyBannerText.Text = I18n.T("Cancelling current operation…", "正在取消当前操作…");
                activeOperation.Cancel();
            }
        };

        queryAllBtn = UiTheme.MakeSecondaryButton("", 30, 12);
        queryAllBtn.Click += (s, e) => RunOperation(I18n.T("Refreshing quotas for all accounts…", "正在刷新全部账号额度…"), RefreshAllQuotasAsync, true);

        addAccountBtn = UiTheme.MakeSecondaryButton("", 30, 12);
        addAccountBtn.Click += (s, e) => RunOperation(I18n.T("Opening official browser sign-in…", "正在打开官方登录页…"), AddOrReloginAccountAsync, true);

        saveCurrentBtn = UiTheme.MakeSecondaryButton("", 30, 11);
        saveCurrentBtn.Click += (s, e) => RunOperation(I18n.T("Saving active login…", "正在保存当前登录…"), SaveCurrentAsync, false);

        refreshBtn = UiTheme.MakeSecondaryButton("", 30, 10);
        refreshBtn.Click += (s, e) => RunOperation(I18n.T("Refreshing status…", "正在刷新状态…"), ManualRefreshAsync, false);

        Content = BuildLayout();
        ApplyStaticLocalization();
        SetFooter(I18n.T(
            "Ready · Switch directly between saved workspaces with non-blocking rollback.",
            "就绪 · 切换后退出客户端即可直接切到下一账号，支持一键撤回。"), UiTheme.InkSecondary);

        pollTimer.Tick += (s, e) => TriggerBackgroundPoll();
        Loaded += (s, e) =>
        {
            if (!previewMode)
            {
                ReloadSnapshotSync(true);
                pollTimer.Start();
            }
        };
        Closed += (s, e) => pollTimer.Stop();
        Closing += (s, e) =>
        {
            if (!busy) return;
            e.Cancel = true;
            closeRequested = true;
            if (activeOperation != null && !activeOperation.IsCancellationRequested)
                activeOperation.Cancel();
            SetFooter(I18n.T("Waiting for active operation cleanup before closing…", "正在等待当前操作安全收尾后再关闭…"), UiTheme.WarnText);
        };
    }

    private void TryLoadWindowIcon()
    {
        try
        {
            string selfExe = System.Reflection.Assembly.GetExecutingAssembly().Location;
            if (!String.IsNullOrEmpty(selfExe) && File.Exists(selfExe))
            {
                using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(selfExe))
                {
                    if (ico != null)
                    {
                        Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(
                            ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    }
                }
            }
        }
        catch { }
    }

    private void ApplyStaticLocalization()
    {
        FontFamily = UiTheme.DefaultFont;
        Title = I18n.T("ChatGPT / Codex · Account Switcher", "ChatGPT / Codex · 账号切换");
        headerTitleText.Text = I18n.T("ChatGPT / Codex Account Switcher", "ChatGPT / Codex 账号切换");
        settingsBtn.Content = I18n.T("Settings", "设置");
        saveNowBtn.Content = I18n.T("Save Now", "立即保存");
        recoverySubText.Text = I18n.T(
            "Non-blocking backup: switch freely anytime, or click Undo to restore the previous account.",
            "不锁定后续切换，可随时切到任意账号；如需回退原账号可点右侧按钮。");
        rollbackBtn.Content = I18n.T("Undo Last Switch", "撤回上次切换");
        dismissBtn.Content = I18n.T("Dismiss", "忽略");
        dismissBtn.ToolTip = I18n.T("Hide this backup notice (all accounts remain saved in your vault).", "移除本次备份提示（原账号仍保留在账号列表中）");
        busyCancelBtn.Content = I18n.T("Cancel", "取消");
        toolbarHintText.Text = I18n.T("Double-click a card or click Switch", "双击卡片或点右侧按钮即可切换");
        queryAllBtn.Content = I18n.T("Refresh Quotas", "刷新全部额度");
        addAccountBtn.Content = I18n.T("+ Sign In / Add", "+ 添加 / 重登账号");
        saveCurrentBtn.Content = I18n.T("Save Active", "保存当前登录");
        refreshBtn.Content = I18n.T("Refresh", "刷新");
        securityNoteText.Text = I18n.T("DPAPI Local Vault · ", "DPAPI 本机加密 · ") + settings.FormatProxyBadge();
    }

    private UIElement BuildLayout()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Row 0: Header
        var headerBorder = new Border
        {
            Background = UiTheme.SurfaceBg,
            BorderBrush = UiTheme.BorderBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(24, 15, 24, 14)
        };
        var headerGrid = new Grid();
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleStack = new StackPanel();
        headerTitleText.FontSize = 18;
        headerTitleText.FontWeight = FontWeights.Bold;
        headerTitleText.Foreground = UiTheme.InkPrimary;
        titleStack.Children.Add(headerTitleText);

        currentAccountText.FontSize = 12;
        currentAccountText.Foreground = UiTheme.InkSecondary;
        currentAccountText.Margin = new Thickness(0, 4, 12, 0);
        currentAccountText.TextTrimming = TextTrimming.CharacterEllipsis;
        titleStack.Children.Add(currentAccountText);
        Grid.SetColumn(titleStack, 0);
        headerGrid.Children.Add(titleStack);

        var rightHeader = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        clientStatusPill.CornerRadius = new CornerRadius(14);
        clientStatusPill.BorderThickness = new Thickness(1);
        clientStatusPill.Padding = new Thickness(11, 5, 11, 5);
        var pillInner = new StackPanel { Orientation = Orientation.Horizontal };
        pillInner.Children.Add(clientStatusDot);
        pillInner.Children.Add(clientStatusLabel);
        clientStatusPill.Child = pillInner;
        rightHeader.Children.Add(clientStatusPill);
        rightHeader.Children.Add(clientQuickActionBtn);
        rightHeader.Children.Add(settingsBtn);
        Grid.SetColumn(rightHeader, 1);
        headerGrid.Children.Add(rightHeader);

        headerBorder.Child = headerGrid;
        Grid.SetRow(headerBorder, 0);
        root.Children.Add(headerBorder);

        // Row 1: Banners
        var bannerStack = new StackPanel { Margin = new Thickness(24, 0, 24, 0) };

        settingsErrorBanner.Background = UiTheme.DangerBg;
        settingsErrorBanner.BorderBrush = UiTheme.DangerBorder;
        settingsErrorBanner.BorderThickness = new Thickness(1);
        settingsErrorBanner.CornerRadius = new CornerRadius(8);
        settingsErrorBanner.Padding = new Thickness(14, 9, 14, 9);
        settingsErrorBanner.Margin = new Thickness(0, 10, 0, 0);
        settingsErrorBanner.Visibility = Visibility.Collapsed;
        settingsErrorText.FontSize = 12;
        settingsErrorText.Foreground = UiTheme.DangerText;
        settingsErrorText.TextWrapping = TextWrapping.Wrap;
        settingsErrorBanner.Child = settingsErrorText;
        bannerStack.Children.Add(settingsErrorBanner);

        unsavedBanner.Background = UiTheme.InfoBg;
        unsavedBanner.BorderBrush = UiTheme.InfoBorder;
        unsavedBanner.BorderThickness = new Thickness(1);
        unsavedBanner.CornerRadius = new CornerRadius(8);
        unsavedBanner.Padding = new Thickness(14, 9, 12, 9);
        unsavedBanner.Margin = new Thickness(0, 12, 0, 0);
        unsavedBanner.Visibility = Visibility.Collapsed;
        var unsavedGrid = new Grid();
        unsavedGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        unsavedGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        unsavedBannerText.FontSize = 12;
        unsavedBannerText.Foreground = UiTheme.InfoText;
        unsavedBannerText.VerticalAlignment = VerticalAlignment.Center;
        unsavedBannerText.TextWrapping = TextWrapping.Wrap;
        Grid.SetColumn(unsavedBannerText, 0);
        unsavedGrid.Children.Add(unsavedBannerText);
        Grid.SetColumn(saveNowBtn, 1);
        unsavedGrid.Children.Add(saveNowBtn);
        unsavedBanner.Child = unsavedGrid;
        bannerStack.Children.Add(unsavedBanner);

        recoveryBanner.Background = UiTheme.AccentSoftBg;
        recoveryBanner.BorderBrush = UiTheme.AccentSoftBorder;
        recoveryBanner.BorderThickness = new Thickness(1);
        recoveryBanner.CornerRadius = new CornerRadius(8);
        recoveryBanner.Padding = new Thickness(14, 8, 10, 8);
        recoveryBanner.Margin = new Thickness(0, 10, 0, 0);
        recoveryBanner.Visibility = Visibility.Collapsed;
        var recGrid = new Grid();
        recGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        recGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var recLeft = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        recoveryBannerText.FontSize = 12;
        recoveryBannerText.FontWeight = FontWeights.Medium;
        recoveryBannerText.Foreground = UiTheme.Accent;
        recoveryBannerText.TextTrimming = TextTrimming.CharacterEllipsis;
        recLeft.Children.Add(recoveryBannerText);
        recoverySubText.FontSize = 11;
        recoverySubText.Foreground = UiTheme.InkSecondary;
        recoverySubText.Margin = new Thickness(0, 2, 0, 0);
        recLeft.Children.Add(recoverySubText);
        Grid.SetColumn(recLeft, 0);
        recGrid.Children.Add(recLeft);
        var recActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        recActions.Children.Add(rollbackBtn);
        recActions.Children.Add(dismissBtn);
        Grid.SetColumn(recActions, 1);
        recGrid.Children.Add(recActions);
        recoveryBanner.Child = recGrid;
        bannerStack.Children.Add(recoveryBanner);

        busyBanner.Background = UiTheme.IndigoBg;
        busyBanner.BorderBrush = UiTheme.IndigoBorder;
        busyBanner.BorderThickness = new Thickness(1);
        busyBanner.CornerRadius = new CornerRadius(8);
        busyBanner.Padding = new Thickness(14, 8, 10, 8);
        busyBanner.Margin = new Thickness(0, 10, 0, 0);
        busyBanner.Visibility = Visibility.Collapsed;
        var busyGrid = new Grid();
        busyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        busyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var busyLeft = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        busyBannerText.FontSize = 12;
        busyBannerText.Foreground = UiTheme.IndigoText;
        busyBannerText.FontWeight = FontWeights.Medium;
        busyLeft.Children.Add(busyBannerText);
        busyLeft.Children.Add(new ProgressBar
        {
            IsIndeterminate = true,
            Height = 3,
            Margin = new Thickness(0, 5, 12, 0),
            Foreground = UiTheme.Accent,
            Background = UiTheme.IndigoBorder,
            BorderThickness = new Thickness(0)
        });
        Grid.SetColumn(busyLeft, 0);
        busyGrid.Children.Add(busyLeft);
        Grid.SetColumn(busyCancelBtn, 1);
        busyCancelBtn.VerticalAlignment = VerticalAlignment.Center;
        busyGrid.Children.Add(busyCancelBtn);
        busyBanner.Child = busyGrid;
        bannerStack.Children.Add(busyBanner);

        Grid.SetRow(bannerStack, 1);
        root.Children.Add(bannerStack);

        // Row 2: Toolbar
        var toolbarGrid = new Grid { Margin = new Thickness(24, 14, 24, 8) };
        toolbarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolbarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftToolbar = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        leftToolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        leftToolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        accountsHeaderText.FontSize = 13;
        accountsHeaderText.FontWeight = FontWeights.SemiBold;
        accountsHeaderText.Foreground = UiTheme.InkPrimary;
        accountsHeaderText.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(accountsHeaderText, 0);
        leftToolbar.Children.Add(accountsHeaderText);

        toolbarHintText.FontSize = 11.5;
        toolbarHintText.Foreground = UiTheme.InkMuted;
        toolbarHintText.Margin = new Thickness(10, 1, 0, 0);
        toolbarHintText.VerticalAlignment = VerticalAlignment.Center;
        toolbarHintText.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(toolbarHintText, 1);
        leftToolbar.Children.Add(toolbarHintText);
        Grid.SetColumn(leftToolbar, 0);
        toolbarGrid.Children.Add(leftToolbar);

        var rightToolbar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        queryAllBtn.Margin = new Thickness(0, 0, 7, 0);
        addAccountBtn.Margin = new Thickness(0, 0, 7, 0);
        saveCurrentBtn.Margin = new Thickness(0, 0, 7, 0);
        rightToolbar.Children.Add(queryAllBtn);
        rightToolbar.Children.Add(addAccountBtn);
        rightToolbar.Children.Add(saveCurrentBtn);
        rightToolbar.Children.Add(refreshBtn);
        Grid.SetColumn(rightToolbar, 1);
        toolbarGrid.Children.Add(rightToolbar);

        Grid.SetRow(toolbarGrid, 2);
        root.Children.Add(toolbarGrid);

        // Row 3: Scrollable Account Cards
        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Padding = new Thickness(24, 2, 24, 10)
        };
        scroll.Content = cardsPanel;
        Grid.SetRow(scroll, 3);
        root.Children.Add(scroll);

        // Row 4: Footer
        var footerBorder = new Border
        {
            Background = UiTheme.SurfaceBg,
            BorderBrush = UiTheme.BorderBrush,
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(24, 9, 24, 9)
        };
        var footerGrid = new Grid();
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footerStatusText.FontSize = 11.8;
        footerStatusText.Foreground = UiTheme.InkSecondary;
        footerStatusText.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(footerStatusText, 0);
        footerGrid.Children.Add(footerStatusText);

        securityNoteText.FontSize = 11;
        securityNoteText.Foreground = UiTheme.InkMuted;
        securityNoteText.Margin = new Thickness(12, 0, 0, 0);
        securityNoteText.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(securityNoteText, 1);
        footerGrid.Children.Add(securityNoteText);

        footerBorder.Child = footerGrid;
        Grid.SetRow(footerBorder, 4);
        root.Children.Add(footerBorder);

        return root;
    }

    private sealed class SnapshotState
    {
        public Account ActiveAccount;
        public string ActiveReadError;
        public PendingSwitch Pending;
        public ClientStatus Client;
        public List<Account> Accounts;
        public Dictionary<string, AccountMetadata> Metadata;
        public int Unreadable;
        public DateTime AuthWrite;
        public DateTime RecoveryWrite;
    }

    private SnapshotState CollectState(bool allowSyncActive)
    {
        var state = new SnapshotState
        {
            AuthWrite = File.Exists(vault.ActivePath) ? File.GetLastWriteTimeUtc(vault.ActivePath) : DateTime.MinValue,
            RecoveryWrite = vault.RecoveryWriteUtc,
            Client = previewMode ? new ClientStatus { State = ClientState.Idle } : codex.GetClientStatus(),
            Accounts = new List<Account>(),
            Metadata = vault.LoadAllMetadata()
        };

        try
        {
            codex.CheckStorageMode();
            byte[] authBytes = AccountVault.ReadAuth(vault.ActivePath);
            try
            {
                state.ActiveAccount = Account.Parse(authBytes);
                if (allowSyncActive && !previewMode)
                {
                    try { vault.SyncActiveIfSaved(authBytes); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    catch (SwitchError) { }
                }
            }
            finally { SecurityPrimitives.ZeroBytes(authBytes); }
        }
        catch (SwitchError error)
        {
            state.ActiveReadError = error.Message;
        }

        if (vault.HasRecovery)
        {
            try { state.Pending = vault.DescribePending(state.ActiveAccount == null ? null : state.ActiveAccount.Key); }
            catch { }
        }

        int unreadable;
        state.Accounts = vault.List(out unreadable);
        state.Unreadable = unreadable;
        return state;
    }

    public void ReloadSnapshotSync(bool allowSyncActive = false)
    {
        try
        {
            stateGeneration++;
            ApplyState(CollectState(allowSyncActive));
        }
        catch (SwitchError error)
        {
            SetFooter(error.Message, UiTheme.DangerText);
        }
        catch (Exception)
        {
            SetFooter(I18n.T(
                "Unable to read local vault state. Check folder permissions.",
                "无法读取本机保存状态，请检查账号目录权限。"), UiTheme.DangerText);
        }
    }

    private async Task ReloadSnapshotAsync(bool allowSyncActive = false)
    {
        int gen = ++stateGeneration;
        var state = await Task.Run(() => CollectState(allowSyncActive));
        if (gen == stateGeneration)
            ApplyState(state);
    }

    private void ApplyState(SnapshotState state)
    {
        observedAuthWrite = state.AuthWrite;
        observedRecoveryWrite = state.RecoveryWrite;
        clientStatus = state.Client ?? new ClientStatus();
        activeAccount = state.ActiveAccount;
        activeReadError = state.ActiveReadError;
        pendingSwitch = state.Pending;
        savedAccounts = state.Accounts ?? new List<Account>();

        metadataByKey.Clear();
        if (state.Metadata != null)
            foreach (var kv in state.Metadata)
                metadataByKey[kv.Key] = kv.Value;

        if (state.Unreadable > 0)
        {
            SetFooter(I18n.F(
                "{0} vault backup(s) could not be decrypted. Use '+ Sign In / Add' to re-enroll.",
                "有 {0} 个账号备份无法解密，可通过「+ 添加 / 重登账号」重新录入。", state.Unreadable), UiTheme.WarnText);
        }

        RenderAll();
    }

    private async void TriggerBackgroundPoll()
    {
        if (busy || pollingInFlight || !IsVisible || WindowState == WindowState.Minimized) return;
        pollingInFlight = true;
        int capturedGen = stateGeneration;
        try
        {
            var probe = await Task.Run(() =>
            {
                DateTime authWrite = File.Exists(vault.ActivePath) ? File.GetLastWriteTimeUtc(vault.ActivePath) : DateTime.MinValue;
                DateTime recWrite = vault.RecoveryWriteUtc;
                ClientStatus status = codex.GetClientStatus();
                return Tuple.Create(authWrite, recWrite, status);
            });

            if (busy || capturedGen != stateGeneration) return;
            bool changed = probe.Item1 != observedAuthWrite
                || probe.Item2 != observedRecoveryWrite
                || !probe.Item3.EqualsStatus(clientStatus);
            if (changed)
            {
                var state = await Task.Run(() => CollectState(false));
                if (!busy && capturedGen == stateGeneration)
                    ApplyState(state);
            }
        }
        catch { }
        finally { pollingInFlight = false; }
    }

    private void RenderAll()
    {
        ApplyStaticLocalization();

        if (activeAccount != null)
        {
            currentAccountText.Text = I18n.T("Active on disk: ", "当前磁盘登录：") + FormatDisplayName(activeAccount);
            currentAccountText.Foreground = UiTheme.InkSecondary;
        }
        else
        {
            currentAccountText.Text = String.IsNullOrEmpty(activeReadError)
                ? I18n.T("No active ChatGPT auth.json detected", "当前磁盘尚未检测到 ChatGPT 登录")
                : activeReadError;
            currentAccountText.Foreground = UiTheme.WarnText;
        }

        clientStatusPill.ToolTip = clientStatus.DetailText;
        clientQuickActionBtn.Visibility = Visibility.Collapsed;
        clientQuickActionBtn.IsEnabled = !busy;
        settingsBtn.IsEnabled = !busy;
        switch (clientStatus.State)
        {
            case ClientState.Idle:
                clientStatusPill.Background = UiTheme.SuccessBg;
                clientStatusPill.BorderBrush = UiTheme.SuccessBorder;
                clientStatusDot.Fill = UiTheme.SuccessDot;
                clientStatusLabel.Foreground = UiTheme.SuccessText;
                clientStatusLabel.Text = I18n.T("Idle · Ready to Switch", "客户端已退出 · 可随时切换");
                break;
            case ClientState.DesktopOpen:
                clientStatusPill.Background = UiTheme.WarnBg;
                clientStatusPill.BorderBrush = UiTheme.WarnBorder;
                clientStatusDot.Fill = UiTheme.WarnDot;
                clientStatusLabel.Foreground = UiTheme.WarnText;
                clientStatusLabel.Text = I18n.T("ChatGPT Running", "ChatGPT 运行中");
                clientQuickActionBtn.Content = I18n.T("Close Client", "退出客户端");
                clientQuickActionBtn.Visibility = clientStatus.VerifiedDesktopCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                break;
            case ClientState.DesktopBackground:
                clientStatusPill.Background = UiTheme.OrangeBg;
                clientStatusPill.BorderBrush = UiTheme.OrangeBorder;
                clientStatusDot.Fill = UiTheme.OrangeDot;
                clientStatusLabel.Foreground = UiTheme.OrangeText;
                clientStatusLabel.Text = I18n.T("Background / Tray", "后台 / 托盘驻留");
                clientQuickActionBtn.Content = I18n.T("Stop Background", "结束后台");
                clientQuickActionBtn.Visibility = clientStatus.VerifiedDesktopCount > 0 ? Visibility.Visible : Visibility.Collapsed;
                break;
            case ClientState.ExternalCodexOnly:
                clientStatusPill.Background = UiTheme.InfoBg;
                clientStatusPill.BorderBrush = UiTheme.InfoBorder;
                clientStatusDot.Fill = UiTheme.InfoDot;
                clientStatusLabel.Foreground = UiTheme.InfoText;
                clientStatusLabel.Text = I18n.T("Codex CLI / IDE Active", "Codex 终端/IDE 运行中");
                break;
            case ClientState.LauncherBusy:
                clientStatusPill.Background = UiTheme.InfoBg;
                clientStatusPill.BorderBrush = UiTheme.InfoBorder;
                clientStatusDot.Fill = UiTheme.InfoDot;
                clientStatusLabel.Foreground = UiTheme.InfoText;
                clientStatusLabel.Text = I18n.T("Launcher Running…", "启动器运行中…");
                break;
        }

        if (settings.HasLoadError)
        {
            settingsErrorText.Text = settings.LoadError;
            settingsErrorBanner.Visibility = Visibility.Visible;
        }
        else
        {
            settingsErrorBanner.Visibility = Visibility.Collapsed;
        }

        bool activeUnsaved = activeAccount != null && !savedAccounts.Any(a => a.Key == activeAccount.Key);
        if (activeUnsaved)
        {
            unsavedBannerText.Text = I18n.F(
                "Active login is not saved in your vault yet: {0}. Save it before switching to avoid losing it.",
                "当前磁盘账号尚未保存到列表：{0}。建议先保存，避免切换后丢失。", activeAccount);
            unsavedBanner.Visibility = Visibility.Visible;
        }
        else
        {
            unsavedBanner.Visibility = Visibility.Collapsed;
        }

        if (pendingSwitch != null)
        {
            recoveryBannerText.Text = I18n.T("Last switch backup: ", "上次切换备份：")
                + ShortenAccountLabel(pendingSwitch.Source) + "  →  " + ShortenAccountLabel(pendingSwitch.Target);
            recoveryBanner.Visibility = Visibility.Visible;
        }
        else
        {
            recoveryBanner.Visibility = Visibility.Collapsed;
        }

        busyBanner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        busyCancelBtn.Visibility = (busy && activeOperation != null) ? Visibility.Visible : Visibility.Collapsed;

        bool netOk = !busy && !settings.HasLoadError;
        accountsHeaderText.Text = I18n.F("Saved Accounts ({0})", "已保存账号（{0}）", savedAccounts.Count);
        queryAllBtn.IsEnabled = netOk && savedAccounts.Count > 0;
        addAccountBtn.IsEnabled = netOk;
        saveCurrentBtn.IsEnabled = !busy && activeAccount != null;
        refreshBtn.IsEnabled = !busy;

        RebuildAccountCards();
    }

    private void RebuildAccountCards()
    {
        cardsPanel.Children.Clear();

        if (savedAccounts.Count == 0)
        {
            var emptyCard = new Border
            {
                Background = UiTheme.SurfaceBg,
                BorderBrush = UiTheme.BorderBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(28, 34, 28, 34),
                Margin = new Thickness(0, 8, 0, 0)
            };
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(new TextBlock
            {
                Text = I18n.T("No ChatGPT / Codex accounts saved yet", "尚未保存任何 ChatGPT / Codex 账号"),
                FontSize = 14.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiTheme.InkPrimary,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            stack.Children.Add(new TextBlock
            {
                Text = I18n.T(
                    "Click 'Save Active' to store your current login, or '+ Sign In / Add' to sign into another account in an isolated browser session.",
                    "点击「保存当前登录」存入当前主账号，或点「+ 添加 / 重登账号」通过隔离浏览器登录录入新账号。"),
                FontSize = 12,
                Foreground = UiTheme.InkSecondary,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 6, 0, 16),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            var saveBtn = UiTheme.MakePrimaryButton(I18n.T("Save Active Login", "保存当前登录"), 32, 16);
            saveBtn.IsEnabled = !busy && activeAccount != null;
            saveBtn.Margin = new Thickness(0, 0, 10, 0);
            saveBtn.Click += (s, e) => RunOperation(I18n.T("Saving active login…", "正在保存当前登录…"), SaveCurrentAsync, false);
            var addBtn = UiTheme.MakeSecondaryButton(I18n.T("+ Sign In / Add", "+ 添加账号"), 32, 16);
            addBtn.IsEnabled = !busy && !settings.HasLoadError;
            addBtn.Click += (s, e) => RunOperation(I18n.T("Opening official browser sign-in…", "正在打开官方登录页…"), AddOrReloginAccountAsync, true);
            btns.Children.Add(saveBtn);
            btns.Children.Add(addBtn);
            stack.Children.Add(btns);
            emptyCard.Child = stack;
            cardsPanel.Children.Add(emptyCard);
            return;
        }

        var ordered = savedAccounts
            .OrderByDescending(a => a.Key == activeKey)
            .ThenBy(a => a.Email, StringComparer.OrdinalIgnoreCase)
            .ThenBy(a => a.WorkspaceLabel, StringComparer.Ordinal)
            .ToList();

        foreach (var account in ordered)
            cardsPanel.Children.Add(BuildAccountCard(account));
    }

    private UIElement BuildAccountCard(Account account)
    {
        bool isCurrent = account.Key == activeKey;
        AccountMetadata meta;
        metadataByKey.TryGetValue(account.Key, out meta);
        string alias = meta == null ? null : meta.Alias;
        QuotaSnapshot quota = meta == null ? null : meta.LastQuota;
        string quotaErr;
        quotaErrorByKey.TryGetValue(account.Key, out quotaErr);
        bool isQuerying = queryingKeys.Contains(account.Key);

        var normalBorder = isCurrent ? UiTheme.Accent : UiTheme.BorderBrush;
        var hoverBorder = isCurrent ? UiTheme.Accent : UiTheme.CardHoverBorder;
        var normalBg = UiTheme.SurfaceBg;
        var hoverBg = isCurrent ? UiTheme.Freeze(250, 255, 254) : UiTheme.Freeze(251, 253, 255);

        var card = new Border
        {
            Background = normalBg,
            BorderBrush = normalBorder,
            BorderThickness = new Thickness(isCurrent ? 1.5 : 1),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(0, 0, 0, 9)
        };
        card.MouseEnter += (s, e) => { card.BorderBrush = hoverBorder; card.Background = hoverBg; };
        card.MouseLeave += (s, e) => { card.BorderBrush = normalBorder; card.Background = normalBg; };
        card.MouseLeftButtonDown += (s, e) =>
        {
            if (e.ClickCount == 2 && !busy)
            {
                e.Handled = true;
                TriggerPrimaryCardAction(account);
            }
        };

        var outerGrid = new Grid();
        outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        outerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        if (isCurrent)
        {
            var stripe = new Border
            {
                Width = 4,
                Background = UiTheme.Accent,
                CornerRadius = new CornerRadius(2),
                Margin = new Thickness(9, 11, 0, 11)
            };
            Grid.SetColumn(stripe, 0);
            outerGrid.Children.Add(stripe);
        }

        var body = new StackPanel { Margin = new Thickness(isCurrent ? 12 : 16, 10, 14, 10) };

        var topGrid = new Grid();
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var line1 = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        if (!String.IsNullOrEmpty(alias))
        {
            line1.Children.Add(new TextBlock
            {
                Text = alias,
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = UiTheme.InkPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });
            line1.Children.Add(new TextBlock
            {
                Text = account.Email,
                FontSize = 12,
                Foreground = UiTheme.InkSecondary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 1, 8, 0)
            });
        }
        else
        {
            line1.Children.Add(new TextBlock
            {
                Text = account.Email,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = UiTheme.InkPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            });
        }

        var planBadge = MakePlanBadge(account);
        planBadge.Margin = new Thickness(0, 1, 6, 1);
        line1.Children.Add(planBadge);

        if (isCurrent)
        {
            var curBadge = UiTheme.MakeBadge(I18n.T("● Active", "● 当前使用"), UiTheme.SuccessBg, UiTheme.SuccessBorder, UiTheme.SuccessText);
            curBadge.Margin = new Thickness(0, 1, 6, 1);
            line1.Children.Add(curBadge);
        }

        if (account.IsAccessTokenExpired)
        {
            var expBadge = UiTheme.MakeBadge(I18n.T("Token Expired", "令牌待续期"), UiTheme.WarnBg, UiTheme.WarnBorder, UiTheme.WarnText);
            expBadge.Margin = new Thickness(0, 1, 6, 1);
            expBadge.ToolTip = I18n.T(
                "Cached access token expired: switch to this account and launch ChatGPT once (or sign in again) to renew.",
                "缓存的访问令牌已过期：切换到该账号启动一次 ChatGPT（或点「添加/重登」）即可自动续期。");
            line1.Children.Add(expBadge);
        }

        infoStack.Children.Add(line1);
        Grid.SetColumn(infoStack, 0);
        topGrid.Children.Add(infoStack);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        Button primaryBtn;
        if (!isCurrent)
        {
            primaryBtn = UiTheme.MakePrimaryButton(I18n.T("Switch & Launch", "切换并启动"), 32, 14);
            primaryBtn.IsEnabled = !busy && !settings.HasLoadError;
        }
        else if (clientStatus.HasDesktopWindow)
        {
            primaryBtn = UiTheme.MakeTintedButton(I18n.T("Focus Window", "切到窗口"), UiTheme.AccentSoftBg, UiTheme.SuccessBg, UiTheme.AccentSoftBorder, UiTheme.Accent, 32, 14);
            primaryBtn.IsEnabled = !busy;
        }
        else
        {
            primaryBtn = UiTheme.MakeTintedButton(I18n.T("Launch Client", "启动 ChatGPT"), UiTheme.AccentSoftBg, UiTheme.SuccessBg, UiTheme.AccentSoftBorder, UiTheme.Accent, 32, 14);
            primaryBtn.IsEnabled = !busy && !settings.HasLoadError;
        }
        primaryBtn.Click += (s, e) => TriggerPrimaryCardAction(account);
        actions.Children.Add(primaryBtn);

        var quotaBtn = UiTheme.MakeSecondaryButton("↻", 32, 0);
        quotaBtn.Width = 32;
        quotaBtn.FontSize = 15;
        quotaBtn.Padding = new Thickness(0, -1, 0, 0);
        quotaBtn.Margin = new Thickness(6, 0, 0, 0);
        quotaBtn.ToolTip = I18n.T("Refresh 5h and weekly quota for this account", "刷新此账号的 5 小时及周额度");
        quotaBtn.IsEnabled = !busy && !settings.HasLoadError;
        quotaBtn.Click += (s, e) => RunOperation(
            I18n.F("Reading quota for {0}…", "正在读取 {0} 的额度…", FormatDisplayName(account)),
            token => RefreshSingleQuotaAsync(account, token), true);
        actions.Children.Add(quotaBtn);

        var moreBtn = UiTheme.MakeSecondaryButton("···", 32, 0);
        moreBtn.Width = 32;
        moreBtn.FontWeight = FontWeights.Bold;
        moreBtn.Margin = new Thickness(6, 0, 0, 0);
        moreBtn.ToolTip = I18n.T("More actions", "更多操作");
        moreBtn.IsEnabled = !busy;
        moreBtn.Click += (s, e) => OpenCardMenu(moreBtn, account, isCurrent);
        actions.Children.Add(moreBtn);

        Grid.SetColumn(actions, 1);
        topGrid.Children.Add(actions);
        body.Children.Add(topGrid);

        var quotaBorder = new Border
        {
            BorderBrush = UiTheme.Freeze(241, 245, 249),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(0, 8, 0, 0)
        };
        quotaBorder.Child = BuildQuotaSection(quota, quotaErr, isQuerying);
        body.Children.Add(quotaBorder);

        Grid.SetColumn(body, 1);
        outerGrid.Children.Add(body);
        card.Child = outerGrid;
        return card;
    }

    private UIElement BuildQuotaSection(QuotaSnapshot quota, string quotaErr, bool isQuerying)
    {
        if (isQuerying)
        {
            return new TextBlock
            {
                Text = I18n.T("Verifying workspace and fetching 5h & weekly quotas…", "正在核对工作区并获取 5 小时及周额度…"),
                FontSize = 11.8,
                Foreground = UiTheme.Accent
            };
        }

        if (!String.IsNullOrEmpty(quotaErr))
        {
            return new TextBlock
            {
                Text = quotaErr,
                FontSize = 11.5,
                Foreground = UiTheme.WarnText,
                TextWrapping = TextWrapping.Wrap
            };
        }

        if (quota != null && quota.HasWindows)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            if (quota.Primary != null)
            {
                var p = BuildQuotaMeter(quota.Primary);
                Grid.SetColumn(p, 0);
                grid.Children.Add(p);
            }
            if (quota.Secondary != null)
            {
                var s = BuildQuotaMeter(quota.Secondary);
                Grid.SetColumn(s, 2);
                grid.Children.Add(s);
            }

            var timeText = new TextBlock
            {
                Text = quota.FormatFetchedTime(),
                FontSize = 10.5,
                Foreground = UiTheme.InkMuted,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(16, 0, 0, 0)
            };
            Grid.SetColumn(timeText, 3);
            grid.Children.Add(timeText);
            return grid;
        }

        if (quota != null && !String.IsNullOrEmpty(quota.Note))
        {
            return new TextBlock
            {
                Text = quota.Note + "  ·  " + quota.FormatFetchedTime(),
                FontSize = 11.5,
                Foreground = UiTheme.InkMuted
            };
        }

        return new TextBlock
        {
            Text = I18n.T(
                "Click ↻ or 'Refresh Quotas' above to fetch 5h and weekly rate limits.",
                "点击右侧 ↻ 或顶部「刷新全部额度」查看 5 小时及周额度"),
            FontSize = 11.5,
            Foreground = UiTheme.InkMuted
        };
    }

    private UIElement BuildQuotaMeter(QuotaWindowInfo window)
    {
        double pct = Math.Max(0, Math.Min(100, window.RemainingPercent));
        SolidColorBrush barFill = pct >= 35 ? UiTheme.SuccessDot : pct >= 15 ? UiTheme.WarnDot : UiTheme.DangerFill;
        SolidColorBrush trackBg = pct >= 35 ? UiTheme.Freeze(226, 232, 240) : pct >= 15 ? UiTheme.Freeze(254, 243, 199) : UiTheme.Freeze(254, 226, 226);
        SolidColorBrush pctText = pct >= 35 ? UiTheme.SuccessText : pct >= 15 ? UiTheme.WarnText : UiTheme.DangerText;

        var stack = new StackPanel();
        var top = new Grid();
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var label = new TextBlock
        {
            Text = window.DisplayLabel,
            FontSize = 11.5,
            Foreground = UiTheme.InkSecondary
        };
        Grid.SetColumn(label, 0);
        top.Children.Add(label);

        var pctBlock = new TextBlock
        {
            Text = I18n.F("{0}% left", "剩余 {0}%", pct.ToString("0.#", CultureInfo.InvariantCulture)),
            FontSize = 11.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = pctText
        };
        Grid.SetColumn(pctBlock, 1);
        top.Children.Add(pctBlock);
        stack.Children.Add(top);

        var track = new Border
        {
            Background = trackBg,
            CornerRadius = new CornerRadius(3),
            Height = 6,
            Margin = new Thickness(0, 5, 0, 4),
            ClipToBounds = true
        };
        var barGrid = new Grid();
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, pct), GridUnitType.Star) });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 100 - pct), GridUnitType.Star) });
        if (pct > 0)
        {
            var fill = new Border { Background = barFill, CornerRadius = new CornerRadius(3) };
            Grid.SetColumn(fill, 0);
            barGrid.Children.Add(fill);
        }
        track.Child = barGrid;
        stack.Children.Add(track);

        string resetText = window.FormatResetTime();
        if (!String.IsNullOrEmpty(resetText))
        {
            stack.Children.Add(new TextBlock
            {
                Text = resetText,
                FontSize = 10.5,
                Foreground = UiTheme.InkMuted
            });
        }
        return stack;
    }

    private static Border MakePlanBadge(Account account)
    {
        string kind = account.PlanKind;
        if (kind == "plus") return UiTheme.MakeBadge(account.BadgeLabel, UiTheme.IndigoBg, UiTheme.IndigoBorder, UiTheme.IndigoText);
        if (kind == "business") return UiTheme.MakeBadge(account.BadgeLabel, UiTheme.AccentSoftBg, UiTheme.AccentSoftBorder, UiTheme.Accent);
        if (kind == "pro") return UiTheme.MakeBadge(account.BadgeLabel, UiTheme.WarnBg, UiTheme.WarnBorder, UiTheme.WarnText);
        if (kind == "enterprise" || kind == "edu") return UiTheme.MakeBadge(account.BadgeLabel, UiTheme.InfoBg, UiTheme.InfoBorder, UiTheme.InfoText);
        return UiTheme.MakeBadge(account.BadgeLabel, UiTheme.SubtleBg, UiTheme.BorderBrush, UiTheme.InkSecondary);
    }

    private void OpenCardMenu(Button anchor, Account account, bool isCurrent)
    {
        var menu = new ContextMenu { FontFamily = UiTheme.DefaultFont, FontSize = 12.5 };

        if (!isCurrent)
        {
            var switchLaunch = new MenuItem { Header = I18n.T("Switch & Launch Client", "切换并启动客户端"), FontWeight = FontWeights.SemiBold, IsEnabled = !settings.HasLoadError };
            switchLaunch.Click += (s, e) => RunOperation(
                I18n.F("Switching to {0}…", "正在切换到 {0}…", FormatDisplayName(account)),
                token => SwitchToAccountAsync(account, true, token), true);
            menu.Items.Add(switchLaunch);

            var switchOnly = new MenuItem { Header = I18n.T("Switch Credentials Only (No Launch)", "仅切换账号（不启动）") };
            switchOnly.Click += (s, e) => RunOperation(
                I18n.F("Switching to {0}…", "正在切换到 {0}…", FormatDisplayName(account)),
                token => SwitchToAccountAsync(account, false, token), true);
            menu.Items.Add(switchOnly);
        }
        else
        {
            var launchItem = new MenuItem
            {
                Header = clientStatus.HasDesktopWindow
                    ? I18n.T("Focus ChatGPT Window", "切到 ChatGPT 窗口")
                    : I18n.T("Launch ChatGPT / Codex", "启动 ChatGPT / Codex"),
                IsEnabled = clientStatus.HasDesktopWindow || !settings.HasLoadError
            };
            launchItem.Click += (s, e) => TriggerPrimaryCardAction(account);
            menu.Items.Add(launchItem);
        }

        var refreshQuota = new MenuItem { Header = I18n.T("Refresh Quota", "刷新此账号额度"), IsEnabled = !settings.HasLoadError };
        refreshQuota.Click += (s, e) => RunOperation(
            I18n.F("Reading quota for {0}…", "正在读取 {0} 的额度…", FormatDisplayName(account)),
            token => RefreshSingleQuotaAsync(account, token), true);
        menu.Items.Add(refreshQuota);

        var renameItem = new MenuItem { Header = I18n.T("Edit Alias…", "设置备注名称…") };
        renameItem.Click += (s, e) => RenameAccountAlias(account);
        menu.Items.Add(renameItem);

        menu.Items.Add(new Separator());

        var removeItem = new MenuItem { Header = I18n.T("Remove from Vault…", "从切换器移除…"), Foreground = UiTheme.DangerText };
        removeItem.Click += (s, e) => RemoveAccount(account, isCurrent);
        menu.Items.Add(removeItem);

        menu.PlacementTarget = anchor;
        menu.IsOpen = true;
    }

    private void OnOpenSettings()
    {
        if (busy) return;
        var opts = new SettingsDialogOptions
        {
            ClientLabelEn = "ChatGPT / Codex Desktop Executable",
            ClientLabelZh = "ChatGPT / Codex 客户端程序",
            DetectedClientPath = codex.TryAutoDetectDesktopPath(),
            ShowCliPath = true,
            DetectedCliPath = codex.TryFindPathCliHintOnly(),
            ShowCustomLauncher = true
        };
        if (SettingsDialog.Show(this, settings, opts))
        {
            ReloadSnapshotSync(false);
            SetFooter(I18n.T("Settings saved.", "设置已保存。"), UiTheme.SuccessText);
        }
    }

    private void TriggerPrimaryCardAction(Account account)
    {
        if (busy) return;
        if (account.Key == activeKey)
        {
            if (clientStatus.HasDesktopWindow)
            {
                if (codex.BringDesktopToFront())
                    SetFooter(I18n.T("Focused the running ChatGPT window.", "已切换到正在运行的 ChatGPT 窗口。"), UiTheme.SuccessText);
                else
                    SetFooter(I18n.T("No visible ChatGPT window found; please refresh.", "未找到可见的 ChatGPT 窗口，请刷新状态。"), UiTheme.WarnText);
                return;
            }
            RunOperation(I18n.T("Launching ChatGPT / Codex…", "正在启动 ChatGPT / Codex…"), LaunchCurrentDesktopAsync, true);
        }
        else
        {
            RunOperation(
                I18n.F("Switching to {0}…", "正在切换到 {0}…", FormatDisplayName(account)),
                token => SwitchToAccountAsync(account, true, token), true);
        }
    }

    private void OnClientQuickAction()
    {
        if (busy) return;
        if (clientStatus.State == ClientState.DesktopOpen)
        {
            if (!CommonDialogs.Confirm(this,
                I18n.T("Close ChatGPT Client", "退出 ChatGPT 客户端"),
                I18n.T(
                    "Please make sure any active chats or edits are saved.\n\nClick 'Close Client' to send a normal close signal and wait for exit.",
                    "请先确认正在进行的对话或代码修改已保存。\n\n点击「退出客户端」将发送正常关闭信号并等待进程退出。"),
                I18n.T("Close Client", "退出客户端")))
                return;
            RunOperation(I18n.T("Closing ChatGPT gracefully…", "正在安全关闭 ChatGPT…"), CloseRunningClientAsync, true);
        }
        else if (clientStatus.State == ClientState.DesktopBackground)
        {
            if (!CommonDialogs.Confirm(this,
                I18n.T("Stop Background Process", "结束后台驻留进程"),
                I18n.F(
                    "ChatGPT windows are closed, but verified background/tray processes remain ({0}).\n\nTerminate residual desktop processes so you can switch accounts?",
                    "检测到 ChatGPT 窗口已关闭，但仍有后台/托盘进程驻留（{0}）。\n\n是否结束后台 ChatGPT 进程以便切换账号？",
                    clientStatus.DetailText),
                I18n.T("Stop Background", "结束后台进程"), I18n.T("Cancel", "取消"), true))
                return;
            RunOperation(I18n.T("Stopping background ChatGPT processes…", "正在结束后台 ChatGPT 进程…"), TerminateBackgroundDesktopAsync, true);
        }
    }

    private async void RunOperation(string busyMessage, Func<CancellationToken, Task> action, bool cancellable)
    {
        if (busy) return;
        busy = true;
        stateGeneration++;
        busyBannerText.Text = busyMessage;
        activeOperation = cancellable ? new CancellationTokenSource() : null;
        RenderAll();
        try
        {
            await action(activeOperation == null ? CancellationToken.None : activeOperation.Token);
        }
        catch (OperationCanceledException)
        {
            SetFooter(I18n.T("Operation cancelled.", "操作已取消。"), UiTheme.InkSecondary);
        }
        catch (SwitchError error)
        {
            SetFooter(error.Message, UiTheme.DangerText);
        }
        catch (Exception ex)
        {
            SetFooter(I18n.F("Operation failed ({0}).", "操作未完成（{0}）。", ex.GetType().Name), UiTheme.DangerText);
        }
        finally
        {
            if (activeOperation != null) activeOperation.Dispose();
            activeOperation = null;
            busy = false;
            queryingKeys.Clear();
        }
        if (closeRequested)
        {
            Close();
            return;
        }
        try { await ReloadSnapshotAsync(false); }
        catch { RenderAll(); }
    }

    private async Task ManualRefreshAsync(CancellationToken token)
    {
        await ReloadSnapshotAsync(true);
        SetFooter(I18n.F("Status refreshed ({0}).", "状态已刷新（{0}）。", DateTime.Now.ToString("HH:mm:ss")), UiTheme.InkSecondary);
    }

    private async Task SaveCurrentAsync(CancellationToken token)
    {
        Account saved = await Task.Run(() =>
        {
            codex.CheckStorageMode();
            byte[] auth = AccountVault.ReadAuth(vault.ActivePath);
            try { return vault.Save(auth); }
            finally { SecurityPrimitives.ZeroBytes(auth); }
        });
        SetFooter(I18n.F("Encrypted & saved: {0}", "已加密保存：{0}", FormatDisplayName(saved)), UiTheme.SuccessText);
    }

    private async Task AddOrReloginAccountAsync(CancellationToken token)
    {
        busyBannerText.Text = I18n.T(
            "Complete sign-in in the opened browser page (use a different account to add another)…",
            "请在打开的官方浏览器页面中登录您的 ChatGPT 账号（如需新增请选择其他账号）…");
        byte[] auth = await codex.AddViaBrowser(token);
        try
        {
            Account account = Account.Parse(auth);
            bool exists = vault.HasSaved(account.Key);
            string title = exists
                ? I18n.T("Update Saved Account Credentials", "更新已保存的账号凭据")
                : I18n.T("Save New Account Locally", "保存新账号到本机");
            string prompt = exists
                ? I18n.F("This account is already in your vault:\n\n{0}\n\nUpdate the encrypted backup with the refreshed credentials?",
                    "登录的账号已在列表中：\n\n{0}\n\n是否使用本次最新凭据更新本机保存记录？", account)
                : I18n.F("Encrypt and save this account locally?\n\n{0}",
                    "将以下账号加密保存在本机切换器中？\n\n{0}", account);
            if (CommonDialogs.Confirm(this, title, prompt,
                exists ? I18n.T("Update", "更新凭据") : I18n.T("Save Account", "保存账号")))
            {
                await Task.Run(() => vault.Save(auth));
                quotaErrorByKey.Remove(account.Key);
                SetFooter((exists ? I18n.T("Updated: ", "已更新凭据：") : I18n.T("Saved: ", "已加密保存：")) + FormatDisplayName(account), UiTheme.SuccessText);
            }
            else
            {
                SetFooter(I18n.T("Discarded sign-in result.", "已取消保存本次登录。"), UiTheme.InkSecondary);
            }
        }
        finally
        {
            SecurityPrimitives.ZeroBytes(auth);
        }
    }

    private async Task<bool> EnsureIdleWithPromptAsync(string actionSummary, CancellationToken token)
    {
        var status = await Task.Run(() => codex.GetClientStatus());
        if (!status.IsRunning) return true;

        if (status.State == ClientState.LauncherBusy)
            throw new SwitchError(I18n.T("Custom launcher is currently running; please wait.", "自定义启动器正在运行，请稍候完成再试。"));

        if (status.State == ClientState.ExternalCodexOnly)
        {
            throw new SwitchError(I18n.F(
                "Standalone Codex CLI or IDE session is running ({0}). Please exit it first.",
                "检测到独立 Codex CLI 或 IDE 进程仍在运行（{0}）。请先退出相关终端或 IDE 后再切换。", status.DetailText));
        }

        if (status.VerifiedDesktopCount == 0)
        {
            throw new SwitchError(I18n.F(
                "Unverified client process detected ({0}). Please close it manually before switching.",
                "检测到未能核实路径的客户端进程（{0}），请手动退出后再切换。", status.DetailText));
        }

        if (status.State == ClientState.DesktopOpen)
        {
            bool ok = CommonDialogs.Confirm(this,
                I18n.T("Close ChatGPT & Continue", "退出 ChatGPT 并继续"),
                I18n.F(
                    "ChatGPT is running ({0}).\nPlease ensure current chats and edits are saved.\n\nClose ChatGPT gracefully and {1}?",
                    "ChatGPT 客户端正在运行（{0}）。\n请先确认当前对话与修改已保存。\n\n是否安全退出 ChatGPT 并{1}？",
                    status.DetailText, actionSummary),
                I18n.T("Close & Continue", "退出并继续"));
            if (!ok) return false;

            busyBannerText.Text = I18n.T("Waiting for ChatGPT to exit gracefully…", "正在等待 ChatGPT 正常退出…");
            status = await codex.CloseDesktopGracefullyAsync(token);
            if (!status.IsRunning) return true;

            if (status.VerifiedDesktopCount > 0)
            {
                bool killBg = CommonDialogs.Confirm(this,
                    I18n.T("Background Process Remaining", "ChatGPT 仍在后台驻留"),
                    I18n.F(
                        "Verified background/tray processes remain after closing the window ({0}).\n\nTerminate residual desktop processes and continue?",
                        "ChatGPT 窗口关闭后仍有后台/托盘进程未退出（{0}）。\n\n是否结束残留的后台进程并继续？",
                        status.DetailText),
                    I18n.T("Stop Background & Continue", "结束后台并继续"), I18n.T("Cancel", "取消"), true);
                if (!killBg) return false;

                busyBannerText.Text = I18n.T("Stopping residual background ChatGPT processes…", "正在结束残留的后台 ChatGPT 进程…");
                status = await codex.TerminateDesktopProcessesAsync(token);
            }
        }
        else if (status.State == ClientState.DesktopBackground)
        {
            bool ok = CommonDialogs.Confirm(this,
                I18n.T("Stop Background & Continue", "结束后台驻留并继续"),
                I18n.F(
                    "ChatGPT is still running in the background/tray ({0}).\n\nStop background processes and {1}?",
                    "检测到 ChatGPT 窗口已关闭，但仍在后台/托盘驻留（{0}）。\n\n是否结束后台进程并{1}？",
                    status.DetailText, actionSummary),
                I18n.T("Stop & Continue", "结束后台并继续"), I18n.T("Cancel", "取消"), true);
            if (!ok) return false;

            busyBannerText.Text = I18n.T("Stopping background ChatGPT processes…", "正在结束后台 ChatGPT 进程…");
            status = await codex.TerminateDesktopProcessesAsync(token);
        }

        if (status.IsRunning)
        {
            throw new SwitchError(I18n.F(
                "Processes are still running ({0}). Switch aborted safely.",
                "仍有进程未退出（{0}），已安全停止切换。请手动退出相关终端或 IDE 后重试。", status.DetailText));
        }
        return true;
    }

    private async Task SwitchToAccountAsync(Account target, bool launchAfter, CancellationToken token)
    {
        string goal = I18n.F("switch to {0}", "切换到 {0}", FormatDisplayName(target));
        if (!await EnsureIdleWithPromptAsync(goal, token))
        {
            SetFooter(I18n.T("Switch cancelled.", "已取消切换。"), UiTheme.InkSecondary);
            return;
        }

        busyBannerText.Text = I18n.T("Writing credentials atomically…", "正在安全切换账号凭据…");
        using (var receipt = await Task.Run(() =>
        {
            codex.CheckStorageMode();
            if (launchAfter) codex.EnsureLaunchTargetAvailable();
            return vault.Switch(target.Key, codex.AssertIdle, activeKey);
        }))
        {
            if (!launchAfter)
            {
                SetFooter(I18n.F("Switched to {0} (client not launched).", "已切换到 {0}（未启动客户端）。", FormatDisplayName(target)), UiTheme.SuccessText);
                return;
            }

            busyBannerText.Text = I18n.T("Credentials written. Launching ChatGPT / Codex…", "凭据已写入，正在启动客户端…");
            Exception launchError = null;
            DesktopLaunchResult launchResult = null;
            try
            {
                launchResult = await codex.StartDesktop(token);
            }
            catch (Exception ex)
            {
                launchError = ex;
            }

            if (launchError != null)
            {
                if (!codex.IsRunning())
                {
                    bool rolledBack = false;
                    try { rolledBack = await Task.Run(() => vault.RollbackIfLaunchFailed(receipt, codex.AssertIdle)); }
                    catch { }
                    if (rolledBack)
                    {
                        throw new SwitchError(launchError.Message + I18n.T(
                            " (Client did not start; previous account automatically restored.)",
                            "（客户端未启动，已自动恢复原账号）"));
                    }
                }
                throw launchError;
            }

            if (launchResult != null && launchResult.ConfirmedRunning)
            {
                SetFooter(I18n.F("Switched to {0} and confirmed client started.", "已切换到 {0}，客户端已启动。",
                    FormatDisplayName(target)) + (launchResult.HookNotice ?? ""), UiTheme.SuccessText);
            }
            else
            {
                SetFooter(I18n.F("Switched to {0} and requested launch (client startup not yet observed; rollback backup retained).",
                    "已切换到 {0} 并发起启动（暂未观察到客户端窗口，保留撤回备份）。",
                    FormatDisplayName(target)) + (launchResult == null ? "" : (launchResult.HookNotice ?? "")), UiTheme.WarnText);
            }
        }
    }

    private async Task LaunchCurrentDesktopAsync(CancellationToken token)
    {
        if (!await EnsureIdleWithPromptAsync(I18n.T("relaunch ChatGPT", "重新启动 ChatGPT"), token))
        {
            SetFooter(I18n.T("Launch cancelled.", "已取消启动。"), UiTheme.InkSecondary);
            return;
        }
        busyBannerText.Text = I18n.T("Launching ChatGPT / Codex…", "正在启动 ChatGPT / Codex…");
        var result = await codex.StartDesktop(token);
        if (result.ConfirmedRunning)
            SetFooter(I18n.T("ChatGPT / Codex launched.", "ChatGPT / Codex 已启动。") + (result.HookNotice ?? ""), UiTheme.SuccessText);
        else
            SetFooter(I18n.T("Launch requested; waiting for ChatGPT / Codex window.", "已发起启动请求，请查看客户端窗口是否打开。") + (result.HookNotice ?? ""), UiTheme.WarnText);
    }

    private async Task CloseRunningClientAsync(CancellationToken token)
    {
        busyBannerText.Text = I18n.T("Waiting for ChatGPT to exit gracefully…", "正在等待 ChatGPT 正常退出…");
        var status = await codex.CloseDesktopGracefullyAsync(token);
        if (!status.IsRunning)
        {
            SetFooter(I18n.T("ChatGPT exited cleanly. Ready to switch accounts.", "ChatGPT 已完全退出，现在可以直接切换账号。"), UiTheme.SuccessText);
            return;
        }
        if (status.VerifiedDesktopCount > 0)
        {
            bool killBg = CommonDialogs.Confirm(this,
                I18n.T("Background Processes Still Active", "仍有后台进程驻留"),
                I18n.F("Verified background/tray processes remain ({0}). Terminate them now?",
                    "窗口关闭后仍有后台/托盘进程未退出（{0}）。是否结束后台 ChatGPT 进程？", status.DetailText),
                I18n.T("Stop Background", "结束后台进程"), I18n.T("Keep", "保留"), true);
            if (killBg)
            {
                status = await codex.TerminateDesktopProcessesAsync(token);
                if (!status.IsRunning)
                {
                    SetFooter(I18n.T("Background processes stopped. Ready to switch accounts.", "已结束后台驻留进程，现在可以直接切换账号。"), UiTheme.SuccessText);
                    return;
                }
            }
        }
        SetFooter(I18n.F("Processes still running: {0}", "仍有进程在运行：{0}", status.DetailText), UiTheme.WarnText);
    }

    private async Task TerminateBackgroundDesktopAsync(CancellationToken token)
    {
        var status = await codex.TerminateDesktopProcessesAsync(token);
        if (!status.IsRunning)
            SetFooter(I18n.T("Background processes cleared. Ready to switch.", "后台 ChatGPT 进程已清理完毕，现在可以直接切换账号。"), UiTheme.SuccessText);
        else
            SetFooter(I18n.F("External processes still running: {0}", "仍有独立进程运行：{0}", status.DetailText), UiTheme.WarnText);
    }

    private async Task RestoreLastSwitchAsync(CancellationToken token)
    {
        if (pendingSwitch == null) return;
        string goal = I18n.F("undo last switch (restore {0})", "撤回上次切换（恢复 {0}）", ShortenAccountLabel(pendingSwitch.Source));
        if (!await EnsureIdleWithPromptAsync(goal, token))
        {
            SetFooter(I18n.T("Rollback cancelled.", "已取消撤回。"), UiTheme.InkSecondary);
            return;
        }
        busyBannerText.Text = I18n.T("Restoring previous account…", "正在恢复原账号…");
        await Task.Run(() =>
        {
            codex.CheckStorageMode();
            vault.Restore(codex.AssertIdle);
        });
        SetFooter(I18n.T("Previous account restored to disk.", "已撤回上次切换，磁盘登录已恢复为原账号。"), UiTheme.SuccessText);
    }

    private async Task DismissRecoveryAsync(CancellationToken token)
    {
        await Task.Run(() => vault.DismissRecovery());
        SetFooter(I18n.T("Backup notice dismissed (all accounts remain saved).", "已清除上次切换备份提示（所有账号仍保留在列表中）。"), UiTheme.InkSecondary);
    }

    private async Task RefreshSingleQuotaAsync(Account target, CancellationToken token)
    {
        queryingKeys.Add(target.Key);
        quotaErrorByKey.Remove(target.Key);
        RebuildAccountCards();

        byte[] auth = null;
        try
        {
            auth = await Task.Run(() => target.Key == activeKey ? AccountVault.ReadAuth(vault.ActivePath) : vault.Load(target.Key));
            if (Account.Parse(auth).Key != target.Key)
                throw new SwitchError(I18n.T("Active login changed; please refresh first.", "当前登录已变化，请先刷新状态。"));
            var snapshot = await codex.ReadQuotaSnapshot(auth, token);
            vault.SaveQuotaCache(target.Key, snapshot);
            UpdateLocalQuotaCache(target.Key, snapshot);
            SetFooter(I18n.F("Verified workspace & updated quota for {0} ({1}).", "已核对工作区并更新额度：{0}（{1}）",
                FormatDisplayName(target), DateTime.Now.ToString("HH:mm")), UiTheme.SuccessText);
        }
        catch (SwitchError err)
        {
            quotaErrorByKey[target.Key] = err.Message;
            SetFooter(FormatDisplayName(target) + ": " + err.Message, UiTheme.WarnText);
        }
        finally
        {
            SecurityPrimitives.ZeroBytes(auth);
            queryingKeys.Remove(target.Key);
            RebuildAccountCards();
        }
    }

    private async Task RefreshAllQuotasAsync(CancellationToken token)
    {
        var list = savedAccounts.ToList();
        int ok = 0;
        int fail = 0;
        for (int i = 0; i < list.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var acc = list[i];
            busyBannerText.Text = I18n.F("Querying quota ({0}/{1}): {2}", "正在查询额度（{0}/{1}）：{2}",
                i + 1, list.Count, FormatDisplayName(acc));
            queryingKeys.Add(acc.Key);
            quotaErrorByKey.Remove(acc.Key);
            RebuildAccountCards();
            byte[] auth = null;
            try
            {
                auth = await Task.Run(() => acc.Key == activeKey ? AccountVault.ReadAuth(vault.ActivePath) : vault.Load(acc.Key));
                if (Account.Parse(auth).Key != acc.Key)
                    throw new SwitchError(I18n.T("Active login changed; skipped.", "磁盘登录已变更，跳过。"));
                var snapshot = await codex.ReadQuotaSnapshot(auth, token);
                vault.SaveQuotaCache(acc.Key, snapshot);
                UpdateLocalQuotaCache(acc.Key, snapshot);
                ok++;
            }
            catch (OperationCanceledException) { throw; }
            catch (SwitchError err)
            {
                quotaErrorByKey[acc.Key] = err.Message;
                fail++;
            }
            catch (Exception)
            {
                quotaErrorByKey[acc.Key] = I18n.T("Quota query failed; check network/proxy settings.", "查询失败，请检查网络或代理设置后重试。");
                fail++;
            }
            finally
            {
                SecurityPrimitives.ZeroBytes(auth);
                queryingKeys.Remove(acc.Key);
                RebuildAccountCards();
            }
        }
        if (fail == 0)
            SetFooter(I18n.F("Updated quotas for all {0} account(s) ({1}).", "全部 {0} 个账号额度已更新（{1}）。", ok, DateTime.Now.ToString("HH:mm")), UiTheme.SuccessText);
        else
            SetFooter(I18n.F("Quota refresh finished: {0} succeeded, {1} unavailable.", "额度刷新完成：成功 {0} 个，未获取 {1} 个（详情见卡片提示）。", ok, fail), UiTheme.WarnText);
    }

    private void UpdateLocalQuotaCache(string key, QuotaSnapshot snapshot)
    {
        AccountMetadata meta;
        if (!metadataByKey.TryGetValue(key, out meta) || meta == null)
        {
            meta = new AccountMetadata();
            metadataByKey[key] = meta;
        }
        meta.LastQuota = snapshot;
    }

    private void RenameAccountAlias(Account account)
    {
        AccountMetadata meta;
        metadataByKey.TryGetValue(account.Key, out meta);
        string currentAlias = meta == null ? "" : (meta.Alias ?? "");
        string updated;
        if (CommonDialogs.PromptText(this,
            I18n.T("Edit Account Alias", "设置账号备注名称"),
            I18n.F("Set a short local label for {0} (e.g. 'Main Team', 'Backup Plus'):",
                "为 {0} 设置易识别的短备注（如「主力团队」「备用 Plus」）：", account),
            currentAlias, 32, out updated))
        {
            try
            {
                vault.SetAlias(account.Key, updated);
                ReloadSnapshotSync(false);
                SetFooter(I18n.T("Account alias updated.", "已更新账号备注。"), UiTheme.SuccessText);
            }
            catch (SwitchError err)
            {
                SetFooter(err.Message, UiTheme.DangerText);
            }
        }
    }

    private void RemoveAccount(Account account, bool isCurrent)
    {
        string extra = isCurrent
            ? I18n.T("\n\nNote: This only removes the encrypted backup from the vault; it will not sign out or delete your active ~/.codex/auth.json.",
                "\n\n注意：仅从切换器列表移除加密备份，不会退出或删除 ChatGPT 当前磁盘登录。")
            : "";
        if (!CommonDialogs.Confirm(this,
            I18n.T("Remove Account from Vault", "从切换器移除账号"),
            I18n.F("Remove this saved backup from the switcher?\n\n{0}{1}",
                "确定要从切换器移除以下保存记录？\n\n{0}{1}", FormatDisplayName(account), extra),
            I18n.T("Remove", "确认移除"), I18n.T("Cancel", "取消"), true))
            return;
        try
        {
            vault.Delete(account.Key);
            quotaErrorByKey.Remove(account.Key);
            ReloadSnapshotSync(false);
            SetFooter(I18n.F("Removed backup: {0}", "已移除保存记录：{0}", account.Email), UiTheme.InkSecondary);
        }
        catch (SwitchError err)
        {
            SetFooter(err.Message, UiTheme.DangerText);
        }
    }

    private string FormatDisplayName(Account account)
    {
        if (account == null) return "";
        AccountMetadata meta;
        if (metadataByKey.TryGetValue(account.Key, out meta) && meta != null && !String.IsNullOrEmpty(meta.Alias))
            return meta.Alias + " (" + account.Email + " · " + account.BadgeLabel + ")";
        return account.ToString();
    }

    private static string ShortenAccountLabel(string raw)
    {
        if (String.IsNullOrEmpty(raw)) return "";
        return raw.Replace("团队工作区（Business）", "团队 Business")
                  .Replace("Team Workspace (Business)", "Business");
    }

    private void SetFooter(string text, SolidColorBrush color)
    {
        footerStatusText.Text = text;
        footerStatusText.Foreground = color;
    }

    public void BringWindowToFront()
    {
        UiTheme.BringWindowToFront(this);
    }
}
