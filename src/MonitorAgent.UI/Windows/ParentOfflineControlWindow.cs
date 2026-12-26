using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MonitorAgent.Shared.Ipc;
using MonitorAgent.Shared.Models;
using Orientation = System.Windows.Controls.Orientation;

namespace MonitorAgent.UI.Windows;

/// <summary>
/// Hidden Parent Offline Control Menu summoned ONLY by pressing the Secret Hotkey (default Ctrl+Alt+Shift+U).
/// Auto-closes after 30s if no PIN is entered.
/// </summary>
public class ParentOfflineControlWindow : Window
{
    private readonly UiStateSnapshot _initialState;
    private readonly DispatcherTimer _autoCloseTimer;
    private int _autoCloseRemaining = 30;
    private string _verifiedPin = string.Empty;

    private readonly StackPanel _pinStepPanel;
    private readonly PasswordBox _pinBox;
    private readonly TextBlock _pinErrorText;
    private readonly TextBlock _autoCloseLabel;

    private readonly StackPanel _controlStepPanel;
    private readonly System.Windows.Controls.CheckBox _monitoringActiveCheck;
    private readonly System.Windows.Controls.CheckBox _unlockScreenCheck;
    private readonly System.Windows.Controls.CheckBox _unblockNetworkCheck;
    private readonly System.Windows.Controls.CheckBox _tempAllowInstallCheck;
    private readonly System.Windows.Controls.ComboBox _bonusCombo;
    private readonly System.Windows.Controls.TextBox _serverUrlBox;

    public ParentOfflineControlWindow(UiStateSnapshot currentState)
    {
        _initialState = currentState;

        Title = "Điều Khiển Phụ Huynh (Offline / Tại Máy)";
        Width = 440;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        FontFamily = UiFormatHelper.MainFont;
        Background = Brushes.White;

        var container = new StackPanel { Margin = new Thickness(24) };

        // ---------- STEP 1: PIN ENTRY ----------
        _pinStepPanel = new StackPanel();
        _pinStepPanel.Children.Add(new TextBlock
        {
            Text = "🔐 Xác Thực Mã PIN Phụ Huynh",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = UiFormatHelper.BrushFromHex("#0F172A"),
        });

        _autoCloseLabel = new TextBlock
        {
            Text = "Hộp thoại sẽ tự đóng sau 30 giây nếu không thao tác.",
            FontSize = 12,
            Foreground = UiFormatHelper.BrushFromHex("#64748B"),
            Margin = new Thickness(0, 4, 0, 14),
        };
        _pinStepPanel.Children.Add(_autoCloseLabel);

        _pinBox = new PasswordBox
        {
            MaxLength = 16,
            Padding = new Thickness(10, 9, 10, 9),
            FontSize = 16,
            Margin = new Thickness(0, 0, 0, 10),
        };
        _pinBox.KeyDown += async (_, e) =>
        {
            _autoCloseRemaining = 30;
            if (e.Key == System.Windows.Input.Key.Enter)
                await VerifyPinStepAsync();
        };
        _pinStepPanel.Children.Add(_pinBox);

        _pinErrorText = new TextBlock
        {
            FontSize = 12.5,
            Foreground = UiFormatHelper.BrushFromHex("#DC2626"),
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 10),
        };
        _pinStepPanel.Children.Add(_pinErrorText);

