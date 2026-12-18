/// <summary>Everything a store build provides. Gameplay talks only to this facade.</summary>
public interface IPlatformServices
{
    IStoreIAPService Iap { get; }
    IStoreAdsService Ads { get; }
    IStoreAnalyticsService Analytics { get; }
    IStorePlatformService Platform { get; }
}
