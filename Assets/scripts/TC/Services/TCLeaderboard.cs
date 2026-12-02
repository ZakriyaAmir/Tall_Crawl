using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SocialPlatforms;
#if UNITY_ANDROID
using GooglePlayGames;
using GooglePlayGames.BasicApi;
using GooglePlayGames.OurUtils;
#endif

/// <summary>
/// Google Play Games leaderboard for Tall Crawl. The ONLY score is the best distance climbed (whole metres,
/// TCSave.Best). Ported from Wordwise Solitaire LeaderboardService (Top 20 worldwide + my worldwide rank).
/// Scores are submitted with LeaderboardsClient.submitScoreImmediate so a success is only recorded when
/// Play confirms it. A failed or unconfirmed best is retried on sign-in, at the end of a run, and when
/// the leaderboard is opened.
/// </summary>
public static class TCLeaderboard
{
    public const int TopCount = 20;
    const string LastSubmittedKey = "tc_lb_submitted";
    const string PublicShareHint =
        "Your best is saved on this device. Play Games may not list a public rank unless game activity is shared publicly. You can turn that on in the Play Games app, in your profile settings.";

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
        public bool missingPublicRank;
        public List<Entry> entries;
    }

    public static string LeaderboardId => TCGameServicesConfig.DistanceLeaderboardId;

    static bool Configured => !string.IsNullOrEmpty(LeaderboardId) && !LeaderboardId.StartsWith("REPLACE");

    static bool _submitBusy;
    static long _queuedSubmit;
#if UNITY_ANDROID && !UNITY_EDITOR
    static AndroidJavaObject _submitClient;
    static AndroidJavaObject _submitTask;
    static AndroidJavaProxy _submitListener;
#endif

    public static bool HasUnconfirmedBest
    {
        get
        {
            long best = TCSave.Best;
            return best > 0 && best > GetLastConfirmed();
        }
    }

    static long GetLastConfirmed()
    {
        string s = PlayerPrefs.GetString(LastSubmittedKey, "");
        if (long.TryParse(s, out long fromString)) return fromString;
        return PlayerPrefs.GetInt(LastSubmittedKey, 0);
    }

    static void SetLastConfirmed(long metres)
    {
        if (metres <= GetLastConfirmed()) return;
        PlayerPrefs.SetString(LastSubmittedKey, metres.ToString());
        PlayerPrefs.Save();
    }

    /// Submits TCSave.Best (best distance in metres). Called after a run that set a new best.
    public static void SubmitBest(Action<bool> onComplete = null)
    {
        SubmitDistance(TCSave.Best, onComplete);
    }

    /// Submits TCSave.Best only if Play has not yet confirmed that exact best (or a higher one).
    public static void SubmitBestIfNeeded(Action<bool> onComplete = null)
    {
        long best = TCSave.Best;
        if (best <= 0 || best <= GetLastConfirmed()) { onComplete?.Invoke(false); return; }
        SubmitDistance(best, onComplete);
    }

    public static void SubmitDistance(long metres, Action<bool> onComplete = null)
    {
        if (metres <= 0 || !Configured || !TCPlayGames.IsSignedIn) { onComplete?.Invoke(false); return; }
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_submitBusy)
        {
            if (metres > _queuedSubmit) _queuedSubmit = metres;
            PgsDiagnostics.Log("submit queued " + metres + "m (already in flight)");
            onComplete?.Invoke(false);
            return;
        }
        _submitBusy = true;
        try
        {
            if (TrySubmitScoreImmediate(metres, onComplete)) return;
            PgsDiagnostics.Log("submitScoreImmediate unavailable; falling back to ReportScore (unconfirmed until Play returns a rank)");
            PlayGamesPlatform.Instance.ReportScore(metres, LeaderboardId, ok =>
            {
                // ReportScore always callbacks true after a fire-and-forget JNI call, so do not
                // treat that as confirmation. Leave LastSubmitted unset so the best is retried.
                PgsDiagnostics.Log("ReportScore fallback " + metres + "m invoked ok=" + ok + " (not marking confirmed)");
                TCServices.Log("leaderboard_score_submitted", ("metres", metres), ("success", 0), ("how", "reportscore_unconfirmed"));
                FinishSubmit(false, metres, onComplete);
            });
        }
        catch (Exception e)
        {
            PgsDiagnostics.Warn("SubmitDistance exception: " + e.Message);
            FinishSubmit(false, metres, onComplete);
        }
