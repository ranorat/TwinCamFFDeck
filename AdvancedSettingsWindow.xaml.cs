using System.Windows;
using System.Windows.Controls;
using TwinCamFFDeck.Models;

namespace TwinCamFFDeck
{
    public partial class AdvancedSettingsWindow : Window
    {
        public int PreviewWidth { get; private set; }
        public int PreviewHeight { get; private set; }
        public int RtBufSizeMb { get; private set; }
        public int UdpBasePort { get; private set; }

        public AdvancedSettingsWindow(AppSettings current)
        {
            InitializeComponent();
            TxtPreviewWidth.Text = current.PreviewWidth.ToString();
            TxtPreviewHeight.Text = current.PreviewHeight.ToString();
            TxtRtBufSizeMb.Text = current.RtBufSizeMb.ToString();
            TxtUdpBasePort.Text = current.UdpBasePort.ToString();
            UpdateDerivedPorts();
        }

        private void TxtUdpBasePort_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateDerivedPorts();
        }

        private void UpdateDerivedPorts()
        {
            if (TxtLeftAudioPort == null) return;

            if (int.TryParse(TxtUdpBasePort.Text.Trim(), out int basePort) && basePort is >= 1024 and <= 65530)
            {
                TxtLeftAudioPort.Text = (basePort + 1).ToString();
                TxtRightVideoPort.Text = (basePort + 2).ToString();
                TxtRightAudioPort.Text = (basePort + 3).ToString();
            }
            else
            {
                TxtLeftAudioPort.Text = "-";
                TxtRightVideoPort.Text = "-";
                TxtRightAudioPort.Text = "-";
            }
        }

        private void BtnOk_Click(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(TxtPreviewWidth.Text.Trim(), out int w) || w < 160 || w > 7680 ||
                !int.TryParse(TxtPreviewHeight.Text.Trim(), out int h) || h < 120 || h > 4320)
            {
                MessageBox.Show("画面サイズは 160〜7680 / 120〜4320 の範囲で入力してください。", "入力エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!int.TryParse(TxtRtBufSizeMb.Text.Trim(), out int bufMb) || bufMb < 16 || bufMb > 4096)
            {
                MessageBox.Show("-rtbufsize は 16〜4096 MB の範囲で入力してください。", "入力エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!int.TryParse(TxtUdpBasePort.Text.Trim(), out int port) || port < 1024 || port > 65530)
            {
                MessageBox.Show("UDP 基準ポートは 1024〜65530 の範囲で入力してください。", "入力エラー", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            PreviewWidth = w;
            PreviewHeight = h;
            RtBufSizeMb = bufMb;
            UdpBasePort = port;
            DialogResult = true;
        }
    }
}