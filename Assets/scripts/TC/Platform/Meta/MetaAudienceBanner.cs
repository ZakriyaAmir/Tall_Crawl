#if TALLCRAWL_META
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Meta Audience Network banner ad anchored at the bottom center of the Android window
/// when the Main Menu is visible and NoAds is not owned.
/// </summary>
public sealed class MetaAudienceBanner : MonoBehaviour
{
    public static MetaAudienceBanner Instance { get; private set; }

    readonly Queue<Action> _main = new Queue<Action>();
    readonly object _gate = new object();

    bool _started;
    bool _loaded;
    bool _wantShow;

#if UNITY_ANDROID && !UNITY_EDITOR
    AndroidJavaObject _adView;
    AndroidJavaObject _container;
    BannerListener _listener;
#endif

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
        DestroyBanner();
    }

    public void Boot()
    {
        if (_started) return;
        _started = true;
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
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var ads = new AndroidJavaClass("com.facebook.ads.AudienceNetworkAds"))
            {
                ads.CallStatic("initialize", activity);
                activity.Call("runOnUiThread", new AndroidJavaRunnable(CreateAndLoadOnUiThread));
            }
        }
        catch (Exception e)
        {
            TCSafeArea.BannerFailed = true;
            Debug.LogWarning("[Meta Ads] Banner init failed: " + e.Message);
        }
#else
        TCSafeArea.BannerFailed = true;
#endif
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    void CreateAndLoadOnUiThread()
    {
        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var adSizeCls = new AndroidJavaClass("com.facebook.ads.AdSize"))
            using (var bannerSize = adSizeCls.GetStatic<AndroidJavaObject>("BANNER_HEIGHT_50"))
            using (var gravityCls = new AndroidJavaClass("android.view.Gravity"))
            {
                _adView = new AndroidJavaObject("com.facebook.ads.AdView", activity, MetaQuestConfig.BannerPlacementId, bannerSize);
                _listener = new BannerListener(this);

                _container = new AndroidJavaObject("android.widget.FrameLayout", activity);
                int bottom = gravityCls.GetStatic<int>("BOTTOM");
                int centerH = gravityCls.GetStatic<int>("CENTER_HORIZONTAL");
                var lp = new AndroidJavaObject("android.widget.FrameLayout$LayoutParams", -2, -2, bottom | centerH);
                _container.Call("addView", _adView, lp);
                _container.Call("setVisibility", _wantShow && !TCSave.NoAds ? 0 : 8);

                var rootLp = new AndroidJavaObject("android.widget.FrameLayout$LayoutParams", -1, -1);
                activity.Call("addContentView", _container, rootLp);

                var builder = _adView.Call<AndroidJavaObject>("buildLoadAdConfig");
                builder = builder.Call<AndroidJavaObject>("withAdListener", _listener);
                var config = builder.Call<AndroidJavaObject>("build");
                _adView.Call("loadAd", config);
                Debug.Log("[Meta Ads] Loading banner " + MetaQuestConfig.BannerPlacementId);
            }
        }
        catch (Exception e)
        {
            Enqueue(() => { TCSafeArea.BannerFailed = true; });
            Debug.LogWarning("[Meta Ads] Banner load failed: " + e.Message);
        }
    }
#endif

    public void Show()
    {
        if (TCSave.NoAds) { Hide(); return; }
        _wantShow = true;
        if (!_started) Boot();
        ApplyVisibility();
    }

    public void Hide()
    {
        _wantShow = false;
        ApplyVisibility();
    }

    void ApplyVisibility()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_container == null) return;
        bool visible = _wantShow && _loaded && !TCSave.NoAds;
        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            {
                activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
                {
                    if (_container != null) _container.Call("setVisibility", visible ? 0 : 8);
                }));
            }
        }
        catch (Exception) { }
#endif
    }

    void HandleLoaded()
    {
        _loaded = true;
        TCSafeArea.BannerFailed = false;
        ApplyVisibility();
        Debug.Log("[Meta Ads] Banner loaded.");
    }

    void HandleError(string message)
    {
        _loaded = false;
        TCSafeArea.BannerFailed = true;
        ApplyVisibility();
        Debug.LogWarning("[Meta Ads] Banner error: " + message);
    }

    void Enqueue(Action action)
    {
        if (action == null) return;
        lock (_gate) _main.Enqueue(action);
    }

    void DestroyBanner()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            if (_adView != null) { _adView.Call("destroy"); _adView.Dispose(); }
            if (_container != null) _container.Dispose();
        }
        catch (Exception) { }
        _adView = null;
        _container = null;
        _listener = null;
#endif
        _loaded = false;
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    sealed class BannerListener : AndroidJavaProxy
    {
        readonly MetaAudienceBanner _owner;

        public BannerListener(MetaAudienceBanner owner)
            : base("com.facebook.ads.AdListener")
        {
            _owner = owner;
        }

        public void onError(AndroidJavaObject ad, AndroidJavaObject error)
        {
            string message = "unknown";
            try { if (error != null) message = error.Call<string>("getErrorMessage"); }
            catch (Exception) { }
            _owner.Enqueue(() => _owner.HandleError(message));
        }

        public void onAdLoaded(AndroidJavaObject ad)
        {
            _owner.Enqueue(_owner.HandleLoaded);
        }

        public void onAdClicked(AndroidJavaObject ad) { }

        public void onLoggingImpression(AndroidJavaObject ad) { }
    }
#endif
}
#endif
