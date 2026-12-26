using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using MonitorAgent.Shared.Models;

namespace MonitorAgent.Shared.Ipc;

public static class IpcClient
{
    public static async Task<IpcResponse> SendAsync(IpcRequest request, int timeoutMs = 4000, CancellationToken ct = default)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", AgentPaths.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await pipe.ConnectAsync(timeoutMs, ct);

            string reqJson = JsonSerializer.Serialize(request) + "\n";
            byte[] reqBytes = Encoding.UTF8.GetBytes(reqJson);
            await pipe.WriteAsync(reqBytes, ct);
            await pipe.FlushAsync(ct);

            using var reader = new StreamReader(pipe, Encoding.UTF8, leaveOpen: true);
            string? line = await reader.ReadLineAsync(ct);
            if (string.IsNullOrWhiteSpace(line))
            {
                return new IpcResponse { Ok = false, Error = "Không nhận được phản hồi từ TlaMonitorService" };
            }

            return JsonSerializer.Deserialize<IpcResponse>(line)
                   ?? new IpcResponse { Ok = false, Error = "Phản hồi IPC không hợp lệ" };
        }
        catch (Exception ex)
        {
            return new IpcResponse { Ok = false, Error = $"Không kết nối được TlaMonitorService: {ex.Message}" };
        }
    }
}
