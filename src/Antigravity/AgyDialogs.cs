using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

internal static class AgyDialogs
{
    public static bool PromptAliasAndTag(Window owner, AccountEntry entry, out string alias, out string statusTag)
    {
        alias = entry.Alias;
        statusTag = entry.StatusTag;

        var dlg = CommonDialogs.CreateDialogShell(owner, I18n.T("Edit Alias & Status Tag", "编辑备注与手工标签"), 440);
        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        root.Children.Add(new TextBlock
        {
            Text = entry.Key + " · " + entry.Email,
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiTheme.InkPrimary,
            Margin = new Thickness(0, 0, 0, 12)
        });

        root.Children.Add(new TextBlock
        {
            Text = I18n.T("Alias (optional, e.g. 'Main Work', 'Backup')", "备注名称（可选，如「主力工作」「备用号」）"),
            FontSize = 12,
            Foreground = UiTheme.InkSecondary,
            Margin = new Thickness(0, 0, 0, 5)
        });
        var aliasBox = new TextBox
        {
            Text = entry.Alias ?? "",
            MaxLength = 24,
            Height = 33,
            FontSize = 12.5,
            Padding = new Thickness(9, 5, 9, 5),
            BorderBrush = UiTheme.StrongBorder,
            BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 12)
        };
        root.Children.Add(aliasBox);

