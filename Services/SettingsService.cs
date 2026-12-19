using System;
using System.IO;
using System.Text.Json;
using TwinCamFFDeck.Models;

namespace TwinCamFFDeck.Services
{
    public class SettingsService
    {
        private readonly string _settingsFilePath;
        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        public SettingsService()
        {
            // 実行ファイルと同じフォルダに settings.json を保存
            string baseDir = AppContext.BaseDirectory;
            _settingsFilePath = Path.Combine(baseDir, "settings.json");
        }

        public AppSettings Load()
        {
            try
            {
                if (File.Exists(_settingsFilePath))
                {
                    string json = File.ReadAllText(_settingsFilePath);
                    return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                }
            }
            catch
            {
                // 読み込み失敗時はデフォルト設定を返す
            }
            return new AppSettings();
        }

        public void Save(AppSettings settings)
        {
            try
            {
                string json = JsonSerializer.Serialize(settings, JsonOptions);
                File.WriteAllText(_settingsFilePath, json);
            }
            catch
            {
                // 書き込みエラー無視
            }
        }

        public AppSettings ResetToDefault()
        {
            var defaultSettings = new AppSettings();
            Save(defaultSettings);
            return defaultSettings;
        }
    }
}
