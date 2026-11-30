using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Mirrors the player's best distance (+ display name + FCM token) to the Firebase Cloud Function
/// functions/index.js:submitScore, which keeps a Top 20 copy in Firestore and sends an FCM push
/// ("NAME just climbed past you!") to anyone in the Top 20 who gets overtaken. Google Play Games has no
/// server callback for "you were passed", so this mirror is the only way to detect it.
///
/// Safe to ship before the function is deployed: a 404/403/5xx simply disables the mirror for the session
/// and the game carries on. All work happens on the main thread (Update), so callbacks from Play Games or
/// Firebase threads only set fields.
/// Logcat: adb logcat -s Unity | grep TCLbMirror
/// </summary>
public sealed class TCLeaderboardMirror : MonoBehaviour
{
    public const string Endpoint = "https://us-central1-tall-crawl-8ea97.cloudfunctions.net/submitScore";
    const string Game = "tallcrawl";
    const string LogPrefix = "[TCLbMirror] ";
    const string PidKey = "tc_lbm_pid", NameKey = "tc_lbm_name", ScoreKey = "tc_lbm_score", SentKey = "tc_lbm_sent";

    [Serializable]
    class Payload
    {
        public string game;
        public string playerId;
        public string name;
        public long score;
        public string token;
        public string tz;
    }

    static TCLeaderboardMirror _runner;
    static bool _booted;
    static volatile bool _dirty;
    static string _pendingPid, _pendingName;
    static long _pendingScore;
    static readonly object Gate = new object();

    bool _busy, _disabled, _loaded;
    string _lastToken;
    float _nextCheck;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (_booted) return;
        _booted = true;
#if UNITY_ANDROID && !UNITY_EDITOR
        var go = new GameObject(nameof(TCLeaderboardMirror));
        DontDestroyOnLoad(go);
        _runner = go.AddComponent<TCLeaderboardMirror>();
#endif
    }

    /// <summary>Thread-safe. Call after a successful leaderboard submit.</summary>
    public static void Report(string playerId, string displayName, long score)
    {
        if (string.IsNullOrEmpty(playerId) || score <= 0) return;
        lock (Gate)
        {
            _pendingPid = playerId;
            _pendingName = displayName;
            _pendingScore = score;
        }
        _dirty = true;
    }

    void Update()
    {
        if (_disabled || _busy) return;
        if (!_loaded)
        {
            _loaded = true;
            _dirty = true; // retry anything a previous session could not send
        }
        if (Time.unscaledTime >= _nextCheck)
        {
            _nextCheck = Time.unscaledTime + 5f;
            string token = PushNotificationService.CurrentToken;
            if (!string.IsNullOrEmpty(token) && token != _lastToken) { _lastToken = token; _dirty = true; }
        }
        if (!_dirty) return;
        _dirty = false;

        lock (Gate)
        {
            if (!string.IsNullOrEmpty(_pendingPid))
            {
                PlayerPrefs.SetString(PidKey, _pendingPid);
                PlayerPrefs.SetString(NameKey, _pendingName ?? "");
                PlayerPrefs.SetString(ScoreKey, _pendingScore.ToString());
                PlayerPrefs.Save();
                _pendingPid = null;
            }
        }

        var p = new Payload
        {
            game = Game,
            playerId = PlayerPrefs.GetString(PidKey, ""),
            name = PlayerPrefs.GetString(NameKey, ""),
            score = long.TryParse(PlayerPrefs.GetString(ScoreKey, "0"), out var s) ? s : 0,
            token = PushNotificationService.CurrentToken ?? "",
            tz = TimeZoneInfo.Local.Id,
        };
        if (string.IsNullOrEmpty(p.playerId) || p.score <= 0) return;
        string sig = Hash(p.playerId + "|" + p.name + "|" + p.score + "|" + p.token);
        if (sig == PlayerPrefs.GetString(SentKey, "")) return;
        StartCoroutine(Send(JsonUtility.ToJson(p), sig));
    }

    IEnumerator Send(string json, string sig)
    {
        _busy = true;
        using (var req = new UnityWebRequest(Endpoint, "POST"))
        {
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.timeout = 15;
            yield return req.SendWebRequest();

            if (req.result == UnityWebRequest.Result.Success)
            {
                PlayerPrefs.SetString(SentKey, sig);
                PlayerPrefs.Save();
                Debug.Log(LogPrefix + "score mirrored (" + req.downloadHandler.text + ")");
                _dirty = true; // a newer score may have arrived while sending
            }
            else
            {
                // Not deployed yet (404), blocked (403) or server error: stay quiet for the rest of this session.
                _disabled = true;
                Debug.Log(LogPrefix + "mirror unavailable (HTTP " + req.responseCode + ", " + req.error + "). Leaderboard alerts are off this session.");
            }
        }
        _busy = false;
    }

    static string Hash(string s)
    {
        unchecked
        {
            ulong h = 14695981039346656037UL;
            foreach (char c in s) { h ^= c; h *= 1099511628211UL; }
            return h.ToString("x16");
        }
    }
}
