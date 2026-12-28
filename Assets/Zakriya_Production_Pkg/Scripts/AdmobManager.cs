using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using UnityEngine;
using GoogleMobileAds.Api;

/// Google Mobile Ads (AdMob) wrapper for Tall Crawl.
/// - Uses configured production IDs on Android when AdsManager.testMode is false, or Google test IDs when testMode is true.
/// - Every SDK callback is marshalled onto the Unity main thread before touching Unity APIs
///   (Android raises GMA callbacks on a Java thread; StartCoroutine / gameObject / UI calls
///   from there throw and silently kill the ad flow).
/// - Interstitial and rewarded are preloaded after init and reloaded after every close / failure.
public class AdmobManager : MonoBehaviour
{
    public static AdmobManager Instance;

    public const string ANDROID_BANNER_ID = "ca-app-pub-5636251467539590/9786897549";
    public const string ANDROID_INTERSTITIAL_ID = "ca-app-pub-5636251467539590/6446418338";
    public const string ANDROID_REWARDED_ID = "ca-app-pub-5636251467539590/9123397615";

    public const string IOS_BANNER_ID = "ca-app-pub-5636251467539590/6082748418";
    public const string IOS_INTERSTITIAL_ID = "ca-app-pub-5636251467539590/6442548902";
    public const string IOS_REWARDED_ID = "ca-app-pub-5636251467539590/8469946446";

    public const string OFFICIAL_BANNER_TEST_ID = "ca-app-pub-3940256099942544/6300978111";
    public const string OFFICIAL_INTERSTITIAL_TEST_ID = "ca-app-pub-3940256099942544/1033173712";
    public const string OFFICIAL_REWARDED_TEST_ID = "ca-app-pub-3940256099942544/5224354917";

    public bool isRewardedAdReady = false;
    [NonSerialized] public bool isInitialized = false;

    BannerView _bannerView;
    InterstitialAd _interstitialAd;
    RewardedAd _rewardedAd;
    RewardedInterstitialAd _rewardedInterstitialAd;
    AppOpenAd _appOpenAd;

    string _adBannerUnitId, _adInterstitialUnitId, _adRewardedUnitId, _adRewardedInterstitialUnitId, _adAppOpenAdUnitId;
    AdsManager _AdsManager;

    const float AdExpirySeconds = 3000f; // 50 minutes (AdMob cache expires ~60m)
    const float InterstitialCooldownSeconds = 60f;
    const float BannerRetryCooldownSeconds = 15f;
    const int MaxRetries = 3;

    bool _initStarted;
    bool _bannerRequestedVisible, _isBannerLoading, _isBannerLoaded;
    bool _isInterstitialLoading, _isRewardedLoading;
    int _bannerFails, _interstitialFails, _rewardedFails;
    float _interstitialLoadedAt = -1f, _rewardedLoadedAt = -1f;
    float _interstitialLoadStart = -1f, _rewardedLoadStart = -1f, _bannerLoadStart = -1f;
    float _lastInterstitialShownAt = -999f, _lastBannerFailAt = -999f;
    Coroutine _bannerRetryCo;
    Action _pendingInterstitialClosed;
    bool _interstitialWantPreload, _rewardedWantPreload;

    Action _pendingRewardedCallback;
    bool _rewardEarned;

    static bool IsNoAdsActive => PlayerPrefs.GetInt("noAds", 0) == 1 || TCSave.NoAds;
    bool IsTestMode => _AdsManager != null && _AdsManager.testMode;

    /// Tracks how many full-screen ads (interstitial/rewarded) are currently active.
    static int _activeFullScreenAds = 0;
    static float _previousTimeScale = 1f;

    /// Fired on the main thread when an interstitial or rewarded ad opens.
    public static event Action OnFullScreenAdOpened;

    /// Fired on the main thread when an interstitial or rewarded ad closes.
    public static event Action OnFullScreenAdClosed;

