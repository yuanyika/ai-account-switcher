using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

internal static class UiTheme
{
    public static readonly FontFamily FontZh = new FontFamily("Microsoft YaHei UI, Segoe UI");
    public static readonly FontFamily FontEn = new FontFamily("Segoe UI, Microsoft YaHei UI");

    public static FontFamily DefaultFont
    {
        get { return I18n.IsChinese ? FontZh : FontEn; }
    }

    public static readonly SolidColorBrush CanvasBg = Freeze(244, 246, 250);
    public static readonly SolidColorBrush SurfaceBg = Freeze(255, 255, 255);
    public static readonly SolidColorBrush SubtleBg = Freeze(248, 250, 252);
    public static readonly SolidColorBrush BorderBrush = Freeze(226, 232, 240);
    public static readonly SolidColorBrush StrongBorder = Freeze(203, 213, 225);

    public static readonly SolidColorBrush InkPrimary = Freeze(15, 23, 42);
    public static readonly SolidColorBrush InkSecondary = Freeze(71, 85, 105);
    public static readonly SolidColorBrush InkMuted = Freeze(148, 163, 184);

    // Configurable per-tool accent palette (defaults to Emerald; Antigravity calls UseCobaltPalette)
    public static SolidColorBrush Accent = Freeze(15, 118, 110);
    public static SolidColorBrush AccentHover = Freeze(17, 94, 89);
    public static SolidColorBrush AccentSoftBg = Freeze(240, 253, 250);
    public static SolidColorBrush AccentSoftBorder = Freeze(153, 246, 228);
    public static SolidColorBrush AccentText = Freeze(15, 118, 110);
    public static SolidColorBrush CardHoverBorder = Freeze(94, 234, 212);
    public static SolidColorBrush CardSelectedBorder = Freeze(94, 234, 212);

    public static readonly SolidColorBrush SuccessBg = Freeze(236, 253, 245);
    public static readonly SolidColorBrush SuccessBorder = Freeze(167, 243, 208);
    public static readonly SolidColorBrush SuccessText = Freeze(6, 95, 70);
    public static readonly SolidColorBrush SuccessDot = Freeze(16, 185, 129);

    public static readonly SolidColorBrush WarnBg = Freeze(255, 251, 235);
    public static readonly SolidColorBrush WarnBorder = Freeze(253, 230, 138);
    public static readonly SolidColorBrush WarnText = Freeze(146, 64, 14);
    public static readonly SolidColorBrush WarnDot = Freeze(245, 158, 11);

    public static readonly SolidColorBrush OrangeBg = Freeze(255, 247, 237);
    public static readonly SolidColorBrush OrangeBorder = Freeze(254, 215, 170);
    public static readonly SolidColorBrush OrangeText = Freeze(154, 52, 18);
    public static readonly SolidColorBrush OrangeDot = Freeze(249, 115, 22);

    public static readonly SolidColorBrush InfoBg = Freeze(239, 246, 255);
    public static readonly SolidColorBrush InfoBorder = Freeze(191, 219, 254);
    public static readonly SolidColorBrush InfoText = Freeze(30, 64, 175);
    public static readonly SolidColorBrush InfoDot = Freeze(59, 130, 246);

    public static readonly SolidColorBrush IndigoBg = Freeze(238, 242, 255);
    public static readonly SolidColorBrush IndigoBorder = Freeze(199, 210, 254);
    public static readonly SolidColorBrush IndigoText = Freeze(67, 56, 202);
    public static readonly SolidColorBrush IndigoDot = Freeze(99, 102, 241);

    public static readonly SolidColorBrush DangerText = Freeze(185, 28, 28);
    public static readonly SolidColorBrush DangerBg = Freeze(254, 242, 242);
    public static readonly SolidColorBrush DangerBorder = Freeze(254, 202, 202);
    public static readonly SolidColorBrush DangerFill = Freeze(220, 38, 38);

    public static readonly SolidColorBrush DisabledBg = Freeze(226, 232, 240);
    public static readonly SolidColorBrush DisabledText = Freeze(148, 163, 184);

    public static void UseEmeraldPalette()
    {
        Accent = Freeze(15, 118, 110);
        AccentHover = Freeze(17, 94, 89);
        AccentSoftBg = Freeze(240, 253, 250);
        AccentSoftBorder = Freeze(153, 246, 228);
        AccentText = Freeze(15, 118, 110);
        CardHoverBorder = Freeze(94, 234, 212);
        CardSelectedBorder = Freeze(94, 234, 212);
    }

