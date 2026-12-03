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
    const string PendingBestKey = "tc_lb_pending_best";
    const string PendingDayKey = "tc_lb_pending_day";
    const string CountryCacheKey = "tc_lb_country";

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

    /// True only when the player achieved a new personal best in an actual run today (same Play Games UTC day)
    /// that has not yet been submitted/confirmed. Prevents re-stamping old all-time bests into Daily/Weekly.
    public static bool HasPendingBestToday => GetPendingBestForToday() > 0;

    static string CurrentPlayGamesDay() => DateTime.UtcNow.AddHours(-7).ToString("yyyy-MM-dd");

    static long GetLastConfirmed()
    {
        string s = PlayerPrefs.GetString(LastSubmittedKey, "");
        if (long.TryParse(s, out long fromString)) return fromString;
        return PlayerPrefs.GetInt(LastSubmittedKey, 0);
    }

    static void SetLastConfirmed(long metres)
    {
        if (metres > GetLastConfirmed())
        {
            PlayerPrefs.SetString(LastSubmittedKey, metres.ToString());
        }
        if (metres >= GetPendingBestRaw())
        {
            PlayerPrefs.DeleteKey(PendingBestKey);
            PlayerPrefs.DeleteKey(PendingDayKey);
        }
        PlayerPrefs.Save();
    }

    static long GetPendingBestRaw()
    {
        string s = PlayerPrefs.GetString(PendingBestKey, "");
        return long.TryParse(s, out long v) ? v : 0;
    }

    static long GetPendingBestForToday()
    {
        long pending = GetPendingBestRaw();
        if (pending <= 0) return 0;
        string day = PlayerPrefs.GetString(PendingDayKey, "");
        if (day != CurrentPlayGamesDay())
        {
            // Stale from a prior Play Games day: clear so an old day's score is never stamped into Today/Weekly.
            PlayerPrefs.DeleteKey(PendingBestKey);
            PlayerPrefs.DeleteKey(PendingDayKey);
            PlayerPrefs.Save();
            return 0;
        }
        if (pending <= GetLastConfirmed())
        {
            PlayerPrefs.DeleteKey(PendingBestKey);
            PlayerPrefs.DeleteKey(PendingDayKey);
            PlayerPrefs.Save();
            return 0;
        }
        return pending;
    }

    static void SetPendingBestToday(long metres)
    {
        if (metres <= 0 || metres <= GetLastConfirmed()) return;
        string today = CurrentPlayGamesDay();
        if (PlayerPrefs.GetString(PendingDayKey, "") == today && metres <= GetPendingBestRaw()) return;
        PlayerPrefs.SetString(PendingBestKey, metres.ToString());
        PlayerPrefs.SetString(PendingDayKey, today);
        PlayerPrefs.Save();
    }

    /// Submits a score achieved in an actual finished run. If it is a new personal best and Play cannot
    /// confirm it immediately (e.g. offline/signed out), remembers it for retry later on the same Play Games day.
    public static void SubmitRunDistance(long metres, bool isNewBest, Action<bool> onComplete = null)
    {
        if (metres <= 0) { onComplete?.Invoke(false); return; }
        if (isNewBest) SetPendingBestToday(metres);
        SubmitDistance(metres, onComplete);
    }

    /// Submits an unconfirmed new personal best ONLY if it was achieved today (same Play Games day).
    public static void SubmitBestIfNeeded(Action<bool> onComplete = null)
    {
        long pending = GetPendingBestForToday();
        if (pending <= 0) { onComplete?.Invoke(false); return; }
        SubmitDistance(pending, onComplete);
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
        string scoreTag = BuildCountryScoreTag();
        try
        {
            if (TrySubmitScoreImmediate(metres, scoreTag, onComplete)) return;
            PgsDiagnostics.Log("submitScoreImmediate unavailable; falling back to ReportScore (unconfirmed until Play returns a rank)");
            Action<bool> onFallback = ok =>
            {
                // ReportScore is fire-and-forget; clear same-day pending retry after firing so launch/open won't loop
                // and stamp future Daily/Weekly buckets, while leaving LastSubmitted unset until All-Time confirms it.
                if (ok && metres >= GetPendingBestRaw())
                {
                    PlayerPrefs.DeleteKey(PendingBestKey);
                    PlayerPrefs.DeleteKey(PendingDayKey);
                    PlayerPrefs.Save();
                }
                PgsDiagnostics.Log("ReportScore fallback " + metres + "m invoked ok=" + ok + " (not marking confirmed)");
                TCServices.Log("leaderboard_score_submitted", ("metres", metres), ("success", 0), ("how", "reportscore_unconfirmed"));
                FinishSubmit(false, metres, onComplete);
            };
            if (!string.IsNullOrEmpty(scoreTag))
                PlayGamesPlatform.Instance.ReportScore(metres, LeaderboardId, scoreTag, onFallback);
            else
                PlayGamesPlatform.Instance.ReportScore(metres, LeaderboardId, onFallback);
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
    static bool TrySubmitScoreImmediate(long metres, string scoreTag, Action<bool> onComplete)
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
                _submitTask = !string.IsNullOrEmpty(scoreTag)
                    ? _submitClient.Call<AndroidJavaObject>("submitScoreImmediate", LeaderboardId, metres, scoreTag)
                    : _submitClient.Call<AndroidJavaObject>("submitScoreImmediate", LeaderboardId, metres);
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
        long pending = GetPendingBestForToday();
        if (pending > next) next = pending;
        // Do not immediately retry the same metres (ReportScore fallback would loop).
        // Only queued runs or today's pending PB continue here; never re-submit an old TCSave.Best.
        if (next > 0 && next != metres && TCPlayGames.IsSignedIn)
            SubmitDistance(next);
    }

    /// Fetches the Top 20 worldwide distances and the signed-in player's worldwide rank.
    /// Play Games time spans. There is no monthly span in Play Games; Daily is offered instead.
    public enum Range { AllTime, Weekly, Daily }

    public static string RangeLabel(Range r) => r == Range.Weekly ? "Weekly" : r == Range.Daily ? "Today's" : "All-Time";

    /// <summary>True when Play has previously confirmed an all-time submit (or returned a submitted score).</summary>
    public static bool HasConfirmedScore() => GetLastConfirmed() > 0;

    public enum PublicProfileVisibility
    {
        /// Confirmed score, public load succeeded, and Play gave no public rank (missing PlayerScore or rank &lt;= 0 / -1).
        LikelyPrivate,
        /// Public load succeeded and Play returned a public rank (&gt; 0).
        Public,
        /// Not signed in, no confirmed score, or the load failed. Do not prompt.
        Inconclusive
    }

    /// <summary>
    /// Practical private-profile check. There is no supported API for profileVisible.
    /// Loads the Public all-time collection and treats a hidden profile as: a confirmed
    /// score plus a successful load with no PlayerScore, or a rank of 0 / -1.
    /// </summary>
    public static void CheckPublicProfileVisibility(Action<PublicProfileVisibility> callback)
    {
        if (callback == null) return;
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!Configured || !TCPlayGames.IsSignedIn)
        {
            callback(PublicProfileVisibility.Inconclusive);
            return;
        }
        try
        {
            PlayGamesPlatform.Instance.LoadScores(
                LeaderboardId,
                LeaderboardStart.TopScores,
                TopCount,
                LeaderboardCollection.Public,
                LeaderboardTimeSpan.AllTime,
                data =>
                {
                    if (data == null || !data.Valid)
                    {
                        PgsDiagnostics.Log("public profile check: load failed ("
                                           + (data != null ? data.Status.ToString() : "unknown") + ")");
                        callback(PublicProfileVisibility.Inconclusive);
                        return;
                    }
                    bool hasPlayerInfo = data.PlayerScore != null;
                    int rank = hasPlayerInfo ? data.PlayerScore.rank : 0;
                    long raw = hasPlayerInfo && data.PlayerScore.value > 0 ? data.PlayerScore.value : 0;
                    if (raw > 0) SetLastConfirmed(raw);
                    if (!HasConfirmedScore() && raw <= 0)
                    {
                        PgsDiagnostics.Log("public profile check: no confirmed score (hasPlayerInfo="
                                           + hasPlayerInfo + " rank=" + rank + ")");
                        callback(PublicProfileVisibility.Inconclusive);
                        return;
                    }
                    // A current-player score can exist on the public board with rank -1 when hidden as private.
                    bool likelyPrivate = !hasPlayerInfo || rank <= 0;
                    PgsDiagnostics.Log("public profile check hasPlayerInfo=" + hasPlayerInfo
                                       + " rank=" + rank + " playerScore=" + (hasPlayerInfo ? data.PlayerScore.value.ToString() : "null")
                                       + " likelyPrivate=" + likelyPrivate);
                    callback(likelyPrivate
                        ? PublicProfileVisibility.LikelyPrivate
                        : PublicProfileVisibility.Public);
                });
        }
        catch (Exception e)
        {
            PgsDiagnostics.Warn("public profile check exception: " + e.Message);
            callback(PublicProfileVisibility.Inconclusive);
        }
#else
        callback(PublicProfileVisibility.Inconclusive);
#endif
    }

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
        bool hasPlayerInfo = data.PlayerScore != null;
        int myRank = hasPlayerInfo ? Math.Max(0, data.PlayerScore.rank) : 0;
        long rawPlayerScore = hasPlayerInfo && data.PlayerScore.value > 0 ? data.PlayerScore.value : 0;
        if (range == Range.AllTime && rawPlayerScore > 0) SetLastConfirmed(rawPlayerScore);
        long myScore = range == Range.AllTime ? Math.Max(rawPlayerScore, mine) : rawPlayerScore;
        // A private Play Games profile is omitted from Collection.Public (no rank / not in the list) even though
        // the submit succeeded. We never ask the player to go public; we add their own row locally instead.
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
            string status = list.Count == 0 ? "No distances yet. Climb to claim #1!" : "";
            TCServices.Log("leaderboard_loaded", ("entries", list.Count), ("my_rank", myRank), ("missing_public_rank", missingPublicRank ? 1 : 0));
            callback?.Invoke(new Result
            {
                success = true,
                isAuthenticated = true,
                statusMessage = status,
                localPlayerRank = myRank,
                localPlayerMetres = myScore,
                missingPublicRank = false,
                entries = list
            });
        }

        if (ids.Count == 0)
        {
            var solo = new List<Entry>();
            InsertLocalPlayer(solo, ref myRank, myScore, me, GetLocalCountryCode());
            Deliver(solo);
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
                string tagCountry = ExtractCountryCode((s as PlayGamesScore)?.metaData);
                list.Add(new Entry
                {
                    rank = s.rank,
                    playerName = names.TryGetValue(s.userID, out var n) ? n : (isMe ? TCPlayGames.DisplayName : "Player"),
                    userId = s.userID,
                    metres = s.value,
                    isLocalPlayer = isMe,
                    avatar = av,
                    avatarUrl = avUrl,
                    countryCode = !string.IsNullOrEmpty(tagCountry) ? tagCountry : (isMe ? localCountry : "")
                });
            }
            InsertLocalPlayer(list, ref myRank, myScore, me, localCountry);
            Deliver(list);
        });
    }

    /// Play omits private-profile players from the public collection. If my score is known (confirmed submit or
    /// Play's own player score) but I am not listed, insert my own row by score and compute my rank locally.
    static void InsertLocalPlayer(List<Entry> list, ref int myRank, long myScore, string me, string localCountry)
    {
        if (myScore <= 0) return;
        foreach (var e in list) if (e.isLocalPlayer) return;
        int pos = 0;
        while (pos < list.Count && list[pos].metres >= myScore) pos++; // ties: existing players first
        if (myRank <= 0 && pos < TopCount) myRank = pos + 1;
        if (pos >= TopCount) return; // below the loaded Top 20: no row, rank stays as Play reports it
        list.Insert(pos, new Entry
        {
            rank = pos + 1,
            playerName = string.IsNullOrEmpty(TCPlayGames.DisplayName) ? "You" : TCPlayGames.DisplayName,
            userId = me,
            metres = myScore,
            isLocalPlayer = true,
            avatarUrl = TCPlayGames.AvatarUrl,
            countryCode = localCountry
        });
        for (int i = pos + 1; i < list.Count; i++) { var e = list[i]; e.rank = i + 1; list[i] = e; }
        while (list.Count > TopCount) list.RemoveAt(list.Count - 1);
    }
