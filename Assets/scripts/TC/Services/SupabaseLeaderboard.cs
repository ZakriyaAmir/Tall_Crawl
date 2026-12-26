using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Supabase-backed leaderboard client (replaces the Google Play Games leaderboards).
/// Talks to the Supabase REST API with UnityWebRequest only (no extra package).
///
/// Server: project "ZakriyaAmir's Project". Tables live in the non-exposed schema leaderboard_private; the app can
/// only call the public RPCs lb_upsert_player / lb_submit_scores / lb_get_leaderboard (see docs/supabase_leaderboards.sql).
/// Ownership: every install creates a random player id + 256-bit secret (only its SHA-256 is stored server-side), so
/// nobody can rename, re-flag or change the scores of another player. The id/secret are also kept in cloud save so a
/// reinstall or new device keeps the same leaderboard row.
///
/// Only the project URL and the publishable (public) client key are in the app. Never put a service_role/secret key here.
/// </summary>
public static class SupabaseLeaderboard
{
    public const string ProjectUrl = "https://xghagpymnkrehqhlggvc.supabase.co";
    // Publishable client key: public by design (like the Firebase API key). Access is limited to the lb_* / meta_save_* RPCs.
    public const string PublishableKey = "sb_publishable_j0MQzAJF1Jk6vkv859MGdQ_2R9Aijqr";
    public const string GameId = "tall_crawl";
    public const int TopCount = 20;

    public enum Range { AllTime, Weekly, Daily }

    public struct Row
    {
        public int rank;
        public string playerId;
        public string displayName;
        public string countryCode;
        /// Play Games profile picture URL (https) or "" for the default avatar.
        public string avatarUrl;
        public long score;
        public bool isMe;
    }

    [Serializable] class RowDto { public long rank; public string player_id; public string display_name; public string country_code; public string avatar_url; public long score; public bool is_me; }
    [Serializable] class RowList { public RowDto[] items; }

    public static string RangeKey(Range r) => r == Range.Weekly ? "weekly" : r == Range.Daily ? "daily" : "all_time";

    static bool _upsertBusy;
    static readonly List<Action<bool, string>> _upsertWaiters = new List<Action<bool, string>>();

    /// Creates or updates this player's row (name + country + Play Games picture URL). No-op callback(false) when there is no custom name yet.
    public static void UpsertProfile(Action<bool, string> done = null)
    {
        if (PlatformServices.Account != null && !PlatformServices.Account.IsSignedIn) { done?.Invoke(false, "Sign in first."); return; }
        if (!LeaderboardProfile.HasName) { done?.Invoke(false, "Set your player name first."); return; }
        if (done != null) _upsertWaiters.Add(done);
        if (_upsertBusy) return;
        _upsertBusy = true;
        string body = "{"
            + Field("p_game", GameId) + ","
            + Field("p_player_id", LeaderboardProfile.PlayerId) + ","
            + Field("p_secret", LeaderboardProfile.Secret) + ","
            + Field("p_name", LeaderboardProfile.DisplayName) + ","
            + Field("p_country", LeaderboardProfile.CountryCode) + ","
            + Field("p_avatar_url", LeaderboardProfile.AvatarUrlOrNull)
            + "}";
        int stamp = LeaderboardProfile.Revision;
        string sentAvatar = LeaderboardProfile.AvatarUrlOrNull ?? "";
        Post("lb_upsert_player", body, (ok, text) =>
        {
            _upsertBusy = false;
            if (ok && stamp == LeaderboardProfile.Revision) LeaderboardProfile.MarkSynced(sentAvatar);
            var waiters = _upsertWaiters.ToArray();
            _upsertWaiters.Clear();
            foreach (var w in waiters) { try { w(ok, ok ? "" : ErrorText(text)); } catch (Exception e) { Debug.LogException(e); } }
            // Profile changed while the request was in flight: send the newest name/country too.
            if (ok && stamp != LeaderboardProfile.Revision) UpsertProfile();
        });
    }

    /// Submits scores. Server keeps the max: all-time best, and the best (or total) for the current daily / weekly period.
    /// Pass 0 (or less) to leave a value untouched.
    public static void SubmitScores(long allTime, long daily, long weekly, Action<bool, string> done = null)
    {
        if (PlatformServices.Account != null && !PlatformServices.Account.IsSignedIn) { done?.Invoke(false, "Sign in first."); return; }
        if (allTime <= 0 && daily <= 0 && weekly <= 0) { done?.Invoke(true, ""); return; }
        if (!LeaderboardProfile.HasName) { done?.Invoke(false, "Set your player name first."); return; }
        if (!LeaderboardProfile.IsSynced)
        {
            UpsertProfile((ok, msg) => { if (ok) SubmitScores(allTime, daily, weekly, done); else done?.Invoke(false, msg); });
            return;
        }
        string body = "{"
            + Field("p_game", GameId) + ","
            + Field("p_player_id", LeaderboardProfile.PlayerId) + ","
            + Field("p_secret", LeaderboardProfile.Secret) + ","
            + NumField("p_all_time", allTime) + ","
            + NumField("p_daily", daily) + ","
            + NumField("p_weekly", weekly)
            + "}";
        Post("lb_submit_scores", body, (ok, text) =>
        {
            if (!ok && text != null && text.Contains("42501"))
            {
                // Row missing on the server (or never created): register again once, then retry.
                LeaderboardProfile.MarkUnsynced();
                UpsertProfile((ok2, msg2) =>
                {
                    if (!ok2) { done?.Invoke(false, msg2); return; }
                    Post("lb_submit_scores", body, (ok3, text3) => done?.Invoke(ok3, ok3 ? "" : ErrorText(text3)));
                });
                return;
            }
            done?.Invoke(ok, ok ? "" : ErrorText(text));
        });
    }

