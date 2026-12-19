using System.Reflection;

namespace TwinCamFFDeck.Models
{
    public static class AppInfo
    {
        public const string ProductName = "TwinCamFFDeck";

        public static string VersionText
        {
            get
            {
                var asm = Assembly.GetExecutingAssembly();
                var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                var raw = !string.IsNullOrWhiteSpace(info)
                    ? info.Split('+')[0]
                    : asm.GetName().Version?.ToString(3) ?? "1.0.0";
                return raw.StartsWith("v", StringComparison.OrdinalIgnoreCase) ? raw : $"v{raw}";
            }
        }

        public static string TitleWithVersion => $"{ProductName} {VersionText}";
    }
}