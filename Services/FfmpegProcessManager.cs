using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using TwinCamFFDeck.Models;

namespace TwinCamFFDeck.Services
{
    public enum AppState
    {
        Idle,       // 停止中
        Previewing, // プレビュー中
        Recording   // 録画中（＋UDPプレビュー中）
    }

public class FfmpegProcessManager : IDisposable
    {
        private readonly string _ffmpegPath;
        private readonly string _ffplayPath;
        private readonly string _channelTag;
        private int _udpPort;
        private string _udpUrl;

        private Process? _ffmpegProcess;
        private Process? _ffplayProcess;
        private CancellationTokenSource? _pipeCts;

        public AppState CurrentState { get; private set; } = AppState.Idle;
        public string OutputDirectory { get; set; }

        public void SetUdpPort(int udpPort)
        {
            if (_udpPort == udpPort && _udpUrl == $"udp://127.0.0.1:{udpPort}") return;
            _udpPort = udpPort;
            _udpUrl = $"udp://127.0.0.1:{udpPort}";
        }

        public Process? PreviewProcess =>
            (_ffplayProcess != null && !_ffplayProcess.HasExited) ? _ffplayProcess : null;

        public event Action<AppState>? StateChanged;
        public event Action<string>? LogReceived;

        public FfmpegProcessManager(
            string channelTag,
            int udpPort,
            string ffmpegPath = "ffmpeg.exe",
            string ffplayPath = "ffplay.exe")
        {
            _channelTag = channelTag;
            _udpPort = udpPort;
            _udpUrl = $"udp://127.0.0.1:{_udpPort}";
            _ffmpegPath = ffmpegPath;
            _ffplayPath = ffplayPath;
            OutputDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
        }

        private void SetState(AppState newState)
        {
            CurrentState = newState;
            StateChanged?.Invoke(newState);
        }

        private void Log(string message)
        {
            LogReceived?.Invoke($"[{DateTime.Now:HH:mm:ss}] [{_channelTag}] {message}");
        }

        public async Task StopAllAsync()
        {
            _pipeCts?.Cancel();

            if (_ffmpegProcess != null && !_ffmpegProcess.HasExited)
            {
                try
                {
                    await _ffmpegProcess.StandardInput.WriteAsync("q");
                    await _ffmpegProcess.StandardInput.FlushAsync();

                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    await _ffmpegProcess.WaitForExitAsync(cts.Token);
                }
                catch
                {
                    try { _ffmpegProcess.Kill(entireProcessTree: true); } catch { }
                }
            }
            _ffmpegProcess?.Dispose();
            _ffmpegProcess = null;

            if (_ffplayProcess != null && !_ffplayProcess.HasExited)
            {
                try
                {
                    _ffplayProcess.Kill(entireProcessTree: true);
                    await _ffplayProcess.WaitForExitAsync();
                }
                catch { }
            }
            _ffplayProcess?.Dispose();
            _ffplayProcess = null;

            await Task.Delay(200);
            SetState(AppState.Idle);
        }

        private void CloseUdpPreviewProcess()
        {
            if (_ffplayProcess != null)
            {
                if (!_ffplayProcess.HasExited)
                {
                    try
                    {
                        _ffplayProcess.Kill(entireProcessTree: true);
                        _ffplayProcess.WaitForExit(1000);
                    }
                    catch { }
                }
                _ffplayProcess.Dispose();
                _ffplayProcess = null;
            }
        }


/// <summary>
        /// プレビュー開始（ffmpeg | ffplay パイプ構成）
        /// </summary>
        public async Task StartPreviewAsync(
            DShowDevice videoDevice, VideoOption videoOpt,
            DShowDevice? audioDevice, AudioOption? audioOpt,
            bool showCenterDot = false, bool showGrid5x5 = false,
            int previewRotation = 0, int previewVolume = 10,
            int previewWidth = 768, int previewHeight = 432, int rtBufSizeMb = 512)
        {
            await StopAllAsync();

            var (ffmpegArgs, ffplayArgs) = BuildPreviewCommandArgs(
                videoDevice, videoOpt, audioDevice, audioOpt,
                showCenterDot, showGrid5x5, previewRotation, previewVolume,
                previewWidth, previewHeight, rtBufSizeMb);

            Log($"プレビュー開始: {videoDevice.DisplayName} ({videoOpt.DisplayName})");

            string ffplayCmdText = $"\"{_ffplayPath}\" {ffplayArgs}";
            LogReceived?.Invoke($"プレビューコマンド: {ffplayCmdText}");

            _ffmpegProcess = CreateProcess(_ffmpegPath, ffmpegArgs, redirectStdout: true, redirectStdin: true);
            _ffplayProcess = CreateProcess(_ffplayPath, ffplayArgs, redirectStdout: false, redirectStdin: true);

            _ffmpegProcess.Start();
            _ffmpegProcess.BeginErrorReadLine();

            _ffplayProcess.Start();
            _ffplayProcess.BeginErrorReadLine();

            _ = MonitorProcessExitAsync(_ffplayProcess);

            _pipeCts = new CancellationTokenSource();
            var token = _pipeCts.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    await _ffmpegProcess.StandardOutput.BaseStream.CopyToAsync(
                        _ffplayProcess.StandardInput.BaseStream, token);
                }
                catch { }
            }, token);

            SetState(AppState.Previewing);
        }

        /// <summary>
        /// 録画＋UDP送信開始
        /// </summary>
        public async Task StartRecordingAsync(
            DShowDevice videoDevice, VideoOption videoOpt,
            DShowDevice? audioDevice, AudioOption? audioOpt,
            bool showCenterDot, bool showGrid5x5,
            VideoEncoderOption encoderOpt, int videoQuality, int audioBitrateKbps,
            int previewRotation = 0, int previewVolume = 10,
            int previewWidth = 768, int previewHeight = 432, int rtBufSizeMb = 512)
        {
            await StopAllAsync();

            Directory.CreateDirectory(OutputDirectory);
            string timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
            string outputPath = Path.Combine(OutputDirectory, $"{timestamp}-{_channelTag}-output.ts").Replace("\\", "/");

            var (ffmpegArgs, ffplayArgs) = BuildRecordingCommandArgs(
                videoDevice, videoOpt, audioDevice, audioOpt,
                outputPath, encoderOpt, videoQuality, audioBitrateKbps,
                showCenterDot, showGrid5x5, previewRotation, previewVolume,
                previewWidth, previewHeight, rtBufSizeMb);

            Log($"録画開始: {outputPath} ({encoderOpt.DisplayName}, 品質={videoQuality}, 音声={audioBitrateKbps}kbps)");
            Log($"実行コマンド: {_ffmpegPath} {ffmpegArgs}");

            _ffmpegProcess = CreateProcess(_ffmpegPath, ffmpegArgs, redirectStdout: false, redirectStdin: true);
            _ffmpegProcess.Start();
            _ffmpegProcess.BeginErrorReadLine();

            await Task.Delay(500);
            if (_ffmpegProcess.HasExited)
            {
                Log($"エラー: FFmpegが終了コード {_ffmpegProcess.ExitCode} で停止しました。");
                SetState(AppState.Idle);
                return;
            }

            await WaitForRecordingStreamReadyAsync(outputPath, timeoutMs: 3000);
            if (_ffmpegProcess.HasExited)
            {
                Log($"エラー: FFmpegが終了コード {_ffmpegProcess.ExitCode} で停止しました。");
                SetState(AppState.Idle);
                return;
            }

            string udpCmdText = $"\"{_ffplayPath}\" {ffplayArgs}";
            LogReceived?.Invoke($"UDPプレビューコマンド: {udpCmdText}");

            _ffplayProcess = CreateProcess(_ffplayPath, ffplayArgs, redirectStdout: false, redirectStdin: false);
            _ffplayProcess.Start();
            _ffplayProcess.BeginErrorReadLine();

            _ = MonitorProcessExitAsync(_ffplayProcess);

            SetState(AppState.Recording);
        }


        private async Task WaitForRecordingStreamReadyAsync(string outputPath, int timeoutMs = 3000)
        {
            const int pollIntervalMs = 250;
            const long minBytes = 256 * 1024; // 初期ヘッダ＋数パケット分の目安
            int elapsed = 0;
            long lastSize = -1;
            int stableTicks = 0;

            while (elapsed < timeoutMs)
            {
                if (_ffmpegProcess == null || _ffmpegProcess.HasExited)
                    return;

                if (File.Exists(outputPath))
                {
                    long currentSize = new FileInfo(outputPath).Length;
                    if (currentSize >= minBytes)
                    {
                        if (currentSize > lastSize)
                        {
                            stableTicks++;
                            if (stableTicks >= 2)
                                return;
                        }
                    }
                    lastSize = currentSize;
                }

                await Task.Delay(pollIntervalMs);
                elapsed += pollIntervalMs;
            }
        }


        /// <summary>
        /// 静止画保存（実解像度PNG）
        /// </summary>
        public async Task<string?> CaptureSnapshotAsync(
            DShowDevice videoDevice, VideoOption videoOpt,
            DShowDevice? audioDevice, AudioOption? audioOpt,
            bool showCenterDot = false, bool showGrid5x5 = false,
            int previewRotation = 0, int previewVolume = 10,
            int previewWidth = 768, int previewHeight = 432, int rtBufSizeMb = 512)
        {
            Directory.CreateDirectory(OutputDirectory);
            string timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            string pngPath = Path.Combine(OutputDirectory, $"{timestamp}-{_channelTag}-snapshot.png");

            if (CurrentState == AppState.Recording)
            {
                bool hadUdpPreview = _ffplayProcess != null && !_ffplayProcess.HasExited;

                if (hadUdpPreview)
                {
                    Log("録画中のためUDPプレビューを一時停止して静止画を取得します...");
                    CloseUdpPreviewProcess();
                }
                else
                {
                    Log("録画中のUDPストリームから静止画を取得します...");
                }

                try
                {
                    string args = BuildSnapshotCommandArgs(videoDevice, videoOpt, pngPath, fromUdp: true);
                    await RunOneShotFfmpegAsync(args, timeoutSeconds: 10);
                }
                finally
                {
                    if (hadUdpPreview)
                    {
                        LaunchUdpPreviewOnly(
                            showCenterDot, showGrid5x5, previewRotation, previewVolume,
                            previewWidth, previewHeight);
                    }
                }
            }
            else
            {
                bool wasPreviewing = (CurrentState == AppState.Previewing);
                if (wasPreviewing)
                {
                    await StopAllAsync();
                }

                Log("デバイスから実解像度で静止画を取得します...");
                string args = BuildSnapshotCommandArgs(videoDevice, videoOpt, pngPath, fromUdp: false);
                await RunOneShotFfmpegAsync(args, timeoutSeconds: 10);

                if (wasPreviewing)
                {
                    await StartPreviewAsync(
                        videoDevice, videoOpt, audioDevice, audioOpt,
                        showCenterDot, showGrid5x5, previewRotation, previewVolume,
                        previewWidth, previewHeight, rtBufSizeMb);
                }
            }

            if (File.Exists(pngPath) && new FileInfo(pngPath).Length > 0)
            {
                Log($"静止画を保存しました: {pngPath}");
                return pngPath;
            }

            Log($"エラー: 静止画の保存に失敗しました（ファイルが生成されませんでした）: {pngPath}");
            return null;
        }

        /// <summary>
        /// 録画中に閉じられたUDPプレビュー（ffplay）のみを再起動する
        /// </summary>
        public void LaunchUdpPreviewOnly(
            bool showCenterDot, bool showGrid5x5,
            int previewRotation = 0, int previewVolume = 10,
            int previewWidth = 768, int previewHeight = 432)
        {
            if (CurrentState != AppState.Recording)
            {
                Log("録画中ではないためUDPプレビューを開けません。");
                return;
            }

            if (_ffplayProcess != null && !_ffplayProcess.HasExited)
            {
                try
                {
                    _ffplayProcess.Kill(entireProcessTree: true);
                    _ffplayProcess.Dispose();
                }
                catch { }
            }

            string ffplayArgs = BuildUdpPreviewArgs(
                showCenterDot, showGrid5x5, previewRotation, previewVolume,
                previewWidth, previewHeight);
            Log("UDPプレビューを再起動します...");

            string udpCmdText = $"\"{_ffplayPath}\" {ffplayArgs}";
            LogReceived?.Invoke($"UDPプレビューコマンド: {udpCmdText}");

            _ffplayProcess = CreateProcess(_ffplayPath, ffplayArgs, redirectStdout: false, redirectStdin: false);
            _ffplayProcess.Start();
            _ffplayProcess.BeginErrorReadLine();
        }


        // =========================================================
        // コマンド引数組み立てヘルパー群（修正時はここを集中的に編集）
        // =========================================================

        private (string FfmpegArgs, string FfplayArgs) BuildPreviewCommandArgs(
            DShowDevice videoDevice, VideoOption videoOpt,
            DShowDevice? audioDevice, AudioOption? audioOpt,
            bool showCenterDot, bool showGrid5x5,
            int previewRotation, int previewVolume,
            int previewWidth, int previewHeight, int rtBufSizeMb)
        {
            string inputArgs = BuildDShowInputArgs(
                videoDevice, videoOpt, audioDevice, audioOpt,
                $"{rtBufSizeMb}M", useThreadQueue: false);
            string ffmpegArgs = $"-hide_banner {inputArgs} -c:v copy -c:a copy -f matroska -";

            string sizeArgs = GetFfplaySizeArgs(previewRotation, previewWidth, previewHeight);
            string baseFfplayArgs = $"-hide_banner -framedrop {sizeArgs} -volume {previewVolume} -i -";
            string ffplayArgs = BuildFfplayArgs(baseFfplayArgs, showCenterDot, showGrid5x5, previewRotation);

            return (ffmpegArgs, ffplayArgs);
        }

        private (string FfmpegArgs, string FfplayArgs) BuildRecordingCommandArgs(
            DShowDevice videoDevice, VideoOption videoOpt,
            DShowDevice? audioDevice, AudioOption? audioOpt,
            string outputPath,
            VideoEncoderOption encoderOpt, int videoQuality, int audioBitrateKbps,
            bool showCenterDot, bool showGrid5x5,
            int previewRotation, int previewVolume,
            int previewWidth, int previewHeight, int rtBufSizeMb)
        {
            double targetFps = videoOpt.MaxFps > 0 ? videoOpt.MaxFps : 30;
            string fpsStr = FormatFps(targetFps);
            int gopSize = Math.Max(1, (int)Math.Round(targetFps, MidpointRounding.AwayFromZero));

            string inputArgs = BuildDShowInputArgs(
                videoDevice, videoOpt, audioDevice, audioOpt,
                $"{rtBufSizeMb}M", useThreadQueue: true, overrideFramerate: fpsStr);

            string videoFilterArgs = $"-vf \"fps=fps={fpsStr}:round=near\"";
            string qualityArgs = encoderOpt.BuildQualityArgs(videoQuality);
            string audioEncodeArgs = audioDevice != null
                ? $"-af \"aresample=async=1:first_pts=0\" -c:a aac -b:a {audioBitrateKbps}k"
                : "";

            string muxerQueueArgs = "-thread_queue_size 1024";
            string selectFilter = audioDevice != null ? @"\'v:0,a:0\'" : @"\'v:0\'";
            string mapArgs = audioDevice != null ? "-map 0:v -map 0:a" : "-map 0:v";

            string teeOutput =
                $"\"[onfail=ignore:f=fifo:fifo_format=mpegts:select={selectFilter}:drop_pkts_on_overflow=0:attempt_recovery=1:recovery_wait_time=1]{outputPath} | " +
                $"[f=fifo:fifo_format=mpegts:select={selectFilter}:drop_pkts_on_overflow=1:attempt_recovery=1:recovery_wait_time=1]{_udpUrl}\"";

            string ffmpegArgs =
                $"-hide_banner {inputArgs} {videoFilterArgs} {qualityArgs} -c:v {encoderOpt.CodecName} -r {fpsStr} -g {gopSize} " +
                $"{audioEncodeArgs} {muxerQueueArgs} -flags +global_header -f tee {mapArgs} {teeOutput}";

            string ffplayArgs = BuildUdpPreviewArgs(
                showCenterDot, showGrid5x5, previewRotation, previewVolume,
                previewWidth, previewHeight);
            return (ffmpegArgs, ffplayArgs);
        }

        private string BuildUdpPreviewArgs(
            bool showCenterDot, bool showGrid5x5,
            int previewRotation, int previewVolume,
            int previewWidth, int previewHeight)
        {
            string sizeArgs = GetFfplaySizeArgs(previewRotation, previewWidth, previewHeight);
            string baseFfplayArgs =
                $"-hide_banner -fflags nobuffer -flags low_delay -probesize 32768 -analyzeduration 0 -sync ext -framedrop {sizeArgs} -volume {previewVolume} {_udpUrl}";
            return BuildFfplayArgs(baseFfplayArgs, showCenterDot, showGrid5x5, previewRotation);
        }

        private static string GetFfplaySizeArgs(int rotationDegrees, int width, int height)
        {
            bool isPortrait = rotationDegrees == 90 || rotationDegrees == 270;
            return isPortrait ? $"-x {height} -y {width}" : $"-x {width} -y {height}";
        }

        private string BuildSnapshotCommandArgs(
            DShowDevice videoDevice, VideoOption videoOpt,
            string pngPath, bool fromUdp)
        {
            if (fromUdp)
            {
                return $"-hide_banner -y -i {_udpUrl} -frames:v 1 \"{pngPath}\"";
            }

            string videoTarget = !string.IsNullOrEmpty(videoDevice.AlternativeName)
                ? videoDevice.AlternativeName
                : videoDevice.Name;
            return $"-hide_banner -y -f dshow {videoOpt.ToFfmpegInputArgs()} -i video=\"{videoTarget}\" -frames:v 1 \"{pngPath}\"";
        }

        private string BuildDShowInputArgs(
            DShowDevice videoDevice, VideoOption videoOpt,
            DShowDevice? audioDevice, AudioOption? audioOpt,
            string rtbufSize, bool useThreadQueue, string? overrideFramerate = null)
        {
            string videoTarget = !string.IsNullOrEmpty(videoDevice.AlternativeName)
                ? videoDevice.AlternativeName
                : videoDevice.Name;
            string videoArgs = videoOpt.ToFfmpegInputArgs();

            if (!string.IsNullOrEmpty(overrideFramerate))
            {
                videoArgs = System.Text.RegularExpressions.Regex.Replace(
                    videoArgs, @"-framerate\s+\S+", $"-framerate {overrideFramerate}");
            }

            if (audioDevice != null)
            {
                string audioTarget = !string.IsNullOrEmpty(audioDevice.AlternativeName)
                    ? audioDevice.AlternativeName
                    : audioDevice.Name;
                string audioOptArgs = audioOpt != null ? audioOpt.ToFfmpegInputArgs() + " " : "";
                return $"-f dshow {videoArgs} {audioOptArgs}-rtbufsize {rtbufSize} -i video=\"{videoTarget}\":audio=\"{audioTarget}\"";
            }

            return $"-f dshow {videoArgs} -rtbufsize {rtbufSize} -i video=\"{videoTarget}\"";
        }

        private static string BuildFfplayArgs(string baseArgs, bool showCenterDot, bool showGrid5x5, int rotationDegrees)
        {
            var filters = new List<string>();

            switch (rotationDegrees)
            {
                case 90:
                    filters.Add("transpose=1");
                    break;
                case 180:
                    filters.Add("hflip,vflip");
                    break;
                case 270:
                    filters.Add("transpose=2");
                    break;
            }

            if (showGrid5x5)
            {
                filters.Add("drawgrid=w=iw/6:h=ih/6:t=1:c=white@0.6");
            }

            if (showCenterDot)
            {
                // 真ん中十字の緑の罫線（横線・縦線：太さ2倍）
                filters.Add("drawbox=x=0:y=ih/2-1:w=iw:h=2:color=green:t=fill");
                filters.Add("drawbox=x=iw/2-1:y=0:w=2:h=ih:color=green:t=fill");

                // 真ん中に赤点（十字線より手前に描画：サイズ2倍 8x8）
                filters.Add("drawbox=x=iw/2-4:y=ih/2-4:w=8:h=8:color=red:t=fill");
            }

            if (filters.Count == 0)
            {
                return baseArgs;
            }

            string vfValue = string.Join(",", filters);
            return $"{baseArgs} -vf \"{vfValue}\"";
        }

        private static string FormatFps(double fps)
        {
            return fps.ToString("0.##", CultureInfo.InvariantCulture);
        }

        // =========================================================
        // プロセス実行・監視
        // =========================================================

        private Process CreateProcess(string fileName, string args, bool redirectStdout, bool redirectStdin)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = redirectStdout,
                RedirectStandardInput = redirectStdin,
                RedirectStandardError = true,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            };

            var p = new Process { StartInfo = psi };
            p.ErrorDataReceived += (s, e) =>
            {
                if (!string.IsNullOrWhiteSpace(e.Data))
                {
                    if (e.Data.Contains("Error", StringComparison.OrdinalIgnoreCase) ||
                        e.Data.Contains("Invalid", StringComparison.OrdinalIgnoreCase) ||
                        e.Data.Contains("Could not", StringComparison.OrdinalIgnoreCase) ||
                        e.Data.Contains("No such", StringComparison.OrdinalIgnoreCase) ||
                        e.Data.Contains("failed", StringComparison.OrdinalIgnoreCase))
                    {
                        Log($"[FFmpeg] {e.Data}");
                    }
                }
            };
            return p;
        }

        private async Task RunOneShotFfmpegAsync(string args, int timeoutSeconds = 10)
        {
            using var p = CreateProcess(_ffmpegPath, args, redirectStdout: false, redirectStdin: false);
            p.Start();
            p.BeginErrorReadLine();

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
            try
            {
                await p.WaitForExitAsync(cts.Token);
            }
            catch (OperationCanceledException)
            {
                Log($"警告: 静止画取得が {timeoutSeconds} 秒でタイムアウトしたためプロセスを終了します。");
                try
                {
                    if (!p.HasExited)
                    {
                        p.Kill(entireProcessTree: true);
                    }
                }
                catch { }
            }
        }

        private async Task MonitorProcessExitAsync(Process process)
        {
            try
            {
                await process.WaitForExitAsync();
                if (CurrentState == AppState.Previewing)
                {
                    await StopAllAsync();
                }
            }
            catch { }
        }

        public void Dispose()
        {
            _ = StopAllAsync();
        }

    }
}
