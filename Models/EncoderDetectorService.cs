using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using TwinCamFFDeck.Models;

namespace TwinCamFFDeck.Services
{
    public class EncoderDetectorService
    {
        private readonly string _ffmpegPath;

        private static readonly List<VideoEncoderOption> Candidates = new()
        {
            new VideoEncoderOption { Kind = VideoEncoderKind.Qsv,   CodecName = "h264_qsv",   DisplayName = "QSV (Intel / h264_qsv)" },
            new VideoEncoderOption { Kind = VideoEncoderKind.Nvenc, CodecName = "h264_nvenc", DisplayName = "NVENC (NVIDIA / h264_nvenc)" },
            new VideoEncoderOption { Kind = VideoEncoderKind.Amf,   CodecName = "h264_amf",   DisplayName = "AMF (AMD / h264_amf)" },
            new VideoEncoderOption { Kind = VideoEncoderKind.X264,  CodecName = "libx264",    DisplayName = "x264 (CPU / libx264)" }
        };

        public EncoderDetectorService(string ffmpegPath = "ffmpeg.exe")
        {
            _ffmpegPath = ffmpegPath;
        }

        public async Task<List<VideoEncoderOption>> GetAvailableEncodersAsync()
        {
            string encodersOutput = await RunCommandAsync("-hide_banner -encoders", timeoutMs: 4000);
            var compiledCodecs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var line in encodersOutput.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    compiledCodecs.Add(parts[1].Trim());
                }
            }

            var available = new List<VideoEncoderOption>();
            foreach (var candidate in Candidates)
            {
                if (!compiledCodecs.Contains(candidate.CodecName))
                    continue;

                if (candidate.Kind == VideoEncoderKind.X264)
                {
                    available.Add(candidate);
                    continue;
                }

                // ハードウェアエンコーダは実際に1フレームエンコードできるか検証
                string testArgs = $"-hide_banner -f lavfi -i testsrc=duration=0.2:size=640x360:rate=30,format=yuv420p -frames:v 5 -c:v {candidate.CodecName} -f null -";
                int exitCode = await RunCommandExitCodeAsync(testArgs, timeoutMs: 8000);
                if (exitCode == 0)
                {
                    available.Add(candidate);
                }
            }

            return available;
        }

        private async Task<string> RunCommandAsync(string args, int timeoutMs)
        {
            var sb = new StringBuilder();
            using var p = CreateProcess(args);
            p.ErrorDataReceived += (_, e) => { if (e.Data != null) sb.AppendLine(e.Data); };
            p.OutputDataReceived += (_, e) => { if (e.Data != null) sb.AppendLine(e.Data); };

            p.Start();
            p.BeginErrorReadLine();
            p.BeginOutputReadLine();

            using var cts = new CancellationTokenSource(timeoutMs);
            try { await p.WaitForExitAsync(cts.Token); }
            catch { try { p.Kill(true); } catch { } }

            return sb.ToString();
        }

        private async Task<int> RunCommandExitCodeAsync(string args, int timeoutMs)
        {
            using var p = CreateProcess(args);
            p.Start();
            p.BeginErrorReadLine();

            using var cts = new CancellationTokenSource(timeoutMs);
            try
            {
                await p.WaitForExitAsync(cts.Token);
                return p.ExitCode;
            }
            catch
            {
                try { p.Kill(true); } catch { }
                return -1;
            }
        }

        private Process CreateProcess(string args)
        {
            return new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = _ffmpegPath,
                    Arguments = args,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    StandardErrorEncoding = Encoding.UTF8,
                    StandardOutputEncoding = Encoding.UTF8
                }
            };
        }
    }
}
