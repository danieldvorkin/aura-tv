using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;

namespace AuraTV.Services;

public static class WebAssetExtractor
{
    private const string EmbeddedZipName = "AuraTV.wwwroot.zip";

    public static string CacheRoot => Path.Combine(SettingsStore.DataRoot, "ui-cache");

    private static bool IsValidExtractedUi(string dir)
    {
        if (!File.Exists(Path.Combine(dir, ".ready")) || !File.Exists(Path.Combine(dir, "index.html")))
            return false;

        string assetsDir = Path.Combine(dir, "assets");
        if (!Directory.Exists(assetsDir)) return false;

        try
        {
            bool hasJs = Directory.EnumerateFiles(assetsDir, "*.js").Any();
            bool hasCss = Directory.EnumerateFiles(assetsDir, "*.css").Any();
            return hasJs && hasCss;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Fail-safe cache reset: purges cached extracted frontend assets under the extraction mutex
    /// so the next ResolveUiFolder extracts a clean copy from the embedded wwwroot.zip.
    /// </summary>
    public static void ForceResetUiCache()
    {
        using var extractMutex = new Mutex(false, "Local\\AuraTV_UiExtract_Mutex");
        bool acquired = false;
        try
        {
            try
            {
                acquired = extractMutex.WaitOne(TimeSpan.FromSeconds(10));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            if (!Directory.Exists(CacheRoot)) return;
            foreach (var dir in Directory.GetDirectories(CacheRoot))
            {
                try { Directory.Delete(dir, recursive: true); } catch { }
            }
            foreach (var file in Directory.GetFiles(CacheRoot))
            {
                try { File.Delete(file); } catch { }
            }
            try { Directory.Delete(CacheRoot, recursive: false); } catch { }
        }
        catch { }
        finally
        {
            if (acquired) extractMutex.ReleaseMutex();
        }
    }

    public static string ResolveUiFolder(string[] args, bool forceReextract = false)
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
        using var resourceStream = asm.GetManifestResourceStream(EmbeddedZipName);
        if (resourceStream != null)
        {
            // Fast 0.001ms build fingerprint using compile-time ModuleVersionId + zip byte length
            // (eliminates reading & SHA256-hashing multi-MB wwwroot.zip synchronously on every warm launch!)
            string mvid = asm.ManifestModule.ModuleVersionId.ToString("N")[..12];
            long zipLen = resourceStream.CanSeek ? resourceStream.Length : 0;
            string fingerprint = zipLen > 0
                ? $"{mvid}-{zipLen:x}"
                : Convert.ToHexString(SHA256.HashData(resourceStream))[..16].ToLowerInvariant();

            string cacheRoot = CacheRoot;
            string targetDir = Path.Combine(cacheRoot, fingerprint);

            if (!forceReextract && IsValidExtractedUi(targetDir))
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

                if (!forceReextract && IsValidExtractedUi(targetDir))
                    return targetDir;

                Directory.CreateDirectory(cacheRoot);
                string stagingDir = Path.Combine(cacheRoot, $"{fingerprint}.{Guid.NewGuid():N}.tmp");
                Directory.CreateDirectory(stagingDir);

                if (resourceStream.CanSeek)
                    resourceStream.Position = 0;

                using var zipStream = resourceStream.CanSeek ? resourceStream : asm.GetManifestResourceStream(EmbeddedZipName)!;
                using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: ReferenceEquals(zipStream, resourceStream)))
                {
                    archive.ExtractToDirectory(stagingDir, overwriteFiles: true);
                }
                File.WriteAllText(Path.Combine(stagingDir, ".ready"), fingerprint);

                string resolvedDir = targetDir;
                if (Directory.Exists(targetDir))
                {
                    try { Directory.Delete(targetDir, recursive: true); } catch { }
                }

                if (!Directory.Exists(targetDir))
                {
                    Directory.Move(stagingDir, targetDir);
                }
                else if (forceReextract)
                {
                    // Target directory is still locked by a live WebView2 handle: promote stagingDir
                    // into a unique fresh recovery folder instead of returning the old locked cache!
                    string recoveryDir = Path.Combine(cacheRoot, $"{fingerprint}-r{DateTime.UtcNow.Ticks:x}");
                    Directory.Move(stagingDir, recoveryDir);
                    resolvedDir = recoveryDir;
                }
                else
                {
                    try { Directory.Delete(stagingDir, recursive: true); } catch { }
                }

                string keepName = Path.GetFileName(resolvedDir);
                // Prune older cache versions cleanly
                try
                {
                    foreach (var dir in Directory.GetDirectories(cacheRoot))
                    {
                        string name = Path.GetFileName(dir);
                        if (!string.Equals(name, keepName, StringComparison.OrdinalIgnoreCase))
                        {
                            try { Directory.Delete(dir, recursive: true); } catch { }
                        }
                    }
                }
                catch { }

                return resolvedDir;
            }
            finally
            {
                if (acquired) extractMutex.ReleaseMutex();
            }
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