    public static void HandleAdOpened()
    {
        _activeFullScreenAds++;
        if (_activeFullScreenAds == 1)
        {
            _previousTimeScale = Time.timeScale;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            Debug.Log("[AdmobManager] Full screen ad opened: paused time & muted audio.");
        }
        OnFullScreenAdOpened?.Invoke();
    }

    public static void HandleAdClosed()
    {
        if (_activeFullScreenAds > 0)
        {
            _activeFullScreenAds--;
            if (_activeFullScreenAds == 0)
            {
                AudioListener.pause = false;
                TCSave.Apply();
                // Restore timeScale only if game is not paused / game over
                var gm = gameManager.Instance;
                var pl = player.Instance;
                if ((gm != null && gm.IsPaused) || (pl != null && pl.GameOver))
                {
                    // keep paused / frozen
                }
                else
                {
                    Time.timeScale = _previousTimeScale > 0f ? _previousTimeScale : 1f;
                }
                Debug.Log("[AdmobManager] Full screen ad closed: unpaused time & restored audio.");
            }
        }
        OnFullScreenAdClosed?.Invoke();
    }

    // ---------------------------------------------------------------- main-thread dispatch
    static readonly ConcurrentQueue<Action> _mainQueue = new ConcurrentQueue<Action>();
    static void OnMain(Action a) { if (a != null) _mainQueue.Enqueue(a); }

    void Update()
    {
        while (_mainQueue.TryDequeue(out var a))
        {
            try { a(); } catch (Exception e) { Debug.LogException(e); }
        }
    }

    void LogFirebaseEvent(string eventName) { TCServices.Log(eventName); }

    /// Sends the AdMob load-failure code/message to Firebase Analytics (event "ad_load_failed") so a store build
    /// that shows no ads can be diagnosed without logcat (code 3 = no fill / app not yet approved, 2 = network,
    /// 1 = invalid request / ad unit id, 0 = internal error).
    static void ReportLoadFail(string type, LoadAdError error)
    {
        try
        {
            int code = error != null ? error.GetCode() : -1;
            string msg = error != null ? error.GetMessage() : "null";
            if (msg != null && msg.Length > 90) msg = msg.Substring(0, 90);
            TCServices.Log("ad_load_failed", ("type", type), ("code", code), ("msg", msg));
        }
        catch (Exception) { }
    }

    public void RefreshUnitIds(bool forceReset = false)
    {
        if (_AdsManager == null) _AdsManager = GetComponent<AdsManager>();
        if (!forceReset && !string.IsNullOrEmpty(_adRewardedUnitId)) return;
        if (_AdsManager != null)
        {
            if (_AdsManager.testMode)
                _AdsManager.ApplyOfficialTestIds();
            else
                _AdsManager.ApplyProductionIds();

            _adBannerUnitId = _AdsManager.AdmobBannerUnitId;
            _adInterstitialUnitId = _AdsManager.AdmobInterstitialUnitId;
            _adRewardedUnitId = _AdsManager.AdmobRewardedUnitId;
            _adRewardedInterstitialUnitId = _AdsManager.AdmobRewardedInterstitialUnitId;
            _adAppOpenAdUnitId = _AdsManager.AdmobAppOpenAdUnitId;
        }
        else
        {
#if UNITY_IOS || UNITY_IPHONE
            _adBannerUnitId = IOS_BANNER_ID;
            _adInterstitialUnitId = IOS_INTERSTITIAL_ID;
            _adRewardedUnitId = IOS_REWARDED_ID;
#else
            _adBannerUnitId = ANDROID_BANNER_ID;
            _adInterstitialUnitId = ANDROID_INTERSTITIAL_ID;
            _adRewardedUnitId = ANDROID_REWARDED_ID;
#endif
        }
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
        RefreshUnitIds(true);
    }

    void Start() { Initialize(); }

