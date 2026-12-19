using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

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

static class Assets {
    public static Stream Open(string name) {
        return typeof(Assets).Assembly.GetManifestResourceStream(name);
    }
    public static string Text(string name) {
        using (var reader = new StreamReader(Open(name))) return reader.ReadToEnd();
    }
}
