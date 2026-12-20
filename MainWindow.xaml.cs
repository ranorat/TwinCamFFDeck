using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TwinCamFFDeck.Models;
using TwinCamFFDeck.Services;
using Microsoft.Win32;
using System.Windows.Threading;

namespace TwinCamFFDeck
{
    public partial class MainWindow : Window
    {
        private readonly SettingsService _settingsService = new();
        private readonly UsbDeviceMatcherService _usbMatcher = new();

        private AppSettings _currentSettings = new();
        private DShowDeviceService _deviceService = null!;
        private StereoSessionCoordinator? _coordinator;
        private List<DShowDevice> _videoDevices = new();
        private List<DShowDevice> _audioDevices = new();
        private bool _isInitializing = false;
        private bool _isSyncingSelection = false;

private bool IsCenterDotChecked => ChkCenterDot.IsChecked == true;
private bool IsGrid5x5Checked => ChkGrid5x5.IsChecked == true;

private EncoderDetectorService _encoderDetector = null!;
private List<VideoEncoderOption> _availableEncoders = new();

private int SelectedPreviewRotation =>
    CmbPreviewRotation.SelectedValue is string s && int.TryParse(s, out int deg) ? deg : 0;

private DispatcherTimer? _recordingTimer;
private DateTime _recordingStartTime;

        public MainWindow()
        {
            InitializeComponent();
            Title = AppInfo.TitleWithVersion;
            Loaded += MainWindow_Loaded;
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            string settingsPath = Path.Combine(AppContext.BaseDirectory, "settings.json");
            bool isFirstRunWithoutSettings = !File.Exists(settingsPath);

            _currentSettings = _settingsService.Load();
            ApplySettingsToUi(_currentSettings);

            if (!EnsureFfmpegAvailable(showDialogIfMissing: isFirstRunWithoutSettings))
            {
                // まだ ffmpeg.exe が未設定でもアプリ自体は落とさず待機状態にする
                TxtStatus.Text = "ffmpeg未設定";
                return;
            }

            // ffmpeg.exe があるときだけサービス初期化・エンコーダ検出・デバイス一覧取得へ進む
            InitializeServices();
            await LoadEncodersAsync();
            await LoadDevicesAsync(restorePreviousSelection: true);
        }

        /// <summary>
        /// 設定画面のパスをもとにサービスを再初期化
        /// </summary>
        private void InitializeServices()
        {
            DetachCoordinatorEvents();
            _coordinator?.Dispose();
            _coordinator = null;

            string ffmpegPath = TxtFfmpegPath.Text.Trim();
            if (string.IsNullOrEmpty(ffmpegPath)) ffmpegPath = "ffmpeg.exe";

            // ffmpeg.exe と同じフォルダに ffplay.exe があればそちらを使う
            string ffplayPath = "ffplay.exe";
            string? dir = Path.GetDirectoryName(ffmpegPath);
            if (!string.IsNullOrEmpty(dir))
            {
                string candidate = Path.Combine(dir, "ffplay.exe");
                if (File.Exists(candidate)) ffplayPath = candidate;
            }

            _deviceService = new DShowDeviceService(ffmpegPath);
            _coordinator = new StereoSessionCoordinator(ffmpegPath, ffplayPath);
            ApplyOutputDirectoryToCoordinator(TxtOutputDir.Text.Trim());

            _coordinator.Left.StateChanged += OnStereoStateChanged;
            _coordinator.Right.StateChanged += OnStereoStateChanged;
            _coordinator.Left.LogReceived += OnLeftLogReceived;
            _coordinator.Right.LogReceived += OnRightLogReceived;

            _encoderDetector = new EncoderDetectorService(ffmpegPath);
        }

        private void DetachCoordinatorEvents()
        {
            if (_coordinator == null) return;

            _coordinator.Left.StateChanged -= OnStereoStateChanged;
            _coordinator.Right.StateChanged -= OnStereoStateChanged;
            _coordinator.Left.LogReceived -= OnLeftLogReceived;
            _coordinator.Right.LogReceived -= OnRightLogReceived;
        }

