using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

/// <summary>One app offered by the launcher, as written in catalog.json.</summary>
sealed class AppEntry {
    public string id { get; set; }
    public string name { get; set; }
    /// <summary>Optional: the folded section the app belongs to. Without it, the app is always visible.</summary>
    public string section { get; set; }
    public string repo { get; set; }
    public string installer { get; set; }
    public string type { get; set; }
    public string uninstallKey { get; set; }
    public string exe { get; set; }
    /// <summary>Optional: the oldest Windows build the app works on, for example 17763. Zero means any.</summary>
    public int windows { get; set; }
    /// <summary>Optional: for an app that keeps working near the clock without a window, the option that starts it that way.</summary>
    public string background { get; set; }

    const int Windows11 = 22000;

    /// <summary>Why this Windows cannot run the app, or null when it can.</summary>
    public string Refusal(int build) {
        if (build >= windows) return null;
        return name + " needs " + (windows >= Windows11 ? "Windows 11." : "a newer version of Windows 10. Run Windows Update, then try again.");
    }
}

/// <summary>
/// The list of apps. GitHub has the current one, so a new app appears without a new launcher.
/// Offline, the last list received is used, then the one built into the launcher.
/// </summary>
static class Catalog {
    sealed class Document {
        public int revision { get; set; }
        public List<AppEntry> apps { get; set; }
    }

    internal static string CacheFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RareLauncher", "catalog.json");

    public static List<AppEntry> Parse(string json) {
        var document = new JavaScriptSerializer().Deserialize<Document>(json);
        if (document == null || document.apps == null || document.apps.Count == 0)
            throw new InvalidDataException("The app list is empty.");
        foreach (var app in document.apps) Validate(app);
        if (document.apps.Select(a => a.id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != document.apps.Count)
            throw new InvalidDataException("Two apps share the same id.");
        return document.apps;
    }

    /// <summary>A list older than the one built into this launcher would hide the apps it was released with.</summary>
    public static bool IsOutdated(string json) {
        return Revision(json) < Revision(Assets.Text("catalog.json"));
    }

    static int Revision(string json) {
        return new JavaScriptSerializer().Deserialize<Document>(json).revision;
    }

    // These values end up in URLs, file paths and registry paths: only plain names get through.
    static void Validate(AppEntry app) {
        if (app == null) throw new InvalidDataException("Empty app entry.");
        Require(app.id, @"\A[a-z0-9][a-z0-9-]{0,63}\z", "id");
        Require(app.name, @"\A[^\x00-\x1f]{1,60}\z", "name");
        if (app.section != null) Require(app.section, @"\A[^\x00-\x1f]{1,40}\z", "section");
        Require(app.repo, @"\A[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z", "repo");
        Require(app.installer, @"\A[A-Za-z0-9][A-Za-z0-9._-]*(\{version\})?[A-Za-z0-9._-]*\.exe\z", "installer");
        Require(app.type, @"\A(nsis|inno)\z", "type");
        Require(app.uninstallKey, @"\A[A-Za-z0-9{][A-Za-z0-9 ._{}-]{0,127}\z", "uninstallKey");
        if (app.background != null) Require(app.background, @"\A--[a-z][a-z-]{0,39}\z", "background");
        Require(app.exe, @"\A[A-Za-z0-9][A-Za-z0-9 ._-]*\.exe\z", "exe");
    }

    static void Require(string value, string pattern, string field) {
        if (value == null || !Regex.IsMatch(value, pattern))
            throw new InvalidDataException("Invalid \"" + field + "\" in the app list.");
    }

    public static List<AppEntry> Local() {
        try {
            string saved = File.Exists(CacheFile) ? File.ReadAllText(CacheFile) : null;
            if (saved != null && !IsOutdated(saved)) return Parse(saved);
        } catch (Exception e) {
            if (!IsDataError(e)) throw;
            // An unreadable copy is replaced at the next successful check.
        }
        return Parse(Assets.Text("catalog.json"));
    }

    public static void Save(string json) {
        try {
            Directory.CreateDirectory(Path.GetDirectoryName(CacheFile));
            File.WriteAllText(CacheFile, json);
        } catch (Exception e) {
            if (!IsDataError(e)) throw;
            // The copy only helps offline: the list in use is already up to date.
        }
    }

    static bool IsDataError(Exception e) {
        return e is IOException || e is UnauthorizedAccessException || e is InvalidDataException ||
            e is ArgumentException || e is InvalidOperationException;
    }
}
