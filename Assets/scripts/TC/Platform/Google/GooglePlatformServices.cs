#if !TALLCRAWL_META
using System;
using System.Collections.Generic;
using UnityEngine;
#if !UNITY_EDITOR
using Firebase;
using Firebase.Analytics;
using Firebase.Extensions;
#endif

/// <summary>Google Play billing, AdMob, Firebase Analytics, and Play Games behind the shared interfaces.</summary>
public sealed class GooglePlatformServices : IPlatformServices
{
    public IStoreIAPService Iap { get; }
    public IStoreAdsService Ads { get; }
    public IStoreAnalyticsService Analytics { get; }
    public IStorePlatformService Platform { get; }

    public GooglePlatformServices()
    {
        Iap = new GoogleIapService();
        Ads = new GoogleAdsService();
        Analytics = new GoogleAnalyticsService();
        Platform = new GoogleAccountService();
    }
}

sealed class GoogleIapService : IStoreIAPService
{
    public bool IsInitialized { get; private set; }
    public event Action Initialized;

    public GoogleIapService()
    {
        UnityIAP.OnIAPInitialized += HandleInitialized;
    }

    void HandleInitialized()
    {
        IsInitialized = true;
        var handler = Initialized;
        if (handler != null) handler();
    }

    public void BuyCore(int productIndex, Action onSuccess)
    {
        if (UnityIAP.Instance == null)
        {
            Debug.Log("IAP not initialised – granting in editor");
            if (Application.isEditor && onSuccess != null) onSuccess();
            return;
        }
        UnityIAP.Instance.onPurchaseComplete = onSuccess;
        UnityIAP.Instance.GeneralFunctionl(productIndex);
    }

    public void BuyGemPack(int packIndex, Action onSuccess)
    {
        if (UnityIAP.Instance == null)
        {
            Debug.Log("IAP not initialised – granting in editor");
            if (Application.isEditor && onSuccess != null) onSuccess();
            return;
        }
        UnityIAP.Instance.onPurchaseComplete = onSuccess;
        UnityIAP.Instance.BuyGemPack(packIndex);
    }

    public string LocalizedPrice(string productId)
    {
        if (UnityIAP.Instance == null) return null;
        return UnityIAP.Instance.LocalizedPrice(productId);
    }

    public void RestorePurchases()
    {
        if (UnityIAP.Instance != null) UnityIAP.Instance.RestorePurchases();
    }
}

sealed class GoogleAdsService : IStoreAdsService
{
    public bool SupportsAds { get { return true; } }

    public bool TestMode
    {
        get
        {
            try { return AdsManager.Instance != null && AdsManager.Instance.testMode; }
            catch (Exception) { return false; }
        }
    }

    public bool IsRewardedReady()
    {
        try
        {
            if (AdsManager.Instance != null) return AdsManager.Instance.IsRewardedAdAvailable();
        }
        catch (Exception) { }
        return false;
    }

    public bool ShowRewarded(Action onReward)
    {
        if (AdsManager.Instance == null) return false;
        return AdsManager.Instance.RunRewardedAd(onReward);
    }

    public void ShowInterstitial()
    {
        if (AdsManager.Instance != null) AdsManager.Instance.RunInterstitialAd();
    }

    public void ShowBanner()
    {
        if (AdsManager.Instance != null) AdsManager.Instance.RunBannerAd();
    }

    public void HideBanner()
    {
        if (AdsManager.Instance != null) AdsManager.Instance.HideBanner();
    }
}

sealed class GoogleAccountService : IStorePlatformService
{
    public bool SupportsAccountSignIn { get { return true; } }
    public bool IsSignedIn { get { return TCPlayGames.IsSignedIn; } }
    public bool StartupSignInInProgress { get { return TCPlayGames.StartupSignInInProgress; } }
    public bool CloudSaveBusy { get { return TCCloudSave.IsBusy; } }
    public string AvatarUrl { get { return TCPlayGames.AvatarUrl; } }
    public string SignInButtonLabel { get { return "SIGN IN WITH GOOGLE PLAY"; } }
    public string SignedInButtonLabel { get { return "GOOGLE PLAY: SIGNED IN"; } }
    public string SignedInSubtitle { get { return "Signed in with Google Play"; } }
    public string ToastConnecting { get { return "Connecting to Google Play..."; } }
    public string ToastSignedIn { get { return "Signed in to Google Play"; } }
    public string ToastSignedOut { get { return "Signed out of Google Play"; } }
    public string ToastAlreadySignedIn { get { return "Signed in to Google Play"; } }
    public event Action Changed;
    public event Action<bool, string> CloudSyncCompleted;