        root.Children.Add(new TextBlock
        {
            Text = I18n.T("Manual Status Tag (optional, local display only)", "手工状态标签（可选，仅本机展示提示）"),
            FontSize = 12,
            Foreground = UiTheme.InkSecondary,
            Margin = new Thickness(0, 0, 0, 6)
        });
        var tagBox = new TextBox
        {
            Text = entry.StatusTag ?? "",
            MaxLength = 16,
            Height = 33,
            FontSize = 12.5,
            Padding = new Thickness(9, 5, 9, 5),
            BorderBrush = UiTheme.StrongBorder,
            BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8)
        };
        root.Children.Add(tagBox);

        string[] presetLabels = I18n.IsChinese
            ? new[] { "清除标签", "主力", "备用", "额度冷却中", "高频常用" }
            : new[] { "Clear Tag", "Primary", "Backup", "Cooldown", "Frequent" };
        var presets = new WrapPanel { Margin = new Thickness(0, 0, 0, 16) };
        for (int i = 0; i < presetLabels.Length; i++)
        {
            string label = presetLabels[i];
            string value = i == 0 ? "" : label;
            var chip = UiTheme.MakeSecondaryButton(label, 26, 9);
            chip.FontSize = 11.5;
            chip.Margin = new Thickness(0, 0, 6, 6);
            chip.Click += (s, e) => { tagBox.Text = value; };
            presets.Children.Add(chip);
        }
        root.Children.Add(presets);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = UiTheme.MakeSecondaryButton(I18n.T("Cancel", "取消"), 32, 15);
        cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        cancelBtn.IsCancel = true;
        cancelBtn.Click += (s, e) => { dlg.DialogResult = false; };
        var okBtn = UiTheme.MakePrimaryButton(I18n.T("Save", "保存"), 32, 18);
        okBtn.IsDefault = true;
        okBtn.Click += (s, e) => { dlg.DialogResult = true; };
        actions.Children.Add(cancelBtn);
        actions.Children.Add(okBtn);
        root.Children.Add(actions);

        dlg.Content = root;
        dlg.Loaded += (s, e) => { aliasBox.Focus(); aliasBox.SelectAll(); };
        if (dlg.ShowDialog() == true)
        {
            alias = aliasBox.Text;
            statusTag = tagBox.Text;
            return true;
        }
        return false;
    }

    public static bool PromptNewSlot(Window owner, out string email, out string alias)
    {
        email = "";
        alias = "";
        var dlg = CommonDialogs.CreateDialogShell(owner, I18n.T("Add Account Slot", "新增账号槽位"), 455);
        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        root.Children.Add(new TextBlock
        {
            Text = I18n.T("Add Expected Google Account Slot", "新增预期 Google 账号槽位"),
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiTheme.InkPrimary,
            Margin = new Thickness(0, 0, 0, 6)
        });
        root.Children.Add(new TextBlock
        {
            Text = I18n.T(
                "Pre-register a slot before signing in, or skip this dialog and click 'Save Active' to auto-create slots from your active Antigravity session.",
                "可提前登记预期邮箱（自动递增分配 Slot 编号）；也可直接点击主界面「保存当前登录」，程序会自动识别并创建槽位。"),
            FontSize = 11.8,
            Foreground = UiTheme.InkSecondary,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 19,
            Margin = new Thickness(0, 0, 0, 12)
        });

        root.Children.Add(new TextBlock
        {
            Text = I18n.T("Google Email (required)", "预期 Google 邮箱（必填）"),
            FontSize = 12,
            Foreground = UiTheme.InkPrimary,
            Margin = new Thickness(0, 0, 0, 5)
        });
        var emailBox = new TextBox
        {
            MaxLength = 160,
            Height = 33,
            FontSize = 12.5,
            Padding = new Thickness(9, 5, 9, 5),
            BorderBrush = UiTheme.StrongBorder,
            BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 10)
        };
        root.Children.Add(emailBox);

        root.Children.Add(new TextBlock
        {
            Text = I18n.T("Alias (optional)", "备注名称（可选）"),
            FontSize = 12,
            Foreground = UiTheme.InkSecondary,
            Margin = new Thickness(0, 0, 0, 5)
        });
        var aliasBox = new TextBox
        {
            MaxLength = 24,
            Height = 33,
            FontSize = 12.5,
            Padding = new Thickness(9, 5, 9, 5),
            BorderBrush = UiTheme.StrongBorder,
            BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8)
        };
        root.Children.Add(aliasBox);

        var errText = new TextBlock { FontSize = 11.5, Foreground = UiTheme.DangerText, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 0, 0, 10) };
        root.Children.Add(errText);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0) };
        var cancelBtn = UiTheme.MakeSecondaryButton(I18n.T("Cancel", "取消"), 32, 15);
        cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        cancelBtn.IsCancel = true;
        cancelBtn.Click += (s, e) => { dlg.DialogResult = false; };
        var okBtn = UiTheme.MakePrimaryButton(I18n.T("Create Slot", "创建槽位"), 32, 16);
        okBtn.IsDefault = true;
        okBtn.Click += (s, e) =>
        {
            if (!AccountCatalog.IsValidEmail(emailBox.Text))
            {
                errText.Text = I18n.T("Please enter a valid email address (e.g. alex@example.com).", "请输入有效的邮箱地址（例如 alex@example.com）。");
                errText.Visibility = Visibility.Visible;
                return;
            }
            dlg.DialogResult = true;
        };
        actions.Children.Add(cancelBtn);
        actions.Children.Add(okBtn);
        root.Children.Add(actions);

        dlg.Content = root;
        dlg.Loaded += (s, e) => { emailBox.Focus(); };
        if (dlg.ShowDialog() == true)
        {
            email = emailBox.Text;
            alias = aliasBox.Text;
            return true;
        }
        return false;
    }

    public static string PromptRestoreHidden(Window owner, List<AccountEntry> hiddenList)
    {
        string chosenKey = null;
        var dlg = CommonDialogs.CreateDialogShell(owner, I18n.T("Hidden Account Slots", "已隐藏的账号槽位"), 450);
        dlg.MaxHeight = Math.Max(360, SystemParameters.WorkArea.Height - 60);

        var outer = new Grid { Margin = new Thickness(22, 18, 22, 18) };
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        outer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(new TextBlock
        {
            Text = I18n.T("Restore Hidden Account Slots", "恢复隐藏的账号槽位"),
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiTheme.InkPrimary,
            Margin = new Thickness(0, 0, 0, 6)
        });
        header.Children.Add(new TextBlock
        {
            Text = I18n.T(
                "Hiding keeps your local DPAPI backup intact. Click Restore to show a slot again:",
                "隐藏不会删除本机加密备份，点击对应项即可重新显示在主界面中："),
            FontSize = 12,
            Foreground = UiTheme.InkSecondary,
            TextWrapping = TextWrapping.Wrap
        });
        Grid.SetRow(header, 0);
        outer.Children.Add(header);

        var scroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(220, SystemParameters.WorkArea.Height - 250)
        };
        var listPanel = new StackPanel();
        foreach (var entry in hiddenList)
        {
            var captured = entry;
            var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lbl = new TextBlock
            {
                Text = captured.Key + " · " + captured.Email,
                FontSize = 12.5,
                Foreground = UiTheme.InkPrimary,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetColumn(lbl, 0);
            row.Children.Add(lbl);
            var btn = UiTheme.MakeTintedButton(I18n.T("Restore", "恢复显示"), UiTheme.AccentSoftBg, UiTheme.InfoBg, UiTheme.AccentSoftBorder, UiTheme.AccentText, 28, 12);
            btn.Margin = new Thickness(10, 0, 0, 0);
            btn.Click += (s, e) => { chosenKey = captured.Key; dlg.DialogResult = true; };
            Grid.SetColumn(btn, 1);
            row.Children.Add(btn);
            listPanel.Children.Add(row);
        }
        scroll.Content = listPanel;
        Grid.SetRow(scroll, 1);
        outer.Children.Add(scroll);

        var closeBtn = UiTheme.MakeSecondaryButton(I18n.T("Close", "关闭"), 30, 16);
        closeBtn.HorizontalAlignment = HorizontalAlignment.Right;
        closeBtn.Margin = new Thickness(0, 10, 0, 0);
        closeBtn.IsCancel = true;
        closeBtn.Click += (s, e) => { dlg.DialogResult = false; };
        Grid.SetRow(closeBtn, 2);
        outer.Children.Add(closeBtn);

        dlg.Content = outer;
        dlg.ShowDialog();
        return chosenKey;
    }
}
