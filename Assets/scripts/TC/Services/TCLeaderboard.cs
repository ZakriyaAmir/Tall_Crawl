using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SocialPlatforms;
#if UNITY_ANDROID
using GooglePlayGames;
using GooglePlayGames.BasicApi;
#endif

/// <summary>
/// Google Play Games leaderboard for Tall Crawl. The ONLY score is the best distance climbed (whole metres,
/// TCSave.Best). Ported from Wordwise Solitaire LeaderboardService (Top 20 worldwide + my worldwide rank).
/// </summary>
public static class TCLeaderboard
{
    public const int TopCount = 20;
    const string LastSubmittedKey = "tc_lb_submitted";

    public struct Entry
    {
        public int rank;
        public string playerName;
        public string userId;
        public long metres;
        public bool isLocalPlayer;
        public Texture2D avatar;
        public string avatarUrl;
        public string countryCode;
    }

    public struct Result
    {
        public bool success;
        public bool isAuthenticated;
        public string statusMessage;
        public int localPlayerRank;
        public long localPlayerMetres;
        public List<Entry> entries;
    }

    public static string LeaderboardId => TCGameServicesConfig.DistanceLeaderboardId;

    static bool Configured => !string.IsNullOrEmpty(LeaderboardId) && !LeaderboardId.StartsWith("REPLACE");

    /// Submits TCSave.Best (best distance in metres). Called after a run that set a new best.
    public static void SubmitBest(Action<bool> onComplete = null)
    {
        SubmitDistance(TCSave.Best, onComplete);
    }

    /// Submits TCSave.Best only if it has not already been submitted (prevents re-stamping old all-time bests into Daily/Weekly on startup).
    public static void SubmitBestIfNeeded(Action<bool> onComplete = null)
    {
        long best = TCSave.Best;
        if (best <= 0 || best <= PlayerPrefs.GetInt(LastSubmittedKey, 0)) { onComplete?.Invoke(false); return; }
        SubmitDistance(best, onComplete);
    }

    public static void SubmitDistance(long metres, Action<bool> onComplete = null)
    {
        if (metres <= 0 || !Configured || !TCPlayGames.IsSignedIn) { onComplete?.Invoke(false); return; }
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            PlayGamesPlatform.Instance.ReportScore(metres, LeaderboardId, ok =>
            {
                PgsDiagnostics.Log("ReportScore " + metres + "m -> " + ok);
                if (ok) { PlayerPrefs.SetInt(LastSubmittedKey, (int)Math.Min(int.MaxValue, metres)); }
                TCServices.Log("leaderboard_score_submitted", ("metres", metres), ("success", ok ? 1 : 0));
                onComplete?.Invoke(ok);
            });
        }
        catch (Exception e) { PgsDiagnostics.Warn("ReportScore exception: " + e.Message); onComplete?.Invoke(false); }
#else
        onComplete?.Invoke(false);
#endif
    }

    /// Fetches the Top 20 worldwide distances and the signed-in player's worldwide rank.
    /// Play Games time spans. There is no monthly span in Play Games; Daily is offered instead.
    public enum Range { AllTime, Weekly, Daily }

    public static string RangeLabel(Range r) => r == Range.Weekly ? "Weekly" : r == Range.Daily ? "Today's" : "All-Time";

    /// All-time Top 20 (used by the Top 20 overtaken check).
    public static void FetchTop20AndMyRank(Action<Result> callback) => FetchTop20AndMyRank(Range.AllTime, callback);

    /// Top 20 + my rank for the given time span. For Weekly/Daily, "my score" is my best in that span (0 if none).
    public static void FetchTop20AndMyRank(Range range, Action<Result> callback)
    {
        long mine = range == Range.AllTime ? TCSave.Best : 0;
        if (!Configured)
        {
            callback?.Invoke(Fail(false, "Leaderboard ID is not configured (TCGameServicesConfig).", mine));
            return;
        }
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!TCPlayGames.IsSignedIn)
        {
            callback?.Invoke(Fail(false, "Sign in with Google Play Games to see the worldwide Top 20 and your rank.", mine));
            return;
        }
        try
        {
            PlayGamesPlatform.Instance.LoadScores(LeaderboardId, LeaderboardStart.TopScores, TopCount,
                LeaderboardCollection.Public, ToSpan(range), data => OnScores(data, mine, range, callback));
        }
        catch (Exception e) { callback?.Invoke(Fail(true, "Could not load leaderboard (" + e.Message + ").", mine)); }
#else
        callback?.Invoke(Fail(false, "Google Play Games leaderboards are available on Android devices.", mine));