    /// Top 20 for the range, plus this player's own row (with real rank) when outside the Top 20.
    public static void Fetch(Range range, Action<bool, string, List<Row>> done)
    {
        if (PlatformServices.Account != null && !PlatformServices.Account.IsSignedIn) { done?.Invoke(false, "Sign in first.", new List<Row>()); return; }
        string body = "{"
            + Field("p_game", GameId) + ","
            + Field("p_range", RangeKey(range)) + ","
            + NumField("p_limit", TopCount) + ","
            + Field("p_player_id", LeaderboardProfile.PlayerId)
            + "}";
        Post("lb_get_leaderboard", body, (ok, text) =>
        {
            var rows = new List<Row>();
            if (!ok) { done?.Invoke(false, ErrorText(text), rows); return; }
            try
            {
                var parsed = JsonUtility.FromJson<RowList>("{\"items\":" + (string.IsNullOrEmpty(text) ? "[]" : text) + "}");
                if (parsed != null && parsed.items != null)
                    foreach (var r in parsed.items)
                        rows.Add(new Row
                        {
                            rank = (int)r.rank,
                            playerId = r.player_id ?? "",
                            displayName = string.IsNullOrEmpty(r.display_name) ? "Player" : r.display_name,
                            countryCode = CountryCatalog.Normalize(r.country_code),
                            avatarUrl = r.avatar_url ?? "",
                            score = r.score,
                            isMe = r.is_me
                        });
                done?.Invoke(true, "", rows);
            }
            catch (Exception e)
            {
                done?.Invoke(false, "Could not read leaderboard (" + e.Message + ").", rows);
            }
        });
    }

    // ------------------------------------------------------------------ HTTP

    static void Post(string rpc, string json, Action<bool, string> done)
    {
        Runner.Ensure().StartCoroutine(PostRoutine(rpc, json, done));
    }

