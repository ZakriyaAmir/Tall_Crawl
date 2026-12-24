/// <summary>Public Horizon ids for the Sillycon Quest build. These are app ids, not secrets.</summary>
public static class MetaQuestConfig
{
    public const string OrganizationId = "1463392990198959";
    public const string AppId = "1463400690198189";
    /// <summary>
    /// Meta Audience Network placement IDs from Meta Monetization Manager.
    /// Replace placeholders before release (or prefix with IMG_16_9_APP_INSTALL# / VID_HD_16_9_15S_APP_INSTALL# for test ads).
    /// </summary>
    public const string InterstitialPlacementId = "YOUR_PLACEMENT_ID";
    public const string RewardedPlacementId = "YOUR_REWARDED_PLACEMENT_ID";
    public const string BannerPlacementId = "YOUR_BANNER_PLACEMENT_ID";
}
