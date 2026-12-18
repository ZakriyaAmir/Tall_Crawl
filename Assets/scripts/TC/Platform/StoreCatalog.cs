/// <summary>
/// Store product ids shared by Google Play and Meta Quest. The SKUs are the same strings on both stores.
/// Keep this list aligned with IAPProductCatalog.json and the Horizon add-on drafts.
/// </summary>
public static class StoreCatalog
{
    public const string Coins1000 = "com.sillycon.tallcrawl.coins_1000";
    public const string NoAds = "com.sillycon.tallcrawl.noads";
    public const string Premium = "com.sillycon.tallcrawl.premium";
    public const string Gems10 = "com.sillycon.tallcrawl.gems_10";
    public const string Gems50 = "com.sillycon.tallcrawl.gems_50";
    public const string Gems100 = "com.sillycon.tallcrawl.gems_100";
    public const string Gems200 = "com.sillycon.tallcrawl.gems_200";

    public static readonly string[] CoreIds = { Coins1000, NoAds, Premium };
    public static readonly string[] GemIds = { Gems10, Gems50, Gems100, Gems200 };
    public static readonly int[] GemAmounts = { 10, 50, 100, 200 };

    public const int Coins1000Grant = 1000;
    public const int NoAdsGemGrant = 20;
    public const int PremiumCoins = 5000;
    public const int PremiumGems = 50;

    public static bool IsGem(string productId, out int amount)
    {
        amount = 0;
        if (string.IsNullOrEmpty(productId)) return false;
        for (int i = 0; i < GemIds.Length; i++)
        {
            if (GemIds[i] == productId)
            {
                amount = GemAmounts[i];
                return true;
            }
        }
        return false;
    }

    public static bool IsDurable(string productId) => productId == NoAds;
}
