using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Tall Crawl leaderboard, served by Supabase (SupabaseLeaderboard.cs). Google Play Games leaderboards are no longer
/// used: private Play Games profiles hid new players on the public Play board. Play Games sign-in + cloud save stay.
///
/// The ONLY score is distance climbed in whole metres (TCSave.Best is the all-time best). Every finished run is sent;
/// the server keeps the player's best for All-Time, today and this week (day = 07:00 UTC reset, week starts Sunday
/// 07:00 UTC, the same reset the Play Games boards used). Rows show the player's custom name + country flag, never the
/// Play Games account name. Each row also carries the player's Play Games profile picture URL (default avatar when not
/// signed in). A run that could not be sent (offline) is retried later the same day. The high score (TCSave.Best) and the
/// custom name are kept in Play Games Saved Games by TCCloudSave, so signing in on a new device restores both.
/// </summary>
public static class TCLeaderboard
{
    public const int TopCount = SupabaseLeaderboard.TopCount;
    const string PendingRunKey = "tc_sb_pending_run";
    const string PendingDayKey = "tc_sb_pending_day";
    const string ConfirmedBestKey = "tc_sb_confirmed_best";

    public struct Entry
    {
        public int rank;
        public string playerName;
        public string userId;
        public long metres;
        public bool isLocalPlayer;
        public string countryCode;
        /// Play Games profile picture URL stored on the Supabase row ("" = default avatar).
        public string avatarUrl;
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

    public enum Range { AllTime, Weekly, Daily }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Boot()
    {
        // Only the store profile picture goes to the leaderboard row (never the account name); signed out = default avatar.
        LeaderboardProfile.AvatarUrlProvider = () =>
        {
            var account = PlatformServices.Account;
            return account != null && account.IsSignedIn ? account.AvatarUrl : null;
        };
        PlatformServices.WhenReady(HookStoreAvatar);
        // Name/country saved or identity restored from cloud save: make sure the best is on that row.
        LeaderboardProfile.Changed -= OnProfileChanged;
        LeaderboardProfile.Changed += OnProfileChanged;
    }

    static void HookStoreAvatar()
    {
        var account = PlatformServices.Account;
        if (account == null) return;
        account.Changed -= LeaderboardProfile.RefreshAvatar;
        account.Changed += LeaderboardProfile.RefreshAvatar;
    }

    static void OnProfileChanged()
    {
        if (LeaderboardProfile.HasName && TCSave.Best > ConfirmedBest()) SubmitBestIfNeeded();
    }

    public static string RangeLabel(Range r) => r == Range.Weekly ? "Weekly" : r == Range.Daily ? "Today's" : "All-Time";

    /// Same day boundary the server uses (07:00 UTC).
    static DateTime LeaderboardDay() => DateTime.UtcNow.AddHours(-7).Date;
    static string DayId(DateTime d) => d.ToString("yyyy-MM-dd");
    static DateTime WeekStart(DateTime d) => d.AddDays(-(int)d.DayOfWeek);

    static long ReadLong(string key) => long.TryParse(PlayerPrefs.GetString(key, ""), out long v) ? v : 0;

    /// Best confirmed by the server for the current leaderboard identity (stored as "playerId|metres", so a
    /// leaderboard identity restored from cloud save gets the local best sent again).
    static long ConfirmedBest()
    {
        string raw = PlayerPrefs.GetString(ConfirmedBestKey, "");
        int bar = raw.IndexOf('|');
        if (bar <= 0 || raw.Substring(0, bar) != LeaderboardProfile.PlayerId) return 0;
        return long.TryParse(raw.Substring(bar + 1), out long v) ? v : 0;
    }

    /// True when a finished run from today has not reached the server yet.
    public static bool HasPendingBestToday => PendingRunToday() > 0 || ConfirmedBest() < TCSave.Best;

    static long PendingRunToday()
    {
        long pending = ReadLong(PendingRunKey);
        if (pending <= 0) return 0;
        return PlayerPrefs.GetString(PendingDayKey, "") == DayId(LeaderboardDay()) ? pending : 0;
    }

    static bool PendingRunThisWeek(out long metres)
    {
        metres = ReadLong(PendingRunKey);
        if (metres <= 0) return false;
        if (!DateTime.TryParse(PlayerPrefs.GetString(PendingDayKey, ""), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var day)) return false;
        return WeekStart(day) == WeekStart(LeaderboardDay());
    }

    static void RememberPendingRun(long metres)
    {
        string today = DayId(LeaderboardDay());
        if (PlayerPrefs.GetString(PendingDayKey, "") == today && metres <= ReadLong(PendingRunKey)) return;
        PlayerPrefs.SetString(PendingRunKey, metres.ToString());
        PlayerPrefs.SetString(PendingDayKey, today);
        PlayerPrefs.Save();
    }

