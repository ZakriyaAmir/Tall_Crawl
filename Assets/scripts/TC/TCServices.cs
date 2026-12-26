using System;
using System.Collections.Generic;
using UnityEngine;
#if !UNITY_EDITOR
using Firebase;
using Firebase.Analytics;
using Firebase.Extensions;
#endif

/// Safe wrappers around the existing Ads / IAP / Firebase managers, so gameplay never throws
/// when a manager is missing (e.g. starting the gameplay scene directly in the editor).
public static class TCServices
{
#if !UNITY_EDITOR
    // Events logged before CheckAndFixDependenciesAsync finishes are queued. Calling LogEvent during
    // that check throws "Don't call other Firebase functions while CheckDependencies is running."
    static bool _analyticsStarted, _analyticsReady, _analyticsFailed;
    static readonly List<(string name, Parameter[] args)> _analyticsQueue = new List<(string, Parameter[])>();
    static readonly object _analyticsGate = new object();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void BootAnalytics()
    {
        EnsureAnalytics();
    }

    static void EnsureAnalytics()
    {
        lock (_analyticsGate)
        {
            if (_analyticsStarted) return;
            _analyticsStarted = true;
        }
        try
        {
            FirebaseBootstrap.ReadyTask.ContinueWithOnMainThread(task =>
            {
                try
                {
                    if (task.IsFaulted || task.IsCanceled || task.Result != DependencyStatus.Available)
                    {
                        _analyticsFailed = true;
                        lock (_analyticsGate) _analyticsQueue.Clear();
                        var why = task.IsFaulted && task.Exception != null
                            ? task.Exception.GetBaseException().Message
                            : (task.IsCanceled ? "canceled" : task.Result.ToString());
                        Debug.LogWarning("[TCAnalytics] Firebase unavailable (" + why + "); events will be dropped.");
                        return;
                    }
                    if (FirebaseApp.DefaultInstance == null)
                    {
                        _analyticsFailed = true;
                        lock (_analyticsGate) _analyticsQueue.Clear();
                        Debug.LogWarning("[TCAnalytics] no default FirebaseApp.");
                        return;
                    }
                    FirebaseAnalytics.SetAnalyticsCollectionEnabled(true);
                    List<(string name, Parameter[] args)> pending;
                    lock (_analyticsGate)
                    {
                        _analyticsReady = true;
                        pending = new List<(string, Parameter[])>(_analyticsQueue);
                        _analyticsQueue.Clear();
                    }
                    foreach (var e in pending) SendAnalytics(e.name, e.args);
                    Debug.Log("[TCAnalytics] collection enabled; flushed " + pending.Count + " queued event(s).");
                }
                catch (Exception e)
                {
                    _analyticsFailed = true;
                    Debug.LogWarning("[TCAnalytics] init failed: " + e.Message);
                }
            });
        }
        catch (Exception e)
        {
            _analyticsFailed = true;
            Debug.LogWarning("[TCAnalytics] init failed: " + e.Message);
        }
    }

    static void SendAnalytics(string evt, Parameter[] list)
    {
        try
        {
            if (list == null || list.Length == 0) FirebaseAnalytics.LogEvent(evt);
            else FirebaseAnalytics.LogEvent(evt, list);
        }
        catch (Exception) { }
    }

    static void EnqueueAnalytics(string evt, Parameter[] list)
    {
        EnsureAnalytics();
        bool sendNow = false;
        lock (_analyticsGate)
        {
            if (_analyticsFailed) return;
            if (_analyticsReady) sendNow = true;
            else _analyticsQueue.Add((evt, list));
        }
        if (sendNow) SendAnalytics(evt, list);
    }

    static Parameter[] ToAnalyticsParams((string key, object value)[] parameters)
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

    public static void Log(string evt, string param = null, long value = 0)
    {
#if !UNITY_EDITOR
        try
        {
            if (param == null) EnqueueAnalytics(evt, null);
            else EnqueueAnalytics(evt, new[] { new Parameter(param, value) });
        }
        catch (Exception) { }
#endif
    }

    public static void Log(string evt, string param, string value)
    {
#if !UNITY_EDITOR
        try
        {
            if (string.IsNullOrEmpty(param)) EnqueueAnalytics(evt, null);
            else EnqueueAnalytics(evt, new[] { new Parameter(param, value ?? "") });
        }
        catch (Exception) { }
#endif
    }