    public void Initialize()
    {
        if (_initStarted) return;
        if (!Application.isMobilePlatform && !Application.isEditor) return; // no desktop client
        _initStarted = true;

        MobileAds.SetRequestConfiguration(new RequestConfiguration
        {
            TestDeviceIds = new List<string> { AdRequest.TestDeviceSimulator, "AAF6E9CA381F9FB97840D63DB7169163" }
        });

        if (Debug.isDebugBuild && !IsTestMode)
        {
            Debug.LogWarning("[AdmobManager] Debug build running with LIVE AdMob IDs! Verify your device ID is registered in TestDeviceIds or enable testMode.");
        }

        Debug.Log("[AdmobManager] Initializing Google Mobile Ads SDK...");
        MobileAds.Initialize(status => OnMain(() =>
        {
            isInitialized = true;
            Debug.Log("[AdmobManager] Google Mobile Ads initialized.");
            RefreshUnitIds(false);
            // Intent-based preloading only: do not blindly fetch interstitial/rewarded on boot.
            if (_interstitialWantPreload && !IsNoAdsActive) LoadInterstitialAd();
            if (_rewardedWantPreload) LoadRewardedAd();
            if (_bannerRequestedVisible && !IsNoAdsActive) showBannerAd();
        }));
    }

    static AdRequest NewRequest() { return new AdRequest(); }

    IEnumerator After(float delay, Action a)
    {
        yield return new WaitForSecondsRealtime(delay);
        a();
    }

    static float Backoff(int fails) { return Mathf.Min(60f, 4f * Mathf.Pow(2f, Mathf.Max(0, fails - 1))); }

    static void ReportAdLoaded(string type, float loadStart)
    {
        if (loadStart < 0f) return;
        long ms = (long)Mathf.Max(0f, (Time.realtimeSinceStartup - loadStart) * 1000f);
        TCServices.Log("ad_loaded", ("type", type), ("latency_ms", ms));
    }

    static void ReportAdPaid(string type, AdValue val)
    {
        if (val == null) return;
        TCServices.Log("ad_paid",
            ("type", type),
            ("value_micros", val.Value),
            ("currency", val.CurrencyCode ?? ""),
            ("precision", (int)val.Precision));
    }

    void DiscardExpiredInterstitial()
    {
        if (_interstitialAd != null && _interstitialLoadedAt >= 0f
            && (Time.realtimeSinceStartup - _interstitialLoadedAt) > AdExpirySeconds)
        {
            Debug.Log("[AdmobManager] Discarding expired interstitial cache.");
            _interstitialAd.Destroy();
            _interstitialAd = null;
            _interstitialLoadedAt = -1f;
        }
    }

    void DiscardExpiredRewarded()
    {
        if (_rewardedAd != null && _rewardedLoadedAt >= 0f
            && (Time.realtimeSinceStartup - _rewardedLoadedAt) > AdExpirySeconds)
        {
            Debug.Log("[AdmobManager] Discarding expired rewarded cache.");
            _rewardedAd.Destroy();
            _rewardedAd = null;
            _rewardedLoadedAt = -1f;
            isRewardedAdReady = false;
        }
    }

    /// Call only when the player enters gameplay (intent to show after run).
    public void PreloadInterstitial()
    {
        if (IsNoAdsActive) return;
        _interstitialWantPreload = true;
        _interstitialFails = 0;
        DiscardExpiredInterstitial();
        if (isInitialized) LoadInterstitialAd();
    }

    /// Call only when the player enters a screen with a rewarded ad button or starts a run.
    public void PreloadRewarded()
    {
        _rewardedWantPreload = true;
        _rewardedFails = 0;
        DiscardExpiredRewarded();
        if (isInitialized) LoadRewardedAd();
    }