    static IEnumerator PostRoutine(string rpc, string json, Action<bool, string> done)
    {
        using (var req = new UnityWebRequest(ProjectUrl + "/rest/v1/rpc/" + rpc, UnityWebRequest.kHttpVerbPOST))
        {
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("Accept", "application/json");
            req.SetRequestHeader("apikey", PublishableKey);
            req.timeout = 12;
            yield return req.SendWebRequest();
            string text = req.downloadHandler != null ? req.downloadHandler.text : "";
            bool ok = req.result == UnityWebRequest.Result.Success && req.responseCode >= 200 && req.responseCode < 300;
            if (!ok) Debug.LogWarning("[SupabaseLeaderboard] " + rpc + " failed (" + req.responseCode + " " + req.error + "): " + text);
            try { done?.Invoke(ok, ok ? text : (string.IsNullOrEmpty(text) ? req.error : text)); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }

    static string ErrorText(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "Leaderboard is offline. Check your connection.";
        if (raw.Contains("\"message\""))
        {
            int i = raw.IndexOf("\"message\"", StringComparison.Ordinal);
            int s = raw.IndexOf('"', raw.IndexOf(':', i) + 1);
            int e = s >= 0 ? raw.IndexOf('"', s + 1) : -1;
            if (s >= 0 && e > s) return "Leaderboard error: " + raw.Substring(s + 1, e - s - 1);
        }
        return raw.Length > 120 ? "Leaderboard is offline. Check your connection." : raw;
    }

    static string Field(string k, string v) => "\"" + k + "\":" + (v == null ? "null" : "\"" + Escape(v) + "\"");
    static string NumField(string k, long v) => "\"" + k + "\":" + (v > 0 ? v.ToString(System.Globalization.CultureInfo.InvariantCulture) : "null");

    static string Escape(string s)
    {
        var sb = new StringBuilder(s.Length + 8);
        foreach (char c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }

    internal class Runner : MonoBehaviour
    {
        static Runner _i;
        public static Runner Ensure()
        {
            if (_i != null) return _i;
            var go = new GameObject("SupabaseLeaderboardRunner");
            DontDestroyOnLoad(go);
            _i = go.AddComponent<Runner>();
            return _i;
        }
    }
}

/// <summary>
/// The player's custom leaderboard identity: display name + ISO country, a stable random player id and a private
/// secret (proves ownership of the leaderboard row). Never uses the Google Play Games account name.
/// </summary>
public static class LeaderboardProfile
{
    public const int MaxNameLength = 16;
    const string IdKey = "tc_lb_player_id";
    const string SecretKey = "tc_lb_secret";
    const string NameKey = "tc_lb_name";
    const string CountryKey = "tc_lb_country";
    const string ProfileTsKey = "tc_lb_profile_ts";
    const string SyncedKey = "tc_lb_synced";
    const string SentAvatarKey = "tc_lb_sent_avatar";

    /// Fired after the name or country changes (locally or from cloud save).
    public static event Action Changed;
    static int _revision;
    public static int Revision => _revision;

    public static string PlayerId
    {
        get
        {
            string id = PlayerPrefs.GetString(IdKey, "");
            if (!Guid.TryParse(id, out _))
            {
                id = Guid.NewGuid().ToString();
                PlayerPrefs.SetString(IdKey, id);
                PlayerPrefs.Save();
            }
            return id;
        }
    }

    public static string Secret
    {
        get
        {
            string s = PlayerPrefs.GetString(SecretKey, "");
            if (s.Length < 32)
            {
                var bytes = new byte[32];
                using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create()) rng.GetBytes(bytes);
                var sb = new StringBuilder(64);
                foreach (var b in bytes) sb.Append(b.ToString("x2"));
                s = sb.ToString();
                PlayerPrefs.SetString(SecretKey, s);
                PlayerPrefs.Save();
            }
            return s;
        }
    }

    public static string DisplayName => Sanitize(PlayerPrefs.GetString(NameKey, ""));
    public static bool HasName => !string.IsNullOrEmpty(DisplayName) && !IsPlaceholderName(DisplayName);
    public static string CountryCode => CountryCatalog.Normalize(PlayerPrefs.GetString(CountryKey, ""));
    public static long ProfileTimestamp => long.TryParse(PlayerPrefs.GetString(ProfileTsKey, "0"), out long t) ? t : 0;
    public static bool IsSynced => PlayerPrefs.GetInt(SyncedKey, 0) == 1 && PlayerPrefs.GetString(SentAvatarKey, "") == (AvatarUrlOrNull ?? "");

    /// Supplies the signed-in Play Games profile picture URL (null/"" when signed out -> default avatar on the board).
    /// Only the picture is used from Play Games, never the account name.
    public static Func<string> AvatarUrlProvider;

    public static string AvatarUrlOrNull
    {
        get
        {
            string u = null;
            try { u = AvatarUrlProvider?.Invoke(); } catch { }
            if (string.IsNullOrEmpty(u)) return null;
            u = u.Trim();
            return u.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && u.Length <= 600 && u.IndexOfAny(new[] { ' ', '"', '<', '>' }) < 0 ? u : null;
        }
    }

    /// Call after Play Games sign-in / sign-out: pushes the new profile picture to the leaderboard row if it changed.
    public static void RefreshAvatar()
    {
        if (!HasName || IsSynced) return;
        _revision++;
        SupabaseLeaderboard.UpsertProfile();
    }

    static bool IsPlaceholderName(string n) => string.Equals(n, "Player", StringComparison.OrdinalIgnoreCase);

    /// Removes rich-text markup characters, control characters and extra spaces; max 16 characters.
    public static string Sanitize(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        var sb = new StringBuilder(raw.Length);
        bool lastSpace = false;
        foreach (char c in raw.Trim())
        {
            if (char.IsControl(c) || c == '<' || c == '>') continue;
            bool sp = char.IsWhiteSpace(c);
            if (sp && lastSpace) continue;
            sb.Append(sp ? ' ' : c);
            lastSpace = sp;
        }
        string s = sb.ToString().Trim();
        return s.Length > MaxNameLength ? s.Substring(0, MaxNameLength).Trim() : s;
    }

    /// Saves name + country and pushes them to the leaderboard row (name and flag update everywhere).
    public static void SetProfile(string name, string countryCode, Action<bool, string> done = null)
    {
        string clean = Sanitize(name);
        if (string.IsNullOrEmpty(clean)) { done?.Invoke(false, "Please enter a name."); return; }
        PlayerPrefs.SetString(NameKey, clean);
        PlayerPrefs.SetString(CountryKey, CountryCatalog.Normalize(countryCode));
        PlayerPrefs.SetString(ProfileTsKey, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString());
        PlayerPrefs.SetInt(SyncedKey, 0);
        PlayerPrefs.Save();
        _revision++;
        Changed?.Invoke();
        SupabaseLeaderboard.UpsertProfile(done);
    }

    public static void SetCountry(string countryCode, Action<bool, string> done = null) => SetProfile(DisplayName, countryCode, done);

    /// Applies the platform account display name (e.g. Meta username) if no custom name is set yet.
    public static void ApplyPlatformNameIfEmpty(string platformName)
    {
        if (HasName) return;
        string clean = Sanitize(platformName);
        if (string.IsNullOrEmpty(clean) || IsPlaceholderName(clean)) return;
        PlayerPrefs.SetString(NameKey, clean);
        PlayerPrefs.SetString(ProfileTsKey, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString());
        PlayerPrefs.SetInt(SyncedKey, 0);
        PlayerPrefs.Save();
        _revision++;
        Changed?.Invoke();
        SupabaseLeaderboard.UpsertProfile();
    }

    internal static void MarkSynced(string sentAvatar) { PlayerPrefs.SetInt(SyncedKey, 1); PlayerPrefs.SetString(SentAvatarKey, sentAvatar ?? ""); PlayerPrefs.Save(); }
    internal static void MarkUnsynced() { PlayerPrefs.SetInt(SyncedKey, 0); PlayerPrefs.Save(); }

    // ---- cloud save (same leaderboard row on reinstall / new device) ----

    [Serializable]
    public class CloudState
    {
        public string playerId;
        public string secret;
        public string name;
        public string country;
        public long profileTs;
    }

    public static CloudState Export()
    {
        if (!PlayerPrefs.HasKey(IdKey) && !HasName) return null;
        return new CloudState { playerId = PlayerId, secret = Secret, name = DisplayName, country = CountryCode, profileTs = ProfileTimestamp };
    }

    /// Applies a cloud copy. The identity (id + secret) from the cloud always wins so every device shares one row;
    /// name/country come from whichever side was edited last.
    public static void Import(CloudState c)
    {
        if (c == null) return;
        bool changed = false;
        if (Guid.TryParse(c.playerId, out _) && !string.IsNullOrEmpty(c.secret) && c.secret.Length >= 32
            && (c.playerId != PlayerPrefs.GetString(IdKey, "") || c.secret != PlayerPrefs.GetString(SecretKey, "")))
        {
            PlayerPrefs.SetString(IdKey, c.playerId);
            PlayerPrefs.SetString(SecretKey, c.secret);
            PlayerPrefs.SetInt(SyncedKey, 0);
            changed = true;
        }
        string cloudName = Sanitize(c.name);
        if (!string.IsNullOrEmpty(cloudName) && !IsPlaceholderName(cloudName) && (c.profileTs > ProfileTimestamp || !HasName))
        {
            PlayerPrefs.SetString(NameKey, cloudName);
            PlayerPrefs.SetString(CountryKey, CountryCatalog.Normalize(c.country));
            PlayerPrefs.SetString(ProfileTsKey, Math.Max(c.profileTs, 1).ToString());
            PlayerPrefs.SetInt(SyncedKey, 0);
            changed = true;
        }
        if (!changed) return;
        PlayerPrefs.Save();
        _revision++;
        Changed?.Invoke();
        if (HasName) SupabaseLeaderboard.UpsertProfile();
    }

    /// Combines two cloud copies: identity (id + secret) from <paramref name="identityFirst"/> when it has one,
    /// name/country from whichever copy was edited last.
    public static string CombineJson(string identityFirst, string other)
    {
        CloudState a = null, b = null;
        try { if (!string.IsNullOrEmpty(identityFirst)) a = JsonUtility.FromJson<CloudState>(identityFirst); } catch { }
        try { if (!string.IsNullOrEmpty(other)) b = JsonUtility.FromJson<CloudState>(other); } catch { }
        if (a == null) return b == null ? "" : JsonUtility.ToJson(b);
        if (b == null) return JsonUtility.ToJson(a);
        bool aHasId = Guid.TryParse(a.playerId, out _) && !string.IsNullOrEmpty(a.secret);
        var r = new CloudState
        {
            playerId = aHasId ? a.playerId : b.playerId,
            secret = aHasId ? a.secret : b.secret,
        };
        var newer = b.profileTs > a.profileTs && !string.IsNullOrEmpty(Sanitize(b.name)) ? b : a;
        if (string.IsNullOrEmpty(Sanitize(newer.name))) newer = newer == a ? b : a;
        r.name = newer.name; r.country = newer.country; r.profileTs = newer.profileTs;
        return JsonUtility.ToJson(r);
    }

    public static string ExportJson() { var s = Export(); return s == null ? "" : JsonUtility.ToJson(s); }

    public static void ImportJson(string json)
    {
        if (string.IsNullOrEmpty(json)) return;
        try { Import(JsonUtility.FromJson<CloudState>(json)); } catch (Exception e) { Debug.LogWarning("[LeaderboardProfile] bad cloud state: " + e.Message); }
    }
}

/// <summary>ISO 3166-1 alpha-2 countries, automatic country detection and flag images.</summary>
public static class CountryCatalog
{
    public struct Country
    {
        public readonly string code;
        public readonly string name;
        public Country(string code, string name) { this.code = code; this.name = name; }
    }

    public static readonly Country[] All =
    {
        new Country("AF", "Afghanistan"),
            new Country("AL", "Albania"),
            new Country("DZ", "Algeria"),
            new Country("AS", "American Samoa"),
            new Country("AD", "Andorra"),
            new Country("AO", "Angola"),
            new Country("AI", "Anguilla"),
            new Country("AQ", "Antarctica"),
            new Country("AG", "Antigua and Barbuda"),
            new Country("AR", "Argentina"),
            new Country("AM", "Armenia"),
            new Country("AW", "Aruba"),
            new Country("AU", "Australia"),
            new Country("AT", "Austria"),
            new Country("AZ", "Azerbaijan"),
            new Country("BS", "Bahamas"),
            new Country("BH", "Bahrain"),
            new Country("BD", "Bangladesh"),
            new Country("BB", "Barbados"),
            new Country("BY", "Belarus"),
            new Country("BE", "Belgium"),
            new Country("BZ", "Belize"),
            new Country("BJ", "Benin"),
            new Country("BM", "Bermuda"),
            new Country("BT", "Bhutan"),
            new Country("BO", "Bolivia"),
            new Country("BA", "Bosnia and Herzegovina"),
            new Country("BW", "Botswana"),
            new Country("BV", "Bouvet Island"),
            new Country("BR", "Brazil"),
            new Country("IO", "British Indian Ocean Terr."),
            new Country("VG", "British Virgin Islands"),
            new Country("BN", "Brunei"),
            new Country("BG", "Bulgaria"),
            new Country("BF", "Burkina Faso"),
            new Country("BI", "Burundi"),
            new Country("CV", "Cabo Verde"),
            new Country("KH", "Cambodia"),
            new Country("CM", "Cameroon"),
            new Country("CA", "Canada"),
            new Country("BQ", "Caribbean Netherlands"),
            new Country("KY", "Cayman Islands"),
            new Country("CF", "Central African Republic"),
            new Country("TD", "Chad"),
            new Country("CL", "Chile"),
            new Country("CN", "China"),
            new Country("CX", "Christmas Island"),
            new Country("CC", "Cocos (Keeling) Islands"),
            new Country("CO", "Colombia"),
            new Country("KM", "Comoros"),
            new Country("CG", "Congo"),
            new Country("CK", "Cook Islands"),
            new Country("CR", "Costa Rica"),
            new Country("HR", "Croatia"),
            new Country("CU", "Cuba"),
            new Country("CW", "Curacao"),
            new Country("CY", "Cyprus"),
            new Country("CZ", "Czechia"),
            new Country("CI", "Cote d'Ivoire"),
            new Country("DK", "Denmark"),
            new Country("DJ", "Djibouti"),
            new Country("DM", "Dominica"),
            new Country("DO", "Dominican Republic"),
            new Country("CD", "DR Congo"),
            new Country("EC", "Ecuador"),
            new Country("EG", "Egypt"),
            new Country("SV", "El Salvador"),
            new Country("GQ", "Equatorial Guinea"),
            new Country("ER", "Eritrea"),
            new Country("EE", "Estonia"),
            new Country("SZ", "Eswatini"),
            new Country("ET", "Ethiopia"),
            new Country("FK", "Falkland Islands (Malvinas)"),
            new Country("FO", "Faroe Islands"),
            new Country("FJ", "Fiji"),
            new Country("FI", "Finland"),
            new Country("FR", "France"),
            new Country("GF", "French Guiana"),
            new Country("PF", "French Polynesia"),
            new Country("TF", "French Southern Territories"),
            new Country("GA", "Gabon"),
            new Country("GM", "Gambia"),
            new Country("GE", "Georgia"),
            new Country("DE", "Germany"),
            new Country("GH", "Ghana"),
            new Country("GI", "Gibraltar"),
            new Country("GR", "Greece"),
            new Country("GL", "Greenland"),
            new Country("GD", "Grenada"),
            new Country("GP", "Guadeloupe"),
            new Country("GU", "Guam"),
            new Country("GT", "Guatemala"),
            new Country("GG", "Guernsey"),
            new Country("GN", "Guinea"),
            new Country("GW", "Guinea-Bissau"),
            new Country("GY", "Guyana"),
            new Country("HT", "Haiti"),
            new Country("HM", "Heard & McDonald Islands"),
            new Country("HN", "Honduras"),
            new Country("HK", "Hong Kong"),
            new Country("HU", "Hungary"),
            new Country("IS", "Iceland"),
            new Country("IN", "India"),
            new Country("ID", "Indonesia"),
            new Country("IR", "Iran"),
            new Country("IQ", "Iraq"),
            new Country("IE", "Ireland"),
            new Country("IM", "Isle of Man"),
            new Country("IL", "Israel"),
            new Country("IT", "Italy"),
            new Country("JM", "Jamaica"),
            new Country("JP", "Japan"),
            new Country("JE", "Jersey"),
            new Country("JO", "Jordan"),
            new Country("KZ", "Kazakhstan"),
            new Country("KE", "Kenya"),
            new Country("KI", "Kiribati"),
            new Country("KW", "Kuwait"),
            new Country("KG", "Kyrgyzstan"),
            new Country("LA", "Laos"),
            new Country("LV", "Latvia"),
            new Country("LB", "Lebanon"),
            new Country("LS", "Lesotho"),
            new Country("LR", "Liberia"),
            new Country("LY", "Libya"),
            new Country("LI", "Liechtenstein"),
            new Country("LT", "Lithuania"),
            new Country("LU", "Luxembourg"),
            new Country("MO", "Macao"),
            new Country("MG", "Madagascar"),
            new Country("MW", "Malawi"),
            new Country("MY", "Malaysia"),
            new Country("MV", "Maldives"),
            new Country("ML", "Mali"),
            new Country("MT", "Malta"),
            new Country("MH", "Marshall Islands"),
            new Country("MQ", "Martinique"),
            new Country("MR", "Mauritania"),
            new Country("MU", "Mauritius"),
            new Country("YT", "Mayotte"),
            new Country("MX", "Mexico"),
            new Country("FM", "Micronesia"),
            new Country("MD", "Moldova"),
            new Country("MC", "Monaco"),
            new Country("MN", "Mongolia"),
            new Country("ME", "Montenegro"),
            new Country("MS", "Montserrat"),
            new Country("MA", "Morocco"),
            new Country("MZ", "Mozambique"),
            new Country("MM", "Myanmar"),
            new Country("NA", "Namibia"),
            new Country("NR", "Nauru"),
            new Country("NP", "Nepal"),
            new Country("NL", "Netherlands"),
            new Country("NC", "New Caledonia"),
            new Country("NZ", "New Zealand"),
            new Country("NI", "Nicaragua"),
            new Country("NE", "Niger"),
            new Country("NG", "Nigeria"),
            new Country("NU", "Niue"),
            new Country("NF", "Norfolk Island"),
            new Country("KP", "North Korea"),
            new Country("MK", "North Macedonia"),
            new Country("MP", "Northern Mariana Islands"),
            new Country("NO", "Norway"),
            new Country("OM", "Oman"),
            new Country("PK", "Pakistan"),
            new Country("PW", "Palau"),
            new Country("PS", "Palestine"),
            new Country("PA", "Panama"),
            new Country("PG", "Papua New Guinea"),
            new Country("PY", "Paraguay"),
            new Country("PE", "Peru"),
            new Country("PH", "Philippines"),
            new Country("PN", "Pitcairn"),
            new Country("PL", "Poland"),
            new Country("PT", "Portugal"),
            new Country("PR", "Puerto Rico"),
            new Country("QA", "Qatar"),
            new Country("RO", "Romania"),
            new Country("RU", "Russia"),
            new Country("RW", "Rwanda"),
            new Country("RE", "Reunion"),
            new Country("BL", "Saint Barthelemy"),
            new Country("SH", "Saint Helena"),
            new Country("LC", "Saint Lucia"),
            new Country("MF", "Saint Martin"),
            new Country("WS", "Samoa"),
            new Country("SM", "San Marino"),
            new Country("ST", "Sao Tome and Principe"),
            new Country("SA", "Saudi Arabia"),
            new Country("SN", "Senegal"),
            new Country("RS", "Serbia"),
            new Country("SC", "Seychelles"),
            new Country("SL", "Sierra Leone"),
            new Country("SG", "Singapore"),
            new Country("SX", "Sint Maarten"),
            new Country("SK", "Slovakia"),
            new Country("SI", "Slovenia"),
            new Country("SB", "Solomon Islands"),
            new Country("SO", "Somalia"),
            new Country("ZA", "South Africa"),
            new Country("GS", "South Georgia"),
            new Country("KR", "South Korea"),
            new Country("SS", "South Sudan"),
            new Country("ES", "Spain"),
            new Country("LK", "Sri Lanka"),
            new Country("KN", "St Kitts & Nevis"),
            new Country("PM", "St Pierre & Miquelon"),
            new Country("VC", "St Vincent & Grenadines"),
            new Country("SD", "Sudan"),
            new Country("SR", "Suriname"),
            new Country("SJ", "Svalbard and Jan Mayen"),
            new Country("SE", "Sweden"),
            new Country("CH", "Switzerland"),
            new Country("SY", "Syria"),
            new Country("TW", "Taiwan"),
            new Country("TJ", "Tajikistan"),
            new Country("TZ", "Tanzania"),
            new Country("TH", "Thailand"),
            new Country("TL", "Timor-Leste"),
            new Country("TG", "Togo"),
            new Country("TK", "Tokelau"),
            new Country("TO", "Tonga"),
            new Country("TT", "Trinidad and Tobago"),
            new Country("TN", "Tunisia"),
            new Country("TM", "Turkmenistan"),
            new Country("TC", "Turks and Caicos Islands"),
            new Country("TV", "Tuvalu"),
            new Country("TR", "Turkiye"),
            new Country("UM", "U.S. Outlying Islands"),
            new Country("VI", "U.S. Virgin Islands"),
            new Country("UG", "Uganda"),
            new Country("UA", "Ukraine"),
            new Country("AE", "United Arab Emirates"),
            new Country("GB", "United Kingdom"),
            new Country("US", "United States"),
            new Country("UY", "Uruguay"),
            new Country("UZ", "Uzbekistan"),
            new Country("VU", "Vanuatu"),
            new Country("VA", "Vatican City"),
            new Country("VE", "Venezuela"),
            new Country("VN", "Vietnam"),
            new Country("WF", "Wallis and Futuna"),
            new Country("EH", "Western Sahara"),
            new Country("YE", "Yemen"),
            new Country("ZM", "Zambia"),
            new Country("ZW", "Zimbabwe"),
            new Country("AX", "Aland Islands")
    };

    static Dictionary<string, string> _names;

    public static string Normalize(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        string s = raw.Trim().ToUpperInvariant();
        if (s == "UK") s = "GB";
        return s.Length == 2 && NameOf(s) != null ? s : "";
    }

    public static string NameOf(string code)
    {
        if (string.IsNullOrEmpty(code)) return null;
        if (_names == null)
        {
            _names = new Dictionary<string, string>(All.Length);
            foreach (var c in All) _names[c.code] = c.name;
        }
        return _names.TryGetValue(code.ToUpperInvariant(), out var n) ? n : null;
    }

    /// Device country without any network call: SIM country, then mobile network country, then the phone's locale region.
    public static string DetectOffline()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var tm = activity != null ? activity.Call<AndroidJavaObject>("getSystemService", "phone") : null)
            {
                if (tm != null)
                {
                    string sim = Normalize(tm.Call<string>("getSimCountryIso"));
                    if (sim != "") return sim;
                    string net = Normalize(tm.Call<string>("getNetworkCountryIso"));
                    if (net != "") return net;
                }
            }
        }
        catch { }
        try
        {
            using (var localeClass = new AndroidJavaClass("java.util.Locale"))
            using (var def = localeClass.CallStatic<AndroidJavaObject>("getDefault"))
            {
                string c = Normalize(def != null ? def.Call<string>("getCountry") : null);
                if (c != "") return c;
            }
        }
        catch { }
#endif
        try
        {
            string r = Normalize(System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName);
            if (r != "") return r;
        }
        catch { }
        return "";
    }

    [Serializable] class CountryIsResponse { public string country; }
    [Serializable] class ReverseGeoResponse { public string countryCode; }

    /// Order: device location (asks permission: Android coarse location / iOS When In Use; never required, 12-20 s
    /// timeout), then SIM country, mobile network country, phone region, then a free IP lookup. Always ISO2 or "".
    public static void Detect(Action<string> done)
    {
        SupabaseLeaderboard.Runner.Ensure().StartCoroutine(DetectRoutine(done));
    }

    static IEnumerator DetectRoutine(Action<string> done)
    {
        string cc = "";
        yield return DetectByLocation(c => cc = c);
        if (cc == "") cc = DetectOffline();
        if (cc == "") yield return DetectByIp(c => cc = c);
        done?.Invoke(Normalize(cc));
    }

    /// Approximate device location -> ISO2. Returns "" when permission is denied, location is off, or it times out.
    static IEnumerator DetectByLocation(Action<string> done)
    {
        string cc = "";
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
#if UNITY_ANDROID
        if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.CoarseLocation)
            && !UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.FineLocation))
        {
            bool answered = false;
            var cb = new UnityEngine.Android.PermissionCallbacks();
            cb.PermissionGranted += _ => answered = true;
            cb.PermissionDenied += _ => answered = true;
            UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.CoarseLocation, cb);
            float t0 = Time.realtimeSinceStartup;
            while (!answered && Time.realtimeSinceStartup - t0 < 20f) yield return null;
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.CoarseLocation)
                && !UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.FineLocation))
            { done?.Invoke(""); yield break; }
        }
        if (!Input.location.isEnabledByUser) { done?.Invoke(""); yield break; }
