using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

/// <summary>A published version and its installer.</summary>
sealed class Release {
    public Version Version;
    public string Tag, Repo, FileName, Sha256;
    public long Size;
}

static class Versions {
    /// <summary>Missing parts count as zero: "21.17" and "21.17.0.0" are the same version.</summary>
    public static bool TryParse(string text, out Version version) {
        version = null;
        if (text == null || !Regex.IsMatch(text, @"\A[0-9]{1,9}(\.[0-9]{1,9}){1,3}\z")) return false;
        var parts = text.Split('.').Select(int.Parse).Concat(new[] { 0, 0 }).Take(4).ToArray();
        version = new Version(parts[0], parts[1], parts[2], parts.Length > 3 ? parts[3] : 0);
        return true;
    }
    public static string Show(Version version) {
        return version.Revision > 0 ? version.ToString(4) : version.Build > 0 ? version.ToString(3) : version.ToString(2);
    }
}

/// <summary>Everything the launcher asks GitHub. Only repositories of this one account are ever contacted.</summary>
class GitHub {
    public const string Owner = "1600miai-cmyk";
    public const string LauncherRepo = "rare-launcher";
    public const string LauncherInstaller = "RareLauncher-Setup.exe";
    const long MaxInstaller = 1024L * 1024 * 1024;
    const int MaxText = 4 * 1024 * 1024;
    const int TimeoutMs = 30000;

    sealed class ApiAsset {
        public string name { get; set; }
        public string digest { get; set; }
        public long size { get; set; }
    }
    sealed class ApiRelease {
        public string tag_name { get; set; }
        public List<ApiAsset> assets { get; set; }
    }

    static HttpWebRequest Request(string url) {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var request = WebRequest.CreateHttp(url);
        request.UserAgent = "RareLauncher";
        request.Timeout = request.ReadWriteTimeout = TimeoutMs;
        return request;
    }

    static byte[] Fetch(string url, string accept) {
        var request = Request(url);
        if (accept != null) request.Accept = accept;
        request.AllowAutoRedirect = false;
        using (var response = (HttpWebResponse)request.GetResponse())
        using (var input = response.GetResponseStream())
        using (var output = new MemoryStream()) {
            if (response.StatusCode != HttpStatusCode.OK) throw new WebException("Unexpected answer from GitHub.");
            var buffer = new byte[81920];
            int count;
            while ((count = input.Read(buffer, 0, buffer.Length)) > 0) {
                if (output.Length + count > MaxText) throw new InvalidDataException("Unexpected answer from GitHub.");
                output.Write(buffer, 0, count);
            }
            return output.ToArray();
        }
    }

    static string Raw(string file) {
        return "https://raw.githubusercontent.com/" + Owner + "/" + LauncherRepo + "/main/" + file;
    }

    public virtual string CatalogText() {
        return System.Text.Encoding.UTF8.GetString(Fetch(Raw("catalog.json"), null)).TrimStart('\uFEFF');
    }

    public virtual byte[] Icon(AppEntry app) {
        return Fetch(Raw("icons/" + app.id + ".png"), null);
    }

    /// <summary>The latest release, or null when the repository has not published one.</summary>
    public virtual Release Latest(string repo, string installer) {
        try {
            var json = Fetch("https://api.github.com/repos/" + Owner + "/" + repo + "/releases/latest", "application/vnd.github+json");
            return ParseRelease(System.Text.Encoding.UTF8.GetString(json), repo, installer);
        } catch (WebException e) {
            var response = e.Response as HttpWebResponse;
            if (response != null && response.StatusCode == HttpStatusCode.NotFound) return null;
            throw;
        }
    }