    // ---------------------------------------------------------------- interstitial
    public void LoadInterstitialAd()
    {
        if (IsNoAdsActive) return;
        if (!isInitialized || _isInterstitialLoading) return;
        DiscardExpiredInterstitial();
        if (_interstitialAd != null && _interstitialAd.CanShowAd()) return;
        if (_interstitialAd != null) { _interstitialAd.Destroy(); _interstitialAd = null; _interstitialLoadedAt = -1f; }
        if (_interstitialFails >= MaxRetries) return;

        _isInterstitialLoading = true;
        _interstitialLoadStart = Time.realtimeSinceStartup;
        Debug.Log("[AdmobManager] Loading interstitial: " + _adInterstitialUnitId);
        InterstitialAd.Load(_adInterstitialUnitId, NewRequest(), (ad, error) => OnMain(() =>
        {
            _isInterstitialLoading = false;
            if (error != null || ad == null)
            {
                _interstitialFails++;
                Debug.LogWarning("[AdmobManager] Interstitial failed to load (" + _interstitialFails + "/" + MaxRetries + "): " + error);
                ReportLoadFail("interstitial", error);
                if (_interstitialFails < MaxRetries && !IsNoAdsActive)
                    StartCoroutine(After(Backoff(_interstitialFails), LoadInterstitialAd));
                return;
            }
            _interstitialFails = 0;
            _interstitialLoadedAt = Time.realtimeSinceStartup;
            ReportAdLoaded("interstitial", _interstitialLoadStart);
            Debug.Log("[AdmobManager] Interstitial loaded.");
            _interstitialAd = ad;
            ad.OnAdImpressionRecorded += () => OnMain(() => TCServices.Log("ad_impression", "type", "interstitial"));
            ad.OnAdClicked += () => OnMain(() => TCServices.Log("ad_click", "type", "interstitial"));
            ad.OnAdPaid += val => OnMain(() => ReportAdPaid("interstitial", val));
            ad.OnAdFullScreenContentOpened += () => OnMain(() =>
            {
                Debug.Log("[AdmobManager] Interstitial opened.");
                _lastInterstitialShownAt = Time.realtimeSinceStartup;
                LogFirebaseEvent("Admob_Interstitial_success");
                HandleAdOpened();
            });
            ad.OnAdFullScreenContentClosed += () => OnMain(() =>
            {
                Debug.Log("[AdmobManager] Interstitial closed.");
                if (_interstitialAd == ad) { _interstitialAd = null; _interstitialLoadedAt = -1f; }
                _interstitialWantPreload = false; // Wait for next explicit intent instead of wasting a request
                ad.Destroy();
                var cb = _pendingInterstitialClosed;
                _pendingInterstitialClosed = null;
                HandleAdClosed();
                cb?.Invoke();
            });
            ad.OnAdFullScreenContentFailed += err => OnMain(() =>
            {
                Debug.LogWarning("[AdmobManager] Interstitial failed to show: " + err);
                TCServices.Log("ad_show_failed", ("type", "interstitial"), ("code", err != null ? err.GetCode() : -1));
                if (_interstitialAd == ad) { _interstitialAd = null; _interstitialLoadedAt = -1f; }
                _interstitialWantPreload = false;
                ad.Destroy();
                var cb = _pendingInterstitialClosed;
                _pendingInterstitialClosed = null;
                HandleAdClosed();
                cb?.Invoke();
            });
        }));
    }

    public bool IsInterstitialReady
    {
        get
        {
            DiscardExpiredInterstitial();
            return _interstitialAd != null && _interstitialAd.CanShowAd();
        }
    }

    public bool ShowInterstitialAd(Action onClosed = null)
    {
        if (IsNoAdsActive) return false;

        if (!IsTestMode && (Time.realtimeSinceStartup - _lastInterstitialShownAt) < InterstitialCooldownSeconds)
        {
            Debug.Log("[AdmobManager] Interstitial skipped (cooldown active).");
            return false;
        }

        if (IsInterstitialReady)
        {
            Debug.Log("[AdmobManager] Showing interstitial.");
            _pendingInterstitialClosed = onClosed;
            _interstitialAd.Show();
            return true;
        }
        Debug.LogWarning("[AdmobManager] Interstitial not ready — skipped (no blocking wait).");
        LogFirebaseEvent("Admob_Interstitial_failed");
        return false;
    }

    public bool IsRewardedReady
    {
        get
        {
            DiscardExpiredRewarded();
            return _rewardedAd != null && _rewardedAd.CanShowAd();
        }
    }