#endif
        // iOS shows the When In Use prompt (NSLocationWhenInUseUsageDescription) on Start().
        bool started = false;
        try { Input.location.Start(5000f, 5000f); started = true; } catch (Exception e) { Debug.LogWarning("[CountryCatalog] location start failed: " + e.Message); }
        if (started)
        {
            float t1 = Time.realtimeSinceStartup;
            while ((Input.location.status == LocationServiceStatus.Initializing || Input.location.status == LocationServiceStatus.Stopped)
                   && Time.realtimeSinceStartup - t1 < 15f)
                yield return null;
            if (Input.location.status == LocationServiceStatus.Running)
            {
                var d = Input.location.lastData;
                Input.location.Stop();
                yield return ReverseGeocode(d.latitude, d.longitude, c => cc = c);
            }
            else
            {
                try { Input.location.Stop(); } catch { }
            }
        }
#endif
        done?.Invoke(cc);
        yield break;
    }

    /// Free, key-less client-side reverse geocoding (BigDataCloud "reverse-geocode-client"); only the country code is used.
    static IEnumerator ReverseGeocode(float lat, float lng, Action<string> done)
    {
        string cc = "";
        string url = "https://api.bigdatacloud.net/data/reverse-geocode-client?latitude="
                     + lat.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                     + "&longitude=" + lng.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                     + "&localityLanguage=en";
        using (var req = UnityWebRequest.Get(url))
        {
            req.timeout = 8;
            yield return req.SendWebRequest();
            if (req.result == UnityWebRequest.Result.Success)
            {
                try { cc = Normalize(JsonUtility.FromJson<ReverseGeoResponse>(req.downloadHandler.text)?.countryCode); } catch { }
            }
        }
        done?.Invoke(cc);
    }

    static IEnumerator DetectByIp(Action<string> done)
    {
        string cc = "";
        using (var req = UnityWebRequest.Get("https://get.geojs.io/v1/ip/country"))
        {
            req.timeout = 6;
            yield return req.SendWebRequest();
            if (req.result == UnityWebRequest.Result.Success) cc = Normalize(req.downloadHandler.text);
        }
        if (cc == "")
        {
            using (var req = UnityWebRequest.Get("https://api.country.is/"))
            {
                req.timeout = 6;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    try { cc = Normalize(JsonUtility.FromJson<CountryIsResponse>(req.downloadHandler.text)?.country); } catch { }
                }
            }
        }
        done?.Invoke(cc);
    }

    // ---- flags: small PNGs from flagcdn.com (Unity fonts cannot draw flag emoji), cached in memory and on disk ----

    static readonly Dictionary<string, Texture2D> _flags = new Dictionary<string, Texture2D>();
    static readonly Dictionary<string, List<Action<Texture2D>>> _flagWaiters = new Dictionary<string, List<Action<Texture2D>>>();

    /// Synchronous lookup from memory or persistent disk cache (returns null if not yet downloaded).
    public static Texture2D TryGetCachedFlag(string code)
    {
        string cc = Normalize(code).ToLowerInvariant();
        if (cc == "") return null;
        if (_flags.TryGetValue(cc, out var t) && t != null) return t;
        if (cc == "il")
        {
            var ps = TryGetCachedFlag("ps");
            if (ps == null) return null;
            var stained = ApplyKetchupStains(ps);
            _flags["il"] = stained;
            return stained;
        }
        return ReadFlagFromDisk(cc);
    }

    static Texture2D ReadFlagFromDisk(string cc)
    {
        string path = Path.Combine(Application.persistentDataPath, "lb_flags", cc + ".png");
        try
        {
            if (File.Exists(path))
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (tex.LoadImage(File.ReadAllBytes(path)) && tex.width > 8)
                {
                    tex.wrapMode = TextureWrapMode.Clamp;
                    _flags[cc] = tex;
                    return tex;
                }
            }
        }
        catch { }
        return null;
    }

    /// Builds a copy of the flag texture with stylized tomato-ketchup splatters (keeping source untouched).
    static Texture2D ApplyKetchupStains(Texture2D src)
    {
        if (src == null || !src.isReadable) return src;
        int w = src.width, h = src.height;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var px = src.GetPixels();

        // Irregular condiment splats (cx, cy, radius, seed, hasDrip)
        (float cx, float cy, float r, float seed, bool drip)[] splats =
        {
            (0.56f, 0.56f, 0.145f, 1.3f, true),
            (0.36f, 0.34f, 0.115f, 2.7f, true),
            (0.75f, 0.30f, 0.095f, 4.1f, false),
            (0.46f, 0.74f, 0.048f, 5.2f, false),
            (0.69f, 0.72f, 0.042f, 6.4f, false),
            (0.24f, 0.62f, 0.040f, 0.8f, false),
            (0.84f, 0.56f, 0.036f, 3.5f, false),
        };

        Color baseRed = new Color(0.78f, 0.08f, 0.04f, 1f);
        Color darkRim = new Color(0.52f, 0.03f, 0.02f, 1f);
        Color glossRed = new Color(0.96f, 0.28f, 0.18f, 1f);
        float aspect = w / (float)Mathf.Max(1, h);

        for (int y = 0; y < h; y++)
        {
            float v = (y + 0.5f) / h;
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float bestCov = 0f;
                float glossAmt = 0f;
                float rimAmt = 0f;

                for (int s = 0; s < splats.Length; s++)
                {
                    var sp = splats[s];
                    float dx = (u - sp.cx) * aspect;
                    float dy = v - sp.cy;
                    float ang = Mathf.Atan2(dy, dx);
                    float wobble = 1f + 0.22f * Mathf.Sin(ang * 4f + sp.seed) + 0.14f * Mathf.Cos(ang * 7f - sp.seed * 1.7f);
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float effR = sp.r * wobble;
                    float cov = Mathf.Clamp01((effR - dist) * 28f);

                    if (sp.drip && Mathf.Abs(dx) < sp.r * 0.28f && dy < 0f && dy > -sp.r * 1.95f)
                    {
                        float dripWidth = sp.r * 0.26f * (1f - Mathf.Clamp01(-dy / (sp.r * 2.1f)) * 0.45f);
                        float dCov = Mathf.Clamp01((dripWidth - Mathf.Abs(dx)) * 32f);
                        cov = Mathf.Max(cov, dCov);
                    }

                    if (cov > bestCov)
                    {
                        bestCov = cov;
                        float edge = Mathf.Clamp01(1f - (effR - dist) / Mathf.Max(0.01f, effR * 0.35f));
                        rimAmt = Mathf.Max(rimAmt, edge * cov);
                        float hdx = dx + sp.r * 0.25f;
                        float hdy = dy - sp.r * 0.25f;
                        float hl = Mathf.Clamp01(1f - Mathf.Sqrt(hdx * hdx + hdy * hdy) / Mathf.Max(0.01f, sp.r * 0.45f));
                        glossAmt = Mathf.Max(glossAmt, hl * cov);
                    }
                }

                if (bestCov > 0.001f)
                {
                    Color stain = Color.Lerp(baseRed, darkRim, rimAmt * 0.55f);
                    stain = Color.Lerp(stain, glossRed, glossAmt * 0.65f);
                    int idx = y * w + x;
                    px[idx] = Color.Lerp(px[idx], stain, bestCov * 0.92f);
                    px[idx].a = 1f;
                }
            }
        }

        tex.SetPixels(px);
        tex.Apply(false, false);
        return tex;
    }

    /// Calls back with the flag texture (null when unknown / offline). Immediate when cached.
    public static void LoadFlag(string code, Action<Texture2D> done)
    {
        string cc = Normalize(code).ToLowerInvariant();
        if (cc == "") { done?.Invoke(null); return; }
        if (_flags.TryGetValue(cc, out var t) && t != null) { done?.Invoke(t); return; }

        if (cc == "il")
        {
            LoadFlag("ps", psTex =>
            {
                if (psTex == null) { done?.Invoke(null); return; }
                if (!_flags.TryGetValue("il", out var ilTex) || ilTex == null)
                {
                    ilTex = ApplyKetchupStains(psTex);
                    _flags["il"] = ilTex;
                }
                done?.Invoke(ilTex);
            });
            return;
        }

        var disk = ReadFlagFromDisk(cc);
        if (disk != null) { done?.Invoke(disk); return; }

        if (_flagWaiters.TryGetValue(cc, out var list)) { if (done != null) list.Add(done); return; }
        _flagWaiters[cc] = new List<Action<Texture2D>>();
        if (done != null) _flagWaiters[cc].Add(done);
        string path = Path.Combine(Application.persistentDataPath, "lb_flags", cc + ".png");
        SupabaseLeaderboard.Runner.Ensure().StartCoroutine(DownloadFlag(cc, path));
    }

    static IEnumerator DownloadFlag(string cc, string path)
    {
        Texture2D result = null;
        using (var req = UnityWebRequest.Get("https://flagcdn.com/w80/" + cc + ".png"))
        {
            req.timeout = 8;
            yield return req.SendWebRequest();
            if (req.result == UnityWebRequest.Result.Success)
            {
                byte[] bytes = req.downloadHandler.data;
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (bytes != null && tex.LoadImage(bytes) && tex.width > 8)
                {
                    tex.wrapMode = TextureWrapMode.Clamp;
                    result = tex;
                    _flags[cc] = tex;
                    try { Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, bytes); } catch { }
                }
            }
        }
        if (_flagWaiters.TryGetValue(cc, out var waiters))
        {
            _flagWaiters.Remove(cc);
            foreach (var w in waiters) { try { w(result); } catch (Exception e) { Debug.LogException(e); } }
        }
    }

    static readonly Dictionary<string, Sprite> _flagSprites = new Dictionary<string, Sprite>();

    public static void LoadFlagSprite(string code, Action<Sprite> done)
    {
        string cc = Normalize(code).ToLowerInvariant();
        if (cc == "") { done?.Invoke(null); return; }
        if (_flagSprites.TryGetValue(cc, out var sp) && sp != null) { done?.Invoke(sp); return; }
        LoadFlag(cc, tex =>
        {
            if (tex == null) { done?.Invoke(null); return; }
            if (!_flagSprites.TryGetValue(cc, out var s) || s == null)
            {
                s = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                _flagSprites[cc] = s;
            }
            done?.Invoke(s);
        });
    }
}