        private void ApplyOutputDirectoryToCoordinator(string outputDir)
        {
            if (_coordinator == null || string.IsNullOrWhiteSpace(outputDir)) return;
            _coordinator.Left.OutputDirectory = outputDir;
            _coordinator.Right.OutputDirectory = outputDir;
        }

private StereoCommonSettings BuildCommonSettings(
            VideoEncoderOption? encoderOpt, int quality, int audioBitrate, int previewVolume)
        {
            string ffmpegPath = TxtFfmpegPath.Text.Trim();
            if (string.IsNullOrEmpty(ffmpegPath)) ffmpegPath = "ffmpeg.exe";

            string ffplayPath = "ffplay.exe";
            string? dir = Path.GetDirectoryName(ffmpegPath);
            if (!string.IsNullOrEmpty(dir))
            {
                string candidate = Path.Combine(dir, "ffplay.exe");
                if (File.Exists(candidate)) ffplayPath = candidate;
            }

            string outputDir = TxtOutputDir.Text.Trim();
            if (string.IsNullOrEmpty(outputDir))
            {
                outputDir = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            }

            var fallbackEncoder = encoderOpt
                ?? (_availableEncoders.FirstOrDefault()
                    ?? new VideoEncoderOption { CodecName = "libx264", DisplayName = "x264 (CPU)" });

            return new StereoCommonSettings(
                ffmpegPath,
                ffplayPath,
                outputDir,
                fallbackEncoder,
                quality,
                audioBitrate,
                IsCenterDotChecked,
                IsGrid5x5Checked,
                SelectedPreviewRotation,
                previewVolume,
                _currentSettings.PreviewWidth,
                _currentSettings.PreviewHeight,
                _currentSettings.RtBufSizeMb,
                _currentSettings.UdpBasePort
            );
        }

        private void ApplySettingsToUi(AppSettings settings)
        {
            TxtFfmpegPath.Text = settings.FfmpegPath;
            TxtOutputDir.Text = settings.OutputDirectory;
            ChkCenterDot.IsChecked = settings.ShowCenterDot;
            ChkGrid5x5.IsChecked = settings.ShowGrid5x5;
            TxtVideoQuality.Text = settings.VideoQuality.ToString();
            TxtAudioBitrate.Text = settings.AudioBitrateKbps.ToString();
            CmbPreviewRotation.SelectedValue = settings.PreviewRotation.ToString();
            TxtPreviewVolume.Text = settings.PreviewVolume.ToString();
        }

        private bool EnsureFfmpegAvailable(bool showDialogIfMissing)
        {
            string path = TxtFfmpegPath.Text.Trim();

            // パスが空なら、exeと同じフォルダにある ffmpeg.exe を探してみる
            if (string.IsNullOrEmpty(path))
            {
                string exeDirFfmpeg = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
                if (File.Exists(exeDirFfmpeg))
                {
                    TxtFfmpegPath.Text = exeDirFfmpeg;
                    path = exeDirFfmpeg;
                }
            }

            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                return true;
            }

            AppendLog("ffmpeg.exe が見つかりません。「参照...」から ffmpeg.exe を指定してください。");

            if (showDialogIfMissing)
            {
                var result = MessageBox.Show(
                    "settings.json が見つからないか、ffmpeg.exe のパスが未設定です。\n今すぐ ffmpeg.exe を選択しますか？",
                    "ffmpeg.exe の指定",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);

                if (result == MessageBoxResult.Yes)
                {
                    BtnBrowseFfmpeg_Click(this, new RoutedEventArgs());
                    return !string.IsNullOrEmpty(TxtFfmpegPath.Text) && File.Exists(TxtFfmpegPath.Text);
                }
            }

            return false;
        }

        private void OnLeftLogReceived(string message) => AppendLogTo(TxtLogLeft, message);

        private void OnRightLogReceived(string message) => AppendLogTo(TxtLogRight, message);

        private void AppendLog(string message) => AppendLogTo(TxtLogLeft, message);

        private void AppendLogTo(TextBox targetBox, string message)
        {
            Dispatcher.Invoke(() =>
            {
                targetBox.AppendText(message + Environment.NewLine);
                targetBox.ScrollToEnd();
            });
        }

        private void OnStereoStateChanged(AppState _)
        {
            Dispatcher.Invoke(() =>
            {
                var leftState = _coordinator?.Left.CurrentState ?? AppState.Idle;
                var rightState = _coordinator?.Right.CurrentState ?? AppState.Idle;

                AppState combined =
                    (leftState == AppState.Recording || rightState == AppState.Recording) ? AppState.Recording :
                    (leftState == AppState.Previewing || rightState == AppState.Previewing) ? AppState.Previewing :
                    AppState.Idle;

                switch (combined)
                {
                    case AppState.Idle:
                        StopRecordingTimer();
                        TxtStatus.Text = "停止中";
                        TxtStatus.Foreground = Brushes.Gray;
                        BtnPreview.IsEnabled = true;
                        BtnRecord.IsEnabled = true;
                        BtnStop.IsEnabled = false;
                        BtnReopenUdp.IsEnabled = false;
                        break;
                    case AppState.Previewing:
                        StopRecordingTimer();
                        TxtStatus.Text = "プレビュー中";
                        TxtStatus.Foreground = Brushes.DarkGreen;
                        BtnPreview.IsEnabled = false;
                        BtnRecord.IsEnabled = true;
                        BtnStop.IsEnabled = true;
                        BtnReopenUdp.IsEnabled = false;
                        break;
                    case AppState.Recording:
                        TxtStatus.Foreground = Brushes.Red;
                        BtnPreview.IsEnabled = false;
                        BtnRecord.IsEnabled = false;
                        BtnStop.IsEnabled = true;
                        BtnReopenUdp.IsEnabled = true;
                        StartRecordingTimer();
                        break;
                }
            });
        }

