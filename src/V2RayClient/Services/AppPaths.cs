using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;

namespace V2RayClient.Services;

public static class AppPaths
{
    public static string DataDir
    {
        get
        {
            var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var dir = Path.Combine(baseDir, "V2RayClient");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string BinDir
    {
        get
        {
            var dir = Path.Combine(DataDir, "bin");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string ConfigDir
    {
        get
        {
            var dir = Path.Combine(DataDir, "configs");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string WebViewDataDir
    {
        get
        {
            var dir = Path.Combine(DataDir, "WebView2");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string StateFile => Path.Combine(DataDir, "state.json");
    public static string ActiveConfigFile => Path.Combine(ConfigDir, "active-singbox.json");
    public static string SingBoxExe => Path.Combine(BinDir, "sing-box.exe");
    public static string ExtractedManifestFile => Path.Combine(BinDir, "core-manifest.txt");

    public static (bool Ready, string Version, string Error) EnsureEmbeddedCoreExtracted()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            var embeddedManifest = ReadEmbeddedText(asm, "core-manifest.txt") ?? "";
            var embeddedVersion = ParseManifestValue(embeddedManifest, "version", "1.14.7");
            var embeddedSha = ParseManifestValue(embeddedManifest, "sha256", "");

            if (File.Exists(SingBoxExe) && File.Exists(ExtractedManifestFile))
            {
                var currentManifest = File.ReadAllText(ExtractedManifestFile);
                var currentSha = ParseManifestValue(currentManifest, "sha256", "");
                if (!string.IsNullOrWhiteSpace(embeddedSha) &&
                    string.Equals(currentSha, embeddedSha, StringComparison.OrdinalIgnoreCase))
                {
                    return (true, embeddedVersion, "");
                }
            }

            var zipResName = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("sing-box-win.zip", StringComparison.OrdinalIgnoreCase));

            if (zipResName == null)
            {
                return File.Exists(SingBoxExe)
                    ? (true, embeddedVersion, "")
                    : (false, "", "Embedded sing-box core resource not found.");
            }

            using var resStream = asm.GetManifestResourceStream(zipResName)!;
            using var archive = new ZipArchive(resStream, ZipArchiveMode.Read);
            foreach (var entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name))
                    continue; // directory entry

                var destPath = Path.Combine(BinDir, entry.Name);
                var tempPath = destPath + ".tmp";
                entry.ExtractToFile(tempPath, overwrite: true);
                File.Move(tempPath, destPath, overwrite: true);
            }

            if (!string.IsNullOrWhiteSpace(embeddedManifest))
            {
                File.WriteAllText(ExtractedManifestFile, embeddedManifest);
            }

            return (File.Exists(SingBoxExe), embeddedVersion, File.Exists(SingBoxExe) ? "" : "sing-box.exe missing after extraction.");
        }
        catch (Exception ex)
        {
            if (File.Exists(SingBoxExe))
                return (true, "1.14.x", "");
            return (false, "", $"Failed to extract proxy core: {ex.Message}");
        }
    }

    public static Stream? OpenEmbeddedUiAsset(string relativePath)
    {
        var asm = Assembly.GetExecutingAssembly();
        var normalized = relativePath.TrimStart('/').Replace('/', '.').Replace('\\', '.');
        var suffix = $".UI.{normalized}";
        var match = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        return match != null ? asm.GetManifestResourceStream(match) : null;
    }

    public static Icon LoadEmbeddedAppIcon()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            var iconRes = asm.GetManifestResourceNames()
                .FirstOrDefault(n => n.EndsWith("app.ico", StringComparison.OrdinalIgnoreCase));
            if (iconRes != null)
            {
                using var stream = asm.GetManifestResourceStream(iconRes);
                if (stream != null)
                    return new Icon(stream);
            }
        }
        catch
        {
            // Fallback to default icon
        }
        return SystemIcons.Shield;
    }

    private static string? ReadEmbeddedText(Assembly asm, string fileSuffix)
    {
        var name = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith(fileSuffix, StringComparison.OrdinalIgnoreCase));
        if (name == null) return null;
        using var stream = asm.GetManifestResourceStream(name);
        if (stream == null) return null;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string ParseManifestValue(string content, string key, string fallback)
    {
        foreach (var line in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = line.IndexOf('=');
            if (idx > 0 && string.Equals(line[..idx].Trim(), key, StringComparison.OrdinalIgnoreCase))
                return line[(idx + 1)..].Trim();
        }
        return fallback;
    }

    public static string ComputeSha256(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }
}
