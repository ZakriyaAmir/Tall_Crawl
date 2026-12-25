#if TALLCRAWL_META
using System;
using AudienceNetwork;
using UnityEngine;

/// <summary>
/// Meta Audience Network interstitial ads using the official AudienceNetwork Unity SDK.
/// </summary>
public sealed class MetaAudienceInterstitial : MonoBehaviour
{
    public static MetaAudienceInterstitial Instance { get; private set; }
    public static bool IsReady { get { return Instance != null && Instance.CheckReady(); } }

    bool _started;
    bool _loading;
    bool _ready;
    bool _showing;
    Action _pendingClosed;
    InterstitialAd _ad;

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
        Load();
#else
        Debug.Log("[Meta Ads] Audience Network interstitial is device-only.");
#endif
    }

    public void Load()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_loading || _showing) return;
        if (string.IsNullOrEmpty(MetaQuestConfig.InterstitialPlacementId) || MetaQuestConfig.InterstitialPlacementId == "YOUR_PLACEMENT_ID")
        {
            Debug.Log("[Meta Ads] Interstitial placement id not configured yet.");
            return;
        }
        try
        {
            DestroyAd();
            _loading = true;
            _ready = false;
            _ad = new InterstitialAd(MetaQuestConfig.InterstitialPlacementId);
            _ad.Register(gameObject);
            _ad.InterstitialAdDidLoad = HandleLoaded;
            _ad.InterstitialAdDidFailWithError = HandleError;
            _ad.InterstitialAdDidClose = HandleDismissed;
            _ad.InterstitialAdActivityDestroyed = HandleDestroyed;
            _ad.LoadAd();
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

    bool CheckReady()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_showing || !_ready || _ad == null) return false;
        try { return _ad.IsValid(); }
        catch (Exception) { return false; }
#else
        return false;
#endif
    }

    public bool Show(Action onClosed)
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
            _pendingClosed = onClosed;
            _showing = true;
            _ready = false;
            bool shown = _ad.Show();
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

    void HandleLoaded()
    {
        _loading = false;
        _ready = true;
        Debug.Log("[Meta Ads] Interstitial loaded.");
    }

    void HandleError(string error)
    {
        _loading = false;
        _ready = false;
        _showing = false;
        _pendingClosed = null;
        Debug.LogWarning("[Meta Ads] Interstitial error: " + error);
        DestroyAd();
    }

    void HandleDismissed()
    {
        _showing = false;
        var closed = _pendingClosed;
        _pendingClosed = null;
        Debug.Log("[Meta Ads] Interstitial closed.");
        DestroyAd();
        if (closed != null) closed();
        Load();
    }

    void HandleDestroyed()
    {
        if (_showing) HandleDismissed();
        else DestroyAd();
    }

    void DestroyAd()
    {
        try { if (_ad != null) _ad.Dispose(); }
        catch (Exception) { }
        _ad = null;
        _ready = false;
        _loading = false;
    }
}
#endif