        private void BtnReopenUdp_Click(object sender, RoutedEventArgs e)
        {
            if (_coordinator == null) return;
            if (!TryGetPreviewVolume(out int volume)) return;

            var selectedEncoder = CmbVideoEncoders.SelectedItem as VideoEncoderOption;
            int.TryParse(TxtVideoQuality.Text.Trim(), out int q);
            int.TryParse(TxtAudioBitrate.Text.Trim(), out int br);
            var common = BuildCommonSettings(selectedEncoder, q > 0 ? q : 23, br > 0 ? br : 320, volume);

            _coordinator.ReopenUdpPreviewAll(common, log: AppendSnapLog);
        }

        private static bool IsSameDevice(DShowDevice? a, DShowDevice? b)
        {
            if (a == null || b == null) return false;
            if (!string.IsNullOrEmpty(a.AlternativeName) && !string.IsNullOrEmpty(b.AlternativeName))
                return string.Equals(a.AlternativeName, b.AlternativeName, StringComparison.OrdinalIgnoreCase);
            return string.Equals(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        }

        private bool HasDuplicateVideoDevice(out string message)
        {
            var left = CmbVideoDevices.SelectedItem as DShowDevice;
            var right = CmbVideoDevicesRight.SelectedItem as DShowDevice;
            if (IsSameDevice(left, right))
            {
                message = "左右で同じ映像デバイスが選択されています。別のカメラを選択してください。";
                return true;
            }
            message = string.Empty;
            return false;
        }


        /// <summary>
        /// ① デバイス一覧取得とUI反映
        /// </summary>
        private async Task LoadDevicesAsync(bool restorePreviousSelection = false)
        {
            _isInitializing = true;
            try
            {
                AppendLog("デバイス一覧を取得しています...");
                var (videos, audios) = await _deviceService.GetDevicesAsync();
                _videoDevices = videos;
                _audioDevices = audios;

                CmbVideoDevices.ItemsSource = _videoDevices;

                // 「音声なし」選択肢を先頭に追加
                var audioItems = new List<DShowDevice>
                {
                    new DShowDevice { Name = "（音声なし）", AlternativeName = "" }
                };
                audioItems.AddRange(_audioDevices);
                CmbAudioDevices.ItemsSource = audioItems;

                CmbVideoDevicesRight.ItemsSource = _videoDevices;
                CmbAudioDevicesRight.ItemsSource = audioItems;

                AppendLog($"映像: {_videoDevices.Count}件 / 音声: {_audioDevices.Count}件 検出しました。");

                if (_videoDevices.Any())
                {
                    // 左眼（前回復元優先）
                    DShowDevice? targetVideo = null;
                    if (restorePreviousSelection && !string.IsNullOrEmpty(_currentSettings.LastVideoDeviceAltName))
                    {
                        targetVideo = _videoDevices.FirstOrDefault(v => v.AlternativeName == _currentSettings.LastVideoDeviceAltName);
                    }

                    CmbVideoDevices.SelectedItem = targetVideo ?? _videoDevices.First();
                    await OnVideoDeviceSelectedAsync((DShowDevice)CmbVideoDevices.SelectedItem, restorePreviousSelection);

                    // 右眼（同型2台目があれば優先選択）
                    var rightDefault = _videoDevices.Count > 1 ? _videoDevices[1] : _videoDevices.First();
                    CmbVideoDevicesRight.SelectedItem = rightDefault;

                    ApplyPairedAudioSelection(restorePreviousSelection);

                    await OnRightVideoDeviceSelectedAsync(rightDefault, restorePreviousOption: false);
                }
            }
            catch (Exception ex)
            {
                AppendLog($"エラー: デバイス取得に失敗しました。ffmpeg.exeのパスを確認してください。({ex.Message})");
            }
            finally
            {
                _isInitializing = false;
            }
        }

        private async void CmbVideoDevices_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || _isSyncingSelection || CmbVideoDevices.SelectedItem is not DShowDevice selectedVideo) return;

            if (CmbVideoDevicesRight.SelectedItem is DShowDevice rightVideo && IsSameDevice(selectedVideo, rightVideo))
            {
                var fallback = _videoDevices.FirstOrDefault(v => !IsSameDevice(v, selectedVideo));
                if (fallback != null)
                {
                    _isSyncingSelection = true;
                    CmbVideoDevicesRight.SelectedItem = fallback;
                    _isSyncingSelection = false;
                    await OnRightVideoDeviceSelectedAsync(fallback, restorePreviousOption: false);
                }
                else
                {
                    AppendLogTo(TxtLogLeft, "警告: 映像デバイスが1件のみのため左右で重複しています。");
                }
            }

