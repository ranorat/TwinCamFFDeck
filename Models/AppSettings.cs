using System;

namespace TwinCamFFDeck.Models
{
    public class AppSettings
    {
        public string FfmpegPath { get; set; } = "ffmpeg.exe";
        public string OutputDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);

        public string LastVideoDeviceAltName { get; set; } = string.Empty;
        public string LastVideoOptionDisplay { get; set; } = string.Empty;
        public string LastAudioDeviceAltName { get; set; } = string.Empty;
        public string LastAudioOptionDisplay { get; set; } = string.Empty;

        public bool ShowCenterDot { get; set; } = false;
        public bool ShowGrid5x5 { get; set; } = false;

        // 追加：エンコード設定
        public string VideoEncoderCodec { get; set; } = "h264_qsv";
        public int VideoQuality { get; set; } = 23;
        public int AudioBitrateKbps { get; set; } = 320;
        public int PreviewRotation { get; set; } = 0; // 0, 90, 180, 270
        public int PreviewVolume { get; set; } = 10; // ffplay -volume (0〜100)

        public int PreviewWidth { get; set; } = 768;
        public int PreviewHeight { get; set; } = 432;
        // MB単位（例: 500 -> "500M"）
        public int RtBufSizeMb { get; set; } = 512;

        // L映像: BasePort, L音声: BasePort+1, R映像: BasePort+2, R音声: BasePort+3
        public int UdpBasePort { get; set; } = 55001;

    }
}