    // ---------------------------------------------------------------- rewarded
    public void LoadRewardedAd()
    {
        if (!isInitialized || _isRewardedLoading) return;
        DiscardExpiredRewarded();
        if (_rewardedAd != null && _rewardedAd.CanShowAd()) { isRewardedAdReady = true; return; }
        if (_rewardedAd != null) { _rewardedAd.Destroy(); _rewardedAd = null; _rewardedLoadedAt = -1f; }
        if (_rewardedFails >= MaxRetries) return;

        isRewardedAdReady = false;
        _isRewardedLoading = true;
        _rewardedLoadStart = Time.realtimeSinceStartup;
        Debug.Log("[AdmobManager] Loading rewarded: " + _adRewardedUnitId);
        RewardedAd.Load(_adRewardedUnitId, NewRequest(), (ad, error) => OnMain(() =>
        {
            _isRewardedLoading = false;
            if (error != null || ad == null)
            {
                _rewardedFails++;
                Debug.LogWarning("[AdmobManager] Rewarded failed to load (" + _rewardedFails + "/" + MaxRetries + "): " + error);
                ReportLoadFail("rewarded", error);
                if (_rewardedFails < MaxRetries)
                    StartCoroutine(After(Backoff(_rewardedFails), LoadRewardedAd));
                return;
            }
            _rewardedFails = 0;
            _rewardedLoadedAt = Time.realtimeSinceStartup;
            ReportAdLoaded("rewarded", _rewardedLoadStart);
            Debug.Log("[AdmobManager] Rewarded loaded.");
            _rewardedAd = ad;
            isRewardedAdReady = true;
            ad.OnAdImpressionRecorded += () => OnMain(() => TCServices.Log("ad_impression", "type", "rewarded"));
            ad.OnAdClicked += () => OnMain(() => TCServices.Log("ad_click", "type", "rewarded"));
            ad.OnAdPaid += val => OnMain(() => ReportAdPaid("rewarded", val));
            ad.OnAdFullScreenContentOpened += () => OnMain(() =>
            {
                Debug.Log("[AdmobManager] Rewarded opened.");
                HandleAdOpened();
            });
            ad.OnAdFullScreenContentClosed += () => OnMain(() =>
            {
                Debug.Log("[AdmobManager] Rewarded closed.");
                if (_rewardedAd == ad) { _rewardedAd = null; _rewardedLoadedAt = -1f; isRewardedAdReady = false; }
                _rewardedWantPreload = false; // Next preload happens on intent (reward screen or run start)
                ad.Destroy();

                if (_rewardEarned)
                {
                    _rewardEarned = false;
                    var cb = _pendingRewardedCallback;
                    _pendingRewardedCallback = null;
                    cb?.Invoke();
                }
                else
                {
                    _pendingRewardedCallback = null;
                }

                HandleAdClosed();
            });
            ad.OnAdFullScreenContentFailed += err => OnMain(() =>
            {
                Debug.LogWarning("[AdmobManager] Rewarded failed to show: " + err);
                TCServices.Log("ad_show_failed", ("type", "rewarded"), ("code", err != null ? err.GetCode() : -1));
                if (_rewardedAd == ad) { _rewardedAd = null; _rewardedLoadedAt = -1f; isRewardedAdReady = false; }
                _rewardedWantPreload = false;
                _pendingRewardedCallback = null;
                _rewardEarned = false;
                ad.Destroy();
                HandleAdClosed();
            });
        }));
    }

    /// Rewarded ads always play (NoAds does not block them). The reward callback runs on the main thread after ad dismiss.
    public bool ShowRewardedAd(Action rewardCallback)
    {
        DiscardExpiredRewarded();
        if (_rewardedAd == null || !_rewardedAd.CanShowAd())
        {
            isRewardedAdReady = false;
            Debug.LogWarning("[AdmobManager] Rewarded not ready — loading on user tap.");
            PreloadRewarded();
            LogFirebaseEvent("Admob_Rewarded_failed");
            return false;
        }
        isRewardedAdReady = false;
        _pendingRewardedCallback = rewardCallback;
        _rewardEarned = false;
        Debug.Log("[AdmobManager] Showing rewarded.");
        _rewardedAd.Show(reward => OnMain(() =>
        {
            Debug.Log("[AdmobManager] User earned reward " + reward.Type + " x" + reward.Amount);
            _rewardEarned = true;
            LogFirebaseEvent("Admob_Rewarded_success");
        }));
        return true;
    }

