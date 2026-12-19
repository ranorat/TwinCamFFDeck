using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using TwinCamFFDeck.Models;

namespace TwinCamFFDeck.Services
{
    public class UsbDeviceMatcherService
    {
        // Windowsのデバイスプロパティキー: 親デバイスのインスタンスID
        private const string DEVPKEY_Device_Parent = "{4340A6C5-93FA-4706-972C-7B648008A5A7} 8";

        /// <summary>
        /// 選択された映像デバイスに紐づく音声デバイスを自動検索する
        /// </summary>
        public DShowDevice? FindMatchingAudioDevice(DShowDevice selectedVideo, IEnumerable<DShowDevice> audioDevices)
        {
            var audioList = audioDevices.ToList();
            if (!audioList.Any()) return null;

            // 1. WMIで親USBデバイスIDを照合
            string? videoParentId = GetParentDeviceIdFromVideoAltName(selectedVideo.AlternativeName);
            if (!string.IsNullOrEmpty(videoParentId))
            {
                var matchingAudioNames = GetAudioDeviceNamesByParentId(videoParentId);
                foreach (var audio in audioList)
                {
                    if (matchingAudioNames.Any(wmiName =>
                        audio.Name.Contains(wmiName, StringComparison.OrdinalIgnoreCase) ||
                        wmiName.Contains(audio.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        return audio;
                    }
                }
            }

            // 2. フォールバック：デバイス名のベース部分（", Video..." より前）で照合
            // 例: "I-O DATA GV-HUVC 4K, Video Capture USB" -> "I-O DATA GV-HUVC 4K"
            string baseVideoName = selectedVideo.Name.Split(',')[0].Trim();
            return audioList.FirstOrDefault(a =>
                a.Name.Contains(baseVideoName, StringComparison.OrdinalIgnoreCase));
        }


        /// <summary>
        /// VideoのAlternativeNameからPnPデバイスIDを取り出し、親デバイスIDをWMIで引く
        /// </summary>
        private string? GetParentDeviceIdFromVideoAltName(string altName)
        {
            // 例: @device_pnp_\\?\usb#vid_2b89&pid_1234&mi_00#6&abcdef&0&0000#{65e8773d-...}
            // から "USB\VID_2B89&PID_1234&MI_00\6&ABCDEF&0&0000" を抽出
            var match = Regex.Match(altName, @"\\\\\?\\([^#]+#[^#]+#[^#]+)#", RegexOptions.IgnoreCase);
            if (!match.Success) return null;

            string pnpDeviceId = match.Groups[1].Value.Replace('#', '\\');
            return QueryParentId(pnpDeviceId);
        }

        /// <summary>
        /// 指定した親デバイスID配下にあるオーディオエンドポイント/デバイスの名前一覧を取得
        /// </summary>
        private List<string> GetAudioDeviceNamesByParentId(string targetParentId)
        {
            var matchedNames = new List<string>();

            try
            {
                // AUDIOENDPOINT または MEDIA クラスのPnPデバイスを検索
                using var searcher = new ManagementObjectSearcher(
                    "SELECT DeviceID, Name, PNPClass FROM Win32_PnPEntity WHERE PNPClass = 'AudioEndpoint' OR PNPClass = 'MEDIA'");

                foreach (ManagementObject device in searcher.Get())
                {
                    string? deviceId = device["DeviceID"]?.ToString();
                    string? name = device["Name"]?.ToString();

                    if (string.IsNullOrEmpty(deviceId) || string.IsNullOrEmpty(name))
                        continue;

                    // 直接の親が一致するか（MEDIAクラスの場合）
                    string? parentId = QueryParentId(deviceId);
                    if (string.Equals(parentId, targetParentId, StringComparison.OrdinalIgnoreCase))
                    {
                        matchedNames.Add(name);
                        continue;
                    }

                    // AudioEndpointの場合は「親がUSBオーディオインターフェース」で「祖父母がUSB複合デバイス」になるため1階層上も辿る
                    if (!string.IsNullOrEmpty(parentId))
                    {
                        string? grandParentId = QueryParentId(parentId);
                        if (string.Equals(grandParentId, targetParentId, StringComparison.OrdinalIgnoreCase))
                        {
                            matchedNames.Add(name);
                        }
                    }
                }
            }
            catch
            {
                // WMIアクセスエラー時は空リストを返しフォールバックへ委ねる
            }

            return matchedNames;
        }

        /// <summary>
        /// WMIの GetDeviceProperties メソッドを使って DEVPKEY_Device_Parent を取得する
        /// </summary>
        private string? QueryParentId(string pnpDeviceId)
        {
            try
            {
                string escapedId = pnpDeviceId.Replace("\\", "\\\\");
                using var device = new ManagementObject($"Win32_PnPEntity.DeviceID='{escapedId}'");

                var inParams = device.GetMethodParameters("GetDeviceProperties");
                inParams["devicePropertyKeys"] = new string[] { DEVPKEY_Device_Parent };

                var outParams = device.InvokeMethod("GetDeviceProperties", inParams, null);
                if (outParams?["deviceProperties"] is ManagementBaseObject[] props && props.Length > 0)
                {
                    return props[0]["Data"]?.ToString();
                }
            }
            catch
            {
                // 取得できないデバイスの場合はnull
            }

            return null;
        }
    }
}