            await OnVideoDeviceSelectedAsync(selectedVideo, restorePreviousOption: false);
            await ReapplyPairedAudioAndOptionsAsync(restorePreviousSelection: false, preferRightSide: false);
        }

        /// <summary>
        /// ② USB自動ペアリング ＆ ③ 映像仕様の取得
        /// </summary>
        /// <summary>
        /// ② 映像仕様の取得（音声ペアリングは ApplyPairedAudioSelection で一括反映）
        /// </summary>
        private async Task OnVideoDeviceSelectedAsync(DShowDevice selectedVideo, bool restorePreviousOption)
        {
            var vOpts = await _deviceService.GetVideoOptionsAsync(selectedVideo);
            CmbVideoOptions.ItemsSource = vOpts;
            if (vOpts.Any())
            {
                VideoOption? targetOpt = null;
                if (restorePreviousOption && !string.IsNullOrEmpty(_currentSettings.LastVideoOptionDisplay))
                {
                    targetOpt = vOpts.FirstOrDefault(o => o.DisplayName == _currentSettings.LastVideoOptionDisplay);
                }
                CmbVideoOptions.SelectedItem = targetOpt ?? vOpts.First();
            }
        }

        private async void CmbAudioDevices_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || CmbAudioDevices.SelectedItem is not DShowDevice selectedAudio) return;
            await EnforceUniqueAudioSelectionAsync(changedLeft: true);
            if (CmbAudioDevices.SelectedItem is DShowDevice currentAudio)
            {
                await OnAudioDeviceSelectedAsync(currentAudio, restorePreviousOption: false);
            }
        }

        private async void CmbAudioDevicesRight_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || CmbAudioDevicesRight.SelectedItem is not DShowDevice selectedAudio) return;
            await EnforceUniqueAudioSelectionAsync(changedLeft: false);
            if (CmbAudioDevicesRight.SelectedItem is DShowDevice currentAudio)
            {
                await OnRightAudioDeviceSelectedAsync(currentAudio);
            }
        }

        private async Task OnAudioDeviceSelectedAsync(DShowDevice selectedAudio, bool restorePreviousOption)
        {
            if (string.IsNullOrEmpty(selectedAudio.AlternativeName))
            {
                CmbAudioOptions.ItemsSource = null;
                return;
            }

            var aOpts = await _deviceService.GetAudioOptionsAsync(selectedAudio);
            CmbAudioOptions.ItemsSource = aOpts;
            if (aOpts.Any())
            {
                AudioOption? targetOpt = null;
                if (restorePreviousOption && !string.IsNullOrEmpty(_currentSettings.LastAudioOptionDisplay))
                {
                    targetOpt = aOpts.FirstOrDefault(o => o.DisplayName == _currentSettings.LastAudioOptionDisplay);
                }
                CmbAudioOptions.SelectedItem = targetOpt ?? aOpts.First();
            }
        }

        // --- ボタン操作イベント ---

                private void BtnBrowseFfmpeg_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "ffmpeg.exe を選択",
                Filter = "実行ファイル (*.exe)|*.exe|すべてのファイル (*.*)|*.*",
                FileName = "ffmpeg.exe"
            };
            if (dialog.ShowDialog() == true)
            {
                TxtFfmpegPath.Text = dialog.FileName;
                InitializeServices();
                _ = LoadDevicesAsync(restorePreviousSelection: false); // ← この1行を追加
            }
        }

private void BtnBrowseOutput_Click(object sender, RoutedEventArgs e)
{
    var dialog = new OpenFolderDialog
    {
        Title = "保存先フォルダを選択",
        InitialDirectory = Directory.Exists(TxtOutputDir.Text) ? TxtOutputDir.Text : ""
    };
    if (dialog.ShowDialog() == true)
    {
        TxtOutputDir.Text = dialog.FolderName;
        ApplyOutputDirectoryToCoordinator(dialog.FolderName);
    }
}

        private async void BtnRefreshDevices_Click(object sender, RoutedEventArgs e)
        {
            //await RefreshDevicesCommonAsync(sourceTag: sender is FrameworkElement fe && fe.Parent is Grid ? "L/R" : "共通");
            await RefreshDevicesCommonAsync("共通");
        }

        private async Task RefreshDevicesCommonAsync(string sourceTag)
        {
            if (!EnsureFfmpegAvailable(showDialogIfMissing: true)) return;

            AppendLog($"[{sourceTag}] デバイス一覧を再取得しています...");
            InitializeServices();
            await LoadEncodersAsync();
            await LoadDevicesAsync(restorePreviousSelection: false);
        }

