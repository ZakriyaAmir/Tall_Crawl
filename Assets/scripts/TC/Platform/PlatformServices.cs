using System;

/// <summary>
/// Active store services. Installed once at startup by <see cref="PlatformBootstrap"/>.
/// Call sites in gameplay and UI use this type and never a store SDK.
/// </summary>
public static class PlatformServices
{
    public static IPlatformServices Current { get; private set; }
    public static event Action Ready;

    public static IStoreIAPService Iap => Current != null ? Current.Iap : null;
    public static IStoreAdsService Ads => Current != null ? Current.Ads : null;
    public static IStoreAnalyticsService Analytics => Current != null ? Current.Analytics : null;
    public static IStorePlatformService Account => Current != null ? Current.Platform : null;

    public static void Install(IPlatformServices services)
    {
        Current = services;
        var ready = Ready;
        if (ready != null) ready();
    }

    public static void WhenReady(Action callback)
    {
        if (callback == null) return;
        if (Current != null) callback();
        Ready += callback;
    }
}
