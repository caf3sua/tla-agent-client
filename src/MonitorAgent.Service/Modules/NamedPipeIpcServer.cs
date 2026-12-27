using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using MonitorAgent.Shared;
using MonitorAgent.Shared.Models;

namespace MonitorAgent.Service.Modules;

public class NamedPipeIpcServer
{
    private readonly AgentStateManager _state;
    private readonly ServerSyncClient _syncClient;
    private readonly ILogger<NamedPipeIpcServer> _logger;

    public NamedPipeIpcServer(
        AgentStateManager state,
        ServerSyncClient syncClient,
        ILogger<NamedPipeIpcServer> logger)
    {
        _state = state;
        _syncClient = syncClient;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            NamedPipeServerStream? serverPipe = null;
            try
            {
                serverPipe = CreateAccessiblePipe();
                await serverPipe.WaitForConnectionAsync(stoppingToken);
                var connectedPipe = serverPipe;
                serverPipe = null; // Ownership transferred to client task

                _ = Task.Run(() => HandleClientConnectionAsync(connectedPipe, stoppingToken), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                serverPipe?.Dispose();
                break;
            }
            catch (Exception ex)
            {
                serverPipe?.Dispose();
                _logger.LogWarning(ex, "NamedPipe listener error; retrying in 1s");
                await Task.Delay(1000, stoppingToken);
            }
        }
    }

    private static NamedPipeServerStream CreateAccessiblePipe()
    {
        var pipeSecurity = new PipeSecurity();
        pipeSecurity.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        pipeSecurity.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
            PipeAccessRights.FullControl,
            AccessControlType.Allow));
        pipeSecurity.AddAccessRule(new PipeAccessRule(
            new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
            PipeAccessRights.ReadWrite,
            AccessControlType.Allow));

        return NamedPipeServerStreamAcl.Create(
            AgentPaths.PipeName,
            PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            inBufferSize: 16384,
            outBufferSize: 16384,
            pipeSecurity);
    }

    private async Task HandleClientConnectionAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        using (pipe)
        {
            try
            {
                using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
                string? line = await reader.ReadLineAsync(ct);
                if (string.IsNullOrWhiteSpace(line))
                    return;

                var req = JsonSerializer.Deserialize<IpcRequest>(line) ?? new IpcRequest();
                var resp = await ProcessRequestAsync(req, ct);

                string outJson = JsonSerializer.Serialize(resp) + "\n";
                byte[] outBytes = Encoding.UTF8.GetBytes(outJson);
                await pipe.WriteAsync(outBytes, ct);
                await pipe.FlushAsync(ct);
            }
            catch
            {
                // Client closed pipe early
            }
        }
    }

    private async Task<IpcResponse> ProcessRequestAsync(IpcRequest req, CancellationToken ct)
    {
        void TriggerFlush() => _ = Task.Run(() => _syncClient.FlushPendingLogsAsync(CancellationToken.None));

        switch (req.Command)
        {
            case "GET_STATUS":
                _state.RecordUiPing(req.UserIdleSeconds, req.CurrentUsername);
                return new IpcResponse
                {
                    Ok = true,
                    State = _state.BuildUiSnapshot(),
                };

            case "PAIR":
                if (string.IsNullOrWhiteSpace(req.ServerUrl) || string.IsNullOrWhiteSpace(req.PairingCode))
                {
                    return new IpcResponse { Ok = false, Error = "Vui lòng nhập đầy đủ Server URL và Mã ghép nối" };
                }
                var (pairOk, pairErr) = await _syncClient.PairWithServerAsync(req.ServerUrl, req.PairingCode, ct);
                return new IpcResponse
                {
                    Ok = pairOk,
                    Error = pairErr,
                    State = _state.BuildUiSnapshot(),
                };

            case "VERIFY_PIN":
                var (valid, lockout) = _state.VerifyMasterPin(req.Pin, req.Context ?? "local_menu", TriggerFlush);
                return new IpcResponse
                {
                    Ok = true,
                    PinValid = valid,
                    LockoutRemainingSeconds = lockout,
                    Error = valid ? null : (lockout > 0 ? $"Đã nhập sai quá 5 lần. Tạm khóa {lockout} giây." : "Mã PIN Phụ huynh không đúng"),
                };

            case "LOCAL_OVERRIDE":
                var (ovValid, ovLockout) = _state.VerifyMasterPin(req.Pin, "offline_menu", TriggerFlush);
                if (!ovValid)
                {
                    return new IpcResponse
                    {
                        Ok = false,
                        PinValid = false,
                        LockoutRemainingSeconds = ovLockout,
                        Error = ovLockout > 0 ? $"Tạm khóa nhập PIN trong {ovLockout} giây." : "Mã PIN Phụ huynh không hợp lệ",
                    };
                }
                _state.ApplyLocalParentOverride(req);
                _ = Task.Run(() => _syncClient.SendHeartbeatAsync(forceSync: true));
                return new IpcResponse
                {
                    Ok = true,
                    PinValid = true,
                    State = _state.BuildUiSnapshot(),
                };

            case "RESOLVE_INSTALLER":
                if (req.ApproveInstaller)
                {
                    var (instPinOk, instLockout) = _state.VerifyMasterPin(req.Pin, "installer_guard", TriggerFlush);
                    if (!instPinOk)
                    {
                        return new IpcResponse
                        {
                            Ok = false,
                            PinValid = false,
                            LockoutRemainingSeconds = instLockout,
                            Error = instLockout > 0 ? $"Tạm khóa nhập PIN ({instLockout}s)." : "Mã PIN Phụ huynh không đúng!",
                        };
                    }
                }
                _state.InstallerGuard.ResolveSuspendedInstaller(req.InstallerProcessId, req.ApproveInstaller, TriggerFlush);
                return new IpcResponse
                {
                    Ok = true,
                    PinValid = req.ApproveInstaller,
                    State = _state.BuildUiSnapshot(),
                };

            case "VERIFY_UNINSTALL":
                var cfg = _state.GetConfigSnapshot();
                if (!cfg.IsPaired || string.IsNullOrWhiteSpace(cfg.FamilySecurity.MasterPinHash))
                {
                    return new IpcResponse { Ok = true, PinValid = true };
                }
                var (uninstValid, uninstLockout) = _state.VerifyMasterPin(req.Pin, "uninstall", TriggerFlush);
                if (uninstValid)
                {
                    // Clean up firewall rules & task manager lock before uninstallation proceeds
                    _state.Firewall.RemoveBlockRules();
                }
                return new IpcResponse
                {
                    Ok = true,
                    PinValid = uninstValid,
                    LockoutRemainingSeconds = uninstLockout,
                    Error = uninstValid ? null : "Mã PIN Phụ huynh không đúng! Không thể gỡ cài đặt.",
                };

            case "SHUTDOWN_PC":
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "shutdown.exe",
                        Arguments = "/s /t 0",
                        CreateNoWindow = true,
                        UseShellExecute = false,
                    });
                    return new IpcResponse { Ok = true };
                }
                catch (Exception ex)
                {
                    return new IpcResponse { Ok = false, Error = ex.Message };
                }

            case "SLEEP_PC":
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "rundll32.exe",
                        Arguments = "powrprof.dll,SetSuspendState 0,1,0",
                        CreateNoWindow = true,
                        UseShellExecute = false,
                    });
                    return new IpcResponse { Ok = true };
                }
                catch (Exception ex)
                {
                    return new IpcResponse { Ok = false, Error = ex.Message };
                }

            default:
                return new IpcResponse { Ok = false, Error = $"Lệnh IPC không hỗ trợ: {req.Command}" };
        }
    }
}
