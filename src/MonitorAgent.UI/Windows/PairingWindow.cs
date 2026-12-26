using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MonitorAgent.Shared.Ipc;
using MonitorAgent.Shared.Models;
using Brush = System.Windows.Media.Brush;
using Orientation = System.Windows.Controls.Orientation;

namespace MonitorAgent.UI.Windows;

public class PairingWindow : Window
{
    private readonly System.Windows.Controls.TextBox _serverUrlBox;
    private readonly System.Windows.Controls.TextBox _codeBox;
    private readonly TextBlock _statusText;
    private readonly System.Windows.Controls.Button _pairBtn;

    public PairingWindow(string initialServerUrl)
    {
        Title = "TLA Parent Guard — Ghép Nối Máy Tính";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = UiFormatHelper.MainFont;
        Background = UiFormatHelper.BrushFromHex("#F8FAFC");
        Topmost = true;

        var root = new StackPanel { Margin = new Thickness(28) };

        root.Children.Add(new TextBlock
        {
            Text = "Kết Nối Máy Tính Với Gia Đình",
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Foreground = UiFormatHelper.BrushFromHex("#0F172A"),
        });

        root.Children.Add(new TextBlock
        {
            Text = "Nhập Server URL và Mã ghép nối 6 ký tự lấy trên trang quản trị Web của phụ huynh. Sau khi kết nối thành công, phần mềm sẽ tự động chuyển sang chế độ chạy ẩn.",
            FontSize = 12.5,
            Foreground = UiFormatHelper.BrushFromHex("#64748B"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 18),
        });

        root.Children.Add(CreateLabel("Địa chỉ Control Server (Vercel URL):"));
        _serverUrlBox = new System.Windows.Controls.TextBox
        {
            Text = string.IsNullOrWhiteSpace(initialServerUrl) ? "http://localhost:8000" : initialServerUrl,
            Padding = new Thickness(10, 8, 10, 8),
            FontSize = 13.5,
            Margin = new Thickness(0, 4, 0, 14),
            BorderBrush = UiFormatHelper.BrushFromHex("#CBD5E1"),
        };
        root.Children.Add(_serverUrlBox);

        root.Children.Add(CreateLabel("Mã ghép nối (Pairing Code 6 ký tự):"));
        _codeBox = new System.Windows.Controls.TextBox
        {
            MaxLength = 8,
            Padding = new Thickness(10, 9, 10, 9),
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            CharacterCasing = CharacterCasing.Upper,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 4, 0, 14),
            BorderBrush = UiFormatHelper.BrushFromHex("#CBD5E1"),
        };
        root.Children.Add(_codeBox);

        _statusText = new TextBlock
        {
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 12),
        };
        root.Children.Add(_statusText);

        _pairBtn = new System.Windows.Controls.Button
        {
            Content = "Ghép Nối & Kích Hoạt Chế Độ Ẩn",
            Padding = new Thickness(14, 11, 14, 11),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Background = UiFormatHelper.BrushFromHex("#4F46E5"),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
        };
        _pairBtn.Click += async (_, _) => await HandlePairAsync();
        root.Children.Add(_pairBtn);

        Content = root;
    }

    private static TextBlock CreateLabel(string text) => new()
    {
        Text = text,
        FontSize = 12.5,
        FontWeight = FontWeights.SemiBold,
        Foreground = UiFormatHelper.BrushFromHex("#334155"),
    };

    private async Task HandlePairAsync()
    {
        string url = _serverUrlBox.Text.Trim();
        string code = _codeBox.Text.Trim().ToUpperInvariant();

        if (string.IsNullOrEmpty(url) || code.Length < 4)
        {
            ShowStatus("Vui lòng nhập đầy đủ địa chỉ Server URL và Mã ghép nối.", isError: true);
            return;
        }

        _pairBtn.IsEnabled = false;
        _pairBtn.Content = "Đang kết nối tới Server...";
        ShowStatus("Đang xác thực mã ghép nối...", isError: false);

        var resp = await IpcClient.SendAsync(new IpcRequest
        {
            Command = "PAIR",
            ServerUrl = url,
            PairingCode = code,
        }, timeoutMs: 12000);

        if (resp.Ok)
        {
            ShowStatus("Ghép nối thành công! Đang chuyển sang chế độ ẩn...", isError: false);
            await Task.Delay(900);
            Close();
        }
        else
        {
            _pairBtn.IsEnabled = true;
            _pairBtn.Content = "Ghép Nối & Kích Hoạt Chế Độ Ẩn";
            ShowStatus(resp.Error ?? "Ghép nối thất bại.", isError: true);
        }
    }

    private void ShowStatus(string msg, bool isError)
    {
        _statusText.Text = msg;
        _statusText.Foreground = UiFormatHelper.BrushFromHex(isError ? "#DC2626" : "#059669");
        _statusText.Visibility = Visibility.Visible;
    }
}
