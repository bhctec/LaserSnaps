using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using LaserSnaps.Services.Storage;

namespace LaserSnaps.Services.Update
{
    internal sealed class UpdateRelease
    {
        internal string Version;
        internal string AssetName;
        internal string AssetUrl;
        internal List<string> ChecksumUrls;
        internal string Digest;
        internal long Size;
    }

    internal static class UpdateAuto
    {
        private const string Owner = "bhctec";
        private const string Repo = "LaserSnaps";
        private const string ApiBase = "https://api.github.com";
        private const string RepoApiUrl = ApiBase + "/repos/" + Owner + "/" + Repo;
        private const string ApiLatestUrl = RepoApiUrl + "/releases/latest";
        private const string ApiReleasesUrl = RepoApiUrl + "/releases?per_page=30";
        private static readonly HashSet<string> AllowedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "api.github.com",
            "github.com",
            "objects.githubusercontent.com",
            "release-assets.githubusercontent.com"
        };
        private const long MaxPackageBytes = 268435456L;
        private const long MaxExtractedBytes = 536870912L;
        private const long MaxChecksumsBytes = 65536L;
        private const int MaxEntries = 2000;
        private const int MaxRedirects = 6;
        private static readonly Random Rand = new Random();

        private static readonly object Gate = new object();
        private static readonly List<string> Lines = new List<string>();

        private static HttpClient _client;
        private static CancellationTokenSource _cancel;
        private static int _started;
        private static string _promptedVersion;
        private static DateTime _nextCheckUtc = DateTime.MinValue;

        internal static UpdateRelease Latest { get; private set; }
        internal static bool IsBusy { get; private set; }
        internal static bool IsChecking { get; private set; }
        internal static int Percent { get; private set; }
        internal static string Phase { get; private set; }
        internal static string LastError { get; private set; }

        internal static bool AutoEnabled
        {
            get
            {
                try { return !string.Equals(GeneralStore.Get("UPDATE_AUTO", "1"), "0", StringComparison.Ordinal); }
                catch { return true; }
            }
        }

        internal static int IntervalHours
        {
            get
            {
                try
                {
                    int hours;
                    if (int.TryParse(GeneralStore.Get("UPDATE_INTERVAL_HOURS", "24"),
                            NumberStyles.Integer, CultureInfo.InvariantCulture, out hours))
                    {
                        if (hours == 6 || hours == 12 || hours == 24 || hours == 72 || hours == 168)
                            return hours;
                    }
                }
                catch { }
                return 24;
            }
        }
        internal static string CurrentVersion { get { return VersionText(AssemblyVersion()); } }
        internal static bool UpdateAvailable
        {
            get
            {
                UpdateRelease release = Latest;
                if (release == null) return false;
                return CompareVersions(release.Version, CurrentVersion) > 0;
            }
        }

        internal static event EventHandler Changed;

        internal static string[] SnapshotLog()
        {
            lock (Gate)
            {
                return Lines.ToArray();
            }
        }

        private static Version AssemblyVersion()
        {
            try
            {
                Version version = typeof(UpdateAuto).Assembly.GetName().Version;
                if (version != null) return version;
            }
            catch { }
            return new Version(0, 0, 0);
        }

        private static string VersionText(Version version)
        {
            if (version == null) return "0.0.0";
            try
            {
                if (version.Revision > 0) return version.ToString(4);
                if (version.Build >= 0) return version.ToString(3);
                return version.ToString(2);
            }
            catch { return "0.0.0"; }
        }

        private static int CompareVersions(string left, string right)
        {
            Version a = ParseVersion(left);
            Version b = ParseVersion(right);
            if (a == null && b == null) return 0;
            if (a == null) return -1;
            if (b == null) return 1;
            return PadVersion(a).CompareTo(PadVersion(b));
        }

        private static Version PadVersion(Version version)
        {
            return new Version(
                version.Major,
                version.Minor,
                version.Build >= 0 ? version.Build : 0,
                version.Revision >= 0 ? version.Revision : 0);
        }

        private static Version ParseVersion(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string value = text.Trim();
            if (value.Length > 0 && (value[0] == 'v' || value[0] == 'V')) value = value.Substring(1);
            Version parsed;
            if (Version.TryParse(value, out parsed)) return parsed;
            return null;
        }

