using System;

/// <summary>Store billing. Gameplay never references Unity IAP, Google Play Billing, or Meta IAP directly.</summary>
public interface IStoreIAPService
{
    bool IsInitialized { get; }
    event Action Initialized;
    void BuyCore(int productIndex, Action onSuccess);
    void BuyGemPack(int packIndex, Action onSuccess);
    string LocalizedPrice(string productId);
    void RestorePurchases();
}