#else
        onComplete?.Invoke(false);
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    static bool TrySubmitScoreImmediate(long metres, Action<bool> onComplete)
    {
        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var games = new AndroidJavaClass("com.google.android.gms.games.PlayGames"))
            {
                if (activity == null) return false;
                _submitClient = games.CallStatic<AndroidJavaObject>("getLeaderboardsClient", activity);
                if (_submitClient == null) return false;
                _submitTask = _submitClient.Call<AndroidJavaObject>("submitScoreImmediate", LeaderboardId, metres);
                if (_submitTask == null)
                {
                    DisposeSubmitJni();
                    return false;
                }

                _submitListener = new CompleteListener(task =>
                {
                    bool ok = false;
                    string detail = "";
                    try
                    {
                        ok = task != null && task.Call<bool>("isSuccessful");
                        if (ok)
                        {
                            detail = ReadSubmissionDetail(task, metres);
                            PgsDiagnostics.Log("submitScoreImmediate " + metres + "m confirmed" + detail);
                        }
                        else
                        {
                            using (var ex = task != null ? task.Call<AndroidJavaObject>("getException") : null)
                            {
                                detail = ex != null ? (ex.Call<string>("toString") ?? "unsuccessful") : "unsuccessful";
                            }
                            PgsDiagnostics.Warn("submitScoreImmediate " + metres + "m failed: " + detail);
                        }
                    }
                    catch (Exception e)
                    {
                        ok = false;
                        PgsDiagnostics.Warn("submitScoreImmediate callback exception: " + e.Message);
                    }

                    DisposeSubmitJni();
                    PlayGamesHelperObject.RunOnGameThread(() =>
                    {
                        if (ok)
                        {
                            SetLastConfirmed(metres);
                            TCServices.Log("leaderboard_score_submitted", ("metres", metres), ("success", 1), ("how", "immediate"));
                        }
                        else
                        {
                            TCServices.Log("leaderboard_score_submitted", ("metres", metres), ("success", 0), ("how", "immediate"));
                        }
                        FinishSubmit(ok, metres, onComplete);
                    });
                });
                _submitTask.Call<AndroidJavaObject>("addOnCompleteListener", _submitListener);
                return true;
            }
        }
        catch (Exception e)
        {
            DisposeSubmitJni();
            PgsDiagnostics.Log("submitScoreImmediate not used (" + e.GetType().Name + ": " + e.Message + ")");
            return false;
        }
    }

    static string ReadSubmissionDetail(AndroidJavaObject task, long metres)
    {
        try
        {
            using (var data = task.Call<AndroidJavaObject>("getResult"))
            {
                if (data == null) return "";
                // LeaderboardVariant.TIME_SPAN_ALL_TIME = 2
                using (var result = data.Call<AndroidJavaObject>("getScoreResult", 2))
                {
                    if (result == null) return "";
                    bool newBest = result.Call<bool>("isNewBest");
                    long raw = result.Call<long>("getRawScore");
                    return " allTimeRaw=" + raw + " newBest=" + newBest;
                }
            }
        }
        catch
        {
            return "";
        }
    }

    static void DisposeSubmitJni()
    {
        _submitListener = null;
        try { _submitTask?.Dispose(); } catch { }
        try { _submitClient?.Dispose(); } catch { }
        _submitTask = null;
        _submitClient = null;
    }

    class CompleteListener : AndroidJavaProxy
    {
        readonly Action<AndroidJavaObject> _callback;

        public CompleteListener(Action<AndroidJavaObject> callback)
            : base("com.google.android.gms.tasks.OnCompleteListener")
        {
            _callback = callback;
        }

        public void onComplete(AndroidJavaObject task)
        {
            _callback?.Invoke(task);
        }
    }
