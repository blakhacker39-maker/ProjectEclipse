using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace Eclipse.Content.TarAssets
{
    public static class ContentUpdate
    {
        public const string ConfigFileName = "content-update.json";
        private const string ManifestFileName = "manifest.json";
        private const int MaxManifestBytes = 256 * 1024;
        private static readonly Dictionary<string, string> Active = new Dictionary<string, string>(StringComparer.Ordinal);
        private static bool ready;
        private static bool checking;
        private static bool embeddedAvailable;

        [Serializable]
        private sealed class Config
        {
            public string baseUrl;
        }

        [Serializable]
        private sealed class Manifest
        {
            public int version;
            public long revision;
            public string catalogSha256;
            public PackagedArtCatalog.BundleRecord[] bundles;
        }

        public static bool Ready { get { return ready; } }
        public static bool Checking { get { return checking; } }
        public static string Status { get; private set; }

#if UNITY_IOS || UNITY_EDITOR
        public static bool Enabled { get { return ReadBaseUrl() != null; } }
#else
        public static bool Enabled { get { return false; } }
#endif

        internal static bool TryGetTar(string file, out string path)
        {
            return Active.TryGetValue(file, out path);
        }

        public static IEnumerator Prepare()
        {
            if (checking || ready) yield break;
            checking = true;
            Status = "Checking for content updates...";
            var update = PrepareContent();
            try
            {
                while (true)
                {
                    bool waiting;
                    try { waiting = update.MoveNext(); }
                    catch (Exception error)
                    {
                        Debug.LogWarning("[ContentUpdate] " + error.Message);
                        Status = "Content update failed. Check the connection and available storage, then retry.";
                        ready = embeddedAvailable;
                        break;
                    }
                    if (!waiting) break;
                    yield return update.Current;
                }
            }
            finally
            {
                (update as IDisposable)?.Dispose();
                checking = false;
            }
        }

        private static IEnumerator PrepareContent()
        {
            string baseUrl = ReadBaseUrl();
            if (baseUrl == null)
            {
                ready = true;
                yield break;
            }

            var resource = Resources.Load<TextAsset>(PackagedArtCatalog.CatalogResourcePath);
            if (resource == null)
            {
                Status = "The built-in content catalog is missing.";
                yield break;
            }
            string catalogText = resource.text;
            Resources.UnloadAsset(resource);
            var builtIn = PackagedArtCatalog.ReadCatalog(catalogText);
            var archives = new Dictionary<string, PackagedArtCatalog.BundleRecord>(StringComparer.Ordinal);
            foreach (var bundle in builtIn.bundles)
                if (!string.IsNullOrEmpty(bundle.file))
                    archives.Add(bundle.file, bundle);

            string catalogHash = HashText(catalogText.TrimStart('\uFEFF').Replace("\r\n", "\n"));
            string root = Path.Combine(Application.persistentDataPath, "SF2DE", "ContentUpdates", HashText(baseUrl + "\n" + catalogHash));
            embeddedAvailable = CanPlay(null, archives, root);
            string manifestPath = Path.Combine(root, ManifestFileName);
            string incoming = Path.Combine(root, "download.tmp");
            Manifest previous = null;
            try
            {
                Directory.CreateDirectory(root);
                Lz4BundleCache.TryDelete(incoming);
                if (File.Exists(manifestPath) && new FileInfo(manifestPath).Length <= MaxManifestBytes)
                    previous = ParseManifest(File.ReadAllText(manifestPath), catalogHash, archives);
            }
            catch (Exception error)
            {
                Debug.LogWarning("[ContentUpdate] Cannot read the saved manifest: " + error.Message);
            }

            string json = null;
            using (var request = UnityWebRequest.Get(baseUrl + "/" + ManifestFileName))
            {
                request.timeout = 8;
                request.redirectLimit = 0;
                request.SetRequestHeader("Cache-Control", "no-cache");
                var operation = request.SendWebRequest();
                while (!operation.isDone)
                {
                    if (request.downloadedBytes > MaxManifestBytes)
                        request.Abort();
                    yield return null;
                }
                if (request.result == UnityWebRequest.Result.Success && request.downloadedBytes <= MaxManifestBytes)
                    json = request.downloadHandler.text;
            }

            Manifest next = null;
            if (!string.IsNullOrEmpty(json))
            {
                try { next = ParseManifest(json, catalogHash, archives); }
                catch (Exception error) { Debug.LogWarning("[ContentUpdate] " + error.Message); }
            }

            if (next != null && (previous == null || next.revision > previous.revision ||
                (next.revision == previous.revision && !CanPlay(previous, archives, root))))
            {
                bool success = true;
                int index = 0;
                foreach (var record in next.bundles)
                {
                    index++;
                    if (HasEmbedded(archives[record.file], record) || HasTar(root, record))
                        continue;

                    string tar = TarPath(root, record);
                    Status = "Downloading content (" + index + "/" + next.bundles.Length + ")\n" + record.file;
                    using (var request = UnityWebRequest.Get(baseUrl + "/bundles/" + record.sha256 + ".tar.lz4"))
                    {
                        request.timeout = 900;
                        request.redirectLimit = 0;
                        request.downloadHandler = new DownloadHandlerFile(incoming) { removeFileOnAbort = true };
                        var operation = request.SendWebRequest();
                        while (!operation.isDone)
                        {
                            if (request.downloadedBytes > (ulong)record.size)
                                request.Abort();
                            Status = "Downloading content (" + index + "/" + next.bundles.Length + ")\n" +
                                record.file + " · " + (request.downloadedBytes / 1048576) + "/" +
                                (record.size / 1048576) + " MB";
                            yield return null;
                        }
                        success = request.result == UnityWebRequest.Result.Success;
                        if (!success)
                            Debug.LogWarning("[ContentUpdate] " + record.file + ": " + request.error);
                    }

                    if (success)
                    {
                        Status = "Verifying content...\n" + record.file;
                        var verification = Task.Run(() => Lz4BundleCache.InstallDownloadedTar(incoming, tar, record));
                        while (!verification.IsCompleted) yield return null;
                        success = !verification.IsFaulted && !verification.IsCanceled;
                        if (verification.IsFaulted)
                            Debug.LogWarning("[ContentUpdate] " + verification.Exception.GetBaseException().Message);
                    }
                    Lz4BundleCache.TryDelete(incoming);
                    if (!success) break;
                }

                if (success && CanPlay(next, archives, root))
                {
                    try
                    {
                        string temporary = manifestPath + ".tmp";
                        File.WriteAllText(temporary, json);
                        if (File.Exists(manifestPath)) File.Replace(temporary, manifestPath, null);
                        else File.Move(temporary, manifestPath);
                        previous = next;
                    }
                    catch (Exception error)
                    {
                        Debug.LogWarning("[ContentUpdate] Cannot commit the new manifest: " + error.Message);
                        Lz4BundleCache.TryDelete(manifestPath + ".tmp");
                    }
                }
            }

            if (CanPlay(previous, archives, root))
            {
                Activate(previous, archives, root);
                ready = true;
            }
            else if (embeddedAvailable)
            {
                ready = true;
            }
            else
            {
                Status = "Game content is missing. Check the connection and available storage, then retry.";
            }
        }

        private static Manifest ParseManifest(string json, string catalogHash,
            Dictionary<string, PackagedArtCatalog.BundleRecord> archives)
        {
            var manifest = JsonUtility.FromJson<Manifest>(json);
            if (manifest == null || manifest.version != 1 || manifest.revision < 1 ||
                manifest.catalogSha256 != catalogHash || manifest.bundles == null ||
                manifest.bundles.Length > archives.Count)
                throw new InvalidDataException("Content update manifest is incompatible with this build.");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var record in manifest.bundles)
            {
                if (record == null || string.IsNullOrEmpty(record.file) || !archives.ContainsKey(record.file) ||
                    !seen.Add(record.file) || record.size < 1 || record.unpackedSize < 1 ||
                    !IsHash(record.sha256))
                    throw new InvalidDataException("Invalid content archive metadata.");
            }
            return manifest;
        }

        private static bool CanPlay(Manifest manifest, Dictionary<string, PackagedArtCatalog.BundleRecord> archives, string root)
        {
            var available = new HashSet<string>(StringComparer.Ordinal);
            if (manifest != null)
                foreach (var record in manifest.bundles)
                {
                    if (!HasEmbedded(archives[record.file], record) && !HasTar(root, record))
                        return false;
                    available.Add(record.file);
                }

            foreach (var record in archives.Values)
                if (!available.Contains(record.file) && !HasEmbedded(record, record))
                    return false;
            return true;
        }

        private static void Activate(Manifest manifest, Dictionary<string, PackagedArtCatalog.BundleRecord> archives, string root)
        {
            if (manifest == null) return;
            foreach (var record in manifest.bundles)
                if (!HasEmbedded(archives[record.file], record))
                    Active.Add(record.file, TarPath(root, record));

            // Only the updater's own cache is collected, after the new manifest is committed.
            try
            {
                var keep = new HashSet<string>(Active.Values, StringComparer.Ordinal);
                foreach (string tar in Directory.EnumerateFiles(root, "*.tar"))
                    if (!keep.Contains(tar)) Lz4BundleCache.TryDelete(tar);
            }
            catch (IOException error) { Debug.LogWarning("[ContentUpdate] " + error.Message); }
            catch (UnauthorizedAccessException error) { Debug.LogWarning("[ContentUpdate] " + error.Message); }
        }

        private static bool HasEmbedded(PackagedArtCatalog.BundleRecord builtIn, PackagedArtCatalog.BundleRecord record)
        {
            if (!string.Equals(builtIn.sha256, record.sha256, StringComparison.OrdinalIgnoreCase) ||
                builtIn.unpackedSize != record.unpackedSize)
                return false;
            string path = Path.Combine(Application.streamingAssetsPath, PackagedArtCatalog.TarStreamingRoot, builtIn.file);
            return HasSize(path, record.size);
        }

        private static bool HasTar(string root, PackagedArtCatalog.BundleRecord record)
        {
            return HasSize(TarPath(root, record), record.unpackedSize);
        }

        private static string TarPath(string root, PackagedArtCatalog.BundleRecord record)
        {
            return Path.Combine(root, record.sha256 + ".tar");
        }

        private static bool HasSize(string path, long size)
        {
            var file = new FileInfo(path);
            return file.Exists && file.Length == size;
        }

        private static bool IsHash(string value)
        {
            if (value == null || value.Length != 64) return false;
            foreach (char c in value)
                if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f')) return false;
            return true;
        }

        private static string HashText(string text)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
        }

        private static string ReadBaseUrl()
        {
            try
            {
                string path = Path.Combine(Application.streamingAssetsPath, ConfigFileName);
                if (!File.Exists(path)) return null;
                var config = JsonUtility.FromJson<Config>(File.ReadAllText(path));
                Uri uri;
                if (config != null && Uri.TryCreate(config.baseUrl, UriKind.Absolute, out uri) &&
                    uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 &&
                    uri.Query.Length == 0 && uri.Fragment.Length == 0)
                    return uri.AbsoluteUri.TrimEnd('/');
                Debug.LogWarning("[ContentUpdate] Expected a plain HTTPS base URL.");
            }
            catch (Exception error) { Debug.LogWarning("[ContentUpdate] " + error.Message); }
            return null;
        }
    }
}
