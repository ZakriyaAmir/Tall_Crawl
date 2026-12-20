#if TALLCRAWL_META
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Meta Audience Network interstitial ads for Quest. Reward buttons call this instead of a rewarded video.
/// </summary>
public sealed class MetaAudienceInterstitial : MonoBehaviour
{
    public static MetaAudienceInterstitial Instance { get; private set; }
    public static bool IsReady { get { return Instance != null && Instance._ready; } }

    readonly Queue<Action> _main = new Queue<Action>();
    readonly object _gate = new object();

    bool _started;
    bool _loading;
    bool _ready;
    bool _showing;
    Action _pendingReward;
    Action _pendingClosed;

#if UNITY_ANDROID && !UNITY_EDITOR
    AndroidJavaObject _ad;
    InterstitialListener _listener;
#endif

    public static MetaAudienceInterstitial Ensure()
    {
        if (Instance != null) return Instance;
        var go = new GameObject("MetaAudienceInterstitial");
        DontDestroyOnLoad(go);
        return go.AddComponent<MetaAudienceInterstitial>();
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
            Debug.Log("[Meta Ads] Audience Network initialized.");
            Load();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Meta Ads] Audience Network init failed: " + e.Message);
        }
#else
        Debug.Log("[Meta Ads] Audience Network interstitial is device-only.");
#endif
    }

    public void Load()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_loading || _showing) return;
        if (string.IsNullOrEmpty(MetaQuestConfig.InterstitialPlacementId))
        {
            Debug.LogWarning("[Meta Ads] Interstitial placement id is empty.");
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
                _listener = new InterstitialListener(this);
                _ad = new AndroidJavaObject("com.facebook.ads.InterstitialAd", activity, MetaQuestConfig.InterstitialPlacementId);
                var builder = _ad.Call<AndroidJavaObject>("buildLoadAdConfig");
                builder = builder.Call<AndroidJavaObject>("withAdListener", _listener);
                var config = builder.Call<AndroidJavaObject>("build");
                _ad.Call("loadAd", config);
            }
            Debug.Log("[Meta Ads] Loading interstitial " + MetaQuestConfig.InterstitialPlacementId);
        }
        catch (Exception e)
        {
            _loading = false;
            _ready = false;
            Debug.LogWarning("[Meta Ads] Interstitial load failed: " + e.Message);
        }
#endif
    }

    public bool Show(Action onClosed)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_showing) return false;
        if (!_ready || _ad == null)
        {
            Load();
            return false;
        }
        try
        {
            bool loaded = _ad.Call<bool>("isAdLoaded");
            bool invalid = _ad.Call<bool>("isAdInvalidated");
            if (!loaded || invalid)
            {
                _ready = false;
                Load();
                return false;
            }
            _pendingClosed = onClosed;
            _showing = true;
            _ready = false;
            bool shown = _ad.Call<bool>("show");
            if (!shown)
            {
                _showing = false;
                _pendingClosed = null;
                Load();
                return false;
            }
            Debug.Log("[Meta Ads] Showing interstitial.");
            return true;
        }
        catch (Exception e)
        {
            _showing = false;
            _pendingClosed = null;
            Debug.LogWarning("[Meta Ads] Interstitial show failed: " + e.Message);
            Load();
            return false;
        }
#else
        if (onClosed != null) onClosed();
        return true;
#endif
    }

    public bool ShowForReward(Action onReward)
    {
        _pendingReward = onReward;
        bool shown = Show(GrantPendingReward);
        if (!shown) _pendingReward = null;
        return shown;
    }

    void GrantPendingReward()
    {
        var reward = _pendingReward;
        _pendingReward = null;
        if (reward != null) reward();
    }

    void HandleLoaded()
    {
        _loading = false;
        _ready = true;
        Debug.Log("[Meta Ads] Interstitial loaded.");
    }

    void HandleError(string message)
    {
        _loading = false;
        _ready = false;
        _showing = false;
        _pendingReward = null;
        _pendingClosed = null;
        Debug.LogWarning("[Meta Ads] Interstitial error: " + message);
    }

    void HandleDismissed()
    {
        _showing = false;
        var closed = _pendingClosed;
        _pendingClosed = null;
        Debug.Log("[Meta Ads] Interstitial closed.");
        if (closed != null) closed();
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
    sealed class InterstitialListener : AndroidJavaProxy
    {
        readonly MetaAudienceInterstitial _owner;

        public InterstitialListener(MetaAudienceInterstitial owner)
            : base("com.facebook.ads.InterstitialAdListener")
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

        public void onInterstitialDisplayed(AndroidJavaObject ad)
        {
            _owner.Enqueue(() => Debug.Log("[Meta Ads] Interstitial displayed."));
        }

        public void onInterstitialDismissed(AndroidJavaObject ad)
        {
            _owner.Enqueue(_owner.HandleDismissed);
        }
    }
#endif
}
#endif
