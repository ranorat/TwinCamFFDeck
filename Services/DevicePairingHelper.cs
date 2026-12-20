using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TwinCamFFDeck.Models;

namespace TwinCamFFDeck.Services
{
    public static class DevicePairingHelper
    {
        private static readonly Regex LeadingIndexRegex = new(@"^\s*\[(?<idx>\d+)\]", RegexOptions.Compiled);
        private static readonly Regex TrailingHashIndexRegex = new(@"\(#(?<idx>\d+)\)\s*$", RegexOptions.Compiled);

        public static string GetDeviceKey(DShowDevice device)
        {
            if (!string.IsNullOrWhiteSpace(device.AlternativeName))
                return device.AlternativeName.Trim().ToLowerInvariant();
            return device.Name.Trim().ToLowerInvariant();
        }

        public static int? ExtractLogicalIndex(DShowDevice device)
        {
            foreach (var candidate in new[] { device.DisplayName, device.Name })
            {
                if (string.IsNullOrWhiteSpace(candidate)) continue;
                var m = LeadingIndexRegex.Match(candidate);
                if (m.Success && int.TryParse(m.Groups["idx"].Value, out int idx))
                    return idx;
            }

            var t = TrailingHashIndexRegex.Match(device.Name ?? string.Empty);
            if (t.Success && int.TryParse(t.Groups["idx"].Value, out int hashIdx))
                return hashIdx;

            return null;
        }

        public static string NormalizeBaseName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return string.Empty;
            string s = name.ToLowerInvariant();
            s = Regex.Replace(s, @"^\s*\[\d+\]\s*", "");
            s = Regex.Replace(s, @"\s*\(#\d+\)\s*$", "");
            s = Regex.Replace(s, @"\b\d+\s*-\s*", "");
            s = s.Replace("マイク", "").Replace("microphone", "");
            s = Regex.Replace(s, @"[^a-z0-9]+", " ").Trim();
            return s;
        }

        public static string NormalizeUsbInstanceKey(string? devicePath)
        {
            if (string.IsNullOrWhiteSpace(devicePath)) return string.Empty;
            string s = devicePath.ToLowerInvariant();
            s = Regex.Replace(s, @"&?mi_\d+", "");
            s = Regex.Replace(s, @"#\{[0-9a-f\-]+\}.*$", "");
            return s.Trim();
        }

        public static (DShowDevice? LeftAudio, DShowDevice? RightAudio) PairStereoAudio(
            DShowDevice leftVideo,
            DShowDevice rightVideo,
            IReadOnlyList<DShowDevice> audioDevices)
        {
            var used = new HashSet<string>(StringComparer.Ordinal);

            DShowDevice? leftAudio = FindBestAudioForVideo(leftVideo, audioDevices, used);
            if (leftAudio != null)
                used.Add(GetDeviceKey(leftAudio));

            DShowDevice? rightAudio = FindBestAudioForVideo(rightVideo, audioDevices, used);
            if (rightAudio != null)
                used.Add(GetDeviceKey(rightAudio));

            return (leftAudio, rightAudio);
        }

        public static DShowDevice? FindBestAudioForVideo(
            DShowDevice videoDevice,
            IReadOnlyList<DShowDevice> audioDevices,
            ISet<string> excludedKeys)
        {
            if (audioDevices.Count == 0) return null;

            // 1. USBインスタンス一致（mi_xx 除去後）
            string videoUsb = NormalizeUsbInstanceKey(videoDevice.AlternativeName);
            if (!string.IsNullOrEmpty(videoUsb))
            {
                var usbMatch = audioDevices.FirstOrDefault(a =>
                    !excludedKeys.Contains(GetDeviceKey(a)) &&
                    NormalizeUsbInstanceKey(a.AlternativeName) == videoUsb);
                if (usbMatch != null) return usbMatch;
            }

            // 2. 論理番号 [1] / [2] 一致
            int? videoIdx = ExtractLogicalIndex(videoDevice);
            if (videoIdx.HasValue)
            {
                var idxMatch = audioDevices.FirstOrDefault(a =>
                    !excludedKeys.Contains(GetDeviceKey(a)) &&
                    ExtractLogicalIndex(a) == videoIdx.Value);
                if (idxMatch != null) return idxMatch;
            }

            // 3. 同一ベース名グループ内の相対順一致（例: Logi C270 HD WebCam の2番目同士）
            string videoBase = NormalizeBaseName(videoDevice.Name);
            if (!string.IsNullOrEmpty(videoBase))
            {
                var sameBaseAudio = audioDevices
                    .Where(a => NormalizeBaseName(a.Name) == videoBase)
                    .ToList();

                if (sameBaseAudio.Count > 0 && videoIdx.HasValue)
                {
                    int zeroBased = Math.Clamp(videoIdx.Value - 1, 0, sameBaseAudio.Count - 1);
                    var candidate = sameBaseAudio[zeroBased];
                    if (!excludedKeys.Contains(GetDeviceKey(candidate)))
                        return candidate;
                }
            }

            // 4. 未使用の音声デバイスからフォールバック
            return audioDevices.FirstOrDefault(a => !excludedKeys.Contains(GetDeviceKey(a)));
        }

        public static bool AreSameDevice(DShowDevice? a, DShowDevice? b)
        {
            if (a == null || b == null) return false;
            return string.Equals(GetDeviceKey(a), GetDeviceKey(b), StringComparison.Ordinal);
        }
    }
}