        var pinBtnRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
        };
        var cancelPinBtn = new System.Windows.Controls.Button
        {
            Content = "Đóng",
            Padding = new Thickness(16, 8, 16, 8),
            Margin = new Thickness(0, 0, 8, 0),
        };
        cancelPinBtn.Click += (_, _) => Close();

        var submitPinBtn = new System.Windows.Controls.Button
        {
            Content = "Mở Bảng Điều Khiển",
            Padding = new Thickness(18, 8, 18, 8),
            FontWeight = FontWeights.SemiBold,
            Background = UiFormatHelper.BrushFromHex("#4F46E5"),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
        };
        submitPinBtn.Click += async (_, _) => await VerifyPinStepAsync();

        pinBtnRow.Children.Add(cancelPinBtn);
        pinBtnRow.Children.Add(submitPinBtn);
        _pinStepPanel.Children.Add(pinBtnRow);

        // ---------- STEP 2: OFFLINE PARENT CONTROLS ----------
        _controlStepPanel = new StackPanel { Visibility = Visibility.Collapsed };
        _controlStepPanel.Children.Add(new TextBlock
        {
            Text = "⚙️ Bảng Điều Khiển Phụ Huynh Offline",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = UiFormatHelper.BrushFromHex("#0F172A"),
            Margin = new Thickness(0, 0, 0, 4),
        });
        _controlStepPanel.Children.Add(new TextBlock
        {
            Text = $"Máy: {currentState.DeviceName} • Hôm nay đã dùng: {UiFormatHelper.FormatDurationVi(currentState.TodayActiveSeconds)}",
            FontSize = 12,
            Foreground = UiFormatHelper.BrushFromHex("#64748B"),
            Margin = new Thickness(0, 0, 0, 16),
        });

        _monitoringActiveCheck = new System.Windows.Controls.CheckBox
        {
            Content = "Bật chế độ Giám sát (Bỏ tích để chuyển sang Inactive hoàn toàn)",
            IsChecked = currentState.IsMonitoringEnabled,
            FontWeight = FontWeights.SemiBold,
            FontSize = 13.5,
            Margin = new Thickness(0, 0, 0, 10),
        };
        _controlStepPanel.Children.Add(_monitoringActiveCheck);

        _unlockScreenCheck = new System.Windows.Controls.CheckBox
        {
            Content = "Mở khóa màn hình (Tắt lệnh khóa từ xa nếu đang bật)",
            IsChecked = currentState.ShouldLockScreen,
            FontSize = 13.5,
            Margin = new Thickness(0, 0, 0, 10),
        };
        _controlStepPanel.Children.Add(_unlockScreenCheck);

        _unblockNetworkCheck = new System.Windows.Controls.CheckBox
        {
            Content = "Bật lại kết nối mạng Internet",
            IsChecked = currentState.IsNetworkBlocked,
            FontSize = 13.5,
            Margin = new Thickness(0, 0, 0, 10),
        };
        _controlStepPanel.Children.Add(_unblockNetworkCheck);

        _tempAllowInstallCheck = new System.Windows.Controls.CheckBox
        {
            Content = "Tạm cho phép cài phần mềm mới trong 15 phút",
            IsChecked = false,
            FontSize = 13.5,
            Margin = new Thickness(0, 0, 0, 14),
        };
        _controlStepPanel.Children.Add(_tempAllowInstallCheck);

        _controlStepPanel.Children.Add(new TextBlock
        {
            Text = "Cộng thêm thời gian sử dụng cho hôm nay:",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4),
        });
        _bonusCombo = new System.Windows.Controls.ComboBox
        {
            Padding = new Thickness(8, 6, 8, 6),
            Margin = new Thickness(0, 0, 0, 14),
        };
        _bonusCombo.Items.Add(new ComboBoxItem { Content = "Không cộng thêm", Tag = 0 });
        _bonusCombo.Items.Add(new ComboBoxItem { Content = "+15 phút", Tag = 15 });
        _bonusCombo.Items.Add(new ComboBoxItem { Content = "+30 phút", Tag = 30 });
        _bonusCombo.Items.Add(new ComboBoxItem { Content = "+60 phút (1 giờ)", Tag = 60 });
        _bonusCombo.Items.Add(new ComboBoxItem { Content = "+120 phút (2 giờ)", Tag = 120 });
        _bonusCombo.SelectedIndex = currentState.ShouldLockScreen ? 2 : 0;
        _controlStepPanel.Children.Add(_bonusCombo);

        _controlStepPanel.Children.Add(new TextBlock
        {
            Text = "Địa chỉ Control Server URL (chỉ sửa khi đổi Server):",
            FontSize = 12,
            Foreground = UiFormatHelper.BrushFromHex("#64748B"),
            Margin = new Thickness(0, 0, 0, 4),
        });
        _serverUrlBox = new System.Windows.Controls.TextBox
        {
            Text = currentState.ServerUrl,
            Padding = new Thickness(8, 6, 8, 6),
            FontSize = 12.5,
            Margin = new Thickness(0, 0, 0, 18),
        };
        _controlStepPanel.Children.Add(_serverUrlBox);

        var applyBtn = new System.Windows.Controls.Button
        {
            Content = "Áp Dụng Ngay",
            Padding = new Thickness(16, 10, 16, 10),
            FontSize = 14,
            FontWeight = FontWeights.Bold,
            Background = UiFormatHelper.BrushFromHex("#059669"),
            Foreground = Brushes.White,
            BorderThickness = new Thickness(0),
        };
        applyBtn.Click += async (_, _) => await ApplyOverridesAsync();
        _controlStepPanel.Children.Add(applyBtn);

        container.Children.Add(_pinStepPanel);
        container.Children.Add(_controlStepPanel);
        Content = container;

        Loaded += (_, _) => _pinBox.Focus();

        _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _autoCloseTimer.Tick += (_, _) =>
        {
            _autoCloseRemaining--;
            _autoCloseLabel.Text = $"Hộp thoại sẽ tự đóng sau {_autoCloseRemaining} giây nếu không thao tác.";
            if (_autoCloseRemaining <= 0)
            {
                _autoCloseTimer.Stop();
                Close();
            }
        };
        _autoCloseTimer.Start();

        Closed += (_, _) => _autoCloseTimer.Stop();
    }

    private async Task VerifyPinStepAsync()
    {
        string pin = _pinBox.Password.Trim();
        if (string.IsNullOrEmpty(pin))
            return;

        var resp = await IpcClient.SendAsync(new IpcRequest
        {
            Command = "VERIFY_PIN",
            Pin = pin,
            Context = "secret_hotkey",
        });

        if (resp.Ok && resp.PinValid)
        {
            _verifiedPin = pin;
            _autoCloseTimer.Stop();
            _pinStepPanel.Visibility = Visibility.Collapsed;
            _controlStepPanel.Visibility = Visibility.Visible;
        }
        else
        {
            _pinErrorText.Text = resp.Error ?? "Mã PIN Phụ huynh không đúng!";
            _pinErrorText.Visibility = Visibility.Visible;
            _pinBox.Clear();
            _pinBox.Focus();
        }
    }

    private async Task ApplyOverridesAsync()
    {
        int bonusMin = 0;
        if (_bonusCombo.SelectedItem is ComboBoxItem cbi && cbi.Tag is int m)
            bonusMin = m;

        string? newUrl = _serverUrlBox.Text.Trim();
        if (newUrl == _initialState.ServerUrl)
            newUrl = null;

        await IpcClient.SendAsync(new IpcRequest
        {
            Command = "LOCAL_OVERRIDE",
            Pin = _verifiedPin,
            SetMonitoringEnabled = _monitoringActiveCheck.IsChecked == true,
            UnlockForceLock = _unlockScreenCheck.IsChecked == true,
            UnblockNetwork = _unblockNetworkCheck.IsChecked == true,
            TempAllowInstall15Min = _tempAllowInstallCheck.IsChecked == true,
            AddBonusMinutes = bonusMin,
            NewServerUrl = newUrl,
        });

        Close();
    }
}