    public static void UseCobaltPalette()
    {
        Accent = Freeze(37, 99, 235);
        AccentHover = Freeze(29, 78, 216);
        AccentSoftBg = Freeze(239, 246, 255);
        AccentSoftBorder = Freeze(191, 219, 254);
        AccentText = Freeze(29, 78, 216);
        CardHoverBorder = Freeze(96, 165, 250);
        CardSelectedBorder = Freeze(147, 197, 253);
    }

    public static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public static Style CreateButtonStyle(SolidColorBrush normalBg, SolidColorBrush hoverBg,
        SolidColorBrush borderBrush, SolidColorBrush foreground, double cornerRadius)
    {
        var style = new Style(typeof(Button));
        style.Setters.Add(new Setter(Control.BackgroundProperty, normalBg));
        style.Setters.Add(new Setter(Control.ForegroundProperty, foreground));
        style.Setters.Add(new Setter(Control.BorderBrushProperty, borderBrush));
        style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
        style.Setters.Add(new Setter(Control.FontFamilyProperty, DefaultFont));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 12.2));
        style.Setters.Add(new Setter(Control.CursorProperty, Cursors.Hand));
        style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));

        var template = new ControlTemplate(typeof(Button));
        var border = new FrameworkElementFactory(typeof(Border));
        border.Name = "bd";
        border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(cornerRadius));
        border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        border.SetValue(UIElement.SnapsToDevicePixelsProperty, true);

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        template.VisualTree = border;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, hoverBg, "bd"));
        template.Triggers.Add(hoverTrigger);

        var disabledTrigger = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabledTrigger.Setters.Add(new Setter(Border.BackgroundProperty, DisabledBg, "bd"));
        disabledTrigger.Setters.Add(new Setter(Border.BorderBrushProperty, BorderBrush, "bd"));
        disabledTrigger.Setters.Add(new Setter(Control.ForegroundProperty, DisabledText));
        template.Triggers.Add(disabledTrigger);

        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        return style;
    }

    public static Button MakePrimaryButton(string text, double height = 31, double padX = 13)
    {
        return new Button
        {
            Content = text,
            Height = height,
            Padding = new Thickness(padX, 0, padX, 0),
            FontWeight = FontWeights.SemiBold,
            Style = CreateButtonStyle(Accent, AccentHover, Accent, Brushes.White, 7)
        };
    }

    public static Button MakeSecondaryButton(string text, double height = 30, double padX = 11)
    {
        return new Button
        {
            Content = text,
            Height = height,
            Padding = new Thickness(padX, 0, padX, 0),
            Style = CreateButtonStyle(SurfaceBg, SubtleBg, StrongBorder, InkPrimary, 7)
        };
    }

    public static Button MakeTintedButton(string text, SolidColorBrush bg, SolidColorBrush hoverBg,
        SolidColorBrush border, SolidColorBrush fg, double height = 30, double padX = 11)
    {
        return new Button
        {
            Content = text,
            Height = height,
            Padding = new Thickness(padX, 0, padX, 0),
            FontWeight = FontWeights.Medium,
            Style = CreateButtonStyle(bg, hoverBg, border, fg, 7)
        };
    }

    public static Button MakeDangerButton(string text, double height = 31, double padX = 13)
    {
        return new Button
        {
            Content = text,
            Height = height,
            Padding = new Thickness(padX, 0, padX, 0),
            FontWeight = FontWeights.SemiBold,
            Style = CreateButtonStyle(DangerFill, Freeze(185, 28, 28), DangerFill, Brushes.White, 7)
        };
    }

    public static Border MakeBadge(string text, SolidColorBrush bg, SolidColorBrush border, SolidColorBrush fg, bool bold = false)
    {
        return new Border
        {
            Background = bg,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(7.5, 1.5, 7.5, 1.5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = text,
                Foreground = fg,
                FontSize = 11,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Medium
            }
        };
    }

    public static void BringWindowToFront(Window window)
    {
        if (window == null) return;
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Show();
        window.Activate();
        window.Topmost = true;
        window.Topmost = false;
        window.Focus();
    }
}