    public static Release ParseRelease(string json, string repo, string installer) {
        var release = new JavaScriptSerializer { MaxJsonLength = MaxText }.Deserialize<ApiRelease>(json);
        Version version;
        if (release == null || release.tag_name == null || !release.tag_name.StartsWith("v", StringComparison.Ordinal) ||
            !Versions.TryParse(release.tag_name.Substring(1), out version))
            throw new InvalidDataException("Unknown release version.");
        string file = installer.Replace("{version}", release.tag_name.Substring(1));
        var asset = (release.assets ?? new List<ApiAsset>()).FirstOrDefault(a => a.name == file);
        if (asset == null) throw new InvalidDataException("This release has no installer.");
        if (asset.size <= 0 || asset.size > MaxInstaller || asset.digest == null ||
            !Regex.IsMatch(asset.digest, @"\Asha256:[0-9a-fA-F]{64}\z"))
            throw new InvalidDataException("This installer cannot be verified.");
        return new Release {
            Version = version, Tag = release.tag_name, Repo = repo, FileName = file,
            Size = asset.size, Sha256 = asset.digest.Substring("sha256:".Length)
        };
    }

    public virtual InstallerFile Download(Release release, IProgress<int> progress, CancellationToken token) {
        var request = Request("https://github.com/" + Owner + "/" + release.Repo + "/releases/download/" + release.Tag + "/" + release.FileName);
        using (token.Register(request.Abort)) {
            try {
                using (var response = request.GetResponse()) {
                    if (!IsGitHub(response.ResponseUri)) throw new InvalidDataException("Unexpected download address.");
                    using (var input = response.GetResponseStream())
                        return InstallerFile.Receive(input, release, progress, token);
                }
            } catch (Exception) {
                token.ThrowIfCancellationRequested();   // an aborted request is a cancel, not a failure
                throw;
            }
        }
    }

    public static bool IsGitHub(Uri uri) {
        return uri.Scheme == "https" && (uri.Host == "github.com" ||
            uri.Host.EndsWith(".githubusercontent.com", StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>A downloaded installer whose size and SHA-256 match the release. Nothing can change the file until Dispose.</summary>
sealed class InstallerFile : IDisposable {
    const string FolderPrefix = "RareLauncher-";
    public string FilePath { get; private set; }
    FileStream locked;
    bool keep;

    public static InstallerFile Receive(Stream input, Release release, IProgress<int> progress, CancellationToken token) {
        var file = new InstallerFile {
            FilePath = Path.Combine(Path.GetTempPath(), FolderPrefix + Guid.NewGuid().ToString("N"), release.FileName)
        };
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(file.FilePath));
            file.Write(input, release.Size, progress, token);
            file.Verify(release.Sha256);
            return file;
        } catch {
            file.Dispose();
            throw;
        }
    }

    void Write(Stream input, long size, IProgress<int> progress, CancellationToken token) {
        using (var output = new FileStream(FilePath, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
            var buffer = new byte[81920];
            int count, last = -1;
            while ((count = input.Read(buffer, 0, buffer.Length)) > 0) {
                token.ThrowIfCancellationRequested();
                if (output.Position + count > size) throw new InvalidDataException("Unexpected installer size.");
                output.Write(buffer, 0, count);
                int percent = (int)(100 * output.Position / size);
                if (percent != last) progress.Report(percent);
                last = percent;
            }
            if (output.Position != size) throw new InvalidDataException("The download is incomplete.");
        }
    }

    void Verify(string sha256) {
        locked = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using (var hash = SHA256.Create()) {
            string actual = BitConverter.ToString(hash.ComputeHash(locked)).Replace("-", "");
            if (!String.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The installer does not match the one on GitHub.");
        }
    }

    /// <summary>Leaves the file for an installer that outlives the launcher. CleanOld removes it later.</summary>
    public void Keep() { keep = true; }

    public void Dispose() {
        if (locked != null) locked.Dispose();
        if (!keep) TryDelete(Path.GetDirectoryName(FilePath));
    }

    public static void CleanOld() {
        foreach (string folder in Directory.GetDirectories(Path.GetTempPath(), FolderPrefix + "*"))
            if (Regex.IsMatch(Path.GetFileName(folder), @"\ARareLauncher-[0-9a-f]{32}\z")) TryDelete(folder);
    }

    static void TryDelete(string folder) {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
        catch (IOException) { }                    // still in use: the next start tries again
        catch (UnauthorizedAccessException) { }
    }
}
