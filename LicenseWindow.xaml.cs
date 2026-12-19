using System.Windows;
using TwinCamFFDeck.Models;

namespace TwinCamFFDeck
{
    public partial class LicenseWindow : Window
    {
        public LicenseWindow()
        {
            InitializeComponent();
            Title = $"ライセンス情報 - {AppInfo.ProductName} ({AppInfo.VersionText})";
            TxtAppHeader.Text = AppInfo.TitleWithVersion; // XAML 側の見出し TextBlock に x:Name を付ける場合
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}