using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
#if UNITY_ANDROID && !UNITY_EDITOR && !TALLCRAWL_META
using Unity.Notifications.Android;
#endif

/// <summary>
/// Top 20 "someone passed you" alert, fully on the device (no backend, Firebase Spark plan friendly).
/// On app open and resume (at most once every 30 min) while signed in to Play Games, loads the distance
/// leaderboard Top 20 + the player's rank (TCLeaderboard.FetchTop20AndMyRank) and compares it with the
/// snapshot saved last time. If the player was in the Top 20 and their rank got worse, the top-most player
/// who is newly above them is named in a popup on the main menu (or an immediate local notification if the
/// app is in the background at that moment). The first check only saves a snapshot. Any failure, offline
/// play or a signed-out player does nothing.
/// Logcat: adb logcat -s Unity | grep TCOvertake
/// </summary>
public sealed class TCOvertakeWatcher : MonoBehaviour
{
    const string SnapshotKey = "tc_ot_snapshot";
    const string LastCheckKey = "tc_ot_last_check";
    const double ThrottleMinutes = 30;
    const string LogPrefix = "[TCOvertake] ";

    // {name} = who passed you, {rank} = your rank now, {score} = their distance.
    static readonly string[][] PassedTexts =
    {
        new[] { "🕷️ {name} just climbed past you!", "You're now #{rank} in the Tall Crawl Top 20. Climb back up!" },
        new[] { "Overtaken by {name}!", "They climbed {score}. Ready to take your spot back?" },
        new[] { "Your Top 20 spot is under attack ⚠️", "{name} passed you. Are you ready to climb higher than before?" },
        new[] { "{name} is ahead of you now 😤", "You slipped to #{rank}. One more climb could fix that!" },
    };
    static readonly string[][] PushedOutTexts =
    {
        new[] { "You dropped out of the Top 20 😱", "{name} climbed {score} and pushed you out. Climb back in!" },
        new[] { "{name} knocked you off the Top 20", "Your spot is gone... for now. Go reclaim it!" },
    };

    [Serializable]
    class Snapshot
    {
        public string playerId;
        public int rank;
        public long score;
        public List<string> aboveIds = new List<string>();
        public List<string> aboveNames = new List<string>();
    }

