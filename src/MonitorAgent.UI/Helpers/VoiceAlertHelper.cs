using System.IO;
using System.Media;
using System.Net.Http;
using System.Windows.Media;
using MonitorAgent.Shared;

namespace MonitorAgent.UI.Helpers;

/// <summary>
/// Plays natural Vietnamese voice warnings ("Còn X phút sẽ hết giờ") at 5-minute and 1-minute milestones.
/// Automatically caches TTS MP3 files under C:\ProgramData\TlaMonitorAgent\tts_cache so alerts work 100% offline.
/// </summary>
public static class VoiceAlertHelper
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static MediaPlayer? _activePlayer;

    public static async Task SpeakMinutesRemainingAsync(int minutes)
    {
        try
        {
            Directory.CreateDirectory(AgentPaths.TtsCacheDir);
            string cachePath = Path.Combine(AgentPaths.TtsCacheDir, $"warn_{minutes}m_vi.mp3");

            if (!File.Exists(cachePath) || new FileInfo(cachePath).Length < 512)
            {
                string phrase = $"Còn {minutes} phút sẽ hết giờ";
                string encoded = Uri.EscapeDataString(phrase);
                string url = $"https://translate.google.com/translate_tts?ie=UTF-8&client=tw-ob&tl=vi&q={encoded}";

                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, url);
                    req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
                    using var resp = await Http.SendAsync(req);
                    if (resp.IsSuccessStatusCode)
                    {
                        byte[] bytes = await resp.Content.ReadAsByteArrayAsync();
                        if (bytes.Length >= 512)
                        {
                            await File.WriteAllBytesAsync(cachePath, bytes);
                        }
                    }
                }
                catch
                {
                    // Offline or blocked -> fall back to system chime below
                }
            }

            if (File.Exists(cachePath) && new FileInfo(cachePath).Length >= 512)
            {
                System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                {
                    try
                    {
                        _activePlayer?.Close();
                        var player = new MediaPlayer();
                        player.Volume = 1.0;
                        player.Open(new Uri(cachePath, UriKind.Absolute));
                        player.Play();
                        _activePlayer = player;
                    }
                    catch
                    {
                        SystemSounds.Exclamation.Play();
                    }
                });
                return;
            }

            // Fallback chime if no cached audio & offline
            SystemSounds.Exclamation.Play();
        }
        catch
        {
            try { SystemSounds.Exclamation.Play(); } catch { }
        }
    }
}
