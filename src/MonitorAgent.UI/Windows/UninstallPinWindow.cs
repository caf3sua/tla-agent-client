using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MonitorAgent.Shared.Ipc;
using MonitorAgent.Shared.Models;
using Orientation = System.Windows.Controls.Orientation;

namespace MonitorAgent.UI.Windows;

/// <summary>
/// Synchronous PIN Verification Window executed by Inno Setup Uninstaller (MonitorAgent.UI.exe --verify-uninstall).
/// Prevents children from uninstalling the monitoring agent from Windows Settings / Control Panel.
/// </summary>
public class UninstallPinWindow : Window
{
    private readonly PasswordBox _pinBox;
    private readonly TextBlock _errorText;

    public UninstallPinWindow()
    {
        Title = "Xác Thực Gỡ Cài Đặt TLA Monitor Agent";
        Width = 420;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        FontFamily = UiFormatHelper.MainFont;
        Background = Brushes.White;

        var root = new StackPanel { Margin = new Thickness(24) };

        root.Children.Add(new TextBlock
        {
            Text = "🔒 Yêu Cầu Mã PIN Phụ Huynh",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = UiFormatHelper.BrushFromHex("#0F172A"),
        });

        root.Children.Add(new TextBlock
        {
            Text = "Nhập Mã PIN Phụ huynh để xác nhận gỡ cài đặt TLA Monitor Agent khỏi máy tính này:",
            FontSize = 12.5,
            Foreground = UiFormatHelper.BrushFromHex("#475569"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 14),
        });

        _pinBox = new PasswordBox
        {
            MaxLength = 16,
            Padding = new Thickness(10, 9, 10, 9),
            FontSize = 16,
            Margin = new Thickness(0, 0, 0, 10),
        };
        _pinBox.KeyDown += async (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
                await VerifyAsync();
        };
        root.Children.Add(_pinBox);

        _errorText = new TextBlock
        {
            FontSize = 12.5,
            Foreground = UiFormatHelper.BrushFromHex("#DC2626"),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 12),
        };
        root.Children.Add(_errorText);

        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
        };

        var cancelBtn = new System.Windows.Controls.Button
        {
            Content = "Hủy",
            Padding = new Thickness(16, 8, 16, 8),
            Margin = new Thickness(0, 0, 8, 0),
        };
        cancelBtn.Click += (_, _) =>
        {
            DialogResult = false;
            Close();
        };

        var okBtn = new System.Windows.Controls.Button
        {
            Content = "Xác Nhận Gỡ Cài Đặt",
            Padding = new Thickness(16, 8, 16, 8),
            Background = UiFormatHelper.BrushFromHex("#DC2626"),
            Foreground = Brushes.White,
            FontWeight = FontWeights.SemiBold,
            BorderThickness = new Thickness(0),
        };
        okBtn.Click += async (_, _) => await VerifyAsync();

        row.Children.Add(cancelBtn);
        row.Children.Add(okBtn);
        root.Children.Add(row);

        Content = root;
        Loaded += async (_, _) =>
        {
            // If service is stopped or not paired yet, check quickly
            var st = await IpcClient.SendAsync(new IpcRequest { Command = "GET_STATUS" }, timeoutMs: 1500);
            if (!st.Ok)
            {
                // Service isn't running at all -> allow cleanup
                DialogResult = true;
                Close();
                return;
            }
            if (st.State != null && !st.State.IsPaired)
            {
                DialogResult = true;
                Close();
                return;
            }
            _pinBox.Focus();
        };
    }

    private async Task VerifyAsync()
    {
        string pin = _pinBox.Password.Trim();
        if (string.IsNullOrEmpty(pin))
            return;

        var resp = await IpcClient.SendAsync(new IpcRequest
        {
            Command = "VERIFY_UNINSTALL",
            Pin = pin,
        });

        if (resp.Ok && resp.PinValid)
        {
            DialogResult = true;
            Close();
        }
        else
        {
            _errorText.Text = resp.Error ?? "Mã PIN Phụ huynh không đúng!";
            _errorText.Visibility = Visibility.Visible;
            _pinBox.Clear();
            _pinBox.Focus();
        }
    }
}
