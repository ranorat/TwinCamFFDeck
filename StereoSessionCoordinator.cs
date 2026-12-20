using System;
using System.Threading.Tasks;
using TwinCamFFDeck.Models;
using TwinCamFFDeck.Services;

namespace TwinCamFFDeck.Services
{
    public sealed class StereoSessionCoordinator : IDisposable
    {
        public FfmpegProcessManager Left { get; }
        public FfmpegProcessManager Right { get; }

        public StereoSessionCoordinator(string ffmpegPath, string ffplayPath)
        {
            Left = new FfmpegProcessManager("L", 55001, ffmpegPath, ffplayPath);
            Right = new FfmpegProcessManager("R", 55003, ffmpegPath, ffplayPath);
        }

        public async Task StartPreviewAllAsync(
            StereoCommonSettings common,
            DShowDevice leftVideo, VideoOption leftVideoOpt, DShowDevice? leftAudio, AudioOption? leftAudioOpt,
            DShowDevice rightVideo, VideoOption rightVideoOpt, DShowDevice? rightAudio, AudioOption? rightAudioOpt,
            Action<string>? log = null)
        {
            ApplyCommon(common);

            GuardDuplicateAudio(leftAudio, ref rightAudio, ref rightAudioOpt, log);

            await Task.WhenAll(
                Left.StartPreviewAsync(leftVideo, leftVideoOpt, leftAudio, leftAudioOpt,
                    common.ShowCenterDot, common.ShowGrid5x5, common.PreviewRotation, common.PreviewVolume,
                    common.PreviewWidth, common.PreviewHeight, common.RtBufSizeMb),
                Right.StartPreviewAsync(rightVideo, rightVideoOpt, rightAudio, rightAudioOpt,
                    common.ShowCenterDot, common.ShowGrid5x5, common.PreviewRotation, common.PreviewVolume,
                    common.PreviewWidth, common.PreviewHeight, common.RtBufSizeMb)
            );

            await SnapPreviewWindowsAsync(
                common.PreviewRotation, log, common.PreviewWidth, common.PreviewHeight);
        }

        public async Task StartRecordingAllAsync(
            StereoCommonSettings common,
            DShowDevice leftVideo, VideoOption leftVideoOpt, DShowDevice? leftAudio, AudioOption? leftAudioOpt,
            DShowDevice rightVideo, VideoOption rightVideoOpt, DShowDevice? rightAudio, AudioOption? rightAudioOpt,
            Action<string>? log = null)
        {
            ApplyCommon(common);

            GuardDuplicateAudio(leftAudio, ref rightAudio, ref rightAudioOpt, log);

            await Left.StartRecordingAsync(leftVideo, leftVideoOpt, leftAudio, leftAudioOpt,
                common.ShowCenterDot, common.ShowGrid5x5,
                common.EncoderOption, common.VideoQuality, common.AudioBitrateKbps,
                common.PreviewRotation, common.PreviewVolume,
                common.PreviewWidth, common.PreviewHeight, common.RtBufSizeMb);

            await Task.Delay(300);

            await Right.StartRecordingAsync(rightVideo, rightVideoOpt, rightAudio, rightAudioOpt,
                common.ShowCenterDot, common.ShowGrid5x5,
                common.EncoderOption, common.VideoQuality, common.AudioBitrateKbps,
                common.PreviewRotation, common.PreviewVolume,
                common.PreviewWidth, common.PreviewHeight, common.RtBufSizeMb);

            await SnapPreviewWindowsAsync(
                common.PreviewRotation, log, common.PreviewWidth, common.PreviewHeight);
        }

        public Task StopAllAsync() => Task.WhenAll(Left.StopAllAsync(), Right.StopAllAsync());

        public void ReopenUdpPreviewAll(StereoCommonSettings common, Action<string>? log = null)
        {
            ApplyCommon(common);
            Left.LaunchUdpPreviewOnly(common.ShowCenterDot, common.ShowGrid5x5,
                common.PreviewRotation, common.PreviewVolume,
                common.PreviewWidth, common.PreviewHeight);
            Right.LaunchUdpPreviewOnly(common.ShowCenterDot, common.ShowGrid5x5,
                common.PreviewRotation, common.PreviewVolume,
                common.PreviewWidth, common.PreviewHeight);

            _ = SnapPreviewWindowsAsync(
                    common.PreviewRotation, log, common.PreviewWidth, common.PreviewHeight);
        }

        private static (int Width, int Height) GetPreviewWindowSize(
            int rotationDegrees, int previewWidth, int previewHeight)
        {
            bool isPortrait = rotationDegrees == 90 || rotationDegrees == 270;
            return isPortrait ? (previewHeight, previewWidth) : (previewWidth, previewHeight);
        }

        public Task SnapPreviewWindowsAsync(
            int rotationDegrees,
            Action<string>? log = null,
            int previewWidth = 768,
            int previewHeight = 432)
        {
            var (w, h) = GetPreviewWindowSize(rotationDegrees, previewWidth, previewHeight);
            return PreviewWindowSnapper.SnapSideBySideAsync(
                Left.PreviewProcess, Right.PreviewProcess, w, h, log: log);
        }

        public Task CaptureSnapshotAllAsync(
            StereoCommonSettings common,
            DShowDevice leftVideo, VideoOption leftVideoOpt, DShowDevice? leftAudio, AudioOption? leftAudioOpt,
            DShowDevice rightVideo, VideoOption rightVideoOpt, DShowDevice? rightAudio, AudioOption? rightAudioOpt)
        {
            ApplyCommon(common);
            return Task.WhenAll(
                Left.CaptureSnapshotAsync(leftVideo, leftVideoOpt, leftAudio, leftAudioOpt,
                    common.ShowCenterDot, common.ShowGrid5x5, common.PreviewRotation, common.PreviewVolume,
                    common.PreviewWidth, common.PreviewHeight, common.RtBufSizeMb),
                Right.CaptureSnapshotAsync(rightVideo, rightVideoOpt, rightAudio, rightAudioOpt,
                    common.ShowCenterDot, common.ShowGrid5x5, common.PreviewRotation, common.PreviewVolume,
                    common.PreviewWidth, common.PreviewHeight, common.RtBufSizeMb)
            );
        }

        private void ApplyCommon(StereoCommonSettings common)
        {
            Left.OutputDirectory = common.OutputDirectory;
            Right.OutputDirectory = common.OutputDirectory;

            int basePort = common.UdpBasePort;
            Left.SetUdpPort(basePort);
            Right.SetUdpPort(basePort + 2);
        }

        public void Dispose()
        {
            Left.Dispose();
            Right.Dispose();
        }

        private static void GuardDuplicateAudio(
            DShowDevice? leftAudio,
            ref DShowDevice? rightAudio,
            ref AudioOption? rightAudioOpt,
            Action<string>? log)
        {
            if (leftAudio != null && rightAudio != null &&
                DevicePairingHelper.AreSameDevice(leftAudio, rightAudio))
            {
                log?.Invoke("警告: 左右で同一の音声デバイスが指定されたため、右側の音声を無効化します。");
                rightAudio = null;
                rightAudioOpt = null;
            }
        }
    }
}
