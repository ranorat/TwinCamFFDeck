using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using TwinCamFFDeck.Models;

namespace TwinCamFFDeck.Services
{
    public class DShowDeviceService
    {
        private readonly string _ffmpegPath;

        public DShowDeviceService(string ffmpegPath = "ffmpeg.exe")
        {
            _ffmpegPath = ffmpegPath;
        }

        /// <summary>
        /// FFmpegを実行して標準エラー出力を取得する共通メソッド
        /// </summary>
        private async Task<string> RunFfmpegCommandAsync(string arguments)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = _ffmpegPath,
                Arguments = arguments,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var process = new Process { StartInfo = startInfo };
            var outputBuilder = new StringBuilder();

            process.ErrorDataReceived += (sender, e) =>
            {
                if (e.Data != null)
                {
                    outputBuilder.AppendLine(e.Data);
                }
            };

            process.Start();
            process.BeginErrorReadLine();
            await process.WaitForExitAsync();

            return outputBuilder.ToString();
        }

        /// <summary>
        /// ① 映像・音声デバイスの一覧を取得
        /// </summary>
        /// <summary>
        /// ① 映像・音声デバイスの一覧を取得（新旧両方のFFmpeg出力形式に対応）
        /// </summary>
        public async Task<(List<DShowDevice> VideoDevices, List<DShowDevice> AudioDevices)> GetDevicesAsync()
        {
            string output = await RunFfmpegCommandAsync("-hide_banner -list_devices true -f dshow -i dummy");

            var videoDevices = new List<DShowDevice>();
            var audioDevices = new List<DShowDevice>();

            // パターン1（旧形式）: "デバイス名" (video) または (audio)
            var oldFormatRegex = new Regex(@"""([^""]+)""\s+\((video|audio)\)", RegexOptions.Compiled);
            // パターン2（新形式）: セクション見出しの後に "デバイス名" のみ出力される行
            var newFormatDeviceRegex = new Regex(@"\[dshow\s+@\s+[^\]]+\]\s+""([^""]+)""\s*$", RegexOptions.Compiled);
            // Alternative name行
            var altNameRegex = new Regex(@"Alternative name\s+""([^""]+)""", RegexOptions.Compiled);

            DeviceType? currentSectionType = null;
            DShowDevice? currentDevice = null;

            foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                // 新形式のセクション見出し判定
                if (line.Contains("DirectShow video devices", StringComparison.OrdinalIgnoreCase))
                {
                    currentSectionType = DeviceType.Video;
                    continue;
                }
                if (line.Contains("DirectShow audio devices", StringComparison.OrdinalIgnoreCase))
                {
                    currentSectionType = DeviceType.Audio;
                    continue;
                }

                // Alternative name の抽出
                var altMatch = altNameRegex.Match(line);
                if (altMatch.Success && currentDevice != null)
                {
                    currentDevice.AlternativeName = altMatch.Groups[1].Value;
                    currentDevice = null;
                    continue;
                }

                // 旧形式のデバイス行チェック
                var oldMatch = oldFormatRegex.Match(line);
                if (oldMatch.Success)
                {
                    string name = oldMatch.Groups[1].Value;
                    string typeStr = oldMatch.Groups[2].Value;
                    if (typeStr == "none") continue;

                    currentDevice = new DShowDevice
                    {
                        Name = name,
                        Type = typeStr == "video" ? DeviceType.Video : DeviceType.Audio
                    };

                    if (currentDevice.Type == DeviceType.Video)
                        videoDevices.Add(currentDevice);
                    else
                        audioDevices.Add(currentDevice);

                    continue;
                }

                // 新形式のデバイス行チェック
                if (currentSectionType.HasValue)
                {
                    var newMatch = newFormatDeviceRegex.Match(line);
                    if (newMatch.Success)
                    {
                        string name = newMatch.Groups[1].Value;
                        currentDevice = new DShowDevice
                        {
                            Name = name,
                            Type = currentSectionType.Value
                        };

                        if (currentDevice.Type == DeviceType.Video)
                            videoDevices.Add(currentDevice);
                        else
                            audioDevices.Add(currentDevice);
                    }
                }
            }

            AssignDuplicateIndices(videoDevices);
            AssignDuplicateIndices(audioDevices);

            return (videoDevices, audioDevices);
        }

        private void AssignDuplicateIndices(List<DShowDevice> devices)
        {
            // すべてのデバイスに 1 から始まる論理番号を付与
            for (int i = 0; i < devices.Count; i++)
            {
                devices[i].LogicalIndex = i + 1;
            }

            // 同名デバイスが複数ある場合は #1, #2 の枝番も付与
            var groups = devices.GroupBy(d => d.Name).Where(g => g.Count() > 1);
            foreach (var group in groups)
            {
                int index = 1;
                foreach (var device in group)
                {
                    device.DuplicateIndex = index++;
                }
            }
        }


        /// <summary>
        /// ③-1 映像デバイスの仕様一覧を取得
        /// </summary>
        public async Task<List<VideoOption>> GetVideoOptionsAsync(DShowDevice videoDevice)
        {
            // AlternativeNameがあればそちらを優先使用（同名デバイス対策）
            string target = !string.IsNullOrEmpty(videoDevice.AlternativeName)
                ? videoDevice.AlternativeName
                : videoDevice.Name;

            string output = await RunFfmpegCommandAsync($"-hide_banner -list_options true -f dshow -i video=\"{target}\"");

            var options = new List<VideoOption>();

            // 例: pixel_format=yuv420p  min s=3840x2160 fps=5 max s=3840x2160 fps=30
            var regex = new Regex(
                @"(pixel_format|vcodec)=([^\s]+)\s+min s=(\d+)x(\d+)\s+fps=([\d\.]+)\s+max s=(\d+)x(\d+)\s+fps=([\d\.]+)",
                RegexOptions.Compiled);

            foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var match = regex.Match(line);
                if (match.Success)
                {
                    var opt = new VideoOption
                    {
                        FormatType = match.Groups[1].Value,
                        FormatName = match.Groups[2].Value,
                        Width = int.Parse(match.Groups[6].Value),      // max側の解像度を採用
                        Height = int.Parse(match.Groups[7].Value),
                        MinFps = double.Parse(match.Groups[5].Value),
                        MaxFps = double.Parse(match.Groups[8].Value)
                    };

                    // 完全重複の除外（DirectShowは同じ仕様を2行出力することがあるため）
                    if (!options.Any(o => o.DisplayName == opt.DisplayName))
                    {
                        options.Add(opt);
                    }
                }
            }

            // 解像度が高い順 → FPSが高い順に並び替え
            return options
                .OrderByDescending(o => o.Width * o.Height)
                .ThenByDescending(o => o.MaxFps)
                .ThenBy(o => o.FormatName)
                .ToList();
        }

        /// <summary>
        /// ③-2 音声デバイスの仕様一覧を取得（出力表記の揺れ＆未返却デバイスへのフォールバック対応）
        /// </summary>
        public async Task<List<AudioOption>> GetAudioOptionsAsync(DShowDevice audioDevice)
        {
            string target = !string.IsNullOrEmpty(audioDevice.AlternativeName)
                ? audioDevice.AlternativeName
                : audioDevice.Name;

            string output = await RunFfmpegCommandAsync($"-hide_banner -list_options true -f dshow -i audio=\"{target}\"");

            var options = new List<AudioOption>();

            // 行単位で ch, bits, rate を個別に抽出（カンマ区切りやスペース揺れに対応）
            var chRegex = new Regex(@"(?:max\s+)?ch(?:annels)?\s*=\s*(\d+)", RegexOptions.Compiled);
            var bitsRegex = new Regex(@"bits\s*=\s*(\d+)", RegexOptions.Compiled);
            var rateRegex = new Regex(@"(?:sample_)?rate\s*=\s*(\d+)", RegexOptions.Compiled);

            foreach (var line in output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                // max側がある場合は後半（max以降）を優先して対象にする
                string targetPart = line.Contains("max ")
                    ? line.Substring(line.IndexOf("max ", StringComparison.Ordinal))
                    : line;

                var chMatch = chRegex.Match(targetPart);
                var bitsMatch = bitsRegex.Match(targetPart);
                var rateMatch = rateRegex.Match(targetPart);

                if (chMatch.Success && rateMatch.Success)
                {
                    var opt = new AudioOption
                    {
                        Channels = int.Parse(chMatch.Groups[1].Value),
                        BitsPerSample = bitsMatch.Success ? int.Parse(bitsMatch.Groups[1].Value) : 16,
                        SampleRate = int.Parse(rateMatch.Groups[1].Value)
                    };

                    if (!options.Any(o => o.DisplayName == opt.DisplayName))
                    {
                        options.Add(opt);
                    }
                }
            }

            // ドライバが仕様を返さなかった場合のフォールバック（標準プリセットを提供）
            if (!options.Any())
            {
                options.Add(new AudioOption { Channels = 2, SampleRate = 48000, BitsPerSample = 16 });
                options.Add(new AudioOption { Channels = 2, SampleRate = 44100, BitsPerSample = 16 });
                options.Add(new AudioOption { Channels = 1, SampleRate = 48000, BitsPerSample = 16 });
            }

            // 48000Hz -> 44100Hz を優先して先頭に並べ、その他は周波数順・2ch優先
            return options
                .OrderByDescending(o => o.SampleRate == 48000)
                .ThenByDescending(o => o.SampleRate == 44100)
                .ThenByDescending(o => o.SampleRate)
                .ThenByDescending(o => o.Channels)
                .ToList();
        }


    }
}
