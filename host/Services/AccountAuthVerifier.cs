using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace AuraTV.Services;

public sealed record ServiceAuthProfile(
    string AppId,
    string LoginUrl,
    string[] Domains,
    string[] CookieDomains,
    string[] StrictAuthCookies,
    bool RequiresStrictCookieForConnected,
    string[] LoginWallPathPrefixes,
    string[] LoginWallHosts,
    string[] AuthenticatedPathPrefixes);

/// <summary>
/// Single source of truth for streaming account sign-in URLs, strict member-only auth cookies,
/// locale-aware login-wall redirect detection, and verified post-login detection.
/// Never trusts guest/visitor cookies alone (e.g. Netflix sets BOTH NetflixId and SecureNetflixId
/// for logged-out visitors, so verified post-login completion in ConnectedAccountsUtc is ALWAYS required!).
/// </summary>
public static class AccountAuthVerifier
{
    private static readonly Regex LeadingLocaleRegex = new(
        @"^/[a-z]{2}(?:-[a-z]{2})?(?=/|$)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Dictionary<string, ServiceAuthProfile> Profiles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["appletv"] = new(
            AppId: "appletv",
            LoginUrl: "https://tv.apple.com/ca",
            Domains: new[] { "tv.apple.com", "apple.com", "idmsa.apple.com", "icloud.com" },
            CookieDomains: new[] { "tv.apple.com", "apple.com", "idmsa.apple.com" },
            StrictAuthCookies: new[] { "media-user-token", "myacinfo" },
            RequiresStrictCookieForConnected: true,
            LoginWallPathPrefixes: new[] { "/signin", "/login" },
            LoginWallHosts: new[] { "idmsa.apple.com", "appleid.apple.com" },
            AuthenticatedPathPrefixes: new[] { "/", "/show", "/movie", "/episode", "/channel", "/library", "/watch" }),

