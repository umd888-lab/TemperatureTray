namespace TemperatureTray
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Net;
    using System.Runtime.Serialization;
    using System.Runtime.Serialization.Json;
    using System.Security.Cryptography;

    // Checks the official GitHub repository for a newer release and downloads
    // its installer. The check is an ordinary HTTPS request; no data about the
    // computer is sent. Only the version comparison and the file download live
    // here - all windows are in UpdateDialogs.cs.
    public static class UpdateService
    {
        public const string Repository = "umd888-lab/TemperatureTray";
        public const string ApiUrl =
            "https://api.github.com/repos/umd888-lab/TemperatureTray/releases/latest";
        public const string AssetName = "TemperatureTray-Setup.exe";

        [DataContract]
        private sealed class ReleaseDto
        {
            [DataMember(Name = "tag_name")]
            public string TagName { get; set; }

            [DataMember(Name = "html_url")]
            public string HtmlUrl { get; set; }

            [DataMember(Name = "assets")]
            public AssetDto[] Assets { get; set; }
        }

        [DataContract]
        private sealed class AssetDto
        {
            [DataMember(Name = "name")]
            public string Name { get; set; }

            [DataMember(Name = "browser_download_url")]
            public string BrowserDownloadUrl { get; set; }

            [DataMember(Name = "size")]
            public long Size { get; set; }

            [DataMember(Name = "digest")]
            public string Digest { get; set; }
        }

        public sealed class UpdateInfo
        {
            public Version LatestVersion;
            public string VersionString;
            public string TagName;
            public string DownloadUrl;
            public string Digest;
            public long Size;
            public string ReleaseUrl;
        }

        public sealed class UpdateCheckResult
        {
            public UpdateInfo Update;
            public bool NoRelease;
            public string Error;

            public bool HasUpdate { get { return Update != null; } }
        }

        // A relative asset link is not expected from GitHub, but checking the
        // scheme keeps the updater from ever using a plain HTTP URL.
        private static void UseTls12()
        {
            try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072; }
            catch { }
        }

        public static UpdateCheckResult CheckForUpdate(string currentVersion)
        {
            return CheckForUpdate(currentVersion, ApiUrl);
        }

        public static UpdateCheckResult CheckForUpdate(string currentVersion, string apiUrl)
        {
            UpdateCheckResult result = new UpdateCheckResult();
            try
            {
                Version current = ParseVersion(currentVersion);
                if (current == null)
                {
                    result.Error = "The current version is not valid.";
                    return result;
                }

                UseTls12();
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(apiUrl);
                request.Method = "GET";
                request.UserAgent = "TemperatureTray/" + currentVersion;
                request.Accept = "application/vnd.github+json";
                request.Headers["X-GitHub-Api-Version"] = "2022-11-28";
                request.Timeout = 10000;
                request.ReadWriteTimeout = 10000;
                request.AutomaticDecompression = DecompressionMethods.GZip |
                    DecompressionMethods.Deflate;

                ReleaseDto release;
                try
                {
                    using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                    using (Stream stream = response.GetResponseStream())
                    {
                        DataContractJsonSerializer serializer =
                            new DataContractJsonSerializer(typeof(ReleaseDto));
                        release = (ReleaseDto)serializer.ReadObject(stream);
                    }
                }
                catch (WebException ex)
                {
                    HttpWebResponse response = ex.Response as HttpWebResponse;
                    if (response != null && response.StatusCode == HttpStatusCode.NotFound)
                    {
                        result.NoRelease = true;
                        return result;
                    }
                    result.Error = DescribeWebError(ex);
                    return result;
                }

                if (release == null || string.IsNullOrEmpty(release.TagName))
                {
                    result.Error = "The release has no version tag.";
                    return result;
                }
                Version latest = ParseVersion(release.TagName);
                if (latest == null)
                {
                    result.Error = "The release has an invalid version tag: " + release.TagName;
                    return result;
                }
                if (latest.CompareTo(current) <= 0)
                {
                    return result;
                }

                AssetDto installer = null;
                if (release.Assets != null)
                {
                    foreach (AssetDto asset in release.Assets)
                    {
                        if (asset != null && string.Equals(asset.Name, AssetName,
                                StringComparison.OrdinalIgnoreCase))
                        {
                            installer = asset;
                            break;
                        }
                    }
                }
                if (installer == null || string.IsNullOrEmpty(installer.BrowserDownloadUrl))
                {
                    result.Error = "The release has no " + AssetName + " asset.";
                    return result;
                }
                Uri url;
                if (!Uri.TryCreate(installer.BrowserDownloadUrl, UriKind.Absolute, out url) ||
                    !string.Equals(url.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                {
                    result.Error = "The installer link is not HTTPS.";
                    return result;
                }

                UpdateInfo update = new UpdateInfo();
                update.LatestVersion = latest;
                update.VersionString = FormatVersion(latest);
                update.TagName = release.TagName;
                update.DownloadUrl = installer.BrowserDownloadUrl;
                update.Digest = installer.Digest;
                update.Size = installer.Size;
                update.ReleaseUrl = release.HtmlUrl;
                result.Update = update;
                return result;
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
                return result;
            }
        }

        // Downloads the installer into a per-user temporary folder and checks
        // what the repository says about it: the size, the sha256 digest (when
        // GitHub provides one) and the version inside the file. The file is
        // only returned when all available checks pass.
        public static string DownloadInstaller(UpdateInfo update)
        {
            return DownloadInstaller(update,
                Path.Combine(Path.GetTempPath(), "TemperatureTray-update"));
        }

        public static string DownloadInstaller(UpdateInfo update, string folder)
        {
            if (update == null) { throw new ArgumentNullException("update"); }
            if (string.IsNullOrEmpty(folder)) { throw new ArgumentNullException("folder"); }
            Directory.CreateDirectory(folder);
            string final = Path.Combine(folder,
                "TemperatureTray-Setup-" + update.VersionString + ".exe");
            string part = final + ".part";

            UseTls12();
            try
            {
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(update.DownloadUrl);
                request.Method = "GET";
                request.UserAgent = "TemperatureTray/" + update.VersionString;
                request.AllowAutoRedirect = true;
                request.Timeout = 15000;
                request.ReadWriteTimeout = 60000;

                using (HttpWebResponse response = (HttpWebResponse)request.GetResponse())
                using (Stream input = response.GetResponseStream())
                using (FileStream output = new FileStream(part, FileMode.Create,
                           FileAccess.Write, FileShare.None))
                {
                    byte[] buffer = new byte[81920];
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        output.Write(buffer, 0, read);
                    }
                }

                long length = new FileInfo(part).Length;
                if (update.Size > 0 && length != update.Size)
                {
                    throw new Exception("The installer size does not match the release.");
                }
                VerifyDigest(part, update.Digest);
                VerifyProductVersion(part, update.LatestVersion);
                if (File.Exists(final)) { File.Delete(final); }
                File.Move(part, final);
                return final;
            }
            catch
            {
                try { if (File.Exists(part)) { File.Delete(part); } } catch { }
                throw;
            }
        }

        // Runs the installer in its silent worker mode. The worker replaces
        // the files, stops this copy and starts the new one; that is why this
        // method does not wait for it.
        public static void StartInstaller(string installer, string target, string dataFolder,
            string language)
        {
            if (string.IsNullOrEmpty(installer) || !File.Exists(installer))
            {
                throw new Exception("The downloaded installer is missing.");
            }
            string result = Path.Combine(Path.GetTempPath(),
                "TemperatureTray-update-" + DateTime.UtcNow.Ticks + ".txt");
            string arguments = "--mode=install --target=" + Quote(target) +
                " --data=" + Quote(dataFolder) +
                " --language=" + Quote(language) +
                " --result=" + Quote(result);

            ProcessStartInfo info = new ProcessStartInfo();
            info.FileName = installer;
            info.Arguments = arguments;
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.WorkingDirectory = Path.GetDirectoryName(installer);
            Process.Start(info);
        }

        private static void VerifyDigest(string path, string digest)
        {
            if (string.IsNullOrEmpty(digest)) { return; }
            string expected = digest.Trim();
            if (expected.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                expected = expected.Substring(7);
            }
            if (expected.Length != 64) { return; }
            using (SHA256 sha = SHA256.Create())
            using (FileStream file = File.OpenRead(path))
            {
                byte[] hash = sha.ComputeHash(file);
                string actual = BitConverter.ToString(hash).Replace("-", "");
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                {
                    throw new Exception("The installer checksum does not match the release.");
                }
            }
        }

        private static void VerifyProductVersion(string path, Version expected)
        {
            string product = null;
            try
            {
                product = FileVersionInfo.GetVersionInfo(path).ProductVersion;
            }
            catch { }
            Version actual = ParseVersion(product);
            if (actual == null || actual.CompareTo(expected) != 0)
            {
                throw new Exception("The downloaded installer has the wrong version.");
            }
        }

        private static Version ParseVersion(string text)
        {
            if (string.IsNullOrEmpty(text)) { return null; }
            text = text.Trim();
            if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            {
                text = text.Substring(1);
            }
            int end = text.IndexOfAny(new char[] { '-', '+' });
            if (end >= 0) { text = text.Substring(0, end); }
            Version version;
            if (!Version.TryParse(text, out version)) { return null; }
            return new Version(version.Major, version.Minor,
                version.Build < 0 ? 0 : version.Build);
        }

        private static string FormatVersion(Version version)
        {
            return version.Major + "." + version.Minor + "." + version.Build;
        }

        private static string Quote(string value)
        {
            if (value == null) { return "\"\""; }
            return "\"" + value + "\"";
        }

        private static string DescribeWebError(WebException ex)
        {
            HttpWebResponse response = ex.Response as HttpWebResponse;
            if (response != null)
            {
                return "HTTP " + (int)response.StatusCode + " " + response.StatusDescription;
            }
            return ex.Message;
        }
    }
}