internal static class CommonDialogs
{
    public static Window CreateDialogShell(Window owner, string title, double width)
    {
        var dlg = new Window
        {
            Title = title,
            Owner = owner,
            WindowStartupLocation = owner != null && owner.IsVisible ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.Height,
            Width = width,
            Background = UiTheme.SurfaceBg,
            FontFamily = UiTheme.DefaultFont,
            ShowInTaskbar = false,
            UseLayoutRounding = true,
            SnapsToDevicePixels = true
        };
        TextOptions.SetTextFormattingMode(dlg, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(dlg, TextRenderingMode.ClearType);
        return dlg;
    }

    public static bool Confirm(Window owner, string title, string message, string confirmLabel,
        string cancelLabel = null, bool danger = false)
    {
        var dlg = CreateDialogShell(owner, title, 450);
        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        root.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiTheme.InkPrimary,
            Margin = new Thickness(0, 0, 0, 10)
        });
        root.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 12.5,
            Foreground = UiTheme.InkSecondary,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 20,
            Margin = new Thickness(0, 0, 0, 18)
        });

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var cancelBtn = UiTheme.MakeSecondaryButton(cancelLabel ?? I18n.T("Cancel", "取消"), 32, 16);
        cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        cancelBtn.IsCancel = true;
        cancelBtn.Click += (s, e) => { dlg.DialogResult = false; };

        var okBtn = danger ? UiTheme.MakeDangerButton(confirmLabel, 32, 16) : UiTheme.MakePrimaryButton(confirmLabel, 32, 16);
        okBtn.IsDefault = true;
        okBtn.Click += (s, e) => { dlg.DialogResult = true; };

        actions.Children.Add(cancelBtn);
        actions.Children.Add(okBtn);
        root.Children.Add(actions);
        dlg.Content = root;
        return dlg.ShowDialog() == true;
    }

    public static void Info(Window owner, string title, string message)
    {
        var dlg = CreateDialogShell(owner, title, 450);
        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        root.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiTheme.InkPrimary,
            Margin = new Thickness(0, 0, 0, 10)
        });
        root.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 12.5,
            Foreground = UiTheme.InkSecondary,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 20,
            Margin = new Thickness(0, 0, 0, 18)
        });
        var okBtn = UiTheme.MakePrimaryButton(I18n.T("OK", "知道了"), 32, 20);
        okBtn.HorizontalAlignment = HorizontalAlignment.Right;
        okBtn.IsDefault = true;
        okBtn.IsCancel = true;
        okBtn.Click += (s, e) => { dlg.DialogResult = true; };
        root.Children.Add(okBtn);
        dlg.Content = root;
        dlg.ShowDialog();
    }

    public static bool PromptText(Window owner, string title, string hint, string initialValue, int maxLength, out string result)
    {
        result = initialValue;
        var dlg = CreateDialogShell(owner, title, 430);
        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        root.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiTheme.InkPrimary,
            Margin = new Thickness(0, 0, 0, 6)
        });
        root.Children.Add(new TextBlock
        {
            Text = hint,
            FontSize = 12,
            Foreground = UiTheme.InkSecondary,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        });

        var box = new TextBox
        {
            Text = initialValue ?? "",
            MaxLength = maxLength,
            Height = 34,
            FontSize = 13,
            Padding = new Thickness(10, 6, 10, 6),
            BorderBrush = UiTheme.StrongBorder,
            BorderThickness = new Thickness(1),
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 16)
        };
        root.Children.Add(box);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var clearBtn = UiTheme.MakeSecondaryButton(I18n.T("Clear", "清除备注"), 32, 12);
        clearBtn.Margin = new Thickness(0, 0, 8, 0);
        clearBtn.Click += (s, e) => { box.Text = ""; dlg.DialogResult = true; };

        var cancelBtn = UiTheme.MakeSecondaryButton(I18n.T("Cancel", "取消"), 32, 14);
        cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        cancelBtn.IsCancel = true;
        cancelBtn.Click += (s, e) => { dlg.DialogResult = false; };

        var okBtn = UiTheme.MakePrimaryButton(I18n.T("Save", "保存"), 32, 18);
        okBtn.IsDefault = true;
        okBtn.Click += (s, e) => { dlg.DialogResult = true; };

        actions.Children.Add(clearBtn);
        actions.Children.Add(cancelBtn);
        actions.Children.Add(okBtn);
        root.Children.Add(actions);
        dlg.Content = root;
        dlg.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };

        if (dlg.ShowDialog() == true)
        {
            result = box.Text;
            return true;
        }
        return false;
    }
}