    static bool _booted;
    static string[] _pendingPopup;   // { title, body } waiting for the main menu
    bool _busy, _paused;
    float _nextPoll;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (_booted) return;
        _booted = true;
#if UNITY_ANDROID && !UNITY_EDITOR
        var go = new GameObject(nameof(TCOvertakeWatcher));
        DontDestroyOnLoad(go);
        go.AddComponent<TCOvertakeWatcher>();
#endif
    }

    void OnApplicationPause(bool paused)
    {
        _paused = paused;
        if (!paused) _nextPoll = 0; // resume: check right away if the throttle allows
    }

    void Update()
    {
        if (_pendingPopup != null) TryShowPopup();
        if (_busy || _paused || Time.unscaledTime < _nextPoll) return;
        _nextPoll = Time.unscaledTime + 5f;
        try
        {
            if (TCAutomation.IsAutomatedRun() || !LeaderboardProfile.HasName) return;
            if (!Due()) return;
            PlayerPrefs.SetString(LastCheckKey, DateTime.UtcNow.Ticks.ToString());
            PlayerPrefs.Save();
            _busy = true;
            TCLeaderboard.FetchTop20AndMyRank(OnResult);
        }
        catch (Exception e)
        {
            _busy = false;
            Debug.LogWarning(LogPrefix + "check failed (" + e.Message + ")");
        }
    }

    static bool Due()
    {
        if (!long.TryParse(PlayerPrefs.GetString(LastCheckKey, ""), out long ticks)) return true;
        var last = new DateTime(ticks, DateTimeKind.Utc);
        var now = DateTime.UtcNow;
        return now < last || (now - last).TotalMinutes >= ThrottleMinutes;
    }

    void OnResult(TCLeaderboard.Result r)
    {
        _busy = false;
        try
        {
            string me = LeaderboardProfile.PlayerId;
            if (!r.success || string.IsNullOrEmpty(me) || r.localPlayerRank <= 0 || r.entries == null) return;

            var prev = Load();
            int now = r.localPlayerRank;
            if (prev != null && prev.playerId == me && prev.rank >= 1 && prev.rank <= TCLeaderboard.TopCount && now > prev.rank)
            {
                var before = new HashSet<string>(prev.aboveIds);
                TCLeaderboard.Entry? passer = null;
                foreach (var e in r.entries)
                {
                    if (e.isLocalPlayer || e.userId == me || string.IsNullOrEmpty(e.userId)) continue;
                    if (e.rank >= now) continue;          // not above me
                    if (before.Contains(e.userId)) continue; // was already above me
                    if (passer == null || e.rank < passer.Value.rank) passer = e;
                }
                if (passer != null) Alert(passer.Value, now);
                else Debug.Log(LogPrefix + "rank " + prev.rank + " -> " + now + " but no new player above; no alert");
            }
            Save(me, r);
        }
        catch (Exception e)
        {
            Debug.LogWarning(LogPrefix + "compare failed (" + e.Message + ")");
        }
    }

    void Alert(TCLeaderboard.Entry passer, int myRank)
    {
        var pool = myRank > TCLeaderboard.TopCount ? PushedOutTexts : PassedTexts;
        var t = pool[UnityEngine.Random.Range(0, pool.Length)];
        string name = string.IsNullOrWhiteSpace(passer.playerName) ? "Someone" : passer.playerName.Trim();
        string title = Fill(t[0], name, myRank, passer.metres);
        string body = Fill(t[1], name, myRank, passer.metres);
        Debug.Log(LogPrefix + "passed by " + name + " (now #" + myRank + ")");
        TCServices.Log("leaderboard_overtaken", ("rank", (object)myRank), ("pushed_out", (object)(myRank > TCLeaderboard.TopCount ? 1 : 0)));
        if (_paused) Notify(title, body);
        else _pendingPopup = new[] { title, body };
    }

    static string Fill(string s, string name, int rank, long metres) =>
        s.Replace("{name}", name).Replace("{rank}", rank.ToString()).Replace("{score}", TCLeaderboard.FormatMetres(metres));

    static void TryShowPopup()
    {
        // Only on the main menu, never mid-climb, and after the splash (~4 s).
        if (SceneManager.GetActiveScene().name != "MainMenu" || TCMenuUI.Instance == null) return;
        if (Time.timeSinceLevelLoad < 7f) return;
        var p = _pendingPopup;
        _pendingPopup = null;
        TCMenuUI.Instance.ShowOvertaken(StripEmoji(p[0]), StripEmoji(p[1]));
    }

    /// The menu font has no emoji glyphs; keep them for the system notification only.
    static string StripEmoji(string s)
    {
        var sb = new System.Text.StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (char.IsSurrogate(c) || c == '\uFE0F' || c == '\u200D' || (c >= '\u2190' && c <= '\u2BFF')) continue;
            sb.Append(c);
        }
        return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), "  +", " ").Trim();
    }

    static void Notify(string title, string body)
    {
#if UNITY_ANDROID && !UNITY_EDITOR && !TALLCRAWL_META
        try
        {
            if (!AndroidNotificationCenter.Initialize()) return;
            var n = new AndroidNotification(title, body, DateTime.Now.AddSeconds(2))
            {
                SmallIcon = "ic_stat_tallcrawl",
                ShouldAutoCancel = true,
                IntentData = "overtaken",
            };
            AndroidNotificationCenter.SendNotification(n, PushNotificationService.ChannelId);
        }
        catch (Exception e)
        {
            Debug.LogWarning(LogPrefix + "notification failed (" + e.Message + ")");
        }
#endif
    }

    static Snapshot Load()
    {
        string json = PlayerPrefs.GetString(SnapshotKey, "");
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonUtility.FromJson<Snapshot>(json); } catch { return null; }
    }

    static void Save(string me, TCLeaderboard.Result r)
    {
        var s = new Snapshot { playerId = me, rank = r.localPlayerRank, score = r.localPlayerMetres };
        foreach (var e in r.entries)
        {
            if (e.isLocalPlayer || e.userId == me || string.IsNullOrEmpty(e.userId) || e.rank >= r.localPlayerRank) continue;
            s.aboveIds.Add(e.userId);
            s.aboveNames.Add(e.playerName ?? "");
        }
        PlayerPrefs.SetString(SnapshotKey, JsonUtility.ToJson(s));
        PlayerPrefs.Save();
    }
}