    // ---------------------------------------------------------------- rewarded interstitial (unused by the game)
    public void LoadRewardedInterstitialAd()
    {
        if (!isInitialized || string.IsNullOrEmpty(_adRewardedInterstitialUnitId)) return;
        if (_rewardedInterstitialAd != null) { _rewardedInterstitialAd.Destroy(); _rewardedInterstitialAd = null; }
        RewardedInterstitialAd.Load(_adRewardedInterstitialUnitId, NewRequest(), (ad, error) => OnMain(() =>
        {
            if (error != null || ad == null) { Debug.LogWarning("[AdmobManager] Rewarded interstitial failed: " + error); return; }
            _rewardedInterstitialAd = ad;
        }));
    }

    public bool ShowRewardedInterstitialAd(Action rewardCallback)
    {
        if (_rewardedInterstitialAd == null || !_rewardedInterstitialAd.CanShowAd())
        {
            LoadRewardedInterstitialAd();
            LogFirebaseEvent("Admob_RewardedInterstitial_failed");
            return false;
        }
        var ad = _rewardedInterstitialAd;
        _rewardedInterstitialAd = null;
        ad.Show(reward => OnMain(() =>
        {
            rewardCallback?.Invoke();
            LogFirebaseEvent("Admob_RewardedInterstitial_success");
        }));
        ad.OnAdFullScreenContentClosed += () => OnMain(() => { ad.Destroy(); LoadRewardedInterstitialAd(); });
        return true;
    }

    // ---------------------------------------------------------------- app open (disabled by default)
    public bool IsAdAvailable => _appOpenAd != null && _appOpenAd.CanShowAd();

    public void LoadAppOpenAd()
    {
        if (!isInitialized || string.IsNullOrEmpty(_adAppOpenAdUnitId)) return;
        if (_appOpenAd != null) { _appOpenAd.Destroy(); _appOpenAd = null; }
        AppOpenAd.Load(_adAppOpenAdUnitId, NewRequest(), (ad, error) => OnMain(() =>
        {
            if (error != null || ad == null) { Debug.LogWarning("[AdmobManager] App open failed: " + error); return; }
            _appOpenAd = ad;
        }));
    }

    public void ShowAppOpenAd()
    {
        if (IsAdAvailable) _appOpenAd.Show();
        else LoadAppOpenAd();
    }