        ["netflix"] = new(
            AppId: "netflix",
            LoginUrl: "https://www.netflix.com/login",
            Domains: new[] { "netflix.com" },
            CookieDomains: new[] { "netflix.com" },
            // NOTE: Netflix sets SecureNetflixId even for logged-out visitors; EvaluateConnectedStatuses ALWAYS requires
            // verified ConnectedAccountsUtc (recorded only after landing on /browse, /profiles, /watch, etc.)!
            StrictAuthCookies: new[] { "SecureNetflixId" },
            RequiresStrictCookieForConnected: true,
            LoginWallPathPrefixes: new[] { "/login", "/signup", "/reg", "/clearcookies" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: new[] { "/browse", "/profiles", "/watch", "/title", "/search", "/latest", "/kids", "/youraccount" }),

        ["disneyplus"] = new(
            AppId: "disneyplus",
            LoginUrl: "https://www.disneyplus.com/identity/login",
            Domains: new[] { "disneyplus.com", "disney.com", "bamgrid.com", "go.com", "cdn.registerdisney.go.com" },
            CookieDomains: new[] { "disneyplus.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/identity/", "/login", "/sign-up", "/welcome" },
            LoginWallHosts: new[] { "cdn.registerdisney.go.com" },
            AuthenticatedPathPrefixes: new[] { "/home", "/select-profile", "/browse", "/movies", "/series", "/originals", "/video", "/play", "/watchlist", "/search" }),

        ["crave"] = new(
            AppId: "crave",
            LoginUrl: "https://www.crave.ca/en",
            Domains: new[] { "crave.ca", "bellmedia.ca", "account.bellmedia.ca", "bell.ca" },
            CookieDomains: new[] { "crave.ca", "bellmedia.ca" },
            StrictAuthCookies: new[] { "bm_session", "crave_auth" },
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin", "/sign-in", "/subscribe" },
            LoginWallHosts: new[] { "account.bellmedia.ca", "login.bellmedia.ca", "identity.bellmedia.ca" },
            // Only strictly member-only routes (never guest-browsable /en/home or /en/movies!)
            AuthenticatedPathPrefixes: new[] { "/profile", "/my-cravings" }),

        ["primevideo"] = new(
            AppId: "primevideo",
            LoginUrl: "https://www.primevideo.com/",
            Domains: new[] { "primevideo.com", "amazon.com", "amazon.ca" },
            CookieDomains: new[] { "primevideo.com", "amazon.com", "amazon.ca" },
            StrictAuthCookies: new[] { "at-main", "at-acbca", "sess-at-main", "sess-at-acbca", "x-main", "x-acbca" },
            RequiresStrictCookieForConnected: true,
            LoginWallPathPrefixes: new[] { "/ap/signin", "/ap/mfa", "/ap/cvf", "/offers/nonprimehomepage" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: new[] { "/storefront", "/region/", "/detail/", "/mystuff", "/home", "/tv", "/movie", "/categories" }),

        ["youtube"] = new(
            AppId: "youtube",
            LoginUrl: "https://accounts.google.com/ServiceLogin?service=youtube&continue=https%3A%2F%2Fwww.youtube.com%2F",
            Domains: new[] { "youtube.com", "google.com", "accounts.google.com" },
            // Restrict strict cookie check strictly to youtube.com so Google OAuth on Spotify/Plex doesn't falsely mark YouTube connected
            CookieDomains: new[] { "youtube.com" },
            StrictAuthCookies: new[] { "SAPISID", "__Secure-3PSID" },
            RequiresStrictCookieForConnected: true,
            LoginWallPathPrefixes: new[] { "/servicelogin", "/v3/signin", "/signin" },
            LoginWallHosts: new[] { "accounts.google.com" },
            AuthenticatedPathPrefixes: new[] { "/", "/feed", "/watch", "/tv" }),

        ["max"] = new(
            AppId: "max",
            LoginUrl: "https://play.max.com/login",
            Domains: new[] { "max.com", "hbomax.com", "warnermediacdn.com" },
            CookieDomains: new[] { "max.com" },
            // WBD may set anonymous pre-login cookies; rely on member-only post-login routes + ConnectedAccountsUtc
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin", "/sign-in" },
            LoginWallHosts: new[] { "auth.max.com" },
            AuthenticatedPathPrefixes: new[] { "/profile", "/home", "/video", "/show", "/movie", "/top-picks" }),

        ["paramountplus"] = new(
            AppId: "paramountplus",
            LoginUrl: "https://www.paramountplus.com/ca/account/signin/",
            Domains: new[] { "paramountplus.com", "cbsinteractive.com" },
            CookieDomains: new[] { "paramountplus.com" },
            StrictAuthCookies: new[] { "CBS_COM" },
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/account/signin", "/login", "/signup" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: new[] { "/home", "/user-profile" }),

        ["crunchyroll"] = new(
            AppId: "crunchyroll",
            LoginUrl: "https://sso.crunchyroll.com/login",
            Domains: new[] { "crunchyroll.com", "sso.crunchyroll.com" },
            CookieDomains: new[] { "crunchyroll.com" },
            StrictAuthCookies: new[] { "etp_rt" },
            RequiresStrictCookieForConnected: true,
            LoginWallPathPrefixes: new[] { "/login", "/register" },
            LoginWallHosts: new[] { "sso.crunchyroll.com" },
            AuthenticatedPathPrefixes: new[] { "/", "/discover", "/watchlist", "/series", "/watch" }),

        ["plex"] = new(
            AppId: "plex",
            LoginUrl: "https://app.plex.tv/auth/",
            Domains: new[] { "plex.tv", "clients.plex.tv" },
            CookieDomains: new[] { "plex.tv" },
            StrictAuthCookies: new[] { "plex_tv_auth" },
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/auth" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: new[] { "/desktop" }),

        ["spotify"] = new(
            AppId: "spotify",
            LoginUrl: "https://accounts.spotify.com/en/login?continue=https%3A%2F%2Fopen.spotify.com%2F",
            Domains: new[] { "spotify.com", "accounts.spotify.com" },
            CookieDomains: new[] { "spotify.com" },
            StrictAuthCookies: new[] { "sp_dc" },
            RequiresStrictCookieForConnected: true,
            LoginWallPathPrefixes: new[] { "/login" },
            LoginWallHosts: new[] { "accounts.spotify.com" },
            AuthenticatedPathPrefixes: new[] { "/", "/collection", "/playlist", "/search" }),

        ["twitch"] = new(
            AppId: "twitch",
            LoginUrl: "https://www.twitch.tv/login",
            Domains: new[] { "twitch.tv", "passport.twitch.tv" },
            CookieDomains: new[] { "twitch.tv" },
            StrictAuthCookies: new[] { "auth-token" },
            RequiresStrictCookieForConnected: true,
            LoginWallPathPrefixes: new[] { "/login", "/signup" },
            LoginWallHosts: new[] { "passport.twitch.tv" },
            AuthenticatedPathPrefixes: new[] { "/", "/directory", "/following" }),

        // Guest-browsable Canadian & free services: keep AuthenticatedPathPrefixes empty so public landing pages
        // NEVER falsely auto-connect; user confirms via "✓ I'm Signed In — Save" in ConnectAccountWindow!
        ["cbcgem"] = new(
            AppId: "cbcgem",
            LoginUrl: "https://gem.cbc.ca/",
            Domains: new[] { "cbc.ca" },
            CookieDomains: new[] { "cbc.ca" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin" },
            LoginWallHosts: new[] { "login.cbc.ca" },
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["sportsnet"] = new(
            AppId: "sportsnet",
            LoginUrl: "https://watch.sportsnet.ca/",
            Domains: new[] { "sportsnet.ca", "rogers.com" },
            CookieDomains: new[] { "sportsnet.ca" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin", "/sign-in" },
            LoginWallHosts: new[] { "login.rogers.com", "auth.sportsnet.ca" },
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["tsn"] = new(
            AppId: "tsn",
            LoginUrl: "https://www.tsn.ca/live",
            Domains: new[] { "tsn.ca", "bellmedia.ca" },
            CookieDomains: new[] { "tsn.ca", "bellmedia.ca" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin" },
            LoginWallHosts: new[] { "account.bellmedia.ca", "login.bellmedia.ca" },
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["tubi"] = new(
            AppId: "tubi",
            LoginUrl: "https://tubitv.com/login",
            Domains: new[] { "tubitv.com" },
            CookieDomains: new[] { "tubitv.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signup" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["plutotv"] = new(
            AppId: "plutotv",
            LoginUrl: "https://pluto.tv/ca/sign-in",
            Domains: new[] { "pluto.tv" },
            CookieDomains: new[] { "pluto.tv" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/sign-in", "/login" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["stacktv"] = new(
            AppId: "stacktv",
            LoginUrl: "https://www.stacktv.ca/",
            Domains: new[] { "stacktv.ca", "globaltv.com", "corusent.com" },
            CookieDomains: new[] { "stacktv.ca", "globaltv.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin", "/sign-in" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["citytvplus"] = new(
            AppId: "citytvplus",
            LoginUrl: "https://citytvplus.ca/",
            Domains: new[] { "citytvplus.ca", "citytv.com", "rogers.com" },
            CookieDomains: new[] { "citytvplus.ca", "citytv.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin", "/sign-in" },
            LoginWallHosts: new[] { "login.rogers.com" },
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["toutv"] = new(
            AppId: "toutv",
            LoginUrl: "https://ici.tou.tv/",
            Domains: new[] { "tou.tv", "radio-canada.ca" },
            CookieDomains: new[] { "tou.tv", "radio-canada.ca" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/connexion", "/login", "/signin" },
            LoginWallHosts: new[] { "connexion.radio-canada.ca" },
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["dazn"] = new(
            AppId: "dazn",
            LoginUrl: "https://www.dazn.com/en-CA/signin",
            Domains: new[] { "dazn.com" },
            CookieDomains: new[] { "dazn.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/signin", "/login", "/welcome", "/account/signin" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["fubo"] = new(
            AppId: "fubo",
            LoginUrl: "https://www.fubo.tv/signin",
            Domains: new[] { "fubo.tv" },
            CookieDomains: new[] { "fubo.tv" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/signin", "/login", "/welcome", "/signup" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: new[] { "/p/home", "/p/watch", "/p/sports", "/p/shows", "/p/movies" }),

        ["f1tv"] = new(
            AppId: "f1tv",
            LoginUrl: "https://f1tv.formula1.com/",
            Domains: new[] { "formula1.com", "f1tv.formula1.com" },
            CookieDomains: new[] { "formula1.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin" },
            LoginWallHosts: new[] { "account.formula1.com" },
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["nba"] = new(
            AppId: "nba",
            LoginUrl: "https://www.nba.com/account/sign-in",
            Domains: new[] { "nba.com" },
            CookieDomains: new[] { "nba.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/account/sign-in", "/login", "/signin" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["mlb"] = new(
            AppId: "mlb",
            LoginUrl: "https://www.mlb.com/login",
            Domains: new[] { "mlb.com" },
            CookieDomains: new[] { "mlb.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["discoveryplus"] = new(
            AppId: "discoveryplus",
            LoginUrl: "https://www.discoveryplus.ca/",
            Domains: new[] { "discoveryplus.ca", "discoveryplus.com" },
            CookieDomains: new[] { "discoveryplus.ca", "discoveryplus.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin", "/sign-in" },
            LoginWallHosts: new[] { "auth.discoveryplus.com", "auth.discoveryplus.ca" },
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["amcplus"] = new(
            AppId: "amcplus",
            LoginUrl: "https://www.amcplus.com/signin",
            Domains: new[] { "amcplus.com", "watch.amcplus.com" },
            CookieDomains: new[] { "amcplus.com", "watch.amcplus.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin", "/signup" },
            LoginWallHosts: new[] { "join.amcplus.com" },
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["britbox"] = new(
            AppId: "britbox",
            LoginUrl: "https://www.britbox.com/ca/account/login",
            Domains: new[] { "britbox.com" },
            CookieDomains: new[] { "britbox.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/account/login", "/login", "/signin" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["hayu"] = new(
            AppId: "hayu",
            LoginUrl: "https://www.hayu.com/",
            Domains: new[] { "hayu.com" },
            CookieDomains: new[] { "hayu.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin", "/welcome" },
            LoginWallHosts: new[] { "get.hayu.com" },
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["shudder"] = new(
            AppId: "shudder",
            LoginUrl: "https://www.shudder.com/login",
            Domains: new[] { "shudder.com" },
            CookieDomains: new[] { "shudder.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin", "/signup" },
            LoginWallHosts: new[] { "try.shudder.com" },
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["mubi"] = new(
            AppId: "mubi",
            LoginUrl: "https://mubi.com/login",
            Domains: new[] { "mubi.com" },
            CookieDomains: new[] { "mubi.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin", "/users/sign_in" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["criterion"] = new(
            AppId: "criterion",
            LoginUrl: "https://ca.criterionchannel.com/login",
            Domains: new[] { "criterionchannel.com", "criterion.com" },
            CookieDomains: new[] { "criterionchannel.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/u/login", "/signin" },
            LoginWallHosts: new[] { "login.criterion.com" },
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["acorntv"] = new(
            AppId: "acorntv",
            LoginUrl: "https://acorn.tv/",
            Domains: new[] { "acorn.tv" },
            CookieDomains: new[] { "acorn.tv" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin", "/signup" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["dropout"] = new(
            AppId: "dropout",
            LoginUrl: "https://watch.dropout.tv/login",
            Domains: new[] { "dropout.tv", "watch.dropout.tv" },
            CookieDomains: new[] { "dropout.tv", "watch.dropout.tv" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["nebula"] = new(
            AppId: "nebula",
            LoginUrl: "https://nebula.tv/login",
            Domains: new[] { "nebula.tv" },
            CookieDomains: new[] { "nebula.tv" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin", "/signup" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: new[] { "/myshows", "/library" }),

        ["applemusic"] = new(
            AppId: "applemusic",
            LoginUrl: "https://music.apple.com/",
            Domains: new[] { "music.apple.com" },
            // Scoped strictly to music.apple.com (never .apple.com myacinfo) so Apple TV+ sign-in doesn't falsely mark Apple Music connected
            CookieDomains: new[] { "music.apple.com" },
            StrictAuthCookies: new[] { "media-user-token" },
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/signin", "/login" },
            LoginWallHosts: new[] { "idmsa.apple.com", "appleid.apple.com" },
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["kanopy"] = new(
            AppId: "kanopy",
            LoginUrl: "https://www.kanopy.com/en/login",
            Domains: new[] { "kanopy.com" },
            CookieDomains: new[] { "kanopy.com" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin", "/signup" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: Array.Empty<string>()),

        ["nfb"] = new(
            AppId: "nfb",
            LoginUrl: "https://www.nfb.ca/",
            Domains: new[] { "nfb.ca" },
            CookieDomains: new[] { "nfb.ca" },
            StrictAuthCookies: Array.Empty<string>(),
            RequiresStrictCookieForConnected: false,
            LoginWallPathPrefixes: new[] { "/login", "/signin" },
            LoginWallHosts: Array.Empty<string>(),
            AuthenticatedPathPrefixes: Array.Empty<string>())
    };

    public static IEnumerable<string> KnownServiceIds => Profiles.Keys;

    public static string GetLoginUrl(string appId, string fallbackUrl) =>
        Profiles.TryGetValue(appId, out var p) ? p.LoginUrl : fallbackUrl;

    public static string[] GetDomainsForService(string appId) =>
        Profiles.TryGetValue(appId, out var p) ? p.Domains : Array.Empty<string>();

    public static bool RequiresStrictCookie(string appId) =>
        Profiles.TryGetValue(appId, out var p) && p.RequiresStrictCookieForConnected;

    /// <summary>Strips a single leading locale path segment such as /en-ca, /fr-ca, /ca, /en-us, /gb.</summary>
    private static string StripLocalePrefix(string path)
    {
        if (string.IsNullOrEmpty(path)) return "/";
        string stripped = LeadingLocaleRegex.Replace(path, "", 1);
        return string.IsNullOrEmpty(stripped) ? "/" : stripped;
    }

    private static bool PathMatchesAnyPrefix(string rawPath, string strippedPath, string[] prefixes)
    {
        foreach (var prefix in prefixes)
        {
            if (prefix == "/")
            {
                if (rawPath == "/" || strippedPath == "/") return true;
                continue;
            }
            if (rawPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                strippedPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static bool HasValidStrictCookie(string appId, IReadOnlyList<CoreWebView2Cookie> allCookies)
    {
        if (!Profiles.TryGetValue(appId, out var profile) || profile.StrictAuthCookies.Length == 0)
            return false;

        DateTime nowUtc = DateTime.UtcNow;
        return allCookies.Any(c =>
        {
            if (string.IsNullOrWhiteSpace(c.Value)) return false;
            if (!c.IsSession && c.Expires != DateTime.MinValue && c.Expires.ToUniversalTime() < nowUtc) return false;

            string dom = (c.Domain ?? "").TrimStart('.');
            bool domainMatch = profile.CookieDomains.Any(d =>
                string.Equals(dom, d, StringComparison.OrdinalIgnoreCase) ||
                dom.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
            if (!domainMatch) return false;

            return profile.StrictAuthCookies.Any(n => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase));
        });
    }

    public static bool IsLoginWallUrl(string appId, string? rawUrl)
    {
        if (string.IsNullOrWhiteSpace(rawUrl) || !Uri.TryCreate(rawUrl, UriKind.Absolute, out var uri))
            return false;

        string host = uri.Host.ToLowerInvariant();
        string rawPath = uri.AbsolutePath.ToLowerInvariant();
        string strippedPath = StripLocalePrefix(rawPath);

        if (Profiles.TryGetValue(appId, out var profile))
        {
            if (profile.LoginWallHosts.Any(h =>
                host.Equals(h, StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }

            if (PathMatchesAnyPrefix(rawPath, strippedPath, profile.LoginWallPathPrefixes))
                return true;

            // Logged-out marketing root pages (locale-stripped covers /, /ca, /en-ca, /fr-ca, /us, /gb, etc.)
            if ((string.Equals(appId, "netflix", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(appId, "disneyplus", StringComparison.OrdinalIgnoreCase)) &&
                (strippedPath == "/" || strippedPath == ""))
            {
                return true;
            }

            return false;
        }

        // Generic login-wall heuristic for custom apps
        return rawPath.Contains("/login") || rawPath.Contains("/signin") || rawPath.Contains("/sign-in");
    }

    /// <summary>
    /// Evaluates whether ConnectAccountWindow or an active stream has genuinely completed sign-in.
    /// Locale-aware (handles /en-ca/home, /fr-ca/browse, etc.) and never triggers on guest-browsable pages.
    /// </summary>
    public static bool IsPostLoginAuthenticated(string appId, string? currentUrl, IReadOnlyList<CoreWebView2Cookie> allCookies)
    {
        if (string.IsNullOrWhiteSpace(currentUrl) || !Uri.TryCreate(currentUrl, UriKind.Absolute, out var uri))
            return false;

        if (IsLoginWallUrl(appId, currentUrl))
            return false;

        if (!Profiles.TryGetValue(appId, out var profile))
            return false; // Custom apps use manual "Done — Save Connection" confirmation

        string host = uri.Host.ToLowerInvariant();
        string rawPath = uri.AbsolutePath.ToLowerInvariant();
        string strippedPath = StripLocalePrefix(rawPath);

        bool onServiceDomain = profile.CookieDomains.Any(d =>
            host.Equals(d, StringComparison.OrdinalIgnoreCase) ||
            host.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
        if (!onServiceDomain)
            return false;

        if (profile.RequiresStrictCookieForConnected)
        {
            if (!HasValidStrictCookie(appId, allCookies))
                return false;

            // Netflix requires BOTH SecureNetflixId AND an authenticated post-login path (since SecureNetflixId exists on guest pages too!)
            if (string.Equals(appId, "netflix", StringComparison.OrdinalIgnoreCase))
                return PathMatchesAnyPrefix(rawPath, strippedPath, profile.AuthenticatedPathPrefixes);

            return true;
        }

        if (profile.StrictAuthCookies.Length > 0 && HasValidStrictCookie(appId, allCookies))
            return true;

        if (profile.AuthenticatedPathPrefixes.Length == 0)
            return false;

        return PathMatchesAnyPrefix(rawPath, strippedPath, profile.AuthenticatedPathPrefixes);
    }

    /// <summary>
    /// Computes accurate Connected status for Home & Settings badges — ZERO false positives!
    /// Always requires verified sign-in recorded in ConnectedAccountsUtc (and for strict-cookie services,
    /// ALSO confirms the auth cookie has not been cleared or expired).
    /// </summary>
    public static Dictionary<string, bool> EvaluateConnectedStatuses(
        IReadOnlyList<CoreWebView2Cookie> allCookies,
        IReadOnlyDictionary<string, string> verifiedConnectedUtc,
        IEnumerable<string> serviceIds)
    {
        var result = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        foreach (var id in serviceIds)
        {
            bool isVerifiedRecorded = verifiedConnectedUtc.ContainsKey(id);
            if (!isVerifiedRecorded)
            {
                result[id] = false;
                continue;
            }

            if (Profiles.TryGetValue(id, out var profile) && profile.RequiresStrictCookieForConnected)
            {
                result[id] = HasValidStrictCookie(id, allCookies);
            }
            else
            {
                result[id] = true;
            }
        }

        return result;
    }
}
