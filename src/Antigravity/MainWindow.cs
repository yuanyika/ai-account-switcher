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
    private readonly AccountCatalog catalog;
    private readonly DpapiVaultStore vault;
    private readonly AntigravityRuntime runtime;
    private readonly ICredentialSlot credentialSlot;
    private readonly SettingsStore settings;
    private readonly DispatcherTimer pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };

    private readonly TextBlock headerTitleText = new TextBlock();
    private readonly TextBlock currentAccountText = new TextBlock();
    private readonly Border clientStatusPill = new Border();
    private readonly Ellipse clientStatusDot = new Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
    private readonly TextBlock clientStatusLabel = new TextBlock { FontSize = 12, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button clientQuickActionBtn;
    private readonly Button settingsBtn;

    private readonly Border errorBanner = new Border();
    private readonly TextBlock errorBannerText = new TextBlock();
    private readonly Border activeNoticeBanner = new Border();
    private readonly TextBlock activeNoticeText = new TextBlock();
    private readonly Button verifyNowBtn;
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
    private readonly Button saveCurrentBtn;
    private readonly Button enrollBtn;
    private readonly Button addSlotBtn;
    private readonly Button hiddenSlotsBtn;
    private readonly Button refreshBtn;

    private readonly Grid cardsGrid = new Grid();
    private readonly ScrollViewer cardsScroll = new ScrollViewer();
    private readonly TextBlock footerStatusText = new TextBlock();
    private readonly TextBlock securityNoteText = new TextBlock();

    private CancellationTokenSource activeOperation;
    private bool busy;
    private bool closeRequested;
    private bool pollingInFlight;
    private int stateGeneration;
    private bool previewMode;
    private int currentColumnCount = 2;
    private string selectedKey;

    private List<AccountSlotStatus> allSlots = new List<AccountSlotStatus>();
    private string activeEmail;
    private string activeBlobSha256 = "";
    private string activeDiagnostic;
    private bool activeSlotEmpty = true;
    private string catalogCorruptionError;
    private LastSwitchBackup lastSwitch;
    private AgyClientStatus clientStatus = new AgyClientStatus();
    private string observedVaultFingerprint = "";
    private string observedSlotFingerprint = "";

    public MainWindow(AccountCatalog accountCatalog, DpapiVaultStore vaultStore, AntigravityRuntime agyRuntime,
        ICredentialSlot slot, SettingsStore settingsStore, bool isPreview = false)
    {
        UiTheme.UseCobaltPalette();
        catalog = accountCatalog;
        vault = vaultStore;
        runtime = agyRuntime;
        credentialSlot = slot;
        settings = settingsStore;
        previewMode = isPreview;

        Width = 910;
        Height = 680;
        MinWidth = 680;
        MinHeight = 520;
        MaxHeight = Math.Max(700, SystemParameters.WorkArea.Height - 24);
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

        verifyNowBtn = UiTheme.MakeTintedButton("", UiTheme.SurfaceBg, UiTheme.WarnBg, UiTheme.WarnBorder, UiTheme.WarnText, 27, 11);
        verifyNowBtn.FontSize = 11.5;
        verifyNowBtn.Margin = new Thickness(10, 0, 0, 0);
        verifyNowBtn.Click += (s, e) => TriggerSaveCurrent();

        rollbackBtn = UiTheme.MakeTintedButton("", UiTheme.SurfaceBg, UiTheme.AccentSoftBg, UiTheme.AccentSoftBorder, UiTheme.AccentText, 26, 10);
        rollbackBtn.FontSize = 11.5;
        rollbackBtn.Click += (s, e) => RunOperation(I18n.T("Rolling back last switch…", "正在撤回上次切换…"), RestoreLastSwitchAsync, true);

        dismissBtn = UiTheme.MakeTintedButton("", UiTheme.AccentSoftBg, UiTheme.SurfaceBg, UiTheme.AccentSoftBorder, UiTheme.InkSecondary, 26, 9);
        dismissBtn.FontSize = 11.5;
        dismissBtn.Margin = new Thickness(6, 0, 0, 0);
        dismissBtn.Click += (s, e) => RunOperation(I18n.T("Dismissing backup notice…", "正在清除备份提示…"), DismissLastSwitchAsync, false);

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

        saveCurrentBtn = UiTheme.MakeSecondaryButton("", 30, 12);
        saveCurrentBtn.Click += (s, e) => TriggerSaveCurrent();

        enrollBtn = UiTheme.MakeSecondaryButton("", 30, 12);
        enrollBtn.Click += (s, e) => RunOperation(I18n.T("Preparing new account enrollment…", "正在准备首次录入…"), StartEnrollmentAsync, true);

        addSlotBtn = UiTheme.MakeSecondaryButton("", 30, 11);
        addSlotBtn.Click += (s, e) => OnAddSlot();

        hiddenSlotsBtn = UiTheme.MakeSecondaryButton("", 30, 10);
        hiddenSlotsBtn.Visibility = Visibility.Collapsed;
        hiddenSlotsBtn.Click += (s, e) => OnManageHiddenSlots();

        refreshBtn = UiTheme.MakeSecondaryButton("", 30, 10);
        refreshBtn.Click += (s, e) => RunOperation(I18n.T("Refreshing status…", "正在刷新状态…"), ManualRefreshAsync, false);

        Content = BuildLayout();
        ApplyStaticLocalization();
        SetFooter(I18n.T(
            "Ready · Scoped strictly to gemini:antigravity credential slot · Gentle close only (never force-kills IDE).",
            "就绪 · 仅读写本机 gemini:antigravity 凭据槽 · 坚持温和退出绝不强杀 IDE 进程。"), UiTheme.InkSecondary);

        SizeChanged += (s, e) => UpdateResponsiveColumns();
        Activated += (s, e) => { if (!previewMode) TriggerBackgroundPoll(true); };
        pollTimer.Tick += (s, e) => TriggerBackgroundPoll(false);
        Loaded += (s, e) =>
        {
            UpdateResponsiveColumns();
            if (!previewMode)
            {
                ReloadSnapshotSync();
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
        Title = I18n.T("Antigravity · Account Switcher", "Antigravity · 账号切换");
        headerTitleText.Text = I18n.T("Antigravity Account Switcher", "Antigravity 账号切换");
        settingsBtn.Content = I18n.T("Settings", "设置");
        verifyNowBtn.Content = I18n.T("Verify & Save Active", "核实并保存当前登录");
        recoverySubText.Text = I18n.T(
            "Non-blocking backup: switch freely anytime; Undo restores only when IDE is closed and slot wasn't externally modified.",
            "不锁定后续操作，随时可切到任意账号；客户端退出且凭据未被外部改写时可撤回。");
        rollbackBtn.Content = I18n.T("Undo Last Switch", "撤回上次切换");
        dismissBtn.Content = I18n.T("Dismiss", "忽略");
        busyCancelBtn.Content = I18n.T("Cancel", "取消");
        toolbarHintText.Text = I18n.T("Double-click a card or click Switch", "双击卡片或点按钮切换");
        saveCurrentBtn.Content = I18n.T("Save Active", "保存当前登录");
        enrollBtn.Content = I18n.T("Enroll Another…", "首次录入…");
        enrollBtn.ToolTip = I18n.T(
            "Back up the current login, clear gemini:antigravity, and launch Antigravity to sign into another Google account.",
            "先保存当前登录、清空活动凭据槽并启动 Antigravity 以登录另一个 Google 账号");
        addSlotBtn.Content = I18n.T("+ Add Slot", "+ 新增槽位");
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

        // Row 1: Contextual Non-Blocking Banners
        var bannerStack = new StackPanel { Margin = new Thickness(24, 0, 24, 0) };

        errorBanner.Background = UiTheme.DangerBg;
        errorBanner.BorderBrush = UiTheme.DangerBorder;
        errorBanner.BorderThickness = new Thickness(1);
        errorBanner.CornerRadius = new CornerRadius(8);
        errorBanner.Padding = new Thickness(14, 9, 14, 9);
        errorBanner.Margin = new Thickness(0, 10, 0, 0);
        errorBanner.Visibility = Visibility.Collapsed;
        errorBannerText.FontSize = 12;
        errorBannerText.Foreground = UiTheme.DangerText;
        errorBannerText.TextWrapping = TextWrapping.Wrap;
        errorBanner.Child = errorBannerText;
        bannerStack.Children.Add(errorBanner);

        activeNoticeBanner.Background = UiTheme.WarnBg;
        activeNoticeBanner.BorderBrush = UiTheme.WarnBorder;
        activeNoticeBanner.BorderThickness = new Thickness(1);
        activeNoticeBanner.CornerRadius = new CornerRadius(8);
        activeNoticeBanner.Padding = new Thickness(14, 8, 10, 8);
        activeNoticeBanner.Margin = new Thickness(0, 10, 0, 0);
        activeNoticeBanner.Visibility = Visibility.Collapsed;
        var noticeGrid = new Grid();
        noticeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        noticeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        activeNoticeText.FontSize = 11.8;
        activeNoticeText.Foreground = UiTheme.WarnText;
        activeNoticeText.VerticalAlignment = VerticalAlignment.Center;
        activeNoticeText.TextWrapping = TextWrapping.Wrap;
        Grid.SetColumn(activeNoticeText, 0);
        noticeGrid.Children.Add(activeNoticeText);
        Grid.SetColumn(verifyNowBtn, 1);
        noticeGrid.Children.Add(verifyNowBtn);
        activeNoticeBanner.Child = noticeGrid;
        bannerStack.Children.Add(activeNoticeBanner);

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
        recoveryBannerText.Foreground = UiTheme.AccentText;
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

        // Row 2: Section Toolbar
        var toolbarGrid = new Grid { Margin = new Thickness(24, 14, 24, 8) };
        toolbarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        toolbarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var leftToolbar = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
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
        saveCurrentBtn.Margin = new Thickness(0, 0, 6, 0);
        enrollBtn.Margin = new Thickness(0, 0, 6, 0);
        addSlotBtn.Margin = new Thickness(0, 0, 6, 0);
        hiddenSlotsBtn.Margin = new Thickness(0, 0, 6, 0);
        rightToolbar.Children.Add(saveCurrentBtn);
        rightToolbar.Children.Add(enrollBtn);
        rightToolbar.Children.Add(addSlotBtn);
        rightToolbar.Children.Add(hiddenSlotsBtn);
        rightToolbar.Children.Add(refreshBtn);
        Grid.SetColumn(rightToolbar, 1);
        toolbarGrid.Children.Add(rightToolbar);

        Grid.SetRow(toolbarGrid, 2);
        root.Children.Add(toolbarGrid);

        // Row 3: Scrollable Responsive Card Grid
        cardsScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        cardsScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        cardsScroll.Padding = new Thickness(24, 2, 24, 10);
        cardsScroll.Content = cardsGrid;
        Grid.SetRow(cardsScroll, 3);
        root.Children.Add(cardsScroll);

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

    private void UpdateResponsiveColumns()
    {
        double available = ActualWidth > 0 ? ActualWidth : Width;
        int desired = available < 730 ? 1 : 2;
        if (desired != currentColumnCount)
        {
            currentColumnCount = desired;
            RebuildCards();
        }
    }

    private sealed class SnapshotState
    {
        public List<AccountSlotStatus> Slots;
        public string ActiveEmail;
        public string ActiveBlobSha256;
        public string ActiveDiagnostic;
        public bool ActiveSlotEmpty;
        public string CatalogError;
        public LastSwitchBackup LastSwitch;
        public AgyClientStatus Client;
        public string VaultFingerprint;
        public string SlotFingerprint;
    }

    private SnapshotState CollectState()
    {
        var state = new SnapshotState
        {
            Client = previewMode
                ? new AgyClientStatus { State = AgyClientState.Idle, DetailText = I18n.T("No related client processes running", "无相关客户端进程运行") }
                : runtime.GetClientStatus(),
            VaultFingerprint = vault.ComputeVaultFingerprint(),
            Slots = new List<AccountSlotStatus>()
        };

        string catErr;
        var accounts = catalog.LoadAll(out catErr);
        state.CatalogError = catErr;

        try
        {
            using (var active = credentialSlot.Read())
            {
                if (active == null)
                {
                    state.ActiveSlotEmpty = true;
                    state.SlotFingerprint = "empty";
                    state.ActiveBlobSha256 = "";
                }
                else
                {
                    state.ActiveSlotEmpty = false;
                    state.ActiveBlobSha256 = active.ComputeBlobSha256Hex();
                    state.SlotFingerprint = state.ActiveBlobSha256;
                    string resolved, diag;
                    if (vault.TryResolveEmailOffline(active, accounts, out resolved, out diag))
                        state.ActiveEmail = resolved;
                    else
                        state.ActiveDiagnostic = diag;
                }
            }
        }
        catch (SwitchError ex)
        {
            state.ActiveSlotEmpty = false;
            state.ActiveDiagnostic = ex.Message;
            state.SlotFingerprint = "error";
        }

        state.Slots = vault.InspectAllSlots(accounts, state.ActiveEmail);
        state.LastSwitch = vault.DescribeLastSwitch(state.ActiveBlobSha256);
        return state;
    }

    public void ReloadSnapshotSync()
    {
        try
        {
            stateGeneration++;
            ApplyState(CollectState());
        }
        catch (SwitchError ex)
        {
            SetFooter(ex.Message, UiTheme.DangerText);
        }
        catch (Exception)
        {
            SetFooter(I18n.T(
                "Unable to read local vault state. Check folder permissions.",
                "无法读取本机状态，请检查账号存储目录权限。"), UiTheme.DangerText);
        }
    }

    private async Task ReloadSnapshotAsync()
    {
        int gen = ++stateGeneration;
        var state = await Task.Run(() => CollectState());
        if (gen == stateGeneration)
            ApplyState(state);
    }

    private void ApplyState(SnapshotState state)
    {
        observedVaultFingerprint = state.VaultFingerprint ?? "";
        observedSlotFingerprint = state.SlotFingerprint ?? "";
        clientStatus = state.Client ?? new AgyClientStatus();
        allSlots = state.Slots ?? new List<AccountSlotStatus>();
        activeEmail = state.ActiveEmail;
        activeBlobSha256 = state.ActiveBlobSha256 ?? "";
        activeDiagnostic = state.ActiveDiagnostic;
        activeSlotEmpty = state.ActiveSlotEmpty;
        catalogCorruptionError = state.CatalogError;
        lastSwitch = state.LastSwitch;

        RenderAll();
    }

    private async void TriggerBackgroundPoll(bool forceCheck)
    {
        if (busy || pollingInFlight || (!forceCheck && (!IsVisible || WindowState == WindowState.Minimized))) return;
        pollingInFlight = true;
        int capturedGen = stateGeneration;
        try
        {
            var probe = await Task.Run(() =>
            {
                var st = runtime.GetClientStatus();
                string vfp = vault.ComputeVaultFingerprint();
                string sfp;
                try { sfp = vault.ComputeActiveSlotFingerprint(); }
                catch { sfp = "error"; }
                return Tuple.Create(st, vfp, sfp);
            });

            if (busy || capturedGen != stateGeneration) return;
            bool changed = !probe.Item1.EqualsStatus(clientStatus)
                || !String.Equals(probe.Item2, observedVaultFingerprint, StringComparison.Ordinal)
                || !String.Equals(probe.Item3, observedSlotFingerprint, StringComparison.Ordinal);

            if (changed)
            {
                var state = await Task.Run(() => CollectState());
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

        var activeSlot = allSlots.FirstOrDefault(s => s.IsCurrent);
        if (activeSlot != null)
        {
            string aliasPart = String.IsNullOrEmpty(activeSlot.Entry.Alias) ? "" : " (" + activeSlot.Entry.Alias + ")";
            currentAccountText.Text = I18n.T("Active slot: ", "当前凭据：") + activeSlot.Entry.Key + aliasPart + " · " + activeSlot.Entry.Email;
            currentAccountText.Foreground = UiTheme.InkSecondary;
        }
        else if (!String.IsNullOrEmpty(activeEmail))
        {
            currentAccountText.Text = I18n.T("Active login (unsaved): ", "当前活动登录（未保存）：") + activeEmail;
            currentAccountText.Foreground = UiTheme.WarnText;
        }
        else if (activeSlotEmpty)
        {
            currentAccountText.Text = I18n.T(
                "Windows credential slot (gemini:antigravity) is empty — sign in inside Antigravity or launch a saved slot.",
                "当前 Windows 凭据槽为空（可在 Antigravity 登录或点下方已保存账号启动）");
            currentAccountText.Foreground = UiTheme.InkMuted;
        }
        else
        {
            currentAccountText.Text = I18n.T("Active credential needs verification: ", "当前凭据待核实：")
                + (activeDiagnostic ?? I18n.T("Could not identify offline", "未能离线识别身份"));
            currentAccountText.Foreground = UiTheme.WarnText;
        }

        clientStatusPill.ToolTip = clientStatus.DetailText;
        clientQuickActionBtn.Visibility = Visibility.Collapsed;
        clientQuickActionBtn.IsEnabled = !busy;
        settingsBtn.IsEnabled = !busy;
        switch (clientStatus.State)
        {
            case AgyClientState.Idle:
                clientStatusPill.Background = UiTheme.SuccessBg;
                clientStatusPill.BorderBrush = UiTheme.SuccessBorder;
                clientStatusDot.Fill = UiTheme.SuccessDot;
                clientStatusLabel.Foreground = UiTheme.SuccessText;
                clientStatusLabel.Text = I18n.T("Idle · Ready to Switch", "已退出 · 可随时切换");
                break;
            case AgyClientState.DesktopOpen:
                clientStatusPill.Background = UiTheme.WarnBg;
                clientStatusPill.BorderBrush = UiTheme.WarnBorder;
                clientStatusDot.Fill = UiTheme.WarnDot;
                clientStatusLabel.Foreground = UiTheme.WarnText;
                clientStatusLabel.Text = I18n.T("Antigravity Running", "Antigravity 运行中");
                clientQuickActionBtn.Content = I18n.T("Request Quit", "请求退出");
                clientQuickActionBtn.Visibility = Visibility.Visible;
                break;
            case AgyClientState.DesktopBackground:
                clientStatusPill.Background = UiTheme.OrangeBg;
                clientStatusPill.BorderBrush = UiTheme.OrangeBorder;
                clientStatusDot.Fill = UiTheme.OrangeDot;
                clientStatusLabel.Foreground = UiTheme.OrangeText;
                clientStatusLabel.Text = I18n.T("Background / Tray", "后台 / 托盘驻留");
                clientQuickActionBtn.Content = I18n.T("Re-check", "重新检测");
                clientQuickActionBtn.Visibility = Visibility.Visible;
                break;
            case AgyClientState.ServiceOccupied:
                clientStatusPill.Background = UiTheme.InfoBg;
                clientStatusPill.BorderBrush = UiTheme.InfoBorder;
                clientStatusDot.Fill = UiTheme.InfoDot;
                clientStatusLabel.Foreground = UiTheme.InfoText;
                clientStatusLabel.Text = I18n.T("Language Server / CLI", "语言服务 / CLI 占用");
                clientQuickActionBtn.Content = I18n.T("Re-check", "重新检测");
                clientQuickActionBtn.Visibility = Visibility.Visible;
                break;
            default:
                clientStatusPill.Background = UiTheme.DangerBg;
                clientStatusPill.BorderBrush = UiTheme.DangerBorder;
                clientStatusDot.Fill = UiTheme.DangerFill;
                clientStatusLabel.Foreground = UiTheme.DangerText;
                clientStatusLabel.Text = I18n.T("Process State Unknown", "无法确认进程状态");
                break;
        }

        string combinedErr = !String.IsNullOrEmpty(catalogCorruptionError)
            ? catalogCorruptionError
            : (settings.HasLoadError ? settings.LoadError : null);
        if (!String.IsNullOrEmpty(combinedErr))
        {
            errorBannerText.Text = combinedErr;
            errorBanner.Visibility = Visibility.Visible;
        }
        else
        {
            errorBanner.Visibility = Visibility.Collapsed;
        }

        bool activeNeedsNotice = !activeSlotEmpty && (activeSlot == null || activeSlot.VaultState != SlotVaultState.Verified);
        if (activeNeedsNotice)
        {
            if (activeSlot != null)
            {
                activeNoticeText.Text = I18n.F(
                    "Active account {0} ({1}) is not encrypted in your vault yet. Click Save to back it up.",
                    "当前活动账号 {0}（{1}）尚未在本机加密保存，建议立即保存。", activeSlot.Entry.Key, activeSlot.Entry.Email);
            }
            else if (!String.IsNullOrEmpty(activeEmail))
            {
                activeNoticeText.Text = I18n.F(
                    "Active login ({0}) is not in your vault yet. Click 'Verify & Save Active' to auto-create a slot and encrypt it locally.",
                    "检测到当前登录（{0}）尚未建槽保存，点击右侧按钮将自动建槽并加密备份。", activeEmail);
            }
            else
            {
                activeNoticeText.Text = activeDiagnostic ?? I18n.T(
                    "Active credential is not bound to a slot yet. Click 'Verify & Save Active' to identify and encrypt it locally.",
                    "检测到活动凭据尚未与槽位绑定，点击右侧按钮向 Google 核实邮箱后自动建槽并加密保存。");
            }
            activeNoticeBanner.Visibility = Visibility.Visible;
        }
        else
        {
            activeNoticeBanner.Visibility = Visibility.Collapsed;
        }

        if (lastSwitch != null)
        {
            recoveryBannerText.Text = I18n.T("Last switch backup: ", "上次切换备份：")
                + lastSwitch.SourceKey + " (" + lastSwitch.SourceEmail + ")  →  "
                + lastSwitch.TargetKey + " (" + lastSwitch.TargetEmail + ")";
            recoveryBanner.Visibility = Visibility.Visible;
        }
        else
        {
            recoveryBanner.Visibility = Visibility.Collapsed;
        }

        busyBanner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        busyCancelBtn.Visibility = (busy && activeOperation != null) ? Visibility.Visible : Visibility.Collapsed;

        var visibleSlots = allSlots.Where(s => !s.Entry.Hidden).ToList();
        var hiddenSlots = allSlots.Where(s => s.Entry.Hidden).ToList();
        int verifiedCount = visibleSlots.Count(s => s.VaultState == SlotVaultState.Verified);
        accountsHeaderText.Text = I18n.F(
            "Account Slots ({0} total · {1} saved)",
            "账号槽位（{0} 个 · 已保存 {1}）", visibleSlots.Count, verifiedCount);

        bool writeAllowed = !busy && String.IsNullOrEmpty(catalogCorruptionError);
        bool launchAllowed = writeAllowed && !settings.HasLoadError;
        saveCurrentBtn.IsEnabled = writeAllowed && !activeSlotEmpty;
        enrollBtn.IsEnabled = launchAllowed;
        addSlotBtn.IsEnabled = writeAllowed;
        refreshBtn.IsEnabled = !busy;
        hiddenSlotsBtn.Visibility = hiddenSlots.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        hiddenSlotsBtn.Content = I18n.F("Hidden ({0})", "已隐藏 ({0})", hiddenSlots.Count);
        hiddenSlotsBtn.IsEnabled = writeAllowed;

        RebuildCards();
    }

    private void RebuildCards()
    {
        cardsGrid.Children.Clear();
        cardsGrid.RowDefinitions.Clear();
        cardsGrid.ColumnDefinitions.Clear();

        var visibleSlots = allSlots.Where(s => !s.Entry.Hidden).ToList();
        if (visibleSlots.Count == 0)
        {
            cardsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cardsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var empty = BuildEmptyStateCard();
            Grid.SetRow(empty, 0);
            Grid.SetColumn(empty, 0);
            cardsGrid.Children.Add(empty);
            return;
        }

        int cols = currentColumnCount <= 1 ? 1 : 2;
        if (cols == 2)
        {
            cardsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cardsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            cardsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }
        else
        {
            cardsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        }

        int rows = (visibleSlots.Count + cols - 1) / cols;
        for (int r = 0; r < rows; r++)
            cardsGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        for (int i = 0; i < visibleSlots.Count; i++)
        {
            var card = BuildAccountCard(visibleSlots[i]);
            int row = i / cols;
            int col = cols == 2 ? (i % 2 == 0 ? 0 : 2) : 0;
            Grid.SetRow(card, row);
            Grid.SetColumn(card, col);
            cardsGrid.Children.Add(card);
        }
    }

    private UIElement BuildEmptyStateCard()
    {
        var card = new Border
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
            Text = I18n.T("No Antigravity accounts saved yet", "尚未添加任何 Antigravity 账号"),
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiTheme.InkPrimary,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        stack.Children.Add(new TextBlock
        {
            Text = I18n.T(
                "Sign in inside Antigravity first, then click 'Save Active Login' to automatically create your first DPAPI-encrypted slot — or click '+ Add Slot' to pre-register expected emails.",
                "请先在 Antigravity 内登录首个账号，点击「保存当前登录」即可自动创建槽位并加密备份；也可点「+ 新增槽位」提前登记预期邮箱。"),
            FontSize = 12,
            Foreground = UiTheme.InkSecondary,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            MaxWidth = 540,
            Margin = new Thickness(0, 6, 0, 16),
            HorizontalAlignment = HorizontalAlignment.Center
        });

        bool writeAllowed = !busy && String.IsNullOrEmpty(catalogCorruptionError);
        var btns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var saveBtn = UiTheme.MakePrimaryButton(I18n.T("Save Active Login", "保存当前登录"), 32, 16);
        saveBtn.IsEnabled = writeAllowed && !activeSlotEmpty;
        saveBtn.Margin = new Thickness(0, 0, 10, 0);
        saveBtn.Click += (s, e) => TriggerSaveCurrent();

        var addBtn = UiTheme.MakeSecondaryButton(I18n.T("+ Add Slot", "+ 新增槽位"), 32, 14);
        addBtn.IsEnabled = writeAllowed;
        addBtn.Margin = new Thickness(0, 0, 10, 0);
        addBtn.Click += (s, e) => OnAddSlot();

        var enrollNowBtn = UiTheme.MakeSecondaryButton(I18n.T("Enroll Another…", "首次录入…"), 32, 14);
        enrollNowBtn.IsEnabled = writeAllowed && !settings.HasLoadError;
        enrollNowBtn.Click += (s, e) => RunOperation(I18n.T("Preparing new account enrollment…", "正在准备首次录入…"), StartEnrollmentAsync, true);

        btns.Children.Add(saveBtn);
        btns.Children.Add(addBtn);
        btns.Children.Add(enrollNowBtn);
        stack.Children.Add(btns);
        card.Child = stack;
        return card;
    }

    private UIElement BuildAccountCard(AccountSlotStatus slot)
    {
        bool isCurrent = slot.IsCurrent;
        bool isSelected = String.Equals(selectedKey, slot.Entry.Key, StringComparison.Ordinal);
        bool isVerified = slot.VaultState == SlotVaultState.Verified;

        var normalBorder = isCurrent ? UiTheme.Accent : (isSelected ? UiTheme.CardSelectedBorder : UiTheme.BorderBrush);
        var hoverBorder = isCurrent ? UiTheme.Accent : UiTheme.CardHoverBorder;
        var normalBg = isCurrent ? UiTheme.Freeze(250, 252, 255) : UiTheme.SurfaceBg;
        var hoverBg = UiTheme.Freeze(248, 251, 255);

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
            if (e.ClickCount == 1)
            {
                selectedKey = slot.Entry.Key;
                RebuildCards();
            }
            else if (e.ClickCount == 2 && !busy && isVerified)
            {
                e.Handled = true;
                TriggerPrimaryCardAction(slot);
            }
        };

        var outer = new Grid();
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        outer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        if (isCurrent)
        {
            var stripe = new Border
            {
                Width = 4,
                Background = UiTheme.Accent,
                CornerRadius = new CornerRadius(2),
                Margin = new Thickness(8, 10, 0, 10)
            };
            Grid.SetColumn(stripe, 0);
            outer.Children.Add(stripe);
        }

        var body = new Grid { Margin = new Thickness(isCurrent ? 11 : 14, 9, 12, 9) };
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var badgeFlow = new WrapPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var keyBadge = UiTheme.MakeBadge(slot.Entry.Key,
            isCurrent ? UiTheme.Accent : UiTheme.AccentSoftBg,
            isCurrent ? UiTheme.Accent : UiTheme.AccentSoftBorder,
            isCurrent ? Brushes.White : UiTheme.AccentText, true);
        keyBadge.Margin = new Thickness(0, 0, 6, 2);
        badgeFlow.Children.Add(keyBadge);

        if (!String.IsNullOrEmpty(slot.Entry.Alias))
        {
            badgeFlow.Children.Add(new TextBlock
            {
                Text = slot.Entry.Alias,
                FontSize = 12.5,
                FontWeight = FontWeights.Bold,
                Foreground = UiTheme.InkPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 2)
            });
        }

        if (isCurrent)
        {
            var curBadge = UiTheme.MakeBadge(I18n.T("● Active", "● 当前"), UiTheme.SuccessBg, UiTheme.SuccessBorder, UiTheme.SuccessText);
            curBadge.Margin = new Thickness(0, 0, 6, 2);
            badgeFlow.Children.Add(curBadge);
        }

        if (!String.IsNullOrEmpty(slot.Entry.StatusTag))
        {
            var tagBadge = MakeStatusTagBadge(slot.Entry.StatusTag);
            tagBadge.Margin = new Thickness(0, 0, 6, 2);
            tagBadge.ToolTip = I18n.T("Manual status tag (edit via '···' menu)", "手工状态标签（可在「···」中修改或清除）");
            badgeFlow.Children.Add(tagBadge);
        }

        Grid.SetColumn(badgeFlow, 0);
        topRow.Children.Add(badgeFlow);

        var moreBtn = UiTheme.MakeSecondaryButton("···", 26, 0);
        moreBtn.Width = 28;
        moreBtn.FontWeight = FontWeights.Bold;
        moreBtn.ToolTip = I18n.T("More actions", "更多操作");
        moreBtn.IsEnabled = !busy;
        moreBtn.Click += (s, e) => OpenCardMenu(moreBtn, slot);
        Grid.SetColumn(moreBtn, 1);
        topRow.Children.Add(moreBtn);
        Grid.SetRow(topRow, 0);
        body.Children.Add(topRow);

        var emailText = new TextBlock
        {
            Text = slot.Entry.Email,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiTheme.InkPrimary,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = slot.Entry.Email,
            Margin = new Thickness(0, 5, 0, 7)
        };
        Grid.SetRow(emailText, 1);
        body.Children.Add(emailText);

        var footerLine = new Border
        {
            BorderBrush = UiTheme.Freeze(241, 245, 249),
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(0, 7, 0, 0)
        };
        var botGrid = new Grid();
        botGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        botGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var metaStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var statusLine = new TextBlock { FontSize = 11.2, TextTrimming = TextTrimming.CharacterEllipsis };
        if (slot.VaultState == SlotVaultState.Verified)
        {
            statusLine.Text = I18n.T("Saved · ", "已保存 · ") + FormatShortLocalTime(slot.SavedUtc);
            statusLine.Foreground = UiTheme.SuccessText;
        }
        else if (slot.VaultState == SlotVaultState.NotSaved)
        {
            statusLine.Text = I18n.T("Not saved · Enroll first", "未保存 · 待首次录入");
            statusLine.Foreground = UiTheme.InkMuted;
        }
        else
        {
            statusLine.Text = I18n.T("Backup error · Re-save", "备份异常 · 需重登保存");
            statusLine.Foreground = UiTheme.DangerText;
            statusLine.ToolTip = slot.VaultNote;
        }
        metaStack.Children.Add(statusLine);

        string switchedLine = FormatLastSwitched(slot.Entry.LastSwitchedUtc);
        if (!String.IsNullOrEmpty(switchedLine))
        {
            metaStack.Children.Add(new TextBlock
            {
                Text = switchedLine,
                FontSize = 10.5,
                Foreground = UiTheme.InkMuted,
                Margin = new Thickness(0, 1, 0, 0)
            });
        }
        Grid.SetColumn(metaStack, 0);
        botGrid.Children.Add(metaStack);

        Button actionBtn;
        bool writeOk = !busy && String.IsNullOrEmpty(catalogCorruptionError);
        bool launchOk = writeOk && !settings.HasLoadError;
        if (isCurrent && clientStatus.HasVerifiedWindow)
        {
            actionBtn = UiTheme.MakeTintedButton(I18n.T("Focus Window", "切到窗口"), UiTheme.AccentSoftBg, UiTheme.InfoBg, UiTheme.AccentSoftBorder, UiTheme.AccentText, 28, 12);
            actionBtn.IsEnabled = !busy;
        }
        else if (isCurrent && !isVerified)
        {
            actionBtn = UiTheme.MakePrimaryButton(I18n.T("Save Active", "保存当前"), 28, 12);
            actionBtn.IsEnabled = writeOk;
        }
        else if (isCurrent && isVerified)
        {
            actionBtn = UiTheme.MakeTintedButton(I18n.T("Launch", "直接启动"), UiTheme.AccentSoftBg, UiTheme.InfoBg, UiTheme.AccentSoftBorder, UiTheme.AccentText, 28, 12);
            actionBtn.IsEnabled = launchOk;
        }
        else if (isVerified)
        {
            actionBtn = UiTheme.MakePrimaryButton(I18n.T("Switch & Launch", "切换并启动"), 28, 12);
            actionBtn.IsEnabled = launchOk;
        }
        else
        {
            actionBtn = UiTheme.MakeSecondaryButton(I18n.T("Enroll", "首次录入"), 28, 11);
            actionBtn.IsEnabled = launchOk;
        }
        actionBtn.FontSize = 11.8;
        actionBtn.Click += (s, e) => TriggerPrimaryCardAction(slot);
        Grid.SetColumn(actionBtn, 1);
        botGrid.Children.Add(actionBtn);

        footerLine.Child = botGrid;
        Grid.SetRow(footerLine, 2);
        body.Children.Add(footerLine);

        Grid.SetColumn(body, 1);
        outer.Children.Add(body);
        card.Child = outer;
        return card;
    }

    private static Border MakeStatusTagBadge(string tag)
    {
        string lower = (tag ?? "").ToLowerInvariant();
        if (tag.Contains("冷却") || tag.Contains("限额") || tag.Contains("满") || lower.Contains("cool") || lower.Contains("limit"))
            return UiTheme.MakeBadge(tag, UiTheme.WarnBg, UiTheme.WarnBorder, UiTheme.WarnText);
        if (tag.Contains("主力") || tag.Contains("常用") || lower.Contains("primary") || lower.Contains("main") || lower.Contains("freq"))
            return UiTheme.MakeBadge(tag, UiTheme.IndigoBg, UiTheme.IndigoBorder, UiTheme.IndigoText);
        return UiTheme.MakeBadge(tag, UiTheme.SubtleBg, UiTheme.BorderBrush, UiTheme.InkSecondary);
    }

    private static string FormatShortLocalTime(DateTime? utc)
    {
        if (!utc.HasValue) return "";
        var local = utc.Value.ToLocalTime();
        if (local.Date == DateTime.Now.Date) return I18n.T("Today ", "今天 ") + local.ToString("HH:mm");
        return local.ToString("MM-dd HH:mm");
    }

    private static string FormatLastSwitched(string isoUtc)
    {
        if (String.IsNullOrEmpty(isoUtc)) return "";
        DateTime parsed;
        if (!DateTime.TryParse(isoUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out parsed))
            return "";
        return I18n.T("Last used ", "上次切入 ") + FormatShortLocalTime(parsed);
    }

    private void OpenCardMenu(Button anchor, AccountSlotStatus slot)
    {
        var menu = new ContextMenu { FontFamily = UiTheme.DefaultFont, FontSize = 12.2 };
        bool isVerified = slot.VaultState == SlotVaultState.Verified;
        bool writeOk = String.IsNullOrEmpty(catalogCorruptionError);
        bool launchOk = writeOk && !settings.HasLoadError;

        if (isVerified)
        {
            var primary = new MenuItem
            {
                Header = slot.IsCurrent
                    ? (clientStatus.HasVerifiedWindow ? I18n.T("Focus Antigravity Window", "切到 Antigravity 窗口") : I18n.T("Launch Antigravity", "直接启动 Antigravity"))
                    : I18n.T("Switch & Launch Antigravity", "切换并启动 Antigravity"),
                FontWeight = FontWeights.SemiBold,
                IsEnabled = launchOk || (slot.IsCurrent && clientStatus.HasVerifiedWindow)
            };
            primary.Click += (s, e) => TriggerPrimaryCardAction(slot);
            menu.Items.Add(primary);

            if (!slot.IsCurrent)
            {
                var switchOnly = new MenuItem { Header = I18n.T("Switch Credentials Only (No Launch)", "仅切换凭据（不启动）"), IsEnabled = writeOk };
                switchOnly.Click += (s, e) => RunOperation(
                    I18n.F("Switching to {0}…", "正在切换到 {0}…", slot.Entry.Key),
                    token => SwitchToSlotAsync(slot.Entry, false, token), true);
                menu.Items.Add(switchOnly);
            }
        }
        else
        {
            var enrollItem = new MenuItem { Header = I18n.T("Enroll This Account…", "首次录入此账号…"), IsEnabled = launchOk };
            enrollItem.Click += (s, e) => RunOperation(I18n.T("Preparing enrollment…", "正在准备首次录入…"), StartEnrollmentAsync, true);
            menu.Items.Add(enrollItem);
        }

        var editMeta = new MenuItem { Header = I18n.T("Edit Alias & Status Tag…", "编辑备注与手工标签…"), IsEnabled = writeOk };
        editMeta.Click += (s, e) => OnEditMetadata(slot.Entry);
        menu.Items.Add(editMeta);

        menu.Items.Add(new Separator());

        var hideItem = new MenuItem
        {
            Header = I18n.T("Hide Slot (Keep Encrypted Backup)", "隐藏此槽位（保留加密备份）"),
            Foreground = UiTheme.InkSecondary,
            IsEnabled = writeOk && !slot.IsCurrent
        };
        hideItem.Click += (s, e) => OnHideSlot(slot.Entry);
        menu.Items.Add(hideItem);

        var removeItem = new MenuItem
        {
            Header = I18n.T("Remove Slot & Backup…", "从切换器移除此槽位…"),
            Foreground = UiTheme.DangerText,
            IsEnabled = writeOk
        };
        removeItem.Click += (s, e) => OnRemoveSlot(slot);
        menu.Items.Add(removeItem);

        menu.PlacementTarget = anchor;
        menu.IsOpen = true;
    }

    private void OnOpenSettings()
    {
        if (busy) return;
        var opts = new SettingsDialogOptions
        {
            ClientLabelEn = "Antigravity Executable (Antigravity.exe)",
            ClientLabelZh = "Antigravity 客户端程序（Antigravity.exe）",
            DetectedClientPath = runtime.TryAutoDetectExePath(),
            ShowCliPath = false,
            ShowCustomLauncher = true
        };
        if (SettingsDialog.Show(this, settings, opts))
        {
            ReloadSnapshotSync();
            SetFooter(I18n.T("Settings saved.", "设置已保存。"), UiTheme.SuccessText);
        }
    }

    private void TriggerSaveCurrent()
    {
        if (busy) return;
        var accounts = allSlots.Select(s => s.Entry).ToList();
        string approvedSha = null;
        string pendingSha;
        if (vault.TryGetPendingOnlineVerifyFingerprint(accounts, out pendingSha))
        {
            if (settings.HasLoadError)
            {
                SetFooter(settings.LoadError, UiTheme.DangerText);
                return;
            }
            bool allow = CommonDialogs.Confirm(this,
                I18n.T("Verify Account Email via Google", "通过 Google 核实当前账号邮箱"),
                I18n.T(
                    "Your current Antigravity credential does not embed a local email label.\n\nAllow a one-time HTTPS request to openidconnect.googleapis.com/v1/userinfo using this specific OAuth token to read the verified email and create/bind the local slot?",
                    "当前 Antigravity 活动凭据不含本地邮箱标签。\n\n是否允许针对当前这组登录令牌向 openidconnect.googleapis.com/v1/userinfo 发起一次只读请求以读取已验证邮箱，并自动创建/绑定本机槽位？"),
                I18n.T("Verify & Save", "允许核实并保存"));
            if (!allow) return;
            approvedSha = pendingSha;
        }
        RunOperation(I18n.T("Verifying and encrypting active login…", "正在核实并加密保存当前登录…"),
            token => SaveCurrentAsync(approvedSha, token), true);
    }

    private void TriggerPrimaryCardAction(AccountSlotStatus slot)
    {
        if (busy) return;
        if (slot.IsCurrent && clientStatus.HasVerifiedWindow)
        {
            if (runtime.BringDesktopToFront())
                SetFooter(I18n.T("Focused the running Antigravity window.", "已切换到正在运行的 Antigravity 窗口。"), UiTheme.SuccessText);
            else
                SetFooter(I18n.T("No visible Antigravity window found; please refresh.", "未找到可见的 Antigravity 窗口，请刷新状态。"), UiTheme.WarnText);
            return;
        }
        if (slot.IsCurrent && slot.VaultState != SlotVaultState.Verified)
        {
            TriggerSaveCurrent();
            return;
        }
        if (slot.IsCurrent && slot.VaultState == SlotVaultState.Verified)
        {
            RunOperation(I18n.T("Launching Antigravity…", "正在启动 Antigravity…"), LaunchCurrentOnlyAsync, true);
            return;
        }
        if (slot.VaultState != SlotVaultState.Verified)
        {
            RunOperation(I18n.T("Preparing enrollment…", "正在准备首次录入…"), StartEnrollmentAsync, true);
            return;
        }
        RunOperation(
            I18n.F("Switching to {0} ({1})…", "正在切换到 {0}（{1}）…", slot.Entry.Key, slot.Entry.Email),
            token => SwitchToSlotAsync(slot.Entry, true, token), true);
    }

    private void OnClientQuickAction()
    {
        if (busy) return;
        if (clientStatus.State == AgyClientState.DesktopOpen)
        {
            if (!CommonDialogs.Confirm(this,
                I18n.T("Gracefully Close Antigravity", "温和退出 Antigravity"),
                I18n.T(
                    "Please make sure your editor files and running agent tasks are saved.\n\nClick 'Request Quit' to send a normal WM_CLOSE signal to verified Antigravity windows (processes are never force-killed).",
                    "请先确认编辑器、正在运行的任务及更改已保存。\n\n点击「发送退出请求」将向已核实的 Antigravity 窗口发送正常关闭信号（绝不强杀进程）。"),
                I18n.T("Request Quit", "发送退出请求")))
                return;
            RunOperation(I18n.T("Waiting for Antigravity to exit gracefully…", "正在等待 Antigravity 正常退出…"), RequestGracefulCloseOnlyAsync, true);
        }
        else
        {
            RunOperation(I18n.T("Re-checking process state…", "正在重新检测进程状态…"), ManualRefreshAsync, false);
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
        catch (SwitchError ex)
        {
            SetFooter(ex.Message, UiTheme.DangerText);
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
        }
        if (closeRequested)
        {
            Close();
            return;
        }
        try { await ReloadSnapshotAsync(); }
        catch { RenderAll(); }
    }

    private async Task ManualRefreshAsync(CancellationToken token)
    {
        await ReloadSnapshotAsync();
        SetFooter(I18n.F("Status refreshed ({0}).", "状态已刷新（{0}）。", DateTime.Now.ToString("HH:mm:ss")), UiTheme.InkSecondary);
    }

    private async Task SaveCurrentAsync(string approvedOnlineBlobSha256, CancellationToken token)
    {
        bool created = false;
        var saved = await Task.Run(() => vault.CaptureCurrent(token, out created, approvedOnlineBlobSha256));
        SetFooter(created
            ? I18n.F("Auto-created {0} and encrypted backup for {1}.", "已自动建槽 {0} 并加密保存：{1}", saved.Key, saved.Email)
            : I18n.F("Verified and encrypted backup: {0} · {1}", "已核实并加密保存：{0} · {1}", saved.Key, saved.Email),
            UiTheme.SuccessText);
    }

    private async Task LaunchCurrentOnlyAsync(CancellationToken token)
    {
        if (!await EnsureIdleSafelyAsync(I18n.T("launch Antigravity", "启动 Antigravity"), token))
        {
            SetFooter(I18n.T("Launch cancelled.", "已取消启动。"), UiTheme.InkSecondary);
            return;
        }
        busyBannerText.Text = I18n.T("Launching Antigravity…", "正在启动 Antigravity…");
        var res = await Task.Run(() => runtime.StartApp());
        if (res.ConfirmedRunning)
            SetFooter(I18n.T("Antigravity launched.", "Antigravity 已启动。") + (res.HookNotice ?? ""), UiTheme.SuccessText);
        else
            SetFooter(I18n.T("Launch requested; waiting for Antigravity window.", "已发起启动请求，请确认 Antigravity 窗口是否打开。") + (res.HookNotice ?? ""), UiTheme.WarnText);
    }

    private async Task<bool> EnsureIdleSafelyAsync(string targetSummary, CancellationToken token)
    {
        var st = await Task.Run(() => runtime.GetClientStatus());
        if (!st.IsRunning) return true;

        if (st.State == AgyClientState.Unknown)
            throw new SwitchError(I18n.T("Unable to verify Antigravity process state; writes paused.", "无法核实 Antigravity 进程状态，已按安全策略暂停写入。"));

        if (st.State == AgyClientState.DesktopOpen)
        {
            bool ok = CommonDialogs.Confirm(this,
                I18n.T("Close Antigravity & Continue", "退出 Antigravity 后继续"),
                I18n.F(
                    "Antigravity is running ({0}).\nPlease ensure editor edits and agent tasks are saved.\n\nClick 'Quit & Continue' to send a gentle close request, then {1} (processes are never force-killed).",
                    "Antigravity 正在运行（{0}）。\n请确认所有编辑器修改和代理任务均已保存。\n\n点击「温和退出并继续」将发送正常关闭信号并等待退出，之后{1}（绝不强杀进程）。",
                    st.DetailText, targetSummary),
                I18n.T("Quit & Continue", "温和退出并继续"));
            if (!ok) return false;

            busyBannerText.Text = I18n.T("Waiting for Antigravity and background services to exit…", "正在等待 Antigravity 及后台服务正常退出…");
            st = await runtime.RequestGracefulCloseAsync(token);
            if (!st.IsRunning) return true;
        }

        // Never force-kill Antigravity / language_server / agy
        while (st.IsRunning)
        {
            string guide = st.State == AgyClientState.ServiceOccupied
                ? I18n.F(
                    "Standalone language_server or agy CLI is still running ({0}).\n\nPlease close related terminals or wait for background services to exit, then click 'Re-check'.",
                    "检测到独立的语言服务或 CLI 仍在运行（{0}）。\n\n请先关闭相关终端或等待语言服务退出，然后点击「重新检测」。", st.DetailText)
                : I18n.F(
                    "Antigravity processes are still running in the background or tray ({0}).\n\nPress Ctrl+Q in Antigravity or right-click its tray icon and choose Quit, then click 'Re-check'.\n(To protect your IDE workspaces, this tool never force-kills processes.)",
                    "Antigravity 仍有进程在后台或托盘驻留（{0}）。\n\n请在 Antigravity 中按 Ctrl+Q 选择 Quit，或在系统托盘图标右键选择 Quit 完全退出，然后点击「重新检测」。\n（为保护编辑器工作区与正在运行的任务，切换器不会强制结束进程。）",
                    st.DetailText);

            bool retry = CommonDialogs.Confirm(this,
                I18n.T("Waiting for Clean Exit", "等待完全退出后继续"),
                guide, I18n.T("Re-check", "重新检测"), I18n.T("Cancel Switch", "取消切换"));
            if (!retry) return false;
            busyBannerText.Text = I18n.T("Re-checking process state…", "正在重新检测进程状态…");
            st = await Task.Run(() => runtime.GetClientStatus());
        }
        return true;
    }

    private async Task RequestGracefulCloseOnlyAsync(CancellationToken token)
    {
        var st = await runtime.RequestGracefulCloseAsync(token);
        if (!st.IsRunning)
        {
            SetFooter(I18n.T("Antigravity exited cleanly. Ready to switch accounts.", "Antigravity 已完全退出，现在可以安全切换账号。"), UiTheme.SuccessText);
            return;
        }
        CommonDialogs.Info(this,
            I18n.T("Background Processes Still Running", "仍有后台进程驻留"),
            I18n.F(
                "Processes remain after closing the window ({0}).\n\nRight-click Antigravity in the system tray and choose Quit (or close related terminals), then click 'Re-check'.",
                "窗口关闭后仍检测到进程驻留（{0}）。\n\n请在右下角系统托盘右键 Antigravity 选择 Quit（或退出相关终端），再点顶部「重新检测」。",
                st.DetailText));
        SetFooter(I18n.F("Still running: {0}", "仍有进程运行：{0}", st.DetailText), UiTheme.WarnText);
    }

    private async Task SwitchToSlotAsync(AccountEntry target, bool launchAfter, CancellationToken token)
    {
        string goal = launchAfter
            ? I18n.F("switch to {0} ({1})", "切换到 {0}（{1}）", target.Key, target.Email)
            : I18n.F("write credentials for {0} ({1})", "仅切换凭据到 {0}（{1}）", target.Key, target.Email);
        if (!await EnsureIdleSafelyAsync(goal, token))
        {
            SetFooter(I18n.T("Switch cancelled.", "已取消切换。"), UiTheme.InkSecondary);
            return;
        }

        busyBannerText.Text = I18n.F("Backing up outgoing account & writing {0}…", "正在备份离开账号并写入 {0} 凭据…", target.Key);
        using (var receipt = await Task.Run(() => vault.SwitchTo(target.Key, runtime.AssertIdle, token)))
        {
            if (!launchAfter)
            {
                SetFooter(I18n.F("Wrote credentials for {0} ({1}) (IDE not launched).", "已写入 {0}（{1}）凭据（未启动客户端）。",
                    target.Key, target.Email), UiTheme.SuccessText);
                return;
            }

            busyBannerText.Text = I18n.T("Credentials written. Launching Antigravity…", "凭据已写入，正在启动 Antigravity…");
            Exception launchError = null;
            AgyLaunchResult launchRes = null;
            try
            {
                launchRes = await Task.Run(() => runtime.StartApp());
            }
            catch (Exception ex)
            {
                launchError = ex;
            }

            if (launchError != null)
            {
                bool rolledBack = false;
                if (!runtime.GetClientStatus().IsRunning)
                {
                    try { rolledBack = await Task.Run(() => vault.TryRollbackAfterLaunchFailure(receipt, runtime.AssertIdle)); }
                    catch { }
                }
                if (rolledBack)
                {
                    throw new SwitchError(launchError.Message + I18n.T(
                        " (IDE did not start; previous credential automatically restored.)",
                        "（客户端未启动，已自动恢复原凭据）"));
                }
                throw launchError;
            }

            if (launchRes != null && launchRes.ConfirmedRunning)
            {
                SetFooter(I18n.F("Switched to {0} ({1}) and confirmed Antigravity started.", "已写入 {0}（{1}）并确认启动，请在应用左下角核对邮箱。",
                    target.Key, target.Email) + (launchRes.HookNotice ?? ""), UiTheme.SuccessText);
            }
            else
            {
                SetFooter(I18n.F("Switched to {0} ({1}) and requested launch (startup not yet observed; rollback backup retained).",
                    "已写入 {0}（{1}）并发起启动（暂未观察到窗口，已保留撤回备份）。",
                    target.Key, target.Email) + (launchRes == null ? "" : (launchRes.HookNotice ?? "")), UiTheme.WarnText);
            }
        }
    }

    private async Task StartEnrollmentAsync(CancellationToken token)
    {
        if (!await EnsureIdleSafelyAsync(I18n.T("clear active slot and open sign-in", "清空活动槽并打开登录页"), token))
        {
            SetFooter(I18n.T("Enrollment cancelled.", "已取消首次录入。"), UiTheme.InkSecondary);
            return;
        }

        busyBannerText.Text = I18n.T("Saving current account and launching Antigravity sign-in…", "正在加密保存原账号并打开 Antigravity 登录页…");
        AgyLaunchResult res = null;
        await Task.Run(() => vault.PrepareEnrollment(runtime.AssertIdle, () => { res = runtime.StartApp(); }, token));
        string hookNotice = res == null ? null : res.HookNotice;

        CommonDialogs.Info(this,
            I18n.T("Enrollment Ready", "已发起首次录入"),
            I18n.T(
                "Your previous login was backed up first, and Antigravity has been launched to the sign-in screen.\n\n1. Sign in with the new Google account inside Antigravity.\n2. Return to this window and click 'Save Active'.\n3. The account will automatically match or create a slot by its verified email.",
                "原账号已先加密保存，Antigravity 已请求启动到登录页。\n\n1. 在 Antigravity 中登录目标 Google 账号（不需要先点退出登录）。\n2. 登录成功后回到本窗口，点击顶部「保存当前登录」。\n3. 程序将按实际登录邮箱自动建槽或匹配对应槽位。")
            + (String.IsNullOrEmpty(hookNotice) ? "" : "\n\n" + hookNotice));
        SetFooter(I18n.T("Active slot cleared & IDE launched. Click 'Save Active' after signing in.", "已清空活动槽并发起启动，登录完成后请点「保存当前登录」。"), UiTheme.SuccessText);
    }

    private async Task RestoreLastSwitchAsync(CancellationToken token)
    {
        if (lastSwitch == null) return;
        string goal = I18n.F("undo last switch (restore {0})", "撤回上次切换（恢复 {0}）", lastSwitch.SourceKey);
        if (!await EnsureIdleSafelyAsync(goal, token))
        {
            SetFooter(I18n.T("Rollback cancelled.", "已取消撤回。"), UiTheme.InkSecondary);
            return;
        }

        busyBannerText.Text = I18n.T("Verifying and restoring previous credential…", "正在校验并撤回上次切换…");
        await Task.Run(() => vault.RestoreLastSwitch(runtime.AssertIdle));
        SetFooter(I18n.F("Rolled back last switch; restored {0}.", "已撤回上次切换，Windows 凭据槽已恢复为 {0}。", lastSwitch.SourceKey), UiTheme.SuccessText);
    }

    private async Task DismissLastSwitchAsync(CancellationToken token)
    {
        await Task.Run(() => vault.DismissLastSwitch());
        SetFooter(I18n.T("Backup notice dismissed (all vault records remain intact).", "已清除上次切换备份提示（所有账号备份仍在列表中）。"), UiTheme.InkSecondary);
    }

    private void OnEditMetadata(AccountEntry entry)
    {
        string alias, tag;
        if (AgyDialogs.PromptAliasAndTag(this, entry, out alias, out tag))
        {
            try
            {
                catalog.UpdateMetadata(entry.Key, alias, tag);
                ReloadSnapshotSync();
                SetFooter(I18n.F("Updated alias & tag for {0}.", "已更新 {0} 的备注与手工标签。", entry.Key), UiTheme.SuccessText);
            }
            catch (SwitchError ex)
            {
                SetFooter(ex.Message, UiTheme.DangerText);
            }
        }
    }

    private void OnAddSlot()
    {
        string email, alias;
        if (AgyDialogs.PromptNewSlot(this, out email, out alias))
        {
            try
            {
                var added = catalog.AddSlot(email, alias);
                ReloadSnapshotSync();
                SetFooter(I18n.F("Created slot {0} ({1}). Use 'Enroll Another…' to bind credentials.",
                    "已创建槽位 {0}（{1}），可通过「首次录入…」完成绑定。", added.Key, added.Email), UiTheme.SuccessText);
            }
            catch (SwitchError ex)
            {
                SetFooter(ex.Message, UiTheme.DangerText);
            }
        }
    }

    private void OnHideSlot(AccountEntry entry)
    {
        if (!CommonDialogs.Confirm(this,
            I18n.T("Hide Account Slot", "隐藏账号槽位"),
            I18n.F("Hide {0} ({1})?\n\nThis only hides the card; the local encrypted backup is preserved and can be restored via 'Hidden' anytime.",
                "确定隐藏 {0}（{1}）？\n\n仅从界面隐藏，不会删除本机加密备份文件，随时可从顶部「已隐藏」恢复显示。",
                entry.Key, entry.Email),
            I18n.T("Hide Slot", "隐藏槽位")))
            return;
        try
        {
            catalog.SetHidden(entry.Key, true);
            ReloadSnapshotSync();
            SetFooter(I18n.F("Hidden {0} (encrypted backup preserved).", "已隐藏槽位 {0}（加密备份已保留）。", entry.Key), UiTheme.InkSecondary);
        }
        catch (SwitchError ex)
        {
            SetFooter(ex.Message, UiTheme.DangerText);
        }
    }

    private void OnRemoveSlot(AccountSlotStatus slot)
    {
        string extra = slot.IsCurrent
            ? I18n.T("\n\nNote: This only removes the encrypted backup from this switcher; your active Windows Credential Manager login is not deleted.",
                "\n\n注意：仅从切换器移除该槽位与加密备份，不会删除当前活动的 Windows 凭据。")
            : "";
        if (!CommonDialogs.Confirm(this,
            I18n.T("Remove Account Slot", "移除账号槽位"),
            I18n.F("Remove {0} ({1}) and delete its encrypted vault backup?{2}",
                "确定移除 {0}（{1}）并删除其本机加密备份文件？{2}", slot.Entry.Key, slot.Entry.Email, extra),
            I18n.T("Remove", "确认移除"), I18n.T("Cancel", "取消"), true))
            return;
        try
        {
            vault.DeleteSlotAndBackup(slot.Entry.Key, slot.Entry.Email);
            ReloadSnapshotSync();
            SetFooter(I18n.F("Removed slot {0} ({1}).", "已移除槽位 {0}（{1}）。", slot.Entry.Key, slot.Entry.Email), UiTheme.InkSecondary);
        }
        catch (SwitchError ex)
        {
            SetFooter(ex.Message, UiTheme.DangerText);
        }
    }

    private void OnManageHiddenSlots()
    {
        var hidden = allSlots.Where(s => s.Entry.Hidden).Select(s => s.Entry).ToList();
        if (hidden.Count == 0) return;
        string restoredKey = AgyDialogs.PromptRestoreHidden(this, hidden);
        if (String.IsNullOrEmpty(restoredKey)) return;
        try
        {
            catalog.SetHidden(restoredKey, false);
            ReloadSnapshotSync();
            SetFooter(I18n.F("Restored slot {0}.", "已恢复显示槽位 {0}。", restoredKey), UiTheme.SuccessText);
        }
        catch (SwitchError ex)
        {
            SetFooter(ex.Message, UiTheme.DangerText);
        }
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
