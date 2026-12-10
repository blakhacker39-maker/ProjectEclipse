using System.IO;
using UnityEngine;

namespace Eclipse.Content.TarAssets
{
    /// <summary>
    /// Opt-in remote content download. Reads an optional small config file
    /// "content-update.json" from StreamingAssets:
    ///   { "baseUrl": "https://your-site.example/content" }
    /// When baseUrl is empty, the game is fully offline and bundles are read only
    /// from the bundled StreamingAssets (no behavior change).
    /// </summary>
    public static class ContentUpdate
    {
        private const string ConfigFileName = "content-update.json";

        private static string _baseUrl;
        private static bool _loaded;

        public static string BaseUrl
        {
            get
            {
                if (!_loaded) LoadConfig();
                return _baseUrl;
            }
        }

        [System.Serializable]
        private sealed class Config
        {
            public string baseUrl = string.Empty;
        }

        private static void LoadConfig()
        {
            _loaded = true;
            _baseUrl = string.Empty;
            try
            {
                string path = Path.Combine(Application.streamingAssetsPath, ConfigFileName);
                if (!File.Exists(path)) return;
                Config config = JsonUtility.FromJson<Config>(File.ReadAllText(path));
                if (!string.IsNullOrEmpty(config.baseUrl))
                    _baseUrl = config.baseUrl.Trim().TrimEnd('/');
            }
            catch
            {
                _baseUrl = string.Empty;
            }
        }

        /// <summary>Returns the remote download URL for a bundle, or null when offline.</summary>
        public static string GetBundleDownloadUrl(string bundleFile)
        {
            string baseUrl = BaseUrl;
            if (string.IsNullOrEmpty(baseUrl) || string.IsNullOrEmpty(bundleFile))
                return null;
            return baseUrl + "/SF2Content/ArtBundles/" + bundleFile.Replace('\\', '/').TrimStart('/');
        }
    }
}
