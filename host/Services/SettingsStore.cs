using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AuraTV.Services;

public sealed class CustomAppEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string SearchUrl { get; set; } = "";
    public string PrimaryColor { get; set; } = "#2D7FF9";
    public string SecondaryColor { get; set; } = "#0D1528";
    public string Category { get; set; } = "custom";
    public string Monogram { get; set; } = "TV";
}

public sealed class UpNextEntry
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string ServiceId { get; set; } = "";
    public string Url { get; set; } = "";
    public string ArtKey { get; set; } = "hero_scifi";
    public string AddedAt { get; set; } = "";
}

public sealed class ProfileEntry
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Initials { get; set; } = "";
    public string Accent { get; set; } = "#3B82F6";
    public List<string>? PinnedAppIds { get; set; }
    public List<UpNextEntry>? UpNext { get; set; }
    public List<string>? RecentAppIds { get; set; }
}

public sealed class AppSettings
{
    public string? TargetDisplayDeviceName { get; set; }
    public string? TargetDisplayDevicePath { get; set; }
    public string? TargetDisplayFriendlyName { get; set; }
    public string? PreferredAudioDeviceId { get; set; }
    public bool AutoSwitchAudioToTv { get; set; } = false;
    public bool LaunchAtStartup { get; set; } = false;
    public bool StartInTray { get; set; } = false;
    public bool HasCompletedSetup { get; set; } = false;
    public bool HasSeenStreamTip { get; set; } = false;
    public int CatalogVersion { get; set; } = 0;

    public bool LaunchFullscreen { get; set; } = true;
    public bool KeepAwake { get; set; } = true;
    public double UiScale { get; set; } = 1.0;
    public double DefaultStreamZoom { get; set; } = 1.0;
    public bool PreferHighestQuality { get; set; } = true;
    public bool AutoNativeVideoZoom { get; set; } = true;
    public Dictionary<string, double> ServiceZoomLevels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> ConnectedAccountsUtc { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public int ScreensaverTimeoutMinutes { get; set; } = 10;
    public string ScreensaverCategory { get; set; } = "all";
    public bool SoundEffectsEnabled { get; set; } = true;
    public bool YoutubeTvMode { get; set; } = false;
    public bool PauseBackgroundStreams { get; set; } = true;
    public string ActiveProfileId { get; set; } = "primary";

    public List<string> PinnedAppIds { get; set; } = new()
    {
        "appletv", "netflix", "disneyplus", "crave", "primevideo", "youtube"
    };

    public List<string> EnabledAppIds { get; set; } = new()
    {
        "appletv", "netflix", "disneyplus", "crave", "primevideo", "youtube",
        "stacktv", "citytvplus", "cbcgem", "sportsnet", "tsn", "dazn", "fubo", "f1tv",
        "max", "paramountplus", "discoveryplus", "amcplus", "britbox", "hayu",
        "crunchyroll", "plex", "spotify", "applemusic", "twitch", "tubi", "plutotv"
    };

    public List<CustomAppEntry> CustomApps { get; set; } = new();
    public List<UpNextEntry> UpNext { get; set; } = new();
    public List<string> RecentAppIds { get; set; } = new();

    public List<ProfileEntry> Profiles { get; set; } = new()
    {
        new ProfileEntry
        {
            Id = "primary",
            Name = "Living Room",
            Initials = "LR",
            Accent = "#38BDF8",
            PinnedAppIds = new() { "appletv", "netflix", "disneyplus", "crave", "primevideo", "youtube" },
            UpNext = new(),
            RecentAppIds = new()
        },
        new ProfileEntry
        {
            Id = "guest",
            Name = "Guest",
            Initials = "G",
            Accent = "#A78BFA",
            PinnedAppIds = new() { "youtube", "netflix", "disneyplus", "appletv", "crave", "tubi" },
            UpNext = new(),
            RecentAppIds = new()
        }
    };
}

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _ioLock = new();

    public static string DataRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AuraTV");

    public static string WebViewProfilePath => Path.Combine(DataRoot, "WebView2Profile");
    public static string SettingsFilePath => Path.Combine(DataRoot, "settings.json");
    public static string SettingsBackupPath => Path.Combine(DataRoot, "settings.json.bak");
    public static string LogsFolder => Path.Combine(DataRoot, "logs");

    public bool RecoveredFromBackup { get; private set; }

    public AppSettings Current { get; private set; } = new();

    public SettingsStore()
    {
        Directory.CreateDirectory(DataRoot);
        Load();
    }

