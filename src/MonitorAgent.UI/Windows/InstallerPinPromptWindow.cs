using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MonitorAgent.Shared.Ipc;
using MonitorAgent.Shared.Models;
using Orientation = System.Windows.Controls.Orientation;

namespace MonitorAgent.UI.Windows;

public class InstallerPinPromptWindow : Window
{
    public int CurrentPid { get; }
    public bool AllowClose { get; set; }

    private readonly PasswordBox _pinBox;
    private readonly TextBlock _errorText;

    public InstallerPinPromptWindow(PendingInstallerPrompt prompt)
    {
        CurrentPid = prompt.ProcessId;

        Title = "TLA Parent Guard — Kiểm Soát Cài Đặt Phần Mềm";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        FontFamily = UiFormatHelper.MainFont;
        Background = Brushes.White;

        var root = new StackPanel { Margin = new Thickness(24) };

        root.Children.Add(new TextBlock
        {
            Text = "🛡️ Yêu Cầu Phê Duyệt Cài Đặt Phần Mềm",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Foreground = UiFormatHelper.BrushFromHex("#0F172A"),
        });

        root.Children.Add(new TextBlock
        {
            Text = "Trình cài đặt dưới đây đã bị tạm đóng băng. Vui lòng nhập Mã PIN Phụ huynh nếu bạn cho phép cài đặt phần mềm này:",
            FontSize = 12.5,
            Foreground = UiFormatHelper.BrushFromHex("#475569"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 14),
        });

        var infoCard = new Border
        {
            Background = UiFormatHelper.BrushFromHex("#F1F5F9"),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 14),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock
                    {
                        Text = prompt.ProcessName,
                        FontWeight = FontWeights.Bold,
                        FontSize = 14,
                        Foreground = UiFormatHelper.BrushFromHex("#0F172A"),
                    },
                    new TextBlock
                    {
                        Text = string.IsNullOrEmpty(prompt.ExecutablePath) ? $"PID: {prompt.ProcessId}" : prompt.ExecutablePath,
                        FontSize = 11.5,
                        Foreground = UiFormatHelper.BrushFromHex("#64748B"),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 2, 0, 0),
                    }
                }
            }
        };
        root.Children.Add(infoCard);

        root.Children.Add(new TextBlock
        {
            Text = "Mã PIN Phụ Huynh:",
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 4),
        });

        _pinBox = new PasswordBox
        {
            MaxLength = 16,
            Padding = new Thickness(10, 8, 10, 8),
            FontSize = 15,
            Margin = new Thickness(0, 0, 0, 10),
        };
        _pinBox.KeyDown += async (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
                await ResolveAsync(approve: true);
        };
        root.Children.Add(_pinBox);

        _errorText = new TextBlock
        {
            FontSize = 12.5,
            Foreground = UiFormatHelper.BrushFromHex("#DC2626"),
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 0, 10),
        };
        root.Children.Add(_errorText);

        var btnRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
        };

        var blockBtn = new System.Windows.Controls.Button
        {
            Content = "Từ Chối & Hủy Cài Đặt",
            Padding = new Thickness(14, 9, 14, 9),
            Margin = new Thickness(0, 0, 10, 0),
            Background = UiFormatHelper.BrushFromHex("#FEE2E2"),
            Foreground = UiFormatHelper.BrushFromHex("#B91C1C"),
            FontWeight = FontWeights.SemiBold,
            BorderThickness = new Thickness(0),
        };
        blockBtn.Click += async (_, _) => await ResolveAsync(approve: false);

        var approveBtn = new System.Windows.Controls.Button
        {
            Content = "Cho Phép Cài Đặt",
            Padding = new Thickness(16, 9, 16, 9),
            Background = UiFormatHelper.BrushFromHex("#4F46E5"),
            Foreground = Brushes.White,
            FontWeight = FontWeights.SemiBold,
            BorderThickness = new Thickness(0),
        };
        approveBtn.Click += async (_, _) => await ResolveAsync(approve: true);

        btnRow.Children.Add(blockBtn);
        btnRow.Children.Add(approveBtn);
        root.Children.Add(btnRow);

        Content = root;
        Loaded += (_, _) => _pinBox.Focus();
    }

    private async Task ResolveAsync(bool approve)
    {
        var resp = await IpcClient.SendAsync(new IpcRequest
        {
            Command = "RESOLVE_INSTALLER",
            InstallerProcessId = CurrentPid,
            ApproveInstaller = approve,
            Pin = _pinBox.Password.Trim(),
        });

        if (!approve || (resp.Ok && resp.PinValid))
        {
            AllowClose = true;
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

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            // Closing window via X treats as Deny/Cancel installation
            _ = IpcClient.SendAsync(new IpcRequest
            {
                Command = "RESOLVE_INSTALLER",
                InstallerProcessId = CurrentPid,
                ApproveInstaller = false,
            });
        }
        base.OnClosing(e);
    }
}