    public GoogleAccountService()
    {
        TCPlayGames.Changed += HandleChanged;
        TCCloudSave.SyncCompleted += HandleCloudSyncCompleted;
    }

    void HandleChanged()
    {
        var handler = Changed;
        if (handler != null) handler();
    }

    void HandleCloudSyncCompleted(bool ok, string msg)
    {
        var handler = CloudSyncCompleted;
        if (handler != null) handler(ok, msg);
    }

    public void SignInInteractive(Action<bool, string> onDone)
    {
        TCPlayGames.SignInInteractive(onDone);
    }

    public void SignOut()
    {
        TCPlayGames.SignOut();
    }

    public void SaveCloudNow()
    {
        TCCloudSave.SaveNow();
    }

    public void ForceOverwriteCloud(Action<bool, string> onComplete = null)
    {
        TCCloudSave.ForceOverwriteCloud(onComplete);
    }
}

/// <summary>Firebase Analytics queue moved out of TCServices. Editor builds drop events, matching the previous behaviour.</summary>
sealed class GoogleAnalyticsService : IStoreAnalyticsService
{
#if !UNITY_EDITOR
    static bool _started, _ready, _failed;
    static readonly List<(string name, Parameter[] args)> _queue = new List<(string, Parameter[])>();
    static readonly object _gate = new object();
#endif

    public GoogleAnalyticsService()
    {
#if !UNITY_EDITOR
        Ensure();
#endif
    }

    public void Log(string eventName, (string key, object value)[] parameters)
    {
#if !UNITY_EDITOR
        try { Enqueue(eventName, ToParams(parameters)); }
        catch (Exception) { }
#endif
    }

#if !UNITY_EDITOR
    static void Ensure()
    {
        lock (_gate)
        {
            if (_started) return;
            _started = true;
        }
        try
        {
            FirebaseBootstrap.ReadyTask.ContinueWithOnMainThread(task =>
            {
                try
                {
                    if (task.IsFaulted || task.IsCanceled || task.Result != DependencyStatus.Available)
                    {
                        _failed = true;
                        lock (_gate) _queue.Clear();
                        var why = task.IsFaulted && task.Exception != null
                            ? task.Exception.GetBaseException().Message
                            : (task.IsCanceled ? "canceled" : task.Result.ToString());
                        Debug.LogWarning("[TCAnalytics] Firebase unavailable (" + why + "); events will be dropped.");
                        return;
                    }
                    if (FirebaseApp.DefaultInstance == null)
                    {
                        _failed = true;
                        lock (_gate) _queue.Clear();
                        Debug.LogWarning("[TCAnalytics] no default FirebaseApp.");
                        return;
                    }
                    FirebaseAnalytics.SetAnalyticsCollectionEnabled(true);
                    List<(string name, Parameter[] args)> pending;
                    lock (_gate)
                    {
                        _ready = true;
                        pending = new List<(string, Parameter[])>(_queue);
                        _queue.Clear();
                    }
                    for (int i = 0; i < pending.Count; i++) Send(pending[i].name, pending[i].args);
                    Debug.Log("[TCAnalytics] collection enabled; flushed " + pending.Count + " queued event(s).");
                }
                catch (Exception e)
                {
                    _failed = true;
                    Debug.LogWarning("[TCAnalytics] init failed: " + e.Message);
                }
            });
        }
        catch (Exception e)
        {
            _failed = true;
            Debug.LogWarning("[TCAnalytics] init failed: " + e.Message);
        }
    }

    static void Send(string evt, Parameter[] list)
    {
        try
        {
            if (list == null || list.Length == 0) FirebaseAnalytics.LogEvent(evt);
            else FirebaseAnalytics.LogEvent(evt, list);
        }
        catch (Exception) { }
    }

    static void Enqueue(string evt, Parameter[] list)
    {
        Ensure();
        bool sendNow = false;
        lock (_gate)
        {
            if (_failed) return;
            if (_ready) sendNow = true;
            else _queue.Add((evt, list));
        }
        if (sendNow) Send(evt, list);
    }

    static Parameter[] ToParams((string key, object value)[] parameters)
    {
        if (parameters == null || parameters.Length == 0) return null;
        var list = new Parameter[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
        {
            string k = parameters[i].key;
            object v = parameters[i].value;
            if (v is long l) list[i] = new Parameter(k, l);
            else if (v is int iv) list[i] = new Parameter(k, (long)iv);
            else if (v is double d) list[i] = new Parameter(k, d);
            else if (v is float f) list[i] = new Parameter(k, (double)f);
            else if (v is bool b) list[i] = new Parameter(k, b ? 1L : 0L);
            else list[i] = new Parameter(k, v != null ? v.ToString() : "");
        }
        return list;
    }
#endif
}
#endif
