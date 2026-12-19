namespace TwinCamFFDeck.Models
{
    public enum VideoEncoderKind
    {
        Qsv,
        Nvenc,
        Amf,
        X264
    }

    public class VideoEncoderOption
    {
        public VideoEncoderKind Kind { get; set; }
        public string CodecName { get; set; } = string.Empty;   // h264_qsv, h264_nvenc, h264_amf, libx264
        public string DisplayName { get; set; } = string.Empty; // プルダウン表示名

        public string BuildQualityArgs(int quality)
        {
            return Kind switch
            {
                VideoEncoderKind.Qsv => $"-global_quality {quality}",
                VideoEncoderKind.Nvenc => $"-b:v 0 -cq {quality}",
                VideoEncoderKind.Amf => $"-rc cqp -qp_i {quality} -qp_p {quality}",
                VideoEncoderKind.X264 => $"-crf {quality}",
                _ => $"-global_quality {quality}"
            };
        }

        public override string ToString() => DisplayName;
    }
}
