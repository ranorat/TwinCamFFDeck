using System;
using System.Collections.Generic;

namespace TwinCamFFDeck.Models
{
    public enum DeviceType
    {
        Video,
        Audio
    }

    /// <summary>
    /// DirectShowデバイス情報
    /// </summary>
    public class DShowDevice
    {
        public int LogicalIndex { get; set; } // 1始まりの論理番号
        public string Name { get; set; } = string.Empty;
        public string AlternativeName { get; set; } = string.Empty;
        public DeviceType Type { get; set; }
        public int DuplicateIndex { get; set; }

        // プルダウン表示用（例: "[1] I-O DATA GV-HUVC 4K..." / 同名複数時は "[2] USB Camera (#2)"）
        public string DisplayName
        {
            get
            {
                if (string.IsNullOrEmpty(AlternativeName))
                    return Name; // 「（音声なし）」用

                string dupSuffix = DuplicateIndex > 0 ? $" (#{DuplicateIndex})" : "";
                return $"[{LogicalIndex}] {Name}{dupSuffix}";
            }
        }

        public override string ToString() => DisplayName;
    }


    /// <summary>
    /// 映像デバイスの仕様オプション
    /// </summary>
    public class VideoOption
    {
        public string FormatType { get; set; } = string.Empty; // "pixel_format" または "vcodec"
        public string FormatName { get; set; } = string.Empty; // "yuv420p", "mjpeg", "nv12" など
        public int Width { get; set; }
        public int Height { get; set; }
        public double MinFps { get; set; }
        public double MaxFps { get; set; }

        public string Resolution => $"{Width}x{Height}";

        // プルダウン表示用（例: "yuv420p | 3840x2160 | 30fps"）
        public string DisplayName => $"{FormatName} | {Width}x{Height} | {MaxFps:0.##}fps";

        // FFmpegの入力オプション生成用（mjpeg等のコーデック指定か、rawピクセルフォーマット指定か）
        public string ToFfmpegInputArgs()
        {
            string formatArg = FormatType == "vcodec"
                ? $"-vcodec {FormatName}"
                : $"-pixel_format {FormatName}";

            return $"{formatArg} -video_size {Width}x{Height} -framerate {MaxFps:0.##}";
        }

        public override string ToString() => DisplayName;
    }

    /// <summary>
    /// 音声デバイスの仕様オプション
    /// </summary>
    public class AudioOption
    {
        public int Channels { get; set; }
        public int SampleRate { get; set; }
        public int BitsPerSample { get; set; }

        // プルダウン表示用（例: "2ch | 48000Hz | 16bit"）
        public string DisplayName => $"{Channels}ch | {SampleRate}Hz | {BitsPerSample}bit";

        // FFmpegの入力オプション生成用
        public string ToFfmpegInputArgs()
        {
            return $"-channels {Channels} -sample_rate {SampleRate} -sample_size {BitsPerSample}";
        }

        public override string ToString() => DisplayName;
    }
}