#endif

    static Result Fail(bool authed, string msg, long mine) => new Result
    {
        success = false, isAuthenticated = authed, statusMessage = msg,
        localPlayerRank = 0, localPlayerMetres = mine, missingPublicRank = false, entries = new List<Entry>()
    };

    public static bool IsValidCountryCode(string code)
    {
        if (string.IsNullOrEmpty(code) || code.Length != 2) return false;
        char a = char.ToUpperInvariant(code[0]), b = char.ToUpperInvariant(code[1]);
        if (a < 'A' || a > 'Z' || b < 'A' || b > 'Z') return false;
        return !((a == 'I' && b == 'V') || (a == 'Z' && b == 'Z'));
    }

    public static void SetCachedCountryCode(string code)
    {
        if (!IsValidCountryCode(code)) return;
        string upper = code.ToUpperInvariant();
        if (PlayerPrefs.GetString(CountryCacheKey, "") == upper) return;
        PlayerPrefs.SetString(CountryCacheKey, upper);
        PlayerPrefs.Save();
    }

    static string BuildCountryScoreTag()
    {
        string cc = GetLocalCountryCode();
        return IsValidCountryCode(cc) ? "cc_" + cc.ToUpperInvariant() : null;
    }

    static string ExtractCountryCode(string metaData)
    {
        if (string.IsNullOrWhiteSpace(metaData)) return "";
        string s = metaData.Trim();
        if (s.StartsWith("cc_", StringComparison.OrdinalIgnoreCase) && s.Length == 5)
            s = s.Substring(3, 2);
        return IsValidCountryCode(s) ? s.ToUpperInvariant() : "";
    }

    public static string GetLocalCountryCode()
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
                    string net = tm.Call<string>("getNetworkCountryIso");
                    if (IsValidCountryCode(net)) return net.ToUpperInvariant();
                    string sim = tm.Call<string>("getSimCountryIso");
                    if (IsValidCountryCode(sim)) return sim.ToUpperInvariant();
                }
            }
        }
        catch { }
        try
        {
            using (var localeClass = new AndroidJavaClass("java.util.Locale"))
            using (var def = localeClass.CallStatic<AndroidJavaObject>("getDefault"))
            {
                string c = def != null ? def.Call<string>("getCountry") : null;
                if (IsValidCountryCode(c)) return c.ToUpperInvariant();
            }
        }
        catch { }
#endif
        try
        {
            string r = System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName;
            if (IsValidCountryCode(r)) return r.ToUpperInvariant();
        }
        catch { }
        string cached = PlayerPrefs.GetString(CountryCacheKey, "");
        return IsValidCountryCode(cached) ? cached.ToUpperInvariant() : "";
    }

    public static string FormatMetres(long m) => m.ToString("N0") + " m";
}