private bool TryGetSelectedParameters(
    out DShowDevice videoDev, out VideoOption videoOpt,
    out DShowDevice? audioDev, out AudioOption? audioOpt)
{
    videoDev = (CmbVideoDevices.SelectedItem as DShowDevice)!;
    videoOpt = (CmbVideoOptions.SelectedItem as VideoOption)!;
    audioDev = CmbAudioDevices.SelectedItem as DShowDevice;
    audioOpt = CmbAudioOptions.SelectedItem as AudioOption;
    if (audioDev != null && string.IsNullOrEmpty(audioDev.AlternativeName))
    {
        audioDev = null;
        audioOpt = null;
    }
    if (videoDev == null || videoOpt == null)
    {
        MessageBox.Show("映像デバイスと映像仕様を選択してください。", "確認", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }
    ApplyOutputDirectoryToCoordinator(TxtOutputDir.Text.Trim());
    return true;
}

        private async void CmbVideoDevicesRight_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isInitializing || _isSyncingSelection || CmbVideoDevicesRight.SelectedItem is not DShowDevice selectedVideo) return;

            if (CmbVideoDevices.SelectedItem is DShowDevice leftVideo && IsSameDevice(selectedVideo, leftVideo))
            {
                var fallback = _videoDevices.FirstOrDefault(v => !IsSameDevice(v, selectedVideo));
                if (fallback != null)
                {
                    _isSyncingSelection = true;
                    CmbVideoDevices.SelectedItem = fallback;
                    _isSyncingSelection = false;
                    await OnVideoDeviceSelectedAsync(fallback, restorePreviousOption: false);
                }
                else
                {
                    AppendLogTo(TxtLogRight, "警告: 映像デバイスが1件のみのため左右で重複しています。");
                }
            }

            await OnRightVideoDeviceSelectedAsync(selectedVideo, restorePreviousOption: false);
            await ReapplyPairedAudioAndOptionsAsync(restorePreviousSelection: false, preferRightSide: true);
        }

        private async Task OnRightVideoDeviceSelectedAsync(DShowDevice selectedVideo, bool restorePreviousOption)
        {
            var vOpts = await _deviceService.GetVideoOptionsAsync(selectedVideo);
            CmbVideoOptionsRight.ItemsSource = vOpts;
            if (vOpts.Any())
            {
                CmbVideoOptionsRight.SelectedItem = vOpts.First();
            }
        }

        private async Task OnRightAudioDeviceSelectedAsync(DShowDevice selectedAudio)
        {
            if (string.IsNullOrEmpty(selectedAudio.AlternativeName))
            {
                CmbAudioOptionsRight.ItemsSource = null;
                return;
            }

            var aOpts = await _deviceService.GetAudioOptionsAsync(selectedAudio);
            CmbAudioOptionsRight.ItemsSource = aOpts;
            if (aOpts.Any())
            {
                CmbAudioOptionsRight.SelectedItem = aOpts.First();
            }
        }

        private bool TryGetRightSelectedParameters(
            out DShowDevice videoDev, out VideoOption videoOpt,
            out DShowDevice? audioDev, out AudioOption? audioOpt)
        {
            videoDev = (CmbVideoDevicesRight.SelectedItem as DShowDevice)!;
            videoOpt = (CmbVideoOptionsRight.SelectedItem as VideoOption)!;
            audioDev = CmbAudioDevicesRight.SelectedItem as DShowDevice;
            audioOpt = CmbAudioOptionsRight.SelectedItem as AudioOption;
            if (audioDev != null && string.IsNullOrEmpty(audioDev.AlternativeName))
            {
                audioDev = null;
                audioOpt = null;
            }
            if (videoDev == null || videoOpt == null)
            {
                MessageBox.Show("右眼の映像デバイスと映像仕様を選択してください。", "確認", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            return true;
        }


private async void BtnPreview_Click(object sender, RoutedEventArgs e)
{
    if (_coordinator == null) return;
    if (!EnsureFfmpegAvailable(showDialogIfMissing: true)) return;
    if (!TryGetSelectedParameters(out var vDev, out var vOpt, out var aDev, out var aOpt)) return;
    if (!TryGetRightSelectedParameters(out var rVid, out var rVOpt, out var rAud, out var rAOpt)) return;
    if (HasDuplicateVideoDevice(out string dupMsg))
            {
                MessageBox.Show(dupMsg, "デバイス重複", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
    if (!TryGetPreviewVolume(out int volume)) return;

    var selectedEncoder = CmbVideoEncoders.SelectedItem as VideoEncoderOption;
    int.TryParse(TxtVideoQuality.Text.Trim(), out int q);
    int.TryParse(TxtAudioBitrate.Text.Trim(), out int br);
    var common = BuildCommonSettings(selectedEncoder, q > 0 ? q : 23, br > 0 ? br : 320, volume);

    try
    {
        await _coordinator.StartPreviewAllAsync(
            common,
            vDev, vOpt, aDev, aOpt,
            rVid, rVOpt, rAud, rAOpt,
            log: AppendSnapLog);
    }
    catch (Exception ex)
    {
        AppendLog($"プレビュー起動エラー: {ex.Message}");
    }
}

private async void BtnRecord_Click(object sender, RoutedEventArgs e)
{
    if (_coordinator == null) return;
    if (!EnsureFfmpegAvailable(showDialogIfMissing: true)) return;
    if (!TryGetSelectedParameters(out var vDev, out var vOpt, out var aDev, out var aOpt)) return;
    if (!TryGetRightSelectedParameters(out var rVid, out var rVOpt, out var rAud, out var rAOpt)) return;
    if (HasDuplicateVideoDevice(out string dupMsg))
            {
                MessageBox.Show(dupMsg, "デバイス重複", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
    if (!TryGetEncodingSettings(out var encOpt, out int quality, out int audioBitrate)) return;
    if (!TryGetPreviewVolume(out int volume)) return;

    var common = BuildCommonSettings(encOpt, quality, audioBitrate, volume);

    await _coordinator.StartRecordingAllAsync(
            common,
            vDev, vOpt, aDev, aOpt,
            rVid, rVOpt, rAud, rAOpt,
            log: AppendSnapLog);
}

private async void BtnStop_Click(object sender, RoutedEventArgs e)
{
    if (_coordinator != null)
    {
        await _coordinator.StopAllAsync();
    }
    AppendLog("停止しました。");
}

private async void BtnSnapshot_Click(object sender, RoutedEventArgs e)
{
    if (_coordinator == null) return;
    if (!EnsureFfmpegAvailable(showDialogIfMissing: true)) return;
    if (!TryGetSelectedParameters(out var vDev, out var vOpt, out var aDev, out var aOpt)) return;
    if (!TryGetRightSelectedParameters(out var rVid, out var rVOpt, out var rAud, out var rAOpt)) return;
    if (!TryGetPreviewVolume(out int volume)) return;

    var selectedEncoder = CmbVideoEncoders.SelectedItem as VideoEncoderOption;
    int.TryParse(TxtVideoQuality.Text.Trim(), out int q);
    int.TryParse(TxtAudioBitrate.Text.Trim(), out int br);
    var common = BuildCommonSettings(selectedEncoder, q > 0 ? q : 23, br > 0 ? br : 320, volume);

    BtnSnapshot.IsEnabled = false;
    try
    {
        await _coordinator.CaptureSnapshotAllAsync(
            common,
            vDev, vOpt, aDev, aOpt,
            rVid, rVOpt, rAud, rAOpt);
    }
    finally
    {
        BtnSnapshot.IsEnabled = true;
    }
}

/// <summary>
/// すべて初期値に戻すボタン
/// </summary>
private async void BtnResetDefaults_Click(object sender, RoutedEventArgs e)
{
    var result = MessageBox.Show(
        "すべての設定を初期値に戻しますか？（実行中の処理は停止します）",
        "初期値に戻す", MessageBoxButton.YesNo, MessageBoxImage.Question);
    if (result != MessageBoxResult.Yes) return;

    if (_coordinator != null)
    {
        await _coordinator.StopAllAsync();
    }
    _currentSettings = _settingsService.ResetToDefault();
    ApplySettingsToUi(_currentSettings);
    InitializeServices();
    AppendLog("すべての設定を初期値に戻しました。");
    await LoadDevicesAsync(restorePreviousSelection: false);
}

/// <summary>
/// 終了時に現在のカスタム設定をJSON保存し、プロセスを安全終了
/// </summary>
private async void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
{
    // カスタム設定を保存
    _currentSettings.FfmpegPath = TxtFfmpegPath.Text.Trim();
    _currentSettings.OutputDirectory = TxtOutputDir.Text.Trim();
    _currentSettings.LastVideoDeviceAltName = (CmbVideoDevices.SelectedItem as DShowDevice)?.AlternativeName ?? "";
    _currentSettings.LastVideoOptionDisplay = (CmbVideoOptions.SelectedItem as VideoOption)?.DisplayName ?? "";
    _currentSettings.LastAudioDeviceAltName = (CmbAudioDevices.SelectedItem as DShowDevice)?.AlternativeName ?? "";
    _currentSettings.LastAudioOptionDisplay = (CmbAudioOptions.SelectedItem as AudioOption)?.DisplayName ?? "";

    _currentSettings.ShowCenterDot = IsCenterDotChecked;
    _currentSettings.ShowGrid5x5 = IsGrid5x5Checked;
    _currentSettings.VideoEncoderCodec = (CmbVideoEncoders.SelectedItem as VideoEncoderOption)?.CodecName ?? "h264_qsv";
    if (int.TryParse(TxtVideoQuality.Text.Trim(), out int q)) _currentSettings.VideoQuality = q;
    if (int.TryParse(TxtAudioBitrate.Text.Trim(), out int br)) _currentSettings.AudioBitrateKbps = br;

    _currentSettings.PreviewRotation = SelectedPreviewRotation;
    if (int.TryParse(TxtPreviewVolume.Text.Trim(), out int vol))
    {
        _currentSettings.PreviewVolume = Math.Clamp(vol, 0, 100);
    }

    _settingsService.Save(_currentSettings);

    bool isBusy = _coordinator != null &&
        (_coordinator.Left.CurrentState != AppState.Idle || _coordinator.Right.CurrentState != AppState.Idle);

    if (isBusy)
    {
        e.Cancel = true;
        DetachCoordinatorEvents();
        await _coordinator!.StopAllAsync();
        _coordinator.Dispose();
        _coordinator = null;
        Application.Current.Shutdown();
    }
    else
    {
        DetachCoordinatorEvents();
        _coordinator?.Dispose();
        _coordinator = null;
    }
}


private async Task LoadEncodersAsync()
{
    _availableEncoders = await _encoderDetector.GetAvailableEncodersAsync();
    CmbVideoEncoders.ItemsSource = _availableEncoders;

    if (_availableEncoders.Count > 0)
    {
        var matched = _availableEncoders.FirstOrDefault(e =>
            string.Equals(e.CodecName, _currentSettings.VideoEncoderCodec, StringComparison.OrdinalIgnoreCase));
        CmbVideoEncoders.SelectedItem = matched ?? _availableEncoders[0];
    }
    else
    {
        AppendLog("警告: 利用可能なH.264エンコーダが検出されませんでした。");
    }
}

private bool TryGetEncodingSettings(out VideoEncoderOption encoderOpt, out int quality, out int audioBitrateKbps)
{
    encoderOpt = (CmbVideoEncoders.SelectedItem as VideoEncoderOption)!;
    quality = 23;
    audioBitrateKbps = 320;

    if (encoderOpt == null)
    {
        MessageBox.Show("有効な動画エンコーダが選択されていません。", "確認", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    if (!int.TryParse(TxtVideoQuality.Text.Trim(), out quality) || quality < 0 || quality > 51)
    {
        MessageBox.Show("品質は 0〜51 の整数で入力してください（既定: 23）。", "入力エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    if (!int.TryParse(TxtAudioBitrate.Text.Trim(), out audioBitrateKbps) || audioBitrateKbps < 32 || audioBitrateKbps > 1000)
    {
        MessageBox.Show("音声ビットレート(kbps)は 32〜1000 の整数で入力してください（既定: 320）。", "入力エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }

    return true;
}

private bool TryGetPreviewVolume(out int volume)
{
    if (!int.TryParse(TxtPreviewVolume.Text.Trim(), out volume) || volume < 0 || volume > 100)
    {
        MessageBox.Show("プレビュー音量は 0〜100 の整数で入力してください（既定: 10）。", "入力エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }
    return true;
}

        private void EnsureRecordingTimer()
        {
            if (_recordingTimer != null) return;

            _recordingTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _recordingTimer.Tick += (_, _) => UpdateRecordingStatusText();
        }

        private void StartRecordingTimer()
        {
            EnsureRecordingTimer();
            _recordingStartTime = DateTime.Now;
            UpdateRecordingStatusText();
            _recordingTimer!.Start();
        }

        private void StopRecordingTimer()
        {
            _recordingTimer?.Stop();
        }

        private void UpdateRecordingStatusText()
        {
            TimeSpan elapsed = DateTime.Now - _recordingStartTime;
            if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;

            int totalHours = (int)elapsed.TotalHours;
            string formatted = $"{totalHours:00}：{elapsed.Minutes:00}：{elapsed.Seconds:00}";
            TxtStatus.Text = $"録画中（UDPプレビュー中） {formatted}";
        }

        // 共通のログ追記ヘルパー（既存の左ログ追記メソッド名に合わせて調整）
        private void AppendSnapLog(string message)
        {
            Dispatcher.BeginInvoke(() =>
            {
                TxtLogLeft.AppendText($"[{DateTime.Now:HH:mm:ss}] [Snap] {message}{Environment.NewLine}");
                TxtLogLeft.ScrollToEnd();
            });
        }

        private void BtnLicense_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new LicenseWindow
            {
                Owner = this
            };
            dialog.ShowDialog();
        }

        private void BtnSettings_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new AdvancedSettingsWindow(_currentSettings) { Owner = this };
            if (dlg.ShowDialog() != true) return;

            _currentSettings.PreviewWidth = dlg.PreviewWidth;
            _currentSettings.PreviewHeight = dlg.PreviewHeight;
            _currentSettings.RtBufSizeMb = dlg.RtBufSizeMb;
            _currentSettings.UdpBasePort = dlg.UdpBasePort;
            _settingsService.Save(_currentSettings);

            AppendLog($"詳細設定を更新: ffplay={dlg.PreviewWidth}x{dlg.PreviewHeight}, rtbufsize={dlg.RtBufSizeMb}M, udp={dlg.UdpBasePort}/+{2}");
        }

        private async Task ReapplyPairedAudioAndOptionsAsync(bool restorePreviousSelection, bool preferRightSide)
        {
            ApplyPairedAudioSelection(restorePreviousSelection, preferRightSide);

            if (CmbAudioDevices.SelectedItem is DShowDevice leftAudio)
                await OnAudioDeviceSelectedAsync(leftAudio, restorePreviousOption: false);

            if (CmbAudioDevicesRight.SelectedItem is DShowDevice rightAudio)
                await OnRightAudioDeviceSelectedAsync(rightAudio);
        }

        private void ApplyPairedAudioSelection(bool restorePreviousSelection, bool preferRightSide = false)
        {
            if (CmbVideoDevices.SelectedItem is not DShowDevice leftVideo ||
                CmbVideoDevicesRight.SelectedItem is not DShowDevice rightVideo)
                return;

            var (pairedLeft, pairedRight) = DevicePairingHelper.PairStereoAudio(
                leftVideo, rightVideo, _audioDevices);

            DShowDevice? leftAudio = pairedLeft;
            DShowDevice? rightAudio = pairedRight;

            // 初回起動時の復元は左側の前回設定を優先（途中切替時は再ペアリング結果を優先）
            if (restorePreviousSelection && !preferRightSide && !string.IsNullOrEmpty(_currentSettings.LastAudioDeviceAltName))
            {
                var restored = _audioDevices.FirstOrDefault(a =>
                    string.Equals(a.AlternativeName, _currentSettings.LastAudioDeviceAltName, StringComparison.OrdinalIgnoreCase));
                if (restored != null)
                    leftAudio = restored;
            }

            // 右側を変更した直後に、もし「元のペアが左右逆だった」場合は入れ替えを優先
            if (preferRightSide && leftAudio != null && rightAudio != null &&
                DevicePairingHelper.AreSameDevice(leftAudio, rightAudio))
            {
                var rightKey = DevicePairingHelper.GetDeviceKey(rightAudio);
                leftAudio = DevicePairingHelper.FindBestAudioForVideo(
                    leftVideo, _audioDevices, new HashSet<string>(StringComparer.Ordinal) { rightKey });
            }
            else if (rightAudio != null && leftAudio != null &&
                     DevicePairingHelper.AreSameDevice(leftAudio, rightAudio))
            {
                var leftKey = DevicePairingHelper.GetDeviceKey(leftAudio);
                rightAudio = DevicePairingHelper.FindBestAudioForVideo(
                    rightVideo, _audioDevices, new HashSet<string>(StringComparer.Ordinal) { leftKey });
            }

            _isInitializing = true;
            SelectAudioComboItem(CmbAudioDevices, leftAudio);
            SelectAudioComboItem(CmbAudioDevicesRight, rightAudio);
            _isInitializing = false;

            if (leftAudio != null)
                AppendLog($"音声再ペアリング(L): {leftVideo.DisplayName} -> {leftAudio.DisplayName}");
            if (rightAudio != null)
                AppendLogTo(TxtLogRight, $"音声再ペアリング(R): {rightVideo.DisplayName} -> {rightAudio.DisplayName}");
        }

        private static void SelectAudioComboItem(ComboBox combo, DShowDevice? target)
        {
            if (combo.ItemsSource is not IEnumerable<DShowDevice> items) return;

            if (target == null || string.IsNullOrEmpty(target.AlternativeName))
            {
                combo.SelectedIndex = 0; // （音声なし）
                return;
            }

            var matched = items.FirstOrDefault(d =>
                !string.IsNullOrEmpty(d.AlternativeName) &&
                DevicePairingHelper.AreSameDevice(d, target));

            combo.SelectedItem = matched ?? items.FirstOrDefault();
        }

        private async Task EnforceUniqueAudioSelectionAsync(bool changedLeft)
        {
            if (CmbAudioDevices.SelectedItem is not DShowDevice leftAudio ||
                CmbAudioDevicesRight.SelectedItem is not DShowDevice rightAudio)
                return;

            if (string.IsNullOrEmpty(leftAudio.AlternativeName) || string.IsNullOrEmpty(rightAudio.AlternativeName))
                return;

            if (!DevicePairingHelper.AreSameDevice(leftAudio, rightAudio))
                return;

            _isInitializing = true;
            if (changedLeft)
            {
                CmbAudioDevicesRight.SelectedIndex = 0; // （音声なし）
                CmbAudioOptionsRight.ItemsSource = null;
                AppendLogTo(TxtLogRight, "左右で同じ音声デバイスが選択されたため、右側の音声を解除しました。");
            }
            else
            {
                CmbAudioDevices.SelectedIndex = 0; // （音声なし）
                CmbAudioOptions.ItemsSource = null;
                AppendLog("左右で同じ音声デバイスが選択されたため、左側の音声を解除しました。");
            }
            _isInitializing = false;

            await Task.CompletedTask;
        }



    }
}
