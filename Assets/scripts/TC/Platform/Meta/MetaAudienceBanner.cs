#if TALLCRAWL_META
using System;
using AudienceNetwork;
using UnityEngine;

/// <summary>
/// Meta Audience Network banner ad using the official AudienceNetwork Unity SDK,
/// positioned at AdPosition.BOTTOM on the Main Menu when NoAds is not owned.
/// </summary>
public sealed class MetaAudienceBanner : MonoBehaviour
{
    public static MetaAudienceBanner Instance { get; private set; }

    bool _started;
    bool _loaded;
    bool _wantShow;
    AdView _adView;

    public static MetaAudienceBanner Ensure()
    {
        if (Instance != null) return Instance;
        var go = new GameObject("MetaAudienceBanner");
        DontDestroyOnLoad(go);
        return go.AddComponent<MetaAudienceBanner>();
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
        DestroyBanner();
    }

    public void Boot()
    {
        if (_started) return;
        _started = true;
#if UNITY_ANDROID && !UNITY_EDITOR
        if (TCSave.NoAds) return;
        Load();
#else
        TCSafeArea.BannerFailed = true;
#endif
    }

    void Load()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (TCSave.NoAds) return;
        if (string.IsNullOrEmpty(MetaQuestConfig.BannerPlacementId) || MetaQuestConfig.BannerPlacementId == "YOUR_BANNER_PLACEMENT_ID")
        {
            TCSafeArea.BannerFailed = true;
            Debug.Log("[Meta Ads] Banner placement id not configured yet.");
            return;
        }
        try
        {
            DestroyBanner();
            _adView = new AdView(MetaQuestConfig.BannerPlacementId, AdSize.BANNER_HEIGHT_50);
            _adView.Register(gameObject);
            _adView.AdViewDidLoad = HandleLoaded;
            _adView.AdViewDidFailWithError = HandleError;
            _adView.LoadAd();
            Debug.Log("[Meta Ads] Loading banner " + MetaQuestConfig.BannerPlacementId);
        }
        catch (Exception e)
        {
            TCSafeArea.BannerFailed = true;
            Debug.LogWarning("[Meta Ads] Banner load failed: " + e.Message);
        }
#endif
    }

    public void Show()
    {
        if (TCSave.NoAds) { Hide(); return; }
        _wantShow = true;
#if UNITY_ANDROID && !UNITY_EDITOR
        if (!_started) Boot();
        if (_adView == null || !_adView.IsValid())
        {
            Load();
            return;
        }
        if (_loaded)
        {
            _adView.Show(AdPosition.BOTTOM);
            TCSafeArea.BannerFailed = false;
        }
#endif
    }

    public void Hide()
    {
        _wantShow = false;
        DestroyBanner();
    }

    void HandleLoaded()
    {
        _loaded = true;
        TCSafeArea.BannerFailed = false;
        Debug.Log("[Meta Ads] Banner loaded.");
        if (_wantShow && !TCSave.NoAds && _adView != null)
            _adView.Show(AdPosition.BOTTOM);
    }

    void HandleError(string error)
    {
        _loaded = false;
        TCSafeArea.BannerFailed = true;
        Debug.LogWarning("[Meta Ads] Banner error: " + error);
        DestroyBanner();
    }

    void DestroyBanner()
    {
        try { if (_adView != null) _adView.Dispose(); }
        catch (Exception) { }
        _adView = null;
        _loaded = false;
    }
}
#endif
