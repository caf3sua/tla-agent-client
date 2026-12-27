using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using MonitorAgent.Shared.Ipc;
using MonitorAgent.Shared.Models;
using Orientation = System.Windows.Controls.Orientation;

namespace MonitorAgent.UI.Windows;

/// <summary>
/// Fullscreen TopMost Lock Dialog shown when time runs out, outside allowed schedule, or locked remotely by parent.
/// Shows Today's usage & Month-to-Date usage. Completely hides any unlock button or PIN prompt!
/// </summary>
public class FullScreenLockWindow : Window
{
    public bool AllowProgrammaticClose { get; set; }

    private readonly TextBlock? _reasonTitle;
    private readonly TextBlock? _todayValueText;
    private readonly TextBlock? _todayLimitSubText;
    private readonly TextBlock? _mtdValueText;
    private readonly TextBlock? _deviceClockText;

    public FullScreenLockWindow(System.Drawing.Rectangle screenBounds, bool isPrimary)
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = UiFormatHelper.MainFont;
        Background = UiFormatHelper.BrushFromHex("#0F172A");

        // Position across the target monitor
        Left = screenBounds.Left;
        Top = screenBounds.Top;
        Width = screenBounds.Width;
        Height = screenBounds.Height;
        Loaded += (_, _) => WindowState = WindowState.Maximized;

        if (!isPrimary)
        {
            Content = new Grid
            {
                Background = UiFormatHelper.BrushFromHex("#0F172A"),
                Children =
                {
                    new TextBlock
                    {
                        Text = "Máy tính đang tạm khóa",
                        Foreground = UiFormatHelper.BrushFromHex("#475569"),
                        FontSize = 22,
                        FontWeight = FontWeights.SemiBold,
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                    }
                }
            };
            return;
        }

        var outerGrid = new Grid();
        var card = new Border
        {
            MaxWidth = 650,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = UiFormatHelper.BrushFromHex("#1E293B"),
            BorderBrush = UiFormatHelper.BrushFromHex("#334155"),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(24),
            Padding = new Thickness(42, 38, 42, 38),
            Margin = new Thickness(24),
        };

        var stack = new StackPanel { HorizontalAlignment = System.Windows.HorizontalAlignment.Center };