    public static void Log(string evt, params (string key, object value)[] parameters)
    {
#if !UNITY_EDITOR
        try
        {
            EnqueueAnalytics(evt, ToAnalyticsParams(parameters));
        }
        catch (Exception) { }
#endif
    }

    public static bool HasInternet()
    {
        return Application.internetReachability != NetworkReachability.NotReachable;
    }

    public static bool IsRewardedReady()
    {
        if (!HasInternet()) return false;
        if (Application.isEditor) return true; // Editor mock: always ready when internet is reachable
        try
        {
            if (AdsManager.Instance != null)
                return AdsManager.Instance.IsRewardedAdAvailable();
        }
        catch (Exception) { }
        return false;
    }

    /// Rewarded ads always play, even when NoAds is on (NoAds only hides banner + interstitial).
    /// On device this shows the official Google AdMob test rewarded unit full-screen and grants
    /// the reward only from AdmobManager's OnUserEarnedReward callback once the ad is closed. In the Editor
    /// there is no visible panel: we log and grant so revive / x2 stay testable.
    public static void Rewarded(Action onReward, string placement, Action onUnavailable = null)
    {
        Log("rewarded_request", "placement_" + placement, 1);
        if (Application.isEditor)
        {
            Debug.Log("[TCServices] Rewarded '" + placement + "' — editor: grant (no ad panel). NoAds=" + TCSave.NoAds);
            onReward?.Invoke();
            return;
        }
        try
        {
            if (AdsManager.Instance != null && AdsManager.Instance.RunRewardedAd(onReward))
            {
                Debug.Log("[TCServices] Rewarded '" + placement + "' — showing AdMob test rewarded ad");
                return;
            }
        }
        catch (Exception e) { Debug.LogWarning("[TCServices] Rewarded show failed: " + e.Message); }
        // Do not fall back to a custom overlay, and do not grant if the ad did not play.
        Debug.LogWarning("[TCServices] Rewarded '" + placement + "' not ready — reward not granted");
        if (onUnavailable != null)
        {
            onUnavailable();
        }
        else
        {
            if (TCMenuUI.Instance != null)
                TCMenuUI.Instance.ShowToast("Ad is loading, please try again in a moment!");
        }
    }

    public static void PreloadInterstitial()
    {
        if (TCSave.NoAds || !HasInternet() || Application.isEditor) return;
        try { if (AdsManager.Instance != null) AdsManager.Instance.PreloadInterstitial(); }
        catch (Exception e) { Debug.LogWarning("[TCServices] PreloadInterstitial failed: " + e.Message); }
    }

    public static void PreloadRewarded()
    {
        if (!HasInternet() || Application.isEditor) return;
        try { if (AdsManager.Instance != null) AdsManager.Instance.PreloadRewarded(); }
        catch (Exception e) { Debug.LogWarning("[TCServices] PreloadRewarded failed: " + e.Message); }
    }

    /// Shows an interstitial if ready & off cooldown. When an ad actually opens, onDone runs after
    /// the ad closes (preventing scene teardown from racing the AdActivity); otherwise onDone runs immediately.
    public static void Interstitial(Action onDone = null)
    {
        if (TCSave.NoAds || Application.isEditor)
        {
            if (Application.isEditor) Debug.Log("[TCServices] Interstitial — editor: skip (no ad panel)");
            onDone?.Invoke();
            return;
        }
        try
        {
            if (AdsManager.Instance != null && AdsManager.Instance.RunInterstitialAd(onDone))
            {
                Log("interstitial_shown");
                return;
            }
        }
        catch (Exception e) { Debug.LogWarning("[TCServices] Interstitial failed: " + e.Message); }
        onDone?.Invoke();
    }

    public static void Banner(bool show)
    {
        if (TCSave.NoAds) show = false;
        TCSafeArea.BannerVisible = show;
        if (Application.isEditor) return;
        try
        {
            if (AdsManager.Instance != null)
            {
                if (show) AdsManager.Instance.RunBannerAd();
                else AdsManager.Instance.HideBanner();
            }
        }
        catch (Exception e) { Debug.LogWarning("[TCServices] Banner failed: " + e.Message); }
    }