#endif

    static void FinishSubmit(bool confirmed, long metres, Action<bool> onComplete)
    {
        _submitBusy = false;
        onComplete?.Invoke(confirmed);
        long next = _queuedSubmit;
        _queuedSubmit = 0;
        long best = TCSave.Best;
        if (best > next && best > GetLastConfirmed()) next = best;
        // Do not immediately retry the same metres (ReportScore fallback would loop).
        // A later EndRun, sign-in, or leaderboard open will try again.
        if (next > 0 && next != metres && next > GetLastConfirmed() && TCPlayGames.IsSignedIn)
            SubmitDistance(next);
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
        FetchTop20AndMyRank(range, callback, alreadyRetriedSubmit: false);
    }

    static void FetchTop20AndMyRank(Range range, Action<Result> callback, bool alreadyRetriedSubmit)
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
                LeaderboardCollection.Public, ToSpan(range), data =>
                {
                    if (ShouldRetrySubmitForMissingRank(range, data, alreadyRetriedSubmit, mine))
                    {
                        bool hasInfo = data != null && data.PlayerScore != null;
                        int rank = hasInfo ? data.PlayerScore.rank : 0;
                        PgsDiagnostics.Log("LoadScores " + RangeLabel(range)
                                           + " hasPlayerInfo=" + hasInfo + " rank=" + rank
                                           + " localBest=" + mine + "; retrying submit then refetch once");
                        SubmitDistance(Math.Max(mine, TCSave.Best), _ =>
                            FetchTop20AndMyRank(range, callback, alreadyRetriedSubmit: true));
                        return;
                    }
                    OnScores(data, mine, range, callback);
                });
        }
        catch (Exception e) { callback?.Invoke(Fail(true, "Could not load leaderboard (" + e.Message + ").", mine)); }
#else
        callback?.Invoke(Fail(false, "Google Play Games leaderboards are available on Android devices.", mine));
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    static bool ShouldRetrySubmitForMissingRank(Range range, LeaderboardScoreData data, bool alreadyRetried, long mine)
    {
        if (alreadyRetried || range != Range.AllTime) return false;
        if (mine <= 0 && TCSave.Best <= 0) return false;
        if (data == null || !data.Valid) return false;
        if (!TCPlayGames.IsSignedIn) return false;
        int rank = data.PlayerScore != null ? data.PlayerScore.rank : 0;
        return data.PlayerScore == null || rank <= 0;
    }

    static LeaderboardTimeSpan ToSpan(Range r) =>
        r == Range.Weekly ? LeaderboardTimeSpan.Weekly : r == Range.Daily ? LeaderboardTimeSpan.Daily : LeaderboardTimeSpan.AllTime;

    static void OnScores(LeaderboardScoreData data, long mine, Range range, Action<Result> callback)
    {
        if (data == null || !data.Valid)
        {
            callback?.Invoke(Fail(true, "Could not load leaderboard (" + (data != null ? data.Status.ToString() : "unknown") + ").", mine));
            return;
        }
        bool hasPlayerInfo = data.PlayerScore != null;
        int myRank = hasPlayerInfo ? data.PlayerScore.rank : 0;
        long myScore = hasPlayerInfo ? (range == Range.AllTime ? Math.Max(data.PlayerScore.value, mine) : data.PlayerScore.value) : mine;
        bool missingPublicRank = range == Range.AllTime && myScore > 0 && myRank <= 0;
        PgsDiagnostics.Log("LoadScores " + RangeLabel(range)
                           + " valid=true hasPlayerInfo=" + hasPlayerInfo
                           + " rank=" + myRank + " playerScore=" + (hasPlayerInfo ? data.PlayerScore.value.ToString() : "null")
                           + " localBest=" + mine + " entries=" + (data.Scores != null ? data.Scores.Length : 0)
                           + (missingPublicRank ? " missingPublicRank=true" : ""));

        string me = TCPlayGames.UserId;
        IScore[] raw = data.Scores ?? Array.Empty<IScore>();
        var ids = new List<string>(raw.Length);
        foreach (var s in raw) if (s != null && !string.IsNullOrEmpty(s.userID)) ids.Add(s.userID);

        void Deliver(List<Entry> list)
        {
            string status = missingPublicRank ? PublicShareHint : (list.Count == 0 ? "No distances yet. Climb to claim #1!" : "");
            TCServices.Log("leaderboard_loaded", ("entries", list.Count), ("my_rank", myRank), ("missing_public_rank", missingPublicRank ? 1 : 0));
            callback?.Invoke(new Result
            {
                success = true,
                isAuthenticated = true,
                statusMessage = status,
                localPlayerRank = myRank,
                localPlayerMetres = myScore,
                missingPublicRank = missingPublicRank,
                entries = list
            });
        }

        if (ids.Count == 0)
        {
            Deliver(new List<Entry>());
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
            Deliver(list);
        });
    }
#endif

    static Result Fail(bool authed, string msg, long mine) => new Result
    {
        success = false, isAuthenticated = authed, statusMessage = msg,
        localPlayerRank = 0, localPlayerMetres = mine, missingPublicRank = false, entries = new List<Entry>()
    };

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