        internal static void StartBackgroundCheck()
        {
            if (Interlocked.Exchange(ref _started, 1) == 1) return;
            _nextCheckUtc = DateTime.UtcNow.AddSeconds(6);
            Task.Run(async () =>
            {
                while (true)
                {
                    try
                    {
                        if (AutoEnabled && !IsBusy && !IsChecking && DateTime.UtcNow >= _nextCheckUtc)
                        {
                            bool ok = await CheckAsync().ConfigureAwait(false);
                            _nextCheckUtc = DateTime.UtcNow.Add(ok ? NextDelay() : TimeSpan.FromMinutes(10));
                            if (ok) { try { PromptIfAvailable(); } catch { } }
                        }
                    }
                    catch { }
                    try
                    {
                        TimeSpan wait = TimeSpan.FromSeconds(30);
                        DateTime now = DateTime.UtcNow;
                        DateTime next = _nextCheckUtc;
                        if (next > now)
                        {
                            TimeSpan remaining = next - now;
                            if (remaining < wait) wait = remaining;
                        }
                        if (wait < TimeSpan.FromSeconds(1)) wait = TimeSpan.FromSeconds(1);
                        await Task.Delay(wait).ConfigureAwait(false);
                    }
                    catch { }
                }
            });
        }

        internal static void CleanupOnStartup()
        {
            try
            {
                string appDir = AppDomain.CurrentDomain.BaseDirectory;
                if (!string.IsNullOrEmpty(appDir))
                {
                    string old = Path.Combine(appDir, "LaserSnaps.exe.old");
                    if (File.Exists(old))
                    {
                        try { File.Delete(old); } catch { }
                    }
                }
                string root = Path.Combine(Path.GetTempPath(), "LaserSnaps", "update");
                if (Directory.Exists(root))
                {
                    try { Directory.Delete(root, true); } catch { }
                }
            }
            catch { }
        }

        internal static void Cancel()
        {
            CancellationTokenSource source = _cancel;
            if (source == null) return;
            try { source.Cancel(); } catch { }
        }

        internal static void ApplySettings()
        {
            _nextCheckUtc = DateTime.UtcNow.AddSeconds(5);
        }

        internal static void PromptIfAvailable()
        {
            if (!UpdateAvailable || Latest == null) return;
            if (IsBusy || IsChecking) return;
            if (string.Equals(_promptedVersion, Latest.Version, StringComparison.Ordinal)) return;
            _promptedVersion = Latest.Version;

            var app = System.Windows.Application.Current;
            if (app == null) return;
            try
            {
                app.Dispatcher.Invoke(new Action(() =>
                {
                    try
                    {
                        var window = new LaserSnaps.Pages.UpdateWindow(app.MainWindow);
                        window.ShowDialog();
                    }
                    catch { }
                }));
            }
            catch { }
        }

        internal static async Task<bool> CheckAsync()
        {
            if (IsBusy) return false;
            if (IsChecking) return false;

            IsChecking = true;
            LastError = null;
            SetPhase("check", 0);
            Append("check: start");

            try
            {
                UpdateRelease release = null;
                bool useList = false;
                using (HttpResponseMessage response = await GetAsync(ApiLatestUrl, CancellationToken.None).ConfigureAwait(false))
                {
                    if (response.StatusCode == System.Net.HttpStatusCode.OK)
                    {
                        string json = await ReadTextAsync(response, 524288L, CancellationToken.None).ConfigureAwait(false);
                        release = ParseRelease(json);
                    }
                    else if (response.StatusCode == System.Net.HttpStatusCode.NotFound
                        || response.StatusCode == System.Net.HttpStatusCode.MethodNotAllowed)
                    {
                        useList = true;
                    }
                    else
                    {
                        Fail("update server returned " + (int)response.StatusCode);
                        return false;
                    }
                }
                if (useList)
                {
                    using (HttpResponseMessage response = await GetAsync(ApiReleasesUrl, CancellationToken.None).ConfigureAwait(false))
                    {
                        if (response.StatusCode != System.Net.HttpStatusCode.OK)
                        {
                            Fail("update server returned " + (int)response.StatusCode);
                            return false;
                        }
                        string json = await ReadTextAsync(response, 2097152L, CancellationToken.None).ConfigureAwait(false);
                        release = ParseReleaseList(json);
                    }
                }
                if (release == null)
                {
                    Fail("release metadata was rejected");
                    return false;
                }
                Latest = release;
                SetPhase("idle", 0);
                Append("check: latest v" + release.Version + " / " + release.AssetName);
                return true;
            }
            catch (Exception ex)
            {
                Fail(ex.Message);
                return false;
            }
            finally
            {
                IsChecking = false;
                Notify();
            }
        }