#endif
    }

    static Result Fail(bool authed, string msg, long mine) => new Result
    {
        success = false, isAuthenticated = authed, statusMessage = msg,
        localPlayerRank = 0, localPlayerMetres = mine, entries = new List<Entry>()
    };

#if UNITY_ANDROID && !UNITY_EDITOR
    static LeaderboardTimeSpan ToSpan(Range r) =>
        r == Range.Weekly ? LeaderboardTimeSpan.Weekly : r == Range.Daily ? LeaderboardTimeSpan.Daily : LeaderboardTimeSpan.AllTime;

    static void OnScores(LeaderboardScoreData data, long mine, Range range, Action<Result> callback)
    {
        if (data == null || !data.Valid)
        {
            callback?.Invoke(Fail(true, "Could not load leaderboard (" + (data != null ? data.Status.ToString() : "unknown") + ").", mine));
            return;
        }
        int myRank = data.PlayerScore != null ? data.PlayerScore.rank : 0;
        long myScore = data.PlayerScore != null ? (range == Range.AllTime ? Math.Max(data.PlayerScore.value, mine) : data.PlayerScore.value) : mine;
        string me = TCPlayGames.UserId;
        IScore[] raw = data.Scores ?? Array.Empty<IScore>();
        var ids = new List<string>(raw.Length);
        foreach (var s in raw) if (s != null && !string.IsNullOrEmpty(s.userID)) ids.Add(s.userID);
        if (ids.Count == 0)
        {
            callback?.Invoke(new Result { success = true, isAuthenticated = true, statusMessage = "No distances yet. Climb to claim #1!",
                localPlayerRank = myRank, localPlayerMetres = myScore, entries = new List<Entry>() });
            return;
        }
        PlayGamesPlatform.Instance.LoadUsers(ids.ToArray(), profiles =>
        {
            var names = new Dictionary<string, string>();
            var avatars = new Dictionary<string, Texture2D>();
            var avatarUrls = new Dictionary<string, string>();
            if (profiles != null)
                foreach (var p in profiles)
                    if (p != null && !string.IsNullOrEmpty(p.id))
                    {
                        if (!string.IsNullOrWhiteSpace(p.userName)) names[p.id] = p.userName;
                        if (p.image != null) avatars[p.id] = p.image;
                        if (p is PlayGamesUserProfile pg && !string.IsNullOrEmpty(pg.AvatarURL)) avatarUrls[p.id] = pg.AvatarURL;
                    }
            string localCountry = GetLocalCountryCode();
            Debug.Log("[Leaderboard] entries=" + raw.Length + ", localCountry='" + localCountry + "'");
            var list = new List<Entry>(raw.Length);
            foreach (var s in raw)
            {
                if (s == null || list.Count >= TopCount) continue;
                bool isMe = !string.IsNullOrEmpty(me) && s.userID == me;
                avatars.TryGetValue(s.userID, out var av);
                avatarUrls.TryGetValue(s.userID, out var avUrl);
                if (isMe && string.IsNullOrEmpty(avUrl)) avUrl = TCPlayGames.AvatarUrl;
                list.Add(new Entry
                {
                    rank = s.rank,
                    playerName = names.TryGetValue(s.userID, out var n) ? n : (isMe ? TCPlayGames.DisplayName : "Player"),
                    userId = s.userID,
                    metres = s.value,
                    isLocalPlayer = isMe,
                    avatar = av,
                    avatarUrl = avUrl,
                    countryCode = isMe ? localCountry : ""
                });
            }
            TCServices.Log("leaderboard_loaded", ("entries", list.Count), ("my_rank", myRank));
            callback?.Invoke(new Result { success = true, isAuthenticated = true, statusMessage = "",
                localPlayerRank = myRank, localPlayerMetres = myScore, entries = list });
        });
    }
#endif

    public static string GetLocalCountryCode()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var localeClass = new AndroidJavaClass("java.util.Locale"))
            using (var def = localeClass.CallStatic<AndroidJavaObject>("getDefault"))
            {
                string c = def != null ? def.Call<string>("getCountry") : null;
                if (!string.IsNullOrEmpty(c) && c.Length == 2 && c != "IV" && c != "ZZ")
                    return c.ToUpperInvariant();
            }
        }
        catch { }
#endif
        try
        {
            string r = System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName;
            if (!string.IsNullOrEmpty(r) && r.Length == 2 && r != "IV" && r != "ZZ")
                return r.ToUpperInvariant();
        }
        catch { }
        return "";
    }

    public static string FormatMetres(long m) => m.ToString("N0") + " m";
}