    // ---------------------------------------------------------------- banner
    public void CreateBannerView()
    {
        if (_bannerView != null) DestroyBannerView();
        AdPosition pos = (_AdsManager != null && _AdsManager.bannerPosition == AdsManager.BannerPosition.Top) ? AdPosition.Top : AdPosition.Bottom;
        AdSize size = AdSize.GetCurrentOrientationAnchoredAdaptiveBannerAdSizeWithWidth(AdSize.FullWidth);
        Debug.Log("[AdmobManager] Creating banner " + _adBannerUnitId);
        var view = new BannerView(_adBannerUnitId, size, pos);
        _bannerView = view;

        view.OnBannerAdLoaded += () => OnMain(() =>
        {
            if (_bannerView != view) return;
            _isBannerLoading = false;
            _isBannerLoaded = true;
            _bannerFails = 0;
            ReportAdLoaded("banner", _bannerLoadStart);
            float h = 0;
            try { h = view.GetHeightInPixels(); } catch (Exception) { }
            TCSafeArea.BannerHeightPx = h;
            TCSafeArea.BannerLoaded = true;
            TCSafeArea.BannerFailed = false;
            Debug.Log("[AdmobManager] Banner loaded (" + h + " px).");
            if (_bannerRequestedVisible && !IsNoAdsActive) view.Show(); else view.Hide();
        });
        view.OnAdImpressionRecorded += () => OnMain(() =>
        {
            LogFirebaseEvent("Admob_Banner_success");
            TCServices.Log("ad_impression", "type", "banner");
        });
        view.OnAdClicked += () => OnMain(() => TCServices.Log("ad_click", "type", "banner"));
        view.OnAdPaid += val => OnMain(() => ReportAdPaid("banner", val));
        view.OnBannerAdLoadFailed += error => OnMain(() =>
        {
            if (_bannerView != view) return;
            _isBannerLoading = false;
            _isBannerLoaded = false;
            _bannerFails++;
            _lastBannerFailAt = Time.realtimeSinceStartup;
            int code = error != null ? error.GetCode() : -1;
            string msg = error != null ? error.GetMessage() : "null";
            Debug.LogWarning("[AdmobManager] Banner failed (" + _bannerFails + "/" + MaxRetries + ") code=" + code + " msg=" + msg);
            ReportLoadFail("banner", error);
            TCSafeArea.BannerLoaded = false; TCSafeArea.BannerFailed = true; TCSafeArea.BannerHeightPx = 0;
            if (_bannerRetryCo != null) { StopCoroutine(_bannerRetryCo); _bannerRetryCo = null; }
            if (_bannerFails < MaxRetries && _bannerRequestedVisible && !IsNoAdsActive)
            {
                _bannerRetryCo = StartCoroutine(After(Backoff(_bannerFails), () =>
                {
                    _bannerRetryCo = null;
                    if (_bannerRequestedVisible && !IsNoAdsActive && !_isBannerLoaded && !_isBannerLoading) LoadBannerAd();
                }));
            }
        });
    }

    public void LoadBannerAd()
    {
        if (!isInitialized || IsNoAdsActive) return;
        // Retain the single loaded banner instance across scenes instead of reloading.
        if (_bannerView != null && _isBannerLoaded) return;
        if (_bannerView == null) CreateBannerView();
        if (_isBannerLoading || _bannerFails >= MaxRetries) return;
        _isBannerLoading = true;
        _bannerLoadStart = Time.realtimeSinceStartup;
        Debug.Log("[AdmobManager] Loading banner.");
        _bannerView.LoadAd(NewRequest());
    }

    public bool showBannerAd()
    {
        if (IsNoAdsActive) { HideBannerAd(); return false; }
        _bannerRequestedVisible = true;
        if (!isInitialized) { Debug.Log("[AdmobManager] Banner queued until SDK init."); return true; }
        if (_bannerView != null && _isBannerLoaded)
        {
            _bannerView.Show();
            float h = TCSafeArea.BannerHeightPx;
            if (h <= 0f) { try { h = _bannerView.GetHeightInPixels(); } catch (Exception) { } }
            TCSafeArea.BannerHeightPx = h;
            TCSafeArea.BannerLoaded = true;
            TCSafeArea.BannerFailed = false;
            Debug.Log("[AdmobManager] Showing retained banner (" + h + " px).");
            return true;
        }
        if (_bannerView == null || (!_isBannerLoaded && !_isBannerLoading))
        {
            // Avoid hammering AdMob with stacked retries when switching scenes/menus quickly.
            if (_bannerFails >= MaxRetries && (Time.realtimeSinceStartup - _lastBannerFailAt) < BannerRetryCooldownSeconds)
                return true;
            if (_bannerRetryCo != null) { StopCoroutine(_bannerRetryCo); _bannerRetryCo = null; }
            if (_bannerFails >= MaxRetries) _bannerFails = 0;
            LoadBannerAd();
        }
        return true;
    }

    public void HideBannerAd()
    {
        _bannerRequestedVisible = false;
        if (_bannerView != null) _bannerView.Hide();
    }

    public void DestroyBannerView()
    {
        if (_bannerView == null) return;
        _bannerView.Destroy();
        _bannerView = null;
        _isBannerLoaded = false;
        TCSafeArea.BannerLoaded = false;
        _isBannerLoading = false;
    }
}
