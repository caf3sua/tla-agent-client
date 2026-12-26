# TLA Agent Client (.NET 8 Windows Service + Stealth WPF UI + Setup Installer)

Agent giám sát và quản lý thời gian sử dụng máy tính Windows 10/11 (x64) dành cho phụ huynh.

## Kiến trúc 3 dự án trong Solution (`MonitorAgent.sln`)
- **`MonitorAgent.Shared`**: Hợp đồng IPC Named Pipe (`TlaMonitorAgentIpc`), lưu trữ cấu hình mã hóa **Windows DPAPI** (`C:\ProgramData\TlaMonitorAgent\vault`), bộ đệm **SQLite WAL** offline và xác thực Mã PIN chuẩn **PBKDF2-HMAC-SHA256**.
- **`MonitorAgent.Service`**: Windows Service chạy ngầm quyền `LocalSystem` (`TlaMonitorService`):
  - Vòng lặp **Smart Heartbeat 4 giây** đồng bộ cấu hình theo `policy_version`.
  - Đếm thời gian Active chính xác (loại trừ lúc máy khóa hoặc không thao tác chuột/phím > 5 phút).
  - Tự động giám sát & khởi chạy lại `MonitorAgent.UI.exe` vào User Session nếu bị tắt.
  - **FirewallManager**: Ngắt kết nối mạng toàn máy qua Windows Firewall nhưng vẫn giữ kết nối điều khiển tới Server Vercel.
  - **WebHistoryCollector**: Thu thập lịch sử Chrome, Edge, Cốc Cốc, Brave, Firefox + Windows DNS Cache (bắt cả tab Ẩn danh).
  - **SoftwareAndInstallerGuard**: Quét Registry `Uninstall` phát hiện cài/gỡ phần mềm & đóng băng bộ cài mới bằng `NtSuspendProcess` đòi Mã PIN Phụ huynh.
- **`MonitorAgent.UI`**: Ứng dụng WPF chạy chế độ **Stealth 100%** (không icon khay hệ thống, không hiện trên Taskbar):
  - **Pairing Wizard** ghép nối lần đầu bằng Pairing Code 6 ký tự.
  - **Popup cảnh báo nhỏ góc phải** đếm ngược trước khi hết giờ 5 phút.
  - **Màn hình khóa Fullscreen đa màn hình** (chặn `Alt+Tab`, `Alt+F4`, `Win`, khóa Task Manager, hiển thị thời gian dùng *Hôm nay* & *Từ đầu tháng đến nay*, ẩn hoàn toàn nút mở khóa).
  - **Tổ hợp phím bí mật toàn cục (`WH_KEYBOARD_LL`)**: Mặc định `Ctrl+Alt+Shift+U` để bố mẹ gọi bảng nhập Mã PIN và mở khóa Offline ngay tại máy.
  - **Bảo vệ chống gỡ cài đặt (`--verify-uninstall`)**: Đòi Mã PIN Phụ huynh khi ai đó bấm Uninstall trong Windows Settings.

## Đóng gói ra 1 file cài đặt `dist\TlaAgentSetup.exe`
```powershell
.\scripts\build-installer.ps1
```
Script sẽ tự động publish `.NET 8` dạng **Self-contained** (máy của con không cần cài sẵn .NET Runtime) và biên dịch bằng **Inno Setup 6** ra file cài đặt duy nhất `dist\TlaAgentSetup.exe`.
