using System;
using UnityEngine;

/// Safe wrappers around store ads, IAP, and analytics (see PlatformServices).
/// Gameplay calls this class. Haptics and the display refresh-rate boost stay here because they are device features, not store features.
public static class TCServices
{
    public static bool AdsSupported
    {
        get
        {
            if (Application.isEditor) return true;
            var ads = PlatformServices.Ads;
            return ads == null || ads.SupportsAds;
        }
    }

    public static void Log(string evt, string param = null, long value = 0)
    {
#if !UNITY_EDITOR || TALLCRAWL_META
        try
        {
            var analytics = PlatformServices.Analytics;
            if (analytics == null) return;
            if (param == null) analytics.Log(evt, null);
            else analytics.Log(evt, new[] { (param, (object)value) });
        }
        catch (Exception) { }
#endif
    }

    public static void Log(string evt, string param, string value)
    {
#if !UNITY_EDITOR || TALLCRAWL_META
        try
        {
            var analytics = PlatformServices.Analytics;
            if (analytics == null) return;
            if (string.IsNullOrEmpty(param)) analytics.Log(evt, null);
            else analytics.Log(evt, new[] { (param, (object)(value ?? "")) });
        }
        catch (Exception) { }
#endif
    }

    public static void Log(string evt, params (string key, object value)[] parameters)
    {
#if !UNITY_EDITOR || TALLCRAWL_META
        try
        {
            var analytics = PlatformServices.Analytics;
            if (analytics == null) return;
            analytics.Log(evt, parameters);
        }
        catch (Exception) { }
#endif
    }

    /// Meta IAP grants the product itself. Google Play still grants from the shop success callback.
    public static void GrantShopPurchase(Action grant)
    {
#if TALLCRAWL_META
        return;
#else
        if (grant != null) grant();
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
        var ads = PlatformServices.Ads;
        if (ads == null || !ads.SupportsAds) return false;
#if TALLCRAWL_META
        return true; // Keep Quest reward buttons visible; the interstitial loads on tap if needed.
#else
        try { return ads.IsRewardedReady(); }
        catch (Exception) { return false; }
#endif
    }

    /// Rewarded ads always play, even when NoAds is on (NoAds only hides banner + interstitial).
    /// On device the active store shows the ad and grants the reward from its own callback.
    /// In the Editor there is no visible panel: we log and grant so revive / x2 stay testable.
    /// Stores that do not allow ads skip the placement and do not grant the reward.
    public static void Rewarded(Action onReward, string placement, Action onUnavailable = null)
    {
        Log("rewarded_request", "placement_" + placement, 1);
        if (Application.isEditor)
        {
            Debug.Log("[TCServices] Rewarded '" + placement + "' — editor: grant (no ad panel). NoAds=" + TCSave.NoAds);
            if (onReward != null) onReward();
            return;
        }
        var ads = PlatformServices.Ads;
        if (ads == null || !ads.SupportsAds)
        {
            Debug.Log("[TCServices] Rewarded '" + placement + "' skipped — ads are not available on this store");
            if (onUnavailable != null) onUnavailable();
            return;
        }
        try
        {
            if (ads.ShowRewarded(onReward))
            {
#if TALLCRAWL_META
                Debug.Log("[TCServices] Reward '" + placement + "' — showing interstitial ad");
#else
                Debug.Log("[TCServices] Rewarded '" + placement + "' — showing rewarded ad");
#endif
                return;
            }
        }
        catch (Exception e) { Debug.LogWarning("[TCServices] Rewarded show failed: " + e.Message); }
        Debug.LogWarning("[TCServices] Rewarded '" + placement + "' not ready — reward not granted");
        if (onUnavailable != null)
        {
            onUnavailable();
        }
        else if (TCMenuUI.Instance != null)
        {
            TCMenuUI.Instance.ShowToast("Ad is loading, please try again in a moment!");
        }
    }

    public static void Interstitial()
    {
        if (TCSave.NoAds) return;
        if (Application.isEditor)
        {
            Debug.Log("[TCServices] Interstitial — editor: skip (no ad panel)");
            return;
        }
        var ads = PlatformServices.Ads;
        if (ads == null || !ads.SupportsAds) return;
        try
        {
            ads.ShowInterstitial();
            Log("interstitial_shown");
        }
        catch (Exception e) { Debug.LogWarning("[TCServices] Interstitial failed: " + e.Message); }
    }

    public static void Banner(bool show)
    {
        if (TCSave.NoAds) show = false;
        var ads = PlatformServices.Ads;
        if (ads != null && !ads.SupportsAds && !Application.isEditor) show = false;
        TCSafeArea.BannerVisible = show;
        if (Application.isEditor) return;
        if (ads == null || !ads.SupportsAds) return;
        try
        {
            if (show) ads.ShowBanner();
            else ads.HideBanner();
        }
        catch (Exception e) { Debug.LogWarning("[TCServices] Banner failed: " + e.Message); }
    }

    /// productIndex maps to StoreCatalog.CoreIds (coins, no-ads, premium).
    public static void Buy(int productIndex, Action onSuccess)
    {
        var iap = PlatformServices.Iap;
        if (iap == null) { Debug.Log("IAP not initialised – granting in editor"); if (Application.isEditor && onSuccess != null) onSuccess(); return; }
        iap.BuyCore(productIndex, onSuccess);
    }

    /// Standalone gem pack purchase (pack index into StoreCatalog.GemIds).
    public static void BuyGems(int pack, Action onSuccess)
    {
        var iap = PlatformServices.Iap;
        if (iap == null) { Debug.Log("IAP not initialised – granting in editor"); if (Application.isEditor && onSuccess != null) onSuccess(); return; }
        iap.BuyGemPack(pack, onSuccess);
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
#if TALLCRAWL_META && !UNITY_EDITOR
        if (TCSave.Vibration) QuestHaptics.PlayStrongPulse();
#elif UNITY_ANDROID && !UNITY_EDITOR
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

#if TALLCRAWL_META && !UNITY_EDITOR
        QuestHaptics.PlayLightPulse();
#elif UNITY_IOS && !UNITY_EDITOR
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
