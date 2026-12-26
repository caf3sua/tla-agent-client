using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MonitorAgent.UI.Windows;

public class WarningToastWindow : Window
{
    private readonly TextBlock _countdownText;

    public WarningToastWindow()
    {
        Width = 340;
        Height = 96;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        FontFamily = UiFormatHelper.MainFont;

        var card = new Border
        {
            CornerRadius = new CornerRadius(14),
            Background = UiFormatHelper.BrushFromHex("#1E293B"),
            BorderBrush = UiFormatHelper.BrushFromHex("#F59E0B"),
            BorderThickness = new Thickness(2),
            Padding = new Thickness(16, 12, 16, 12),
            Margin = new Thickness(6),
        };

        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = "⏰ Sắp hết thời gian dùng máy tính!",
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Foreground = UiFormatHelper.BrushFromHex("#FBBF24"),
        });

        _countdownText = new TextBlock
        {
            Text = "Thời gian còn lại: 05:00",
            FontSize = 16,
            FontWeight = FontWeights.ExtraBold,
            Foreground = Brushes.White,
            Margin = new Thickness(0, 4, 0, 2),
        };
        stack.Children.Add(_countdownText);

        stack.Children.Add(new TextBlock
        {
            Text = "Hãy lưu lại bài học hoặc công việc đang làm nhé.",
            FontSize = 11.5,
            Foreground = UiFormatHelper.BrushFromHex("#CBD5E1"),
        });

        card.Child = stack;
        Content = card;

        Loaded += (_, _) => PositionBottomRight();
    }

    private void PositionBottomRight()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - Width - 16;
        Top = workArea.Bottom - Height - 16;
    }

    public void UpdateCountdown(int remainingSeconds)
    {
        _countdownText.Text = $"Thời gian còn lại: {UiFormatHelper.FormatCountdown(remainingSeconds)}";
    }
}