        // Lock Badge
        stack.Children.Add(new Border
        {
            Width = 72,
            Height = 72,
            CornerRadius = new CornerRadius(20),
            Background = UiFormatHelper.BrushFromHex("#312E81"),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 20),
            Child = new TextBlock
            {
                Text = "🔒",
                FontSize = 34,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            }
        });

        _reasonTitle = new TextBlock
        {
            Text = "Thời gian sử dụng máy tính hôm nay đã hết",
            FontSize = 26,
            FontWeight = FontWeights.ExtraBold,
            Foreground = Brushes.White,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        stack.Children.Add(_reasonTitle);

        stack.Children.Add(new TextBlock
        {
            Text = "Đã đến lúc nghỉ ngơi bảo vệ mắt và sức khỏe rồi! Hãy đứng dậy vận động hoặc trao đổi với bố mẹ nếu cần thêm thời gian học tập.",
            FontSize = 14.5,
            Foreground = UiFormatHelper.BrushFromHex("#94A3B8"),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 28),
        });

        // Two Statistics Cards: Today & Month-to-Date
        var statsGrid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 22) };

        // Card 1: Today
        var todayCard = new Border
        {
            Background = UiFormatHelper.BrushFromHex("#0F172A"),
            BorderBrush = UiFormatHelper.BrushFromHex("#334155"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(20, 18, 20, 18),
            Margin = new Thickness(0, 0, 10, 0),
        };
        var todayStack = new StackPanel();
        todayStack.Children.Add(new TextBlock
        {
            Text = "HÔM NAY ĐÃ SỬ DỤNG",
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = UiFormatHelper.BrushFromHex("#818CF8"),
        });
        _todayValueText = new TextBlock
        {
            Text = "0 phút",
            FontSize = 24,
            FontWeight = FontWeights.ExtraBold,
            Foreground = Brushes.White,
            Margin = new Thickness(0, 6, 0, 4),
        };
        todayStack.Children.Add(_todayValueText);
        _todayLimitSubText = new TextBlock
        {
            Text = "Hạn mức hôm nay: 2 giờ",
            FontSize = 12,
            Foreground = UiFormatHelper.BrushFromHex("#64748B"),
        };
        todayStack.Children.Add(_todayLimitSubText);
        todayCard.Child = todayStack;

        // Card 2: Month-to-Date (MTD)
        var mtdCard = new Border
        {
            Background = UiFormatHelper.BrushFromHex("#0F172A"),
            BorderBrush = UiFormatHelper.BrushFromHex("#334155"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(20, 18, 20, 18),
            Margin = new Thickness(10, 0, 0, 0),
        };
        var mtdStack = new StackPanel();
        mtdStack.Children.Add(new TextBlock
        {
            Text = "TỪ ĐẦU THÁNG ĐẾN NAY",
            FontSize = 11.5,
            FontWeight = FontWeights.Bold,
            Foreground = UiFormatHelper.BrushFromHex("#34D399"),
        });
        _mtdValueText = new TextBlock
        {
            Text = "0 phút",
            FontSize = 24,
            FontWeight = FontWeights.ExtraBold,
            Foreground = Brushes.White,
            Margin = new Thickness(0, 6, 0, 4),
        };
        mtdStack.Children.Add(_mtdValueText);
        mtdStack.Children.Add(new TextBlock
        {
            Text = $"Tổng tích lũy tháng {DateTime.Now:MM/yyyy}",
            FontSize = 12,
            Foreground = UiFormatHelper.BrushFromHex("#64748B"),
        });
        mtdCard.Child = mtdStack;

        statsGrid.Children.Add(todayCard);
        statsGrid.Children.Add(mtdCard);
        stack.Children.Add(statsGrid);

        // Two Power Action Buttons: Sleep & Shutdown (no unlock button exposed!)
        var powerRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 20),
        };

        var sleepBtn = new System.Windows.Controls.Button
        {
            Content = "🌙  Ngủ máy (Sleep)",
            Padding = new Thickness(22, 11, 22, 11),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Background = UiFormatHelper.BrushFromHex("#334155"),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            Margin = new Thickness(0, 0, 12, 0),
        };
        sleepBtn.Click += async (_, _) =>
        {
            sleepBtn.IsEnabled = false;
            await IpcClient.SendAsync(new IpcRequest { Command = "SLEEP_PC" }, timeoutMs: 3000);
            await Task.Delay(1500);
            sleepBtn.IsEnabled = true;
        };

        var shutdownBtn = new System.Windows.Controls.Button
        {
            Content = "⏻  Tắt máy (Shutdown)",
            Padding = new Thickness(22, 11, 22, 11),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Background = UiFormatHelper.BrushFromHex("#DC2626"),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        shutdownBtn.Click += async (_, _) =>
        {
            shutdownBtn.IsEnabled = false;
            shutdownBtn.Content = "Đang tắt máy...";
            await IpcClient.SendAsync(new IpcRequest { Command = "SHUTDOWN_PC" }, timeoutMs: 3000);
        };

        powerRow.Children.Add(sleepBtn);
        powerRow.Children.Add(shutdownBtn);
        stack.Children.Add(powerRow);

        _deviceClockText = new TextBlock
        {
            Text = DateTime.Now.ToString("HH:mm — dd/MM/yyyy"),
            FontSize = 12.5,
            Foreground = UiFormatHelper.BrushFromHex("#475569"),
            TextAlignment = TextAlignment.Center,
        };
        stack.Children.Add(_deviceClockText);

        card.Child = stack;
        outerGrid.Children.Add(card);
        Content = outerGrid;
    }

    public void UpdateLockStats(string reason, int todaySeconds, int mtdSeconds, int effectiveLimitMinutes, string deviceName)
    {
        if (_reasonTitle == null) return;
        _reasonTitle.Text = reason;
        _todayValueText!.Text = UiFormatHelper.FormatDurationVi(todaySeconds);
        _todayLimitSubText!.Text = $"Giới hạn hôm nay: {UiFormatHelper.FormatMinutesVi(effectiveLimitMinutes)}";
        _mtdValueText!.Text = UiFormatHelper.FormatDurationVi(mtdSeconds);
        _deviceClockText!.Text = $"{deviceName} • {DateTime.Now:HH:mm:ss — dd/MM/yyyy}";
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
