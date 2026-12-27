using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MonitorAgent.Shared;
using MonitorAgent.Shared.Ipc;
using MonitorAgent.Shared.Models;
using Orientation = System.Windows.Controls.Orientation;

namespace MonitorAgent.UI.Windows;

/// <summary>
/// Fullscreen TopMost Lock Screen styled with deep ocean navy theme, center glass card,
/// auto-lock badge, live clock, Sleep & Shutdown buttons, italic footer quote, and Agent version.
/// Completely hides any unlock button or PIN prompt!
/// </summary>
public class FullScreenLockWindow : Window
{
    public bool AllowProgrammaticClose { get; set; }

    private readonly TextBlock? _topClockText;
    private readonly TextBlock? _reasonLineText;
    private readonly TextBlock? _todayValueText;
    private readonly TextBlock? _deviceLockedText;
    private readonly string _lockedAtTimeText;

    public FullScreenLockWindow(System.Drawing.Rectangle screenBounds, bool isPrimary)
    {
        _lockedAtTimeText = DateTime.Now.ToString("HH:mm:ss");

        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = UiFormatHelper.MainFont;

        var bgBrush = new LinearGradientBrush(
            (Color)ColorConverter.ConvertFromString("#014578")!,
            (Color)ColorConverter.ConvertFromString("#003560")!,
            new System.Windows.Point(0, 0),
            new System.Windows.Point(1, 1));
        bgBrush.Freeze();
        Background = bgBrush;

        Left = screenBounds.Left;
        Top = screenBounds.Top;
        Width = screenBounds.Width;
        Height = screenBounds.Height;
        Loaded += (_, _) => WindowState = WindowState.Maximized;

        if (!isPrimary)
        {
            Content = new Grid
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = "Máy tính đã được khóa",
                        Foreground = UiFormatHelper.BrushFromHex("#93C5E5"),
                        FontSize = 22,
                        FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    }
                }
            };
            return;
        }

        var root = new Grid { Margin = new Thickness(32, 24, 32, 24) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // ==================== TOP BAR ====================
        var topBar = new Grid();
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        topBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Left pill badge: CHẾ ĐỘ KHÓA TỰ ĐỘNG
        var badge = new Border
        {
            Background = UiFormatHelper.BrushFromHex("#0A4977"),
            BorderBrush = UiFormatHelper.BrushFromHex("#2E6E9E"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(14, 6, 14, 6),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var badgeRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        badgeRow.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M12,1L3,5v6c0,5.55,3.84,10.74,9,12c5.16-1.26,9-6.45,9-12V5L12,1z M10,17l-4-4l1.41-1.41L10,14.17l6.59-6.59L18,9L10,17z"),
            Fill = Brushes.White,
            Width = 13,
            Height = 13,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        badgeRow.Children.Add(new TextBlock
        {
            Text = "CHẾ ĐỘ KHÓA TỰ ĐỘNG",
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
        });
        badge.Child = badgeRow;
        Grid.SetColumn(badge, 0);
        topBar.Children.Add(badge);

        // Right live clock: HH:mm:ss • dd/MM/yyyy
        _topClockText = new TextBlock
        {
            Text = DateTime.Now.ToString("HH:mm:ss  •  dd/MM/yyyy"),
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiFormatHelper.BrushFromHex("#E2EEF7"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(_topClockText, 2);
        topBar.Children.Add(_topClockText);

        Grid.SetRow(topBar, 0);
        root.Children.Add(topBar);

        // ==================== CENTER CARD ====================
        var card = new Border
        {
            Width = 650,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = UiFormatHelper.BrushFromHex("#0A4977"),
            BorderBrush = UiFormatHelper.BrushFromHex("#276592"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(48, 42, 48, 34),
        };

        var stack = new StackPanel();

        // Circular Lock Icon
        var iconCircle = new Border
        {
            Width = 82,
            Height = 82,
            CornerRadius = new CornerRadius(41),
            Background = UiFormatHelper.BrushFromHex("#083B63"),
            BorderBrush = UiFormatHelper.BrushFromHex("#5285AC"),
            BorderThickness = new Thickness(1.5),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 22),
            Child = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M18,8h-1V6c0-2.76-2.24-5-5-5S7,3.24,7,6v2H6c-1.1,0-2,0.9-2,2v10c0,1.1,0.9,2,2,2h12c1.1,0,2-0.9,2-2V10C20,8.9,19.1,8,18,8z M12,17c-1.1,0-2-0.9-2-2s0.9-2,2-2s2,0.9,2,2S13.1,17,12,17z M15.1,8H8.9V6c0-1.71,1.39-3.1,3.1-3.1s3.1,1.39,3.1,3.1V8z"),
                Fill = Brushes.White,
                Width = 34,
                Height = 34,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            }
        };
        stack.Children.Add(iconCircle);

        // Main Title
        stack.Children.Add(new TextBlock
        {
            Text = "Máy tính đã được khóa",
            FontSize = 32,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 0, 0, 10),
        });

        // Reason Subtitle
        _reasonLineText = new TextBlock
        {
            Text = "Thời gian sử dụng đã hết.",
            FontSize = 15,
            Foreground = UiFormatHelper.BrushFromHex("#E2EEF7"),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        stack.Children.Add(_reasonLineText);

        stack.Children.Add(new TextBlock
        {
            Text = "Hãy nghỉ ngơi để bảo vệ mắt.",
            FontSize = 15,
            Foreground = UiFormatHelper.BrushFromHex("#E2EEF7"),
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 2, 0, 26),
        });

        // Inner Dark Navy Usage Box
        var usageBox = new Border
        {
            Width = 340,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Background = UiFormatHelper.BrushFromHex("#053358"),
            BorderBrush = UiFormatHelper.BrushFromHex("#235D8A"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(24, 18, 24, 20),
            Margin = new Thickness(0, 0, 0, 34),
        };
        var usageStack = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };
        usageStack.Children.Add(new TextBlock
        {
            Text = "HÔM NAY ĐÃ SỬ DỤNG",
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            Foreground = UiFormatHelper.BrushFromHex("#E2EEF7"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
        });
        _todayValueText = new TextBlock
        {
            Text = "0 phút",
            FontSize = 28,
            FontWeight = FontWeights.Bold,
            Foreground = Brushes.White,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0),
        };
        usageStack.Children.Add(_todayValueText);
        usageBox.Child = usageStack;
        stack.Children.Add(usageBox);

        // Divider Line
        stack.Children.Add(new Border
        {
            Height = 1,
            Background = UiFormatHelper.BrushFromHex("#2A6996"),
            Margin = new Thickness(0, 0, 0, 18),
        });

        // Card Footer Row: Left (device • locked time), Right (Sleep + Shutdown buttons)
        var footerGrid = new Grid();
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _deviceLockedText = new TextBlock
        {
            Text = $"PC  •  Đã khóa lúc {_lockedAtTimeText}",
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            FontSize = 12.5,
            Foreground = UiFormatHelper.BrushFromHex("#D5E7F5"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(_deviceLockedText, 0);
        footerGrid.Children.Add(_deviceLockedText);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        var sleepBtn = CreateActionButton(
            label: "Sleep",
            iconPathData: "M12,3c-4.97,0-9,4.03-9,9s4.03,9,9,9s9-4.03,9-9c0-0.46-0.04-0.92-0.1-1.36c-0.98,1.37-2.58,2.26-4.4,2.26c-2.98,0-5.4-2.42-5.4-5.4c0-1.81,0.89-3.42,2.26-4.4C12.92,3.04,12.46,3,12,3z",
            bgHex: "#2F5E85",
            hoverBgHex: "#3B6F9A");
        sleepBtn.Margin = new Thickness(0, 0, 10, 0);
        sleepBtn.Click += async (_, _) =>
        {
            sleepBtn.IsEnabled = false;
            await IpcClient.SendAsync(new IpcRequest { Command = "SLEEP_PC" }, timeoutMs: 3000);
            await Task.Delay(1500);
            sleepBtn.IsEnabled = true;
        };

        var shutdownBtn = CreateActionButton(
            label: "Shutdown",
            iconPathData: "M13,3h-2v10h2V3z M17.83,5.17l-1.42,1.42C17.99,7.86,19,9.81,19,12c0,3.87-3.13,7-7,7s-7-3.13-7-7c0-2.19,1.01-4.14,2.58-5.42L6.17,5.17C4.23,6.82,3,9.26,3,12c0,4.97,4.03,9,9,9s9-4.03,9-9C21,9.26,19.77,6.82,17.83,5.17z",
            bgHex: "#C2410C",
            hoverBgHex: "#D94D14");
        shutdownBtn.Click += async (_, _) =>
        {
            shutdownBtn.IsEnabled = false;
            await IpcClient.SendAsync(new IpcRequest { Command = "SHUTDOWN_PC" }, timeoutMs: 3000);
        };

        btnRow.Children.Add(sleepBtn);
        btnRow.Children.Add(shutdownBtn);
        Grid.SetColumn(btnRow, 1);
        footerGrid.Children.Add(btnRow);

        stack.Children.Add(footerGrid);
        card.Child = stack;

        Grid.SetRow(card, 1);
        root.Children.Add(card);

        // ==================== BOTTOM BAR ====================
        var bottomBar = new Grid();
        bottomBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottomBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var quoteText = new TextBlock
        {
            Text = "\"Khen ai khéo vẽ trò vui thế\nVui thế bao nhiêu nhục bấy nhiêu...\"",
            FontSize = 13,
            FontStyle = FontStyles.Italic,
            Foreground = UiFormatHelper.BrushFromHex("#F1F5F9"),
            LineHeight = 19,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        Grid.SetColumn(quoteText, 0);
        bottomBar.Children.Add(quoteText);

        var versionText = new TextBlock
        {
            Text = $"Version {AgentPaths.AgentVersion}",
            FontFamily = new FontFamily("Consolas, Segoe UI"),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = UiFormatHelper.BrushFromHex("#E2EEF7"),
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        Grid.SetColumn(versionText, 1);
        bottomBar.Children.Add(versionText);

        Grid.SetRow(bottomBar, 2);
        root.Children.Add(bottomBar);

        Content = root;
    }

    private static System.Windows.Controls.Button CreateActionButton(
        string label,
        string iconPathData,
        string bgHex,
        string hoverBgHex)
    {
        var btn = new System.Windows.Controls.Button
        {
            Cursor = System.Windows.Input.Cursors.Hand,
            Background = UiFormatHelper.BrushFromHex(bgHex),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(16, 8, 16, 8),
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
        };

        var content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        content.Children.Add(new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse(iconPathData),
            Fill = Brushes.White,
            Width = 14,
            Height = 14,
            Stretch = Stretch.Uniform,
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        content.Children.Add(new TextBlock
        {
            Text = label,
            Foreground = Brushes.White,
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });
        btn.Content = content;

        // Rounded ControlTemplate
        var template = new ControlTemplate(typeof(System.Windows.Controls.Button));
        var borderFactory = new FrameworkElementFactory(typeof(Border), "bd");
        borderFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        borderFactory.SetValue(Border.BackgroundProperty, UiFormatHelper.BrushFromHex(bgHex));
        borderFactory.SetValue(Border.PaddingProperty, new Thickness(16, 8, 16, 8));

        var presenterFactory = new FrameworkElementFactory(typeof(ContentPresenter));
        presenterFactory.SetValue(HorizontalAlignmentProperty, System.Windows.HorizontalAlignment.Center);
        presenterFactory.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        borderFactory.AppendChild(presenterFactory);

        template.VisualTree = borderFactory;

        var hoverTrigger = new Trigger { Property = IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, UiFormatHelper.BrushFromHex(hoverBgHex), "bd"));
        template.Triggers.Add(hoverTrigger);

        var disabledTrigger = new Trigger { Property = IsEnabledProperty, Value = false };
        disabledTrigger.Setters.Add(new Setter(OpacityProperty, 0.55, "bd"));
        template.Triggers.Add(disabledTrigger);

        btn.Template = template;
        return btn;
    }

    public void UpdateLockStats(string reason, int todaySeconds, int mtdSeconds, int effectiveLimitMinutes, string deviceName)
    {
        if (_todayValueText == null) return;

        _topClockText!.Text = DateTime.Now.ToString("HH:mm:ss  •  dd/MM/yyyy");
        _reasonLineText!.Text = string.IsNullOrWhiteSpace(reason) ? "Thời gian sử dụng đã hết." : reason;
        _todayValueText.Text = UiFormatHelper.FormatDurationVi(todaySeconds);
        _deviceLockedText!.Text = $"{deviceName}  •  Đã khóa lúc {_lockedAtTimeText}";
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowProgrammaticClose)
        {
            e.Cancel = true;
            return;
        }
        base.OnClosing(e);
    }
}