    /// productIndex maps to UnityIAP.kProductIDs (dummy IDs, see README).
    public static void Buy(int productIndex, Action onSuccess)
    {
        if (UnityIAP.Instance == null) { Debug.Log("IAP not initialised – granting in editor"); if (Application.isEditor) onSuccess?.Invoke(); return; }
        UnityIAP.Instance.onPurchaseComplete = onSuccess;
        UnityIAP.Instance.GeneralFunctionl(productIndex);
    }

    /// Standalone gem pack purchase (pack index into UnityIAP.GemProductIDs, 10 gems per USD).
    public static void BuyGems(int pack, Action onSuccess)
    {
        if (UnityIAP.Instance == null) { Debug.Log("IAP not initialised – granting in editor"); if (Application.isEditor) onSuccess?.Invoke(); return; }
        UnityIAP.Instance.onPurchaseComplete = onSuccess;
        UnityIAP.Instance.BuyGemPack(pack);
    }

#if UNITY_IOS && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")]
    private static extern void _TC_PlayLightHaptic();
#endif

#if UNITY_ANDROID && !UNITY_EDITOR
    static AndroidJavaObject vibratorInstance;
    static int androidSdkVersion = -1;
    static bool androidHapticsInit;

    static void EnsureAndroidVibrator()
    {
        if (androidHapticsInit) return;
        androidHapticsInit = true;
        try
        {
            using (var versionClass = new AndroidJavaClass("android.os.Build$VERSION"))
            {
                androidSdkVersion = versionClass.GetStatic<int>("SDK_INT");
            }
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            {
                if (activity != null)
                {
                    vibratorInstance = activity.Call<AndroidJavaObject>("getSystemService", "vibrator");
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[TCServices] Android haptics init: " + ex.Message);
        }
    }

    private static void PlayAndroidLightHaptic()
    {
        try
        {
            EnsureAndroidVibrator();
            if (vibratorInstance == null)
            {
                Handheld.Vibrate();
                return;
            }

            bool hasVib = vibratorInstance.Call<bool>("hasVibrator");
            if (!hasVib) return;

            // API 29+ (Android 10+): Subtle native tick
            if (androidSdkVersion >= 29)
            {
                try
                {
                    using (var effectClass = new AndroidJavaClass("android.os.VibrationEffect"))
                    {
                        int effectTick = effectClass.GetStatic<int>("EFFECT_TICK");
                        using (var effect = effectClass.CallStatic<AndroidJavaObject>("createPredefined", effectTick))
                        {
                            vibratorInstance.Call("vibrate", effect);
                            return;
                        }
                    }
                }
                catch { }
            }

            // API 26+ (Android 8.0+): 20ms at light amplitude (70 / 255)
            if (androidSdkVersion >= 26)
            {
                try
                {
                    using (var effectClass = new AndroidJavaClass("android.os.VibrationEffect"))
                    using (var effect = effectClass.CallStatic<AndroidJavaObject>("createOneShot", (long)20, 70))
                    {
                        vibratorInstance.Call("vibrate", effect);
                        return;
                    }
                }
                catch { }
            }

            // Legacy Android: short 20ms pulse
            vibratorInstance.Call("vibrate", (long)20);
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[TCServices] Android LightHaptic error: " + ex.Message);
            Handheld.Vibrate();
        }
    }
#endif

    public static void Haptic()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        // Use non-blocking light haptic on Android rather than synchronous Handheld.Vibrate()
        PlayAndroidLightHaptic();
#elif UNITY_IOS && !UNITY_EDITOR
        if (TCSave.Vibration) Handheld.Vibrate();
#endif
    }

    /// <summary>
    /// Plays a very subtle/little vibration compatible with both Android (via VibrationEffect tick/short pulse)
    /// and iOS (via UIImpactFeedbackGenerator light style).
    /// </summary>
    public static void LightHaptic()
    {
        if (!TCSave.Vibration) return;

#if UNITY_IOS && !UNITY_EDITOR
        try
        {
            _TC_PlayLightHaptic();
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[TCServices] iOS LightHaptic error: " + ex.Message);
            Handheld.Vibrate();
        }
#elif UNITY_ANDROID && !UNITY_EDITOR
        PlayAndroidLightHaptic();
#else
        if (Application.isEditor)
        {
            // Subtle indicator in editor if desired
        }
#endif
    }

    /// <summary>
    /// Detects the highest refresh rate supported by the current display / device
    /// (e.g. 90Hz, 120Hz ProMotion, 144Hz, 165Hz, 240Hz) and sets Application.targetFrameRate accordingly.
    /// </summary>
    static bool _refreshRateApplied;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    public static void ApplyMaxDeviceRefreshRate()
    {
        if (_refreshRateApplied) return;
        _refreshRateApplied = true;
        int maxHz = 60;

        try
        {
            // 1. Query all display modes supported by the current resolution / display:
            var resolutions = Screen.resolutions;
            if (resolutions != null && resolutions.Length > 0)
            {
                for (int i = 0; i < resolutions.Length; i++)
                {
                    int hz = Mathf.RoundToInt((float)resolutions[i].refreshRateRatio.value);
                    if (hz > maxHz) maxHz = hz;
                }
            }

            int curHz = Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value);
            if (curHz > maxHz) maxHz = curHz;
        }
        catch (Exception) { }

#if UNITY_ANDROID && !UNITY_EDITOR
        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var windowManager = activity.Call<AndroidJavaObject>("getWindowManager"))
            using (var display = windowManager.Call<AndroidJavaObject>("getDefaultDisplay"))
            {
                int bestModeId = -1;
                float highestRate = 60f;

                // Query all hardware display modes supported by the screen:
                var modes = display.Call<AndroidJavaObject[]>("getSupportedModes");
                if (modes != null)
                {
                    for (int i = 0; i < modes.Length; i++)
                    {
                        var m = modes[i];
                        if (m != null)
                        {
                            float rate = m.Call<float>("getRefreshRate");
                            int rounded = Mathf.RoundToInt(rate);
                            if (rounded > maxHz) maxHz = rounded;

                            if (rate > highestRate)
                            {
                                highestRate = rate;
                                bestModeId = m.Call<int>("getModeId");
                            }
                        }
                    }
                }
                float curRate = display.Call<float>("getRefreshRate");
                int curRounded = Mathf.RoundToInt(curRate);
                if (curRounded > maxHz) maxHz = curRounded;

                // On Android 6.0+ (API 23+), the OS defaults windows to 60Hz unless the Window explicitly requests
                // the higher refresh mode via WindowManager.LayoutParams.preferredDisplayModeId or Window.setFrameRate.
                if (bestModeId > 0)
                {
                    int targetModeId = bestModeId;
                    activity.Call("runOnUiThread", new AndroidJavaRunnable(() =>
                    {
                        try
                        {
                            using (var up = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                            using (var act = up.GetStatic<AndroidJavaObject>("currentActivity"))
                            using (var window = act != null ? act.Call<AndroidJavaObject>("getWindow") : null)
                            {
                                if (window != null)
                                {
                                    using (var layoutParams = window.Call<AndroidJavaObject>("getAttributes"))
                                    {
                                        if (layoutParams != null)
                                        {
                                            layoutParams.Set("preferredDisplayModeId", targetModeId);
                                            window.Call("setAttributes", layoutParams);
                                        }
                                    }
                                }
                            }
                        }
                        catch (Exception winEx)
                        {
                            Debug.LogWarning("[TCServices] Set preferredDisplayModeId error: " + winEx.Message);
                        }
                    }));
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[TCServices] Android display mode check: " + ex.Message);
        }
#elif UNITY_IOS && !UNITY_EDITOR
        // On iOS devices with ProMotion (iPhone 13 Pro+, iPad Pro), Apple requires requesting
        // 120fps via Application.targetFrameRate to unlock full 120Hz display refresh.
        // Fixed 60Hz iOS screens will naturally sync to their 60Hz hardware limit.
        if (maxHz < 120) maxHz = 120;
#endif

        // Ensure we never drop below 60fps
        maxHz = Mathf.Max(60, maxHz);

        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = maxHz;
        Debug.Log($"[TCServices] Display max refresh rate applied: targetFrameRate = {maxHz} fps (vSyncCount = 0)");
    }
}