    public void Load()
    {
        lock (_ioLock)
        {
            RecoveredFromBackup = false;
            if (!File.Exists(SettingsFilePath))
            {
                // Fail-safe: recover from last-known-good backup if settings.json vanished mid-crash/power loss
                if (TryLoadFromFile(SettingsBackupPath, out var fromBak, out int bakCatalogVer))
                {
                    Current = fromBak;
                    RecoveredFromBackup = true;
                    SaveInternal();
                    return;
                }

                Current = Normalize(new AppSettings());
                SaveInternal();
                return;
            }

            if (TryLoadFromFile(SettingsFilePath, out var loaded, out int loadedCatalogVer))
            {
                Current = loaded;
                if (Current.CatalogVersion != loadedCatalogVer || !File.Exists(SettingsBackupPath))
                    SaveInternal();
                return;
            }

            // Preserve corrupted settings file before attempting last-known-good backup recovery
            try
            {
                string backup = $"{SettingsFilePath}.corrupt.{DateTime.UtcNow:yyyyMMddHHmmss}.bak";
                File.Copy(SettingsFilePath, backup, overwrite: true);
            }
            catch { }

            if (TryLoadFromFile(SettingsBackupPath, out var recovered, out _))
            {
                Current = recovered;
                RecoveredFromBackup = true;
                SaveInternal();
                return;
            }

            Current = Normalize(new AppSettings());
            SaveInternal();
        }
    }

