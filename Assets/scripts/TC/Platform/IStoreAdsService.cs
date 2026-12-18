using System;

/// <summary>Rewarded, interstitial, and banner ads. A store that cannot show ads reports SupportsAds false.</summary>
public interface IStoreAdsService
{
    bool SupportsAds { get; }
    bool TestMode { get; }
    bool IsRewardedReady();
    bool ShowRewarded(Action onReward);
    void ShowInterstitial();
    void ShowBanner();
    void HideBanner();
}
