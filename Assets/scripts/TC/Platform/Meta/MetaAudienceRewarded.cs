#if TALLCRAWL_META
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Meta Audience Network rewarded video ads for Quest.
/// Rewards are granted only when onRewardedVideoCompleted fires.
/// </summary>
public sealed class MetaAudienceRewarded : MonoBehaviour
{
    public static MetaAudienceRewarded Instance { get; private set; }

    public static bool IsReady
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return Instance != null && Instance.CheckReady();
#else
            return true;
#endif
        }
    }

    readonly Queue<Action> _main = new Queue<Action>();
    readonly object _gate = new object();

    bool _started;
    bool _loading;
    bool _ready;
    bool _showing;
    bool _rewardEarned;
    Action _pendingReward;

#if UNITY_ANDROID && !UNITY_EDITOR
    AndroidJavaObject _ad;
    RewardedListener _listener;
#endif

    public static MetaAudienceRewarded Ensure()
    {
        if (Instance != null) return Instance;
        var go = new GameObject("MetaAudienceRewarded");
        DontDestroyOnLoad(go);
        return go.AddComponent<MetaAudienceRewarded>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    void Start()
    {
        Boot();
    }

    void Update()
    {
        while (true)
        {
            Action action = null;
            lock (_gate)
            {
                if (_main.Count == 0) break;
                action = _main.Dequeue();
            }
            try { if (action != null) action(); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        DestroyAd();
    }

    public void Boot()
    {
        if (_started) return;
        _started = true;
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var ads = new AndroidJavaClass("com.facebook.ads.AudienceNetworkAds"))
            {
                ads.CallStatic("initialize", activity);
            }
            Debug.Log("[Meta Ads] Rewarded Video SDK initialized.");
            Load();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Meta Ads] Rewarded init failed: " + e.Message);
        }
#else
        Debug.Log("[Meta Ads] Rewarded Video is device-only (mocked ready in Editor).");
#endif
    }

    public void Load()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_loading || _showing) return;
        if (string.IsNullOrEmpty(MetaQuestConfig.RewardedPlacementId) || MetaQuestConfig.RewardedPlacementId == "YOUR_REWARDED_PLACEMENT_ID")
        {
            Debug.Log("[Meta Ads] Rewarded placement id not configured yet.");
            return;
        }
        try
        {
            DestroyAd();
            _loading = true;
            _ready = false;
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            {
                _listener = new RewardedListener(this);
                _ad = new AndroidJavaObject("com.facebook.ads.RewardedVideoAd", activity, MetaQuestConfig.RewardedPlacementId);
                var builder = _ad.Call<AndroidJavaObject>("buildLoadAdConfig");
                builder = builder.Call<AndroidJavaObject>("withAdListener", _listener);
                var config = builder.Call<AndroidJavaObject>("build");
                _ad.Call("loadAd", config);
            }
            Debug.Log("[Meta Ads] Loading rewarded video " + MetaQuestConfig.RewardedPlacementId);
        }
        catch (Exception e)
        {
            _loading = false;
            _ready = false;
            Debug.LogWarning("[Meta Ads] Rewarded load failed: " + e.Message);
        }
#endif
    }

    bool CheckReady()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_showing || !_ready || _ad == null) return false;
        try
        {
            return _ad.Call<bool>("isAdLoaded") && !_ad.Call<bool>("isAdInvalidated");
        }
        catch (Exception)
        {
            return false;
        }
#else
        return true;
#endif
    }

    public bool Show(Action onReward)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_showing) return false;
        if (!CheckReady())
        {
            Load();
            return false;
        }
        try
        {
            _pendingReward = onReward;
            _rewardEarned = false;
            _showing = true;
            _ready = false;
            bool shown = _ad.Call<bool>("show");
            if (!shown)
            {
                _showing = false;
                _pendingReward = null;
                _rewardEarned = false;
                Load();
                return false;
            }
            Debug.Log("[Meta Ads] Showing rewarded video.");
            return true;
        }
        catch (Exception e)
        {
            _showing = false;
            _pendingReward = null;
            _rewardEarned = false;
            Debug.LogWarning("[Meta Ads] Rewarded show failed: " + e.Message);
            Load();
            return false;
        }
#else
        if (onReward != null) onReward();
        return true;
#endif
    }

    void HandleLoaded()
    {
        _loading = false;
        _ready = true;
        Debug.Log("[Meta Ads] Rewarded video loaded.");
    }

    void HandleError(string message)
    {
        _loading = false;
        _ready = false;
        _showing = false;
        _rewardEarned = false;
        _pendingReward = null;
        Debug.LogWarning("[Meta Ads] Rewarded error: " + message);
    }

    void HandleCompleted()
    {
        _rewardEarned = true;
        Debug.Log("[Meta Ads] Rewarded video completed.");
    }

    void HandleClosed()
    {
        _showing = false;
        var reward = _rewardEarned ? _pendingReward : null;
        _pendingReward = null;
        _rewardEarned = false;
        Debug.Log("[Meta Ads] Rewarded video closed (earned=" + (reward != null) + ").");
        if (reward != null)
        {
            try { reward(); }
            catch (Exception e) { Debug.LogException(e); }
        }
        Load();
    }

    void Enqueue(Action action)
    {
        if (action == null) return;
        lock (_gate) _main.Enqueue(action);
    }

    void DestroyAd()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            if (_ad != null)
            {
                _ad.Call("destroy");
                _ad.Dispose();
            }
        }
        catch (Exception) { }
        _ad = null;
        _listener = null;
#endif
        _ready = false;
        _loading = false;
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    sealed class RewardedListener : AndroidJavaProxy
    {
        readonly MetaAudienceRewarded _owner;

        public RewardedListener(MetaAudienceRewarded owner)
            : base("com.facebook.ads.RewardedVideoAdListener")
        {
            _owner = owner;
        }

        public void onAdLoaded(AndroidJavaObject ad)
        {
            _owner.Enqueue(_owner.HandleLoaded);
        }

        public void onError(AndroidJavaObject ad, AndroidJavaObject error)
        {
            string message = "unknown";
            try { if (error != null) message = error.Call<string>("getErrorMessage"); }
            catch (Exception) { }
            _owner.Enqueue(() => _owner.HandleError(message));
        }

        public void onAdClicked(AndroidJavaObject ad) { }

        public void onLoggingImpression(AndroidJavaObject ad) { }

        public void onRewardedVideoCompleted()
        {
            _owner.Enqueue(_owner.HandleCompleted);
        }

        public void onRewardedVideoClosed()
        {
            _owner.Enqueue(_owner.HandleClosed);
        }
    }
#endif
}
#endif
