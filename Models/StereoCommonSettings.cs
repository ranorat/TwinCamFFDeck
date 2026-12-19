namespace TwinCamFFDeck.Models
{
    public sealed record StereoCommonSettings(
        string FfmpegPath,
        string FfplayPath,
        string OutputDirectory,
        VideoEncoderOption EncoderOption,
        int VideoQuality,
        int AudioBitrateKbps,
        bool ShowCenterDot,
        bool ShowGrid5x5,
        int PreviewRotation,
        int PreviewVolume,
        int PreviewWidth = 768,
        int PreviewHeight = 432,
        int RtBufSizeMb = 512,
        int UdpBasePort = 55001
    );
}