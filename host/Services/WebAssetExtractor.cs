using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;

namespace AuraTV.Services;

public static class WebAssetExtractor
{
    private const string EmbeddedZipName = "AuraTV.wwwroot.zip";

    public static string ResolveUiFolder(string[] args)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--dev-ui", StringComparison.OrdinalIgnoreCase) &&
                Directory.Exists(args[i + 1]))
            {
                return Path.GetFullPath(args[i + 1]);
            }
        }

        var asm = Assembly.GetExecutingAssembly();
        using var hashStream = asm.GetManifestResourceStream(EmbeddedZipName);
        if (hashStream != null)
        {
            // Stream SHA256 directly without allocating a 6-12MB buffer on warm startups
            string hash = Convert.ToHexString(SHA256.HashData(hashStream))[..16].ToLowerInvariant();
            string cacheRoot = Path.Combine(SettingsStore.DataRoot, "ui-cache");
            string targetDir = Path.Combine(cacheRoot, hash);
            string marker = Path.Combine(targetDir, ".ready");

            if (File.Exists(marker) && File.Exists(Path.Combine(targetDir, "index.html")))
                return targetDir;

            using var extractMutex = new Mutex(false, "Local\\AuraTV_UiExtract_Mutex");
            bool acquired = false;
            try
            {
                try
                {
                    acquired = extractMutex.WaitOne(TimeSpan.FromSeconds(15));
                }
                catch (AbandonedMutexException)
                {
                    acquired = true;
                }
                if (File.Exists(marker) && File.Exists(Path.Combine(targetDir, "index.html")))
                    return targetDir;

                Directory.CreateDirectory(cacheRoot);
                string stagingDir = Path.Combine(cacheRoot, $"{hash}.{Guid.NewGuid():N}.tmp");
                Directory.CreateDirectory(stagingDir);

                using var zipStream = asm.GetManifestResourceStream(EmbeddedZipName)!;
                using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Read))
                {
                    archive.ExtractToDirectory(stagingDir, overwriteFiles: true);
                }
                File.WriteAllText(Path.Combine(stagingDir, ".ready"), hash);

                if (Directory.Exists(targetDir))
                {
                    try { Directory.Delete(targetDir, recursive: true); } catch { }
                }

                if (!Directory.Exists(targetDir))
                {
                    Directory.Move(stagingDir, targetDir);
                }
                else
                {
                    try { Directory.Delete(stagingDir, recursive: true); } catch { }
                }

                // Prune older cache versions cleanly
                try
                {
                    foreach (var dir in Directory.GetDirectories(cacheRoot))
                    {
                        string name = Path.GetFileName(dir);
                        if (!string.Equals(name, hash, StringComparison.OrdinalIgnoreCase))
                        {
                            try { Directory.Delete(dir, recursive: true); } catch { }
                        }
                    }
                }
                catch { }
            }
            finally
            {
                if (acquired) extractMutex.ReleaseMutex();
            }

            return targetDir;
        }

        string baseDir = AppContext.BaseDirectory;
        string[] candidates =
        {
            Path.Combine(baseDir, "wwwroot"),
            Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", "frontend", "dist")),
            Path.GetFullPath(Path.Combine(baseDir, "..", "frontend", "dist"))
        };
        foreach (var c in candidates)
        {
            if (File.Exists(Path.Combine(c, "index.html")))
                return c;
        }

        throw new DirectoryNotFoundException("Aura TV UI assets (wwwroot.zip or dist/index.html) were not found.");
    }
}