        private static TimeSpan NextDelay()
        {
            double hours = IntervalHours;
            double delta = (Rand.NextDouble() * 0.1 - 0.05) * hours;
            double total = hours + delta;
            if (total < 1) total = 1;
            return TimeSpan.FromHours(total);
        }

        private static UpdateRelease ParseRelease(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 1048576;
                serializer.RecursionLimit = 64;
                object parsed = serializer.DeserializeObject(json);
                return ParseReleaseObject(parsed as Dictionary<string, object>);
            }
            catch { return null; }
        }

        private static UpdateRelease ParseReleaseList(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 4194304;
                serializer.RecursionLimit = 64;
                object parsed = serializer.DeserializeObject(json);
                IList items = parsed as IList;
                if (items == null) return null;
                Dictionary<string, object> best = null;
                Version bestVersion = null;
                foreach (object item in items)
                {
                    var root = item as Dictionary<string, object>;
                    Version version;
                    if (root == null || !TryReleaseVersion(root, out version)) continue;
                    if (bestVersion != null && PadVersion(version).CompareTo(PadVersion(bestVersion)) <= 0) continue;
                    best = root;
                    bestVersion = version;
                }
                return best == null ? null : ParseReleaseObject(best);
            }
            catch { return null; }
        }

        private static bool TryReleaseVersion(Dictionary<string, object> root, out Version version)
        {
            version = null;
            if (root == null) return false;
            if (BoolValue(root, "draft")) return false;
            if (BoolValue(root, "prerelease")) return false;
            string tag = StringValue(root, "tag_name");
            if (tag.IndexOf('-') >= 0) return false;
            version = ParseVersion(tag);
            return version != null;
        }

        private static UpdateRelease ParseReleaseObject(Dictionary<string, object> root)
        {
            if (root == null) return null;
            Version tagVersion;
            if (!TryReleaseVersion(root, out tagVersion)) return null;

            IList assets = ListValue(root, "assets");
            if (assets == null) return null;

            UpdateRelease release = new UpdateRelease();
            release.Version = VersionText(tagVersion);
            release.ChecksumUrls = new List<string>();

            var packages = new List<Dictionary<string, object>>();
            var checksumHints = new List<string>();
            var checksumCandidates = new List<string>();
            foreach (object item in assets)
            {
                var asset = item as Dictionary<string, object>;
                if (asset == null) continue;
                string name = StringValue(asset, "name");
                string url = StringValue(asset, "browser_download_url");
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url)) continue;
                if (!IsAllowedUrl(url)) continue;

                long size = LongValue(asset, "size");
                if (IsPackageName(name))
                {
                    if (size > 0 && size <= MaxPackageBytes) packages.Add(asset);
                    continue;
                }
                if (IsSignatureName(name)) continue;
                if (size <= 0 || size > MaxChecksumsBytes) continue;
                List<string> target = IsChecksumName(name) ? checksumHints : checksumCandidates;
                if (!target.Contains(url)) target.Add(url);
            }

            foreach (string url in checksumHints) release.ChecksumUrls.Add(url);
            foreach (string url in checksumCandidates)
            {
                if (!release.ChecksumUrls.Contains(url)) release.ChecksumUrls.Add(url);
            }

            Dictionary<string, object> package = ChoosePackage(packages, release.Version);
            if (package == null) return null;

            release.AssetName = StringValue(package, "name");
            release.AssetUrl = StringValue(package, "browser_download_url");
            release.Digest = StringValue(package, "digest");
            release.Size = LongValue(package, "size");

            if (string.IsNullOrEmpty(release.AssetName) || string.IsNullOrEmpty(release.AssetUrl)) return null;
            if (release.Size <= 0 || release.Size > MaxPackageBytes) return null;
            if (string.IsNullOrEmpty(DigestHex(release.Digest)) && release.ChecksumUrls.Count == 0) return null;
            return release;
        }

        private static bool BoolValue(Dictionary<string, object> root, string key)
        {
            object value;
            if (root == null || !root.TryGetValue(key, out value) || value == null) return false;
            try { return Convert.ToBoolean(value, CultureInfo.InvariantCulture); } catch { return false; }
        }

        private static long LongValue(Dictionary<string, object> root, string key)
        {
            object value;
            if (root == null || !root.TryGetValue(key, out value) || value == null) return 0;
            try { return Convert.ToInt64(value, CultureInfo.InvariantCulture); } catch { return 0; }
        }

        private static string StringValue(Dictionary<string, object> root, string key)
        {
            object value;
            if (root == null || !root.TryGetValue(key, out value) || value == null) return string.Empty;
            return value as string ?? string.Empty;
        }

        private static IList ListValue(Dictionary<string, object> root, string key)
        {
            object value;
            if (root == null || !root.TryGetValue(key, out value)) return null;
            return value as IList;
        }

        internal static async Task<bool> InstallAsync()
        {
            if (IsBusy || IsChecking) return false;
            if (Latest == null)
            {
                if (!await CheckAsync().ConfigureAwait(false)) return false;
            }
            if (!UpdateAvailable)
            {
                Fail("no newer release");
                return false;
            }
            IsBusy = true;
            LastError = null;
            _cancel = new CancellationTokenSource();
            CancellationToken token = _cancel.Token;

            try
            {
                string root = Path.Combine(Path.GetTempPath(), "LaserSnaps", "update", Latest.Version);
                Directory.CreateDirectory(root);
                string package = Path.Combine(root, "package.zip");

                SetPhase("download", 0);
                Append("download: " + Latest.AssetName);
                string hash = await DownloadAsync(Latest.AssetUrl, package, Latest.Size, token).ConfigureAwait(false);

                SetPhase("verify", 100);
                string anchor = DigestHex(Latest.Digest);
                ChecksumOutcome checksum = ChecksumOutcome.None;
                if (Latest.ChecksumUrls != null && Latest.ChecksumUrls.Count > 0)
                {
                    checksum = await VerifyChecksumsAsync(Latest.ChecksumUrls, Latest.AssetName, hash, token).ConfigureAwait(false);
                }
                if (!string.IsNullOrEmpty(anchor))
                {
                    if (!string.Equals(anchor, hash, StringComparison.OrdinalIgnoreCase))
                    {
                        Fail("asset digest does not match");
                        return false;
                    }
                    Append("verify: digest sha256 " + hash);
                    if (checksum == ChecksumOutcome.Mismatch)
                    {
                        Fail("checksum does not match");
                        return false;
                    }
                    if (checksum == ChecksumOutcome.Match) Append("verify: checksum sha256 " + hash);
                }
                else if (checksum == ChecksumOutcome.Match)
                {
                    Append("verify: checksum sha256 " + hash);
                }
                else if (checksum == ChecksumOutcome.Mismatch)
                {
                    Fail("checksum does not match");
                    return false;
                }
                else
                {
                    Fail("no integrity anchor in release");
                    return false;
                }

                SetPhase("extract", 100);
                string staging = Path.Combine(root, "files");
                if (Directory.Exists(staging)) Directory.Delete(staging, true);
                Extract(package, staging);
                if (!File.Exists(Path.Combine(staging, "LaserSnaps.exe")))
                {
                    Fail("package does not contain the application");
                    return false;
                }
                Append("extract: " + CountFiles(staging) + " files");

                SetPhase("apply", 100);
                Append("apply: writing files");
                ApplyAndRestart(staging);
                return true;
            }
            catch (OperationCanceledException)
            {
                Fail("update cancelled");
                return false;
            }
            catch (Exception ex)
            {
                Fail(ex.Message);
                return false;
            }
            finally
            {
                IsBusy = false;
                _cancel = null;
                Notify();
            }
        }

        private static string FindHash(string manifest, string name)
        {
            if (string.IsNullOrEmpty(manifest) || string.IsNullOrEmpty(name)) return string.Empty;
            foreach (string raw in manifest.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                if (line[0] == '\uFEFF') line = line.Substring(1).TrimStart();
                if (line.Length == 0) continue;
                string hash;
                string file;
                if (!TryParseHashLine(line, out hash, out file)) continue;
                if (!string.Equals(file, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (hash.Length != 64) return string.Empty;
                return hash;
            }
            return string.Empty;
        }

        private static bool TryParseHashLine(string line, out string hash, out string file)
        {
            hash = string.Empty;
            file = string.Empty;
            if (line.StartsWith("SHA256", StringComparison.OrdinalIgnoreCase))
            {
                int index = 6;
                while (index < line.Length && char.IsWhiteSpace(line[index])) index++;
                if (index < line.Length && line[index] == '(')
                {
                    int close = line.IndexOf(')', index + 1);
                    if (close > index + 1)
                    {
                        int equals = line.IndexOf('=', close + 1);
                        if (equals > close)
                        {
                            hash = line.Substring(equals + 1).Trim();
                            file = line.Substring(index + 1, close - index - 1).Trim();
                            return hash.Length > 0 && file.Length > 0;
                        }
                    }
                }
            }
            int split = 0;
            while (split < line.Length && !char.IsWhiteSpace(line[split])) split++;
            if (split <= 0 || split >= line.Length) return false;
            hash = line.Substring(0, split).Trim();
            file = line.Substring(split).Trim();
            if (file.StartsWith("*", StringComparison.Ordinal)) file = file.Substring(1).Trim();
            return hash.Length > 0 && file.Length > 0;
        }

        private static string FindBareHash(string manifest)
        {
            if (string.IsNullOrEmpty(manifest)) return string.Empty;
            string value = manifest.Trim();
            if (value.Length > 0 && value[0] == '\uFEFF') value = value.Substring(1).Trim();
            if (value.Length != 64) return string.Empty;
            foreach (char c in value)
            {
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return string.Empty;
            }
            return value;
        }

        private static string UrlFileName(string url)
        {
            try
            {
                Uri uri;
                if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return string.Empty;
                string path = uri.AbsolutePath ?? string.Empty;
                int slash = path.LastIndexOf('/');
                string name = slash >= 0 ? path.Substring(slash + 1) : path;
                return Uri.UnescapeDataString(name);
            }
            catch { return string.Empty; }
        }

        private static bool IsBareHashManifest(string url, string assetName)
        {
            string fileName = UrlFileName(url);
            if (string.IsNullOrEmpty(fileName) || string.IsNullOrEmpty(assetName)) return false;
            string prefix = assetName + ".";
            if (!fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
            string suffix = fileName.Substring(prefix.Length).ToLowerInvariant();
            return suffix == "sha256"
                || suffix == "sha256sum"
                || suffix == "sha256sums"
                || suffix == "sha256.txt"
                || suffix == "sha256sums.txt";
        }

        private enum ChecksumOutcome
        {
            None,
            Match,
            Mismatch
        }

        private static async Task<ChecksumOutcome> VerifyChecksumsAsync(List<string> urls, string name, string hash, CancellationToken token)
        {
            bool mismatch = false;
            if (urls != null)
            {
                foreach (string url in urls)
                {
                    byte[] manifest;
                    try
                    {
                        manifest = await DownloadBytesAsync(url, MaxChecksumsBytes, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch { continue; }
                    if (manifest == null || manifest.Length == 0) continue;
                    string text = Encoding.UTF8.GetString(manifest);
                    string expected = FindHash(text, name);
                    if (string.IsNullOrEmpty(expected) && IsBareHashManifest(url, name))
                        expected = FindBareHash(text);
                    if (string.IsNullOrEmpty(expected)) continue;
                    if (string.Equals(expected, hash, StringComparison.OrdinalIgnoreCase)) return ChecksumOutcome.Match;
                    mismatch = true;
                }
            }
            return mismatch ? ChecksumOutcome.Mismatch : ChecksumOutcome.None;
        }

        private static bool IsSignatureName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string value = name.ToLowerInvariant();
            return value.EndsWith(".sig", StringComparison.Ordinal)
                || value.EndsWith(".asc", StringComparison.Ordinal)
                || value.EndsWith(".minisig", StringComparison.Ordinal);
        }

        private static bool IsChecksumName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string value = name.ToLowerInvariant();
            return value.IndexOf("sha256", StringComparison.Ordinal) >= 0
                || value.IndexOf("checksum", StringComparison.Ordinal) >= 0
                || value.IndexOf("hash", StringComparison.Ordinal) >= 0;
        }

        private static bool IsPackageName(string name)
        {
            return name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        }

        private static Dictionary<string, object> ChoosePackage(List<Dictionary<string, object>> candidates, string version)
        {
            if (candidates == null || candidates.Count == 0) return null;
            if (candidates.Count == 1) return candidates[0];
            Dictionary<string, object> match = null;
            if (!string.IsNullOrEmpty(version))
            {
                foreach (Dictionary<string, object> candidate in candidates)
                {
                    string name = StringValue(candidate, "name");
                    if (!ContainsVersion(name, version)) continue;
                    if (match != null) return null;
                    match = candidate;
                }
            }
            return match;
        }

        private static bool ContainsVersion(string name, string version)
        {
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(version)) return false;
            string normalized = name.Replace('_', '.').Replace('-', '.');
            int start = 0;
            while (start <= normalized.Length - version.Length)
            {
                int index = normalized.IndexOf(version, start, StringComparison.OrdinalIgnoreCase);
                if (index < 0) return false;
                int end = index + version.Length;
                bool left = index == 0 || !char.IsDigit(normalized[index - 1]);
                bool right = end >= normalized.Length || !char.IsDigit(normalized[end]);
                if (left && right) return true;
                start = index + 1;
            }
            return false;
        }

        private static string DigestHex(string digest)
        {
            if (string.IsNullOrEmpty(digest)) return string.Empty;
            string value = digest.Trim();
            string algorithm = "sha256";
            int colon = value.IndexOf(':');
            if (colon >= 0)
            {
                algorithm = value.Substring(0, colon).Trim();
                value = value.Substring(colon + 1).Trim();
            }
            if (!string.Equals(algorithm, "sha256", StringComparison.OrdinalIgnoreCase)) return string.Empty;
            if (value.Length != 64) return string.Empty;
            foreach (char c in value)
            {
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return string.Empty;
            }
            return value;
        }

        private static HttpClient Client
        {
            get
            {
                HttpClient client = _client;
                if (client != null) return client;
                var handler = new HttpClientHandler();
                handler.AllowAutoRedirect = false;
                handler.CheckCertificateRevocationList = true;
                handler.AutomaticDecompression = System.Net.DecompressionMethods.GZip | System.Net.DecompressionMethods.Deflate;
                handler.SslProtocols = SslProtocols.None;
                client = new HttpClient(handler, true);
                client.Timeout = TimeSpan.FromMinutes(10);
                _client = client;
                return client;
            }
        }

        private static bool IsAllowedUrl(string url)
        {
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri)) return false;
            if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.Ordinal)) return false;
            return AllowedHosts.Contains(uri.Host);
        }

        private static async Task<HttpResponseMessage> GetAsync(string url, CancellationToken token)
        {
            string current = url;
            for (int hop = 0; hop <= MaxRedirects; hop++)
            {
                if (!IsAllowedUrl(current)) throw new InvalidDataException("blocked host");
                var request = new HttpRequestMessage(HttpMethod.Get, current);
                request.Headers.UserAgent.ParseAdd("LaserSnaps-Updater/1.0");
                if (current.StartsWith(ApiBase + "/", StringComparison.Ordinal))
                {
                    request.Headers.Accept.ParseAdd("application/vnd.github+json");
                    request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
                }
                HttpResponseMessage response = await Client.SendAsync(
                    request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                int status = (int)response.StatusCode;
                if (status >= 300 && status < 400 && response.Headers.Location != null)
                {
                    Uri next = response.Headers.Location.IsAbsoluteUri
                        ? response.Headers.Location
                        : new Uri(new Uri(current), response.Headers.Location);
                    response.Dispose();
                    current = next.AbsoluteUri;
                    continue;
                }
                return response;
            }
            throw new InvalidDataException("too many redirects");
        }

        private static async Task<string> ReadTextAsync(HttpResponseMessage response, long max, CancellationToken token)
        {
            using (Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var memory = new MemoryStream())
            {
                var buffer = new byte[8192];
                long total = 0;
                while (true)
                {
                    int read = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false);
                    if (read <= 0) break;
                    total += read;
                    if (total > max) throw new InvalidDataException("response too large");
                    memory.Write(buffer, 0, read);
                }
                return Encoding.UTF8.GetString(memory.ToArray());
            }
        }

        private static async Task<byte[]> DownloadBytesAsync(string url, long max, CancellationToken token)
        {
            using (HttpResponseMessage response = await GetAsync(url, token).ConfigureAwait(false))
            {
                if (response.StatusCode != System.Net.HttpStatusCode.OK) throw new InvalidDataException("download failed");
                using (Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var memory = new MemoryStream())
                {
                    var buffer = new byte[8192];
                    long total = 0;
                    while (true)
                    {
                        int read = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false);
                        if (read <= 0) break;
                        total += read;
                        if (total > max) throw new InvalidDataException("download too large");
                        memory.Write(buffer, 0, read);
                    }
                    return memory.ToArray();
                }
            }
        }

        private static async Task<string> DownloadAsync(string url, string path, long hint, CancellationToken token)
        {
            using (HttpResponseMessage response = await GetAsync(url, token).ConfigureAwait(false))
            {
                if (response.StatusCode != System.Net.HttpStatusCode.OK) throw new InvalidDataException("download failed");
                long length = 0;
                if (response.Content.Headers.ContentLength.HasValue) length = response.Content.Headers.ContentLength.Value;
                if (length <= 0) length = hint;

                using (Stream stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                using (SHA256 sha = SHA256.Create())
                {
                    var buffer = new byte[81920];
                    long total = 0;
                    int read;
                    while ((read = await stream.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) > 0)
                    {
                        await file.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
                        sha.TransformBlock(buffer, 0, read, null, 0);
                        total += read;
                        if (total > MaxPackageBytes) throw new InvalidDataException("package too large");
                        int percent = 0;
                        if (length > 0) percent = (int)Math.Min(100, total * 100 / length);
                        SetPhase("download", percent);
                    }
                    sha.TransformFinalBlock(buffer, 0, 0);
                    return ToHex(sha.Hash);
                }
            }
        }

        private static string ToHex(byte[] value)
        {
            if (value == null) return string.Empty;
            var text = new StringBuilder(value.Length * 2);
            foreach (byte b in value) text.Append(b.ToString("x2", CultureInfo.InvariantCulture));
            return text.ToString();
        }

        private static void Extract(string package, string root)
        {
            Directory.CreateDirectory(root);
            string rootFull = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using (ZipArchive archive = ZipFile.OpenRead(package))
            {
                if (archive.Entries.Count > MaxEntries) throw new InvalidDataException("too many entries");
                long total = 0;
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    string name = entry.FullName.Replace('\\', '/');
                    ValidateEntry(name);
                    if (!IsAllowedEntry(name)) throw new InvalidDataException("unexpected file");
                    total += entry.Length;
                    if (total > MaxExtractedBytes) throw new InvalidDataException("archive too large");
                    string target = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
                    if (!target.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("path outside root");
                    string directory = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                    entry.ExtractToFile(target, true);
                }
            }
        }

        private static void ValidateEntry(string name)
        {
            if (string.IsNullOrEmpty(name)) throw new InvalidDataException("empty name");
            if (name[0] == '/' || name[0] == '\\') throw new InvalidDataException("absolute path");
            if (name.IndexOf(':') >= 0) throw new InvalidDataException("stream separator");
            if (name.IndexOf("..", StringComparison.Ordinal) >= 0) throw new InvalidDataException("parent segment");
            if (name.IndexOf('\0') >= 0) throw new InvalidDataException("invalid character");
            foreach (string segment in name.Split('/'))
            {
                if (segment.Length == 0) continue;
                if (segment.Length > 128) throw new InvalidDataException("segment too long");
                if (segment.EndsWith(" ", StringComparison.Ordinal) || segment.EndsWith(".", StringComparison.Ordinal))
                    throw new InvalidDataException("trailing character");
                if (IsReserved(segment)) throw new InvalidDataException("reserved name");
                foreach (char c in segment)
                {
                    if (c < 32) throw new InvalidDataException("control character");
                }
            }
        }

        private static bool IsReserved(string segment)
        {
            string name = segment;
            int dot = name.IndexOf('.');
            if (dot >= 0) name = name.Substring(0, dot);
            name = name.Trim().ToUpperInvariant();
            if (name == "CON" || name == "PRN" || name == "AUX" || name == "NUL") return true;
            if (name.Length == 4)
            {
                if (name.StartsWith("COM", StringComparison.Ordinal) || name.StartsWith("LPT", StringComparison.Ordinal))
                {
                    char digit = name[3];
                    if (digit >= '1' && digit <= '9') return true;
                }
            }
            return false;
        }

        private static bool IsAllowedEntry(string name)
        {
            if (name.IndexOf('/') < 0)
            {
                return string.Equals(name, "LaserSnaps.exe", StringComparison.Ordinal)
                    || string.Equals(name, "LICENSE.txt", StringComparison.Ordinal)
                    || string.Equals(name, "NOTICE.txt", StringComparison.Ordinal);
            }
            if (!name.StartsWith("Languages/", StringComparison.OrdinalIgnoreCase)) return false;
            string file = name.Substring("Languages/".Length);
            if (file.IndexOf('/') >= 0) return false;
            if (!file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return false;
            string code = Path.GetFileNameWithoutExtension(file);
            return IsLanguageCode(code);
        }

        private static bool IsLanguageCode(string code)
        {
            if (string.IsNullOrEmpty(code) || code.Length < 2 || code.Length > 8) return false;
            foreach (char c in code)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')
                    || (c >= '0' && c <= '9') || c == '-';
                if (!ok) return false;
            }
            return true;
        }

        private static int CountFiles(string root)
        {
            try { return Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length; }
            catch { return 0; }
        }

        private static void ApplyAndRestart(string staging)
        {
            var app = System.Windows.Application.Current;
            if (app == null) throw new InvalidOperationException("application is not running");

            Exception failure = null;
            app.Dispatcher.Invoke(new Action(() =>
            {
                string appDir = null;
                string exe = null;
                string old = null;
                string backupRoot = null;
                bool exeMoved = false;
                bool started = false;
                var backups = new List<KeyValuePair<string, string>>();
                var created = new List<string>();
                try
                {
                    appDir = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
                    if (!appDir.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal))
                        appDir += Path.DirectorySeparatorChar;
                    if (!Directory.Exists(appDir))
                        throw new DirectoryNotFoundException("application folder is missing");

                    string probe = Path.Combine(appDir, ".update-write-test");
                    using (var stream = new FileStream(probe, FileMode.Create, FileAccess.Write,
                        FileShare.None, 1, FileOptions.DeleteOnClose))
                    {
                        stream.WriteByte(0);
                    }

                    exe = Path.Combine(appDir, "LaserSnaps.exe");
                    if (!File.Exists(exe)) throw new FileNotFoundException("application file is missing");

                    old = exe + ".old";
                    backupRoot = Path.Combine(Path.GetTempPath(), "LaserSnaps", "update",
                        "backup-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(backupRoot);

                    string[] files = Directory.GetFiles(staging, "*", SearchOption.AllDirectories);
                    foreach (string source in files)
                    {
                        string relative = source.Substring(staging.Length).TrimStart(Path.DirectorySeparatorChar);
                        if (string.Equals(relative, "LaserSnaps.exe", StringComparison.OrdinalIgnoreCase)) continue;
                        string target = Path.GetFullPath(Path.Combine(appDir, relative));
                        if (!target.StartsWith(appDir, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("target outside application folder");
                        string directory = Path.GetDirectoryName(target);
                        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                        if (File.Exists(target))
                        {
                            string backup = Path.Combine(backupRoot, relative);
                            string backupDir = Path.GetDirectoryName(backup);
                            if (!string.IsNullOrEmpty(backupDir)) Directory.CreateDirectory(backupDir);
                            File.Copy(target, backup, true);
                            backups.Add(new KeyValuePair<string, string>(target, backup));
                        }
                        else
                        {
                            created.Add(target);
                        }
                        File.Copy(source, target, true);
                    }

                    if (File.Exists(old))
                    {
                        try { File.Delete(old); } catch { }
                    }
                    File.Move(exe, old);
                    exeMoved = true;
                    File.Copy(Path.Combine(staging, "LaserSnaps.exe"), exe, true);

                    try { App.ReleaseInstanceLock(); } catch { }
                    System.Diagnostics.Process.Start(exe);
                    started = true;
                    app.Shutdown();
                }
                catch (Exception ex)
                {
                    if (!started)
                    {
                        if (exeMoved && exe != null && old != null && File.Exists(old))
                        {
                            try
                            {
                                try { if (File.Exists(exe)) File.Delete(exe); } catch { }
                                File.Move(old, exe);
                            }
                            catch { }
                        }
                        for (int i = backups.Count - 1; i >= 0; i--)
                        {
                            try { File.Copy(backups[i].Value, backups[i].Key, true); } catch { }
                        }
                        for (int i = created.Count - 1; i >= 0; i--)
                        {
                            try { if (File.Exists(created[i])) File.Delete(created[i]); } catch { }
                        }
                    }
                    failure = ex;
                }
                finally
                {
                    if (!string.IsNullOrEmpty(backupRoot))
                    {
                        try { Directory.Delete(backupRoot, true); } catch { }
                    }
                }
            }));

            if (failure != null) throw failure;
        }

        private static void SetPhase(string phase, int percent)
        {
            int value = Math.Max(0, Math.Min(100, percent));
            if (string.Equals(Phase, phase, StringComparison.Ordinal) && Percent == value) return;
            Phase = phase;
            Percent = value;
            Notify();
        }

        private static void Fail(string message)
        {
            LastError = string.IsNullOrEmpty(message) ? "update failed" : message;
            Phase = "error";
            Percent = 0;
            Append("error: " + LastError);
            Notify();
        }

        private static void Append(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + (message ?? string.Empty);
            lock (Gate)
            {
                Lines.Add(line);
                if (Lines.Count > 400) Lines.RemoveRange(0, Lines.Count - 400);
            }
            try { DiagnosticLog.Info("update: " + message); } catch { }
            Notify();
        }

        private static void Notify()
        {
            EventHandler handler = Changed;
            if (handler == null) return;
            try
            {
                var app = System.Windows.Application.Current;
                if (app == null) return;
                app.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { handler(null, EventArgs.Empty); } catch { }
                }));
            }
            catch { }
        }
    }
}