    static void ClearPending(long sentRun, long sentBest)
    {
        if (sentRun >= ReadLong(PendingRunKey)) { PlayerPrefs.DeleteKey(PendingRunKey); PlayerPrefs.DeleteKey(PendingDayKey); }
        if (sentBest > ConfirmedBest()) PlayerPrefs.SetString(ConfirmedBestKey, LeaderboardProfile.PlayerId + "|" + sentBest);
        PlayerPrefs.Save();
    }

    /// Called at the end of every run with the distance climbed.
    public static void SubmitRunDistance(long metres, bool isNewBest, Action<bool> onComplete = null)
    {
        if (metres <= 0) { onComplete?.Invoke(false); return; }
        RememberPendingRun(metres);
        SubmitBestIfNeeded(onComplete);
    }

    /// Sends today's unsent run (Today + Week + All-Time) and any all-time best the server has not confirmed yet
    /// (All-Time only, so an old best is never stamped into today's or this week's board).
    public static void SubmitBestIfNeeded(Action<bool> onComplete = null)
    {
        if (!LeaderboardProfile.HasName) { onComplete?.Invoke(false); return; }
        long today = PendingRunToday();
        long week = 0;
        if (today <= 0 && PendingRunThisWeek(out long w)) week = w;
        else week = today;
        long best = Math.Max(TCSave.Best, Math.Max(today, week));
        bool needBest = best > ConfirmedBest();
        if (today <= 0 && week <= 0 && !needBest) { onComplete?.Invoke(true); return; }
        long sentRun = Math.Max(today, week);
        SupabaseLeaderboard.SubmitScores(needBest ? best : 0, today, week, (ok, msg) =>
        {
            if (ok) ClearPending(sentRun, best);
            TCServices.Log("leaderboard_score_submitted", ("metres", sentRun > 0 ? sentRun : best), ("success", ok ? 1 : 0), ("how", "supabase"));
            if (!ok) Debug.LogWarning("[TCLeaderboard] submit failed: " + msg);
            onComplete?.Invoke(ok);
        });
    }

    /// All-time Top 20 (used by the Top 20 overtaken check).
    public static void FetchTop20AndMyRank(Action<Result> callback) => FetchTop20AndMyRank(Range.AllTime, callback);

    /// Top 20 + my rank for the range. For Weekly/Daily "my score" is my best in that span (0 if none).
    public static void FetchTop20AndMyRank(Range range, Action<Result> callback)
    {
        var sbRange = range == Range.Weekly ? SupabaseLeaderboard.Range.Weekly
            : range == Range.Daily ? SupabaseLeaderboard.Range.Daily : SupabaseLeaderboard.Range.AllTime;
        long mine = range == Range.AllTime ? TCSave.Best : 0;
        SupabaseLeaderboard.Fetch(sbRange, (ok, msg, rows) =>
        {
            if (!ok)
            {
                callback?.Invoke(new Result
                {
                    success = false, isAuthenticated = LeaderboardProfile.HasName, statusMessage = msg,
                    localPlayerMetres = mine, entries = new List<Entry>()
                });
                return;
            }
            int myRank = 0;
            long myScore = 0;
            var list = new List<Entry>(rows.Count);
            foreach (var r in rows)
            {
                if (r.isMe) { myRank = r.rank; myScore = r.score; }
                if (r.rank > TopCount) continue; // my own row outside the Top 20: shown in the rank card only
                list.Add(new Entry
                {
                    rank = r.rank,
                    playerName = r.displayName,
                    userId = r.playerId,
                    metres = r.score,
                    isLocalPlayer = r.isMe,
                    countryCode = r.countryCode,
                    avatarUrl = r.avatarUrl
                });
            }
            TCServices.Log("leaderboard_loaded", ("entries", list.Count), ("my_rank", myRank), ("range", range.ToString()));
            callback?.Invoke(new Result
            {
                success = true,
                isAuthenticated = LeaderboardProfile.HasName,
                statusMessage = "",
                localPlayerRank = myRank,
                localPlayerMetres = range == Range.AllTime ? Math.Max(myScore, mine) : myScore,
                entries = list
            });
        });
    }

    public static bool IsValidCountryCode(string code) => CountryCatalog.Normalize(code) != "";

    /// The player's chosen country (Settings / first-launch prompt).
    public static string GetLocalCountryCode() => LeaderboardProfile.CountryCode;

    public static string FormatMetres(long m) => m.ToString("N0") + " m";
}
