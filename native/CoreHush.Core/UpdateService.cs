using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CoreHush.Core
{
    public static class UpdateService
    {
        public const string CurrentVersion = "2.5.4";
        public const string DefaultApiUrl = "https://api.github.com/repos/smitlad01/CoreHush/releases/latest";

        static UpdateService()
        {
            // Required on .NET Framework 4.x for GitHub API TLS 1.2
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            }
            catch { }
        }

        public static string GetApiUrl()
        {
            string env = Environment.GetEnvironmentVariable("EH_UPDATE_API_URL");
            return string.IsNullOrEmpty(env) ? DefaultApiUrl : env;
        }

        public static bool IsAllowedUpdateUrl(string rawUrl)
        {
            Uri parsed;
            if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out parsed)) return false;

            string env = Environment.GetEnvironmentVariable("EH_UPDATE_API_URL");
            if (!string.IsNullOrEmpty(env))
            {
                Uri envUri;
                if (Uri.TryCreate(env, UriKind.Absolute, out envUri) &&
                    string.Equals(parsed.Scheme, envUri.Scheme, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(parsed.Authority, envUri.Authority, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            if (!string.Equals(parsed.Scheme, "https", StringComparison.OrdinalIgnoreCase)) return false;
            string host = (parsed.Host ?? "").ToLowerInvariant();
            return host == "github.com" ||
                   host.EndsWith(".github.com", StringComparison.Ordinal) ||
                   host == "githubusercontent.com" ||
                   host.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
        }

        public static int CompareSemVer(string v1, string v2)
        {
            int[] p1 = ParseSemVerParts(v1);
            int[] p2 = ParseSemVerParts(v2);
            for (int i = 0; i < 3; i++)
            {
                if (p1[i] > p2[i]) return 1;
                if (p1[i] < p2[i]) return -1;
            }
            return 0;
        }

        private static int[] ParseSemVerParts(string v)
        {
            int[] parts = new int[3];
            string clean = (v ?? "0.0.0").Trim();
            if (clean.StartsWith("v", StringComparison.OrdinalIgnoreCase)) clean = clean.Substring(1);
            string[] split = clean.Split('.');
            for (int i = 0; i < 3 && i < split.Length; i++)
            {
                int n;
                int.TryParse(split[i], out n);
                parts[i] = n;
            }
            return parts;
        }

        public static string ParseSha256Hex(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            Match m = Regex.Match(raw, @"\b([a-f0-9]{64})\b", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
        }

        public static string ComputeFileSha256(string filePath)
        {
            using (SHA256 sha = SHA256.Create())
            using (FileStream fs = File.OpenRead(filePath))
            {
                byte[] hash = sha.ComputeHash(fs);
                StringBuilder sb = new StringBuilder(hash.Length * 2);
                for (int i = 0; i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        public static UpdateCheckResult CheckForUpdates()
        {
            UpdateCheckResult res = new UpdateCheckResult();
            res.LatestVersion = CurrentVersion;

            string apiUrl = GetApiUrl();
            if (!IsAllowedUpdateUrl(apiUrl))
            {
                res.Error = "Disallowed update API URL";
                return res;
            }

            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(apiUrl);
                req.Method = "GET";
                req.Timeout = 4000;
                req.ReadWriteTimeout = 4000;
                req.UserAgent = "CoreHush-Updater/" + CurrentVersion;
                req.Accept = "application/vnd.github.v3+json";

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream stream = resp.GetResponseStream())
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    string body = reader.ReadToEnd();
                    JavaScriptSerializer ser = new JavaScriptSerializer();
                    Dictionary<string, object> release = ser.Deserialize<Dictionary<string, object>>(body);
                    if (release == null) return res;

                    object tagObj = release.ContainsKey("tag_name") ? release["tag_name"] : (release.ContainsKey("name") ? release["name"] : "");
                    string tag = tagObj != null ? tagObj.ToString() : "";
                    Match m = Regex.Match(tag, @"v?(\d+\.\d+\.\d+)");
                    if (!m.Success)
                    {
                        res.LatestVersion = "unknown";
                        res.Error = "Non-SemVer release tag";
                        return res;
                    }

                    string latestVer = m.Groups[1].Value;
                    res.LatestVersion = latestVer;
                    res.UpdateAvailable = CompareSemVer(latestVer, CurrentVersion) > 0;
                    res.ReleaseNotes = release.ContainsKey("body") && release["body"] != null ? release["body"].ToString() : "";

                    if (release.ContainsKey("assets") && release["assets"] is IEnumerable && !(release["assets"] is string))
                    {
                        foreach (object assetObj in (IEnumerable)release["assets"])
                        {
                            Dictionary<string, object> asset = assetObj as Dictionary<string, object>;
                            if (asset == null) continue;
                            string name = asset.ContainsKey("name") && asset["name"] != null ? asset["name"].ToString() : "";
                            string dlUrl = asset.ContainsKey("browser_download_url") && asset["browser_download_url"] != null
                                ? asset["browser_download_url"].ToString()
                                : (asset.ContainsKey("url") && asset["url"] != null ? asset["url"].ToString() : "");

                            if (Regex.IsMatch(name, @"CoreHush_Setup.*\.exe$", RegexOptions.IgnoreCase) && IsAllowedUpdateUrl(dlUrl))
                            {
                                res.DownloadUrl = dlUrl;
                                if (asset.ContainsKey("digest") && asset["digest"] != null)
                                {
                                    res.ExpectedSha256 = ParseSha256Hex(asset["digest"].ToString());
                                }
                            }
                            else if (Regex.IsMatch(name, @"\.sha256$", RegexOptions.IgnoreCase) && IsAllowedUpdateUrl(dlUrl))
                            {
                                res.ChecksumUrl = dlUrl;
                            }
                        }
                    }
                    return res;
                }
            }
            catch (Exception ex)
            {
                res.Error = ex.Message;
                return res;
            }
        }

        public static UpdateDownloadResult DownloadAndVerify(UpdateCheckResult check, Action<int> onProgress)
        {
            UpdateDownloadResult res = new UpdateDownloadResult();
            if (check == null || string.IsNullOrEmpty(check.DownloadUrl) || !IsAllowedUpdateUrl(check.DownloadUrl))
            {
                res.Error = "No valid update download URL available.";
                return res;
            }

            string expected = check.ExpectedSha256;
            if (string.IsNullOrEmpty(expected) && !string.IsNullOrEmpty(check.ChecksumUrl))
            {
                expected = ParseSha256Hex(FetchTextWithRedirects(check.ChecksumUrl, 5));
            }
            if (string.IsNullOrEmpty(expected))
            {
                res.Error = "Couldn't verify the download, so it wasn't installed.";
                return res;
            }

            string tempFile = Path.Combine(Path.GetTempPath(), "CoreHush_Setup_Latest.exe");
            try
            {
                DownloadFileWithRedirects(check.DownloadUrl, tempFile, 5, onProgress);
                string actual = ComputeFileSha256(tempFile);
                if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(tempFile); } catch { }
                    res.Error = "Couldn't verify the download, so it wasn't installed.";
                    return res;
                }
                res.Success = true;
                res.Verified = true;
                res.FilePath = tempFile;
                return res;
            }
            catch (Exception ex)
            {
                try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
                res.Error = ex.Message;
                return res;
            }
        }

        private static string FetchTextWithRedirects(string url, int maxRedirects)
        {
            string current = url;
            for (int r = 0; r <= maxRedirects; r++)
            {
                if (!IsAllowedUpdateUrl(current)) throw new InvalidOperationException("Disallowed checksum URL");
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(current);
                req.AllowAutoRedirect = false;
                req.Timeout = 10000;
                req.UserAgent = "CoreHush-Updater/" + CurrentVersion;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    int code = (int)resp.StatusCode;
                    if (code >= 300 && code < 400)
                    {
                        string loc = resp.Headers["Location"];
                        if (string.IsNullOrEmpty(loc)) throw new InvalidOperationException("Empty redirect");
                        current = new Uri(new Uri(current), loc).AbsoluteUri;
                        continue;
                    }
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        return sr.ReadToEnd();
                    }
                }
            }
            throw new InvalidOperationException("Too many redirects");
        }

        private static void DownloadFileWithRedirects(string url, string destPath, int maxRedirects, Action<int> onProgress)
        {
            string current = url;
            for (int r = 0; r <= maxRedirects; r++)
            {
                if (!IsAllowedUpdateUrl(current)) throw new InvalidOperationException("Disallowed download URL");
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(current);
                req.AllowAutoRedirect = false;
                req.Timeout = 15000;
                req.ReadWriteTimeout = 15000;
                req.UserAgent = "CoreHush-Updater/" + CurrentVersion;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    int code = (int)resp.StatusCode;
                    if (code >= 300 && code < 400)
                    {
                        string loc = resp.Headers["Location"];
                        if (string.IsNullOrEmpty(loc)) throw new InvalidOperationException("Empty redirect");
                        current = new Uri(new Uri(current), loc).AbsoluteUri;
                        continue;
                    }
                    long total = resp.ContentLength;
                    long received = 0;
                    byte[] buffer = new byte[16384];
                    using (Stream rs = resp.GetResponseStream())
                    using (FileStream fs = File.Create(destPath))
                    {
                        int read;
                        while ((read = rs.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            fs.Write(buffer, 0, read);
                            received += read;
                            if (onProgress != null && total > 0)
                            {
                                onProgress((int)Math.Min(99, (received * 100L) / total));
                            }
                        }
                    }
                    if (onProgress != null) onProgress(100);
                    return;
                }
            }
            throw new InvalidOperationException("Too many redirects");
        }
    }
}