    private static bool TryLoadFromFile(string path, out AppSettings settings, out int originalCatalogVersion)
    {
        settings = null!;
        originalCatalogVersion = 0;
        if (!File.Exists(path)) return false;

        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                string json = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(json)) return false;
                var parsed = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts);
                if (parsed != null)
                {
                    originalCatalogVersion = parsed.CatalogVersion;
                    settings = Normalize(parsed);
                    return true;
                }
                return false;
            }
            catch (IOException) when (attempt < 2)
            {
                Thread.Sleep(60 * (attempt + 1));
            }
            catch
            {
                return false;
            }
        }
        return false;
    }

    public void ReplaceAndSave(AppSettings next)
    {
        lock (_ioLock)
        {
            Current = Normalize(next);
            SaveInternal();
        }
    }

    public double GetZoomForService(string appId)
    {
        lock (_ioLock)
        {
            if (Current.ServiceZoomLevels.TryGetValue(appId, out double z))
                return Math.Clamp(z, 0.75, 1.75);
            return Math.Clamp(Current.DefaultStreamZoom, 0.75, 1.75);
        }
    }

    public double SetZoomForService(string appId, double zoom)
    {
        lock (_ioLock)
        {
            double clamped = Math.Round(Math.Clamp(zoom, 0.75, 1.75), 2);
            Current.ServiceZoomLevels[appId] = clamped;
            SaveInternal();
            return clamped;
        }
    }

    public double ResetZoomForService(string appId)
    {
        lock (_ioLock)
        {
            if (Current.ServiceZoomLevels.Remove(appId))
                SaveInternal();
            return Math.Clamp(Current.DefaultStreamZoom, 0.75, 1.75);
        }
    }

    public UpNextEntry AddUpNextBookmark(string title, string subtitle, string serviceId, string url, string artKey)
    {
        lock (_ioLock)
        {
            var entry = new UpNextEntry
            {
                Id = $"up-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                Title = title.Trim(),
                Subtitle = subtitle.Trim(),
                ServiceId = serviceId,
                Url = url,
                ArtKey = artKey,
                AddedAt = DateTime.UtcNow.ToString("O")
            };

            var prof = GetActiveProfileLocked();
            prof.UpNext ??= new();
            prof.UpNext.RemoveAll(x => string.Equals(x.Url, url, StringComparison.OrdinalIgnoreCase) &&
                                       string.Equals(x.ServiceId, serviceId, StringComparison.OrdinalIgnoreCase));
            prof.UpNext.Insert(0, entry);
            Current.UpNext = new List<UpNextEntry>(prof.UpNext);
            SaveInternal();
            return entry;
        }
    }

    public void MarkAccountConnected(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return;
        lock (_ioLock)
        {
            Current.ConnectedAccountsUtc[appId] = DateTime.UtcNow.ToString("O");
            SaveInternal();
        }
    }

    public void MarkAccountDisconnected(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return;
        lock (_ioLock)
        {
            if (Current.ConnectedAccountsUtc.Remove(appId))
                SaveInternal();
        }
    }

    public void ClearAllConnectedAccounts()
    {
        lock (_ioLock)
        {
            if (Current.ConnectedAccountsUtc.Count > 0)
            {
                Current.ConnectedAccountsUtc.Clear();
                SaveInternal();
            }
        }
    }

    public void RecordRecentApp(string appId)
    {
        lock (_ioLock)
        {
            var prof = GetActiveProfileLocked();
            prof.RecentAppIds ??= new();
            prof.RecentAppIds.RemoveAll(x => string.Equals(x, appId, StringComparison.OrdinalIgnoreCase));
            prof.RecentAppIds.Insert(0, appId);
            if (prof.RecentAppIds.Count > 12)
                prof.RecentAppIds.RemoveRange(12, prof.RecentAppIds.Count - 12);

            Current.RecentAppIds = new List<string>(prof.RecentAppIds);
            SaveInternal();
        }
    }

    public void Save()
    {
        lock (_ioLock)
        {
            SaveInternal();
        }
    }

    private void SaveInternal()
    {
        string tmp = $"{SettingsFilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(DataRoot);
            string json = JsonSerializer.Serialize(Current, JsonOpts);
            byte[] bytes = Encoding.UTF8.GetBytes(json);

            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }

            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    File.Move(tmp, SettingsFilePath, overwrite: true);
                    WriteBackupBestEffort(bytes);
                    return;
                }
                catch (IOException) when (attempt < 2)
                {
                    Thread.Sleep(60 * (attempt + 1));
                }
            }
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    private static void WriteBackupBestEffort(byte[] bytes)
    {
        string tmpBak = $"{SettingsBackupPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = new FileStream(tmpBak, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmpBak, SettingsBackupPath, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmpBak)) File.Delete(tmpBak); } catch { }
        }
    }

    private ProfileEntry GetActiveProfileLocked()
    {
        var prof = Current.Profiles.FirstOrDefault(p => string.Equals(p.Id, Current.ActiveProfileId, StringComparison.OrdinalIgnoreCase));
        if (prof == null)
        {
            prof = Current.Profiles[0];
            Current.ActiveProfileId = prof.Id;
        }
        return prof;
    }

    private static AppSettings Normalize(AppSettings s)
    {
        var defaults = new AppSettings();
        s.PinnedAppIds = (s.PinnedAppIds is { Count: > 0 } ? s.PinnedAppIds : defaults.PinnedAppIds).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        s.EnabledAppIds = (s.EnabledAppIds is { Count: > 0 } ? s.EnabledAppIds : defaults.EnabledAppIds).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // One-time v1.5 catalog upgrade: surface top newly added Canadian & mainstream services on Home without overwriting user pins
        const int CurrentCatalogVersion = 2;
        if (s.CatalogVersion < CurrentCatalogVersion)
        {
            string[] v15Highlights =
            {
                "stacktv", "citytvplus", "dazn", "fubo", "f1tv",
                "discoveryplus", "amcplus", "britbox", "hayu", "applemusic"
            };
            foreach (string id in v15Highlights)
            {
                if (!s.EnabledAppIds.Any(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase)))
                    s.EnabledAppIds.Add(id);
            }
            s.CatalogVersion = CurrentCatalogVersion;
        }
        s.CustomApps ??= new();
        s.UpNext ??= new();
        s.RecentAppIds ??= new();
        s.ServiceZoomLevels = s.ServiceZoomLevels != null
            ? new Dictionary<string, double>(s.ServiceZoomLevels, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        s.ConnectedAccountsUtc = s.ConnectedAccountsUtc != null
            ? new Dictionary<string, string>(s.ConnectedAccountsUtc, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (s.Profiles == null || s.Profiles.Count == 0)
            s.Profiles = defaults.Profiles;

        if (!s.Profiles.Any(p => string.Equals(p.Id, s.ActiveProfileId, StringComparison.OrdinalIgnoreCase)))
            s.ActiveProfileId = s.Profiles[0].Id;

        foreach (var p in s.Profiles)
        {
            bool isActive = string.Equals(p.Id, s.ActiveProfileId, StringComparison.OrdinalIgnoreCase);
            p.PinnedAppIds ??= isActive ? new List<string>(s.PinnedAppIds) : new List<string>(defaults.PinnedAppIds);
            p.UpNext ??= isActive ? new List<UpNextEntry>(s.UpNext) : new List<UpNextEntry>();
            p.RecentAppIds ??= isActive ? new List<string>(s.RecentAppIds) : new List<string>();
        }

        // Sync active profile fields with top-level compatibility properties
        var active = s.Profiles.First(p => string.Equals(p.Id, s.ActiveProfileId, StringComparison.OrdinalIgnoreCase));
        s.PinnedAppIds = new List<string>(active.PinnedAppIds!);
        s.UpNext = new List<UpNextEntry>(active.UpNext!);
        s.RecentAppIds = new List<string>(active.RecentAppIds!);

        s.UiScale = Math.Clamp(s.UiScale, 0.80, 1.35);
        s.DefaultStreamZoom = Math.Clamp(s.DefaultStreamZoom, 0.75, 1.75);
        s.ScreensaverCategory = string.IsNullOrWhiteSpace(s.ScreensaverCategory) ? "all" : s.ScreensaverCategory;

        // Avoid re-showing first-run wizard on existing v1.0 upgrades that already have user state
        if (!s.HasCompletedSetup &&
            (!string.IsNullOrWhiteSpace(s.TargetDisplayDeviceName) || s.UpNext.Count > 0 || s.RecentAppIds.Count > 0))
        {
            s.HasCompletedSetup = true;
        }

        return s;
    }
}
