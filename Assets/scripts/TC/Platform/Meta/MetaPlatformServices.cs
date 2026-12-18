#if TALLCRAWL_META
using System;
using System.Collections.Generic;
using Oculus.Platform;
using Oculus.Platform.Models;
using UnityEngine;
using Application = UnityEngine.Application;

/// <summary>
/// Meta Quest store services: Horizon entitlement, add-on IAP, no-op ads, and analytics.
/// Google Play types are not referenced here.
/// </summary>
public sealed class MetaPlatformServices : IPlatformServices
{
    public IStoreIAPService Iap { get; }
    public IStoreAdsService Ads { get; }
    public IStoreAnalyticsService Analytics { get; }
    public IStorePlatformService Platform { get; }

    public MetaPlatformServices()
    {
        var iap = new MetaIapService();
        var account = new MetaAccountService();
        Iap = iap;
        Ads = new MetaAdsService();
        Analytics = new MetaAnalyticsService();
        Platform = account;
        MetaPlatformDriver.Boot(iap, account);
    }
}

/// <summary>Starts the Platform SDK before the first scene finishes loading.</summary>
public static class MetaPlatformDriver
{
    public static bool Entitled { get; private set; }
    public static bool Initialized { get; private set; }
    public static bool Failed { get; private set; }

    static MetaIapService _iap;
    static MetaAccountService _account;

    public static void Boot(MetaIapService iap, MetaAccountService account)
    {
        _iap = iap;
        _account = account;
        if (Application.isEditor)
        {
            Debug.Log("[Meta] Editor play mode skips the device entitlement check. App id " + MetaQuestConfig.AppId);
            return;
        }
        try
        {
            Core.AsyncInitialize(MetaQuestConfig.AppId).OnComplete(OnInitialized);
        }
        catch (Exception e)
        {
            Debug.LogError("[Meta] Platform init failed: " + e.Message);
        }
    }

    static void OnInitialized(Message<PlatformInitialize> msg)
    {
        if (msg == null || msg.IsError)
        {
            Failed = true;
            Debug.LogError("[Meta] AsyncInitialize failed: " + ErrorText(msg));
            return;
        }
        Initialized = true;
        Debug.Log("[Meta] Platform SDK ready. Checking Horizon entitlement.");
        // Required store check. GetIsViewerEntitled is the v210 name; this alias is the documented call.
        Entitlements.IsUserEntitledToApplication().OnComplete(OnEntitlement);
    }

    static void OnEntitlement(Message msg)
    {
        if (msg == null || msg.IsError)
        {
            Entitled = false;
            Failed = true;
            Debug.LogError("[Meta] User is not entitled to Tall Crawl: " + ErrorText(msg));
            _account.SetSignedIn(false);
            Application.Quit();
            return;
        }
        Entitled = true;
        _account.SetSignedIn(true);
        Debug.Log("[Meta] Entitlement check passed.");
        _iap.RefreshOwnership();
        try
        {
            Users.GetLoggedInUser().OnComplete(userMsg =>
            {
                if (userMsg != null && !userMsg.IsError && userMsg.Data != null)
                    _account.SetDisplayName(userMsg.Data.OculusID);
            });
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Meta] Logged-in user lookup failed: " + e.Message);
        }
    }

    public static string ErrorText(Message msg)
    {
        if (msg == null) return "no message";
        try
        {
            var err = msg.GetError();
            return err != null ? err.Message : msg.ToString();
        }
        catch (Exception) { return "error"; }
    }
}

public sealed class MetaIapService : IStoreIAPService
{
    readonly Dictionary<string, string> _prices = new Dictionary<string, string>();
    public bool IsInitialized { get; private set; }
    public event Action Initialized;

    Action _pending;

    public void RefreshOwnership()
    {
        var req = IAP.GetProductsBySKU(AllSkus());
        if (req != null) req.OnComplete(OnProducts);
        var owned = IAP.GetViewerPurchases();
        if (owned != null) owned.OnComplete(OnOwned);
    }

    static string[] AllSkus()
    {
        var ids = new string[StoreCatalog.CoreIds.Length + StoreCatalog.GemIds.Length];
        StoreCatalog.CoreIds.CopyTo(ids, 0);
        StoreCatalog.GemIds.CopyTo(ids, StoreCatalog.CoreIds.Length);
        return ids;
    }

    void OnProducts(Message<ProductList> msg)
    {
        if (msg == null || msg.IsError)
        {
            Debug.LogWarning("[Meta IAP] product query failed: " + MetaPlatformDriver.ErrorText(msg));
            return;
        }
        var list = msg.GetProductList();
        if (list != null)
        {
            foreach (var product in list)
            {
                if (product == null || string.IsNullOrEmpty(product.Sku)) continue;
                if (!string.IsNullOrEmpty(product.FormattedPrice))
                    _prices[product.Sku] = product.FormattedPrice;
            }
        }
        IsInitialized = true;
        var handler = Initialized;
        if (handler != null) handler();
    }

    void OnOwned(Message<PurchaseList> msg)
    {
        if (msg == null || msg.IsError)
        {
            Debug.LogWarning("[Meta IAP] viewer purchases failed, trying durable cache: " + MetaPlatformDriver.ErrorText(msg));
            var cache = IAP.GetViewerPurchasesDurableCache();
            if (cache != null) cache.OnComplete(OnDurableCache);
            return;
        }
        ApplyPurchases(msg.GetPurchaseList(), consumeConsumables: true);
    }

    void OnDurableCache(Message<PurchaseList> msg)
    {
        if (msg == null || msg.IsError) return;
        ApplyPurchases(msg.GetPurchaseList(), consumeConsumables: false);
    }

    void ApplyPurchases(PurchaseList list, bool consumeConsumables)
    {
        if (list == null) return;
        foreach (var purchase in list)
        {
            if (purchase == null || string.IsNullOrEmpty(purchase.Sku)) continue;
            if (purchase.Type == ProductType.Durable || StoreCatalog.IsDurable(purchase.Sku))
            {
                GrantDurable(purchase);
                continue;
            }
            if (!consumeConsumables) continue;
            if (TCIapLedger.HasTx(TCIapLedger.Current, purchase.ID))
            {
                Consume(purchase.Sku);
                continue;
            }
            GrantConsumable(purchase);
            Consume(purchase.Sku);
        }
    }

    public void BuyCore(int productIndex, Action onSuccess)
    {
        if (productIndex < 0 || productIndex >= StoreCatalog.CoreIds.Length) return;
        Buy(StoreCatalog.CoreIds[productIndex], onSuccess);
    }

    public void BuyGemPack(int packIndex, Action onSuccess)
    {
        if (packIndex < 0 || packIndex >= StoreCatalog.GemIds.Length) return;
        Buy(StoreCatalog.GemIds[packIndex], onSuccess);
    }

    void Buy(string sku, Action onSuccess)
    {
        if (Application.isEditor || !MetaPlatformDriver.Initialized)
        {
            Debug.Log("[Meta IAP] checkout unavailable — granting in editor for " + sku);
            if (Application.isEditor && onSuccess != null) onSuccess();
            return;
        }
        _pending = onSuccess;
        var req = IAP.LaunchCheckoutFlow(sku);
        if (req == null)
        {
            _pending = null;
            return;
        }
        req.OnComplete(OnCheckout);
    }

    void OnCheckout(Message<Purchase> msg)
    {
        var done = _pending;
        _pending = null;
        if (msg == null || msg.IsError)
        {
            Debug.Log("[Meta IAP] checkout ended: " + MetaPlatformDriver.ErrorText(msg));
            return;
        }
        var purchase = msg.GetPurchase();
        if (purchase == null) return;
        if (purchase.Type == ProductType.Durable || StoreCatalog.IsDurable(purchase.Sku))
            GrantDurable(purchase);
        else
        {
            GrantConsumable(purchase);
            Consume(purchase.Sku);
        }
        if (done != null) done();
    }

    void GrantDurable(Purchase purchase)
    {
        if (purchase.Sku != StoreCatalog.NoAds) return;
        if (!TCSave.NoAds)
        {
            int gemsBefore = TCSave.Gems;
            TCSave.NoAds = true;
            TCSave.Gems += StoreCatalog.NoAdsGemGrant;
            TCServices.Banner(false);
            TCIapLedger.Record(purchase.Sku, purchase.ID, true, 0, TCSave.Gems - gemsBefore);
        }
        else if (!TCIapLedger.Owns(purchase.Sku))
        {
            TCIapLedger.Record(purchase.Sku, purchase.ID, true, 0, 0);
        }
    }

    void GrantConsumable(Purchase purchase)
    {
        if (!string.IsNullOrEmpty(purchase.ID) && TCIapLedger.HasTx(TCIapLedger.Current, purchase.ID))
            return;
        int coinsBefore = TCSave.Coins;
        int gemsBefore = TCSave.Gems;
        int gems;
        if (StoreCatalog.IsGem(purchase.Sku, out gems)) TCSave.Gems += gems;
        else if (purchase.Sku == StoreCatalog.Coins1000) TCSave.Coins += StoreCatalog.Coins1000Grant;
        else if (purchase.Sku == StoreCatalog.Premium)
        {
            TCSave.Coins += StoreCatalog.PremiumCoins;
            TCSave.Gems += StoreCatalog.PremiumGems;
        }
        else
        {
            Debug.LogWarning("[Meta IAP] unknown consumable " + purchase.Sku);
            return;
        }
        TCIapLedger.Record(purchase.Sku, purchase.ID, false, TCSave.Coins - coinsBefore, TCSave.Gems - gemsBefore);
    }

    static void Consume(string sku)
    {
        if (string.IsNullOrEmpty(sku)) return;
        var req = IAP.ConsumePurchase(sku);
        if (req == null) return;
        req.OnComplete(msg =>
        {
            if (msg != null && msg.IsError)
                Debug.LogWarning("[Meta IAP] consume failed for " + sku + ": " + MetaPlatformDriver.ErrorText(msg));
            else
                Debug.Log("[Meta IAP] consumed " + sku);
        });
    }

    public string LocalizedPrice(string productId)
    {
        string price;
        return productId != null && _prices.TryGetValue(productId, out price) ? price : null;
    }

    public void RestorePurchases()
    {
        if (Application.isEditor)
        {
            Debug.Log("[Meta IAP] restore skipped in editor");
            return;
        }
        RefreshOwnership();
    }
}

public sealed class MetaAdsService : IStoreAdsService
{
    public bool SupportsAds { get { return false; } }
    public bool TestMode { get { return false; } }
    public bool IsRewardedReady() { return false; }
    public bool ShowRewarded(Action onReward) { return false; }
    public void ShowInterstitial() { }
    public void ShowBanner() { }
    public void HideBanner() { }
}

public sealed class MetaAnalyticsService : IStoreAnalyticsService
{
    public void Log(string eventName, (string key, object value)[] parameters)
    {
        // Horizon's built-in dashboards record sessions, retention, and purchases after publish.
        // There is no custom-event call in Platform SDK 210, so gameplay events are logged locally
        // and still flow through TCServices for any later sink.
        if (string.IsNullOrEmpty(eventName)) return;
        if (parameters == null || parameters.Length == 0)
        {
            Debug.Log("[MetaAnalytics] " + eventName);
            return;
        }
        var parts = new string[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
            parts[i] = parameters[i].key + "=" + (parameters[i].value ?? "");
        Debug.Log("[MetaAnalytics] " + eventName + " " + string.Join(" ", parts));
    }
}

public sealed class MetaAccountService : IStorePlatformService
{
    public bool SupportsAccountSignIn { get { return false; } }
    public bool IsSignedIn { get; private set; }
    public bool StartupSignInInProgress { get { return !Application.isEditor && !MetaPlatformDriver.Entitled && !MetaPlatformDriver.Failed; } }
    public bool CloudSaveBusy { get { return false; } }
    public string AvatarUrl { get { return null; } }
    public string SignInButtonLabel { get { return "SIGN IN"; } }
    public string SignedInButtonLabel { get { return "HORIZON"; } }
    public string SignedInSubtitle { get { return "Signed in with Meta Horizon"; } }
    public string ToastConnecting { get { return "Connecting to Meta Horizon..."; } }
    public string ToastSignedIn { get { return "Signed in to Meta Horizon"; } }
    public string ToastSignedOut { get { return "Signed out"; } }
    public string ToastAlreadySignedIn { get { return "Signed in to Meta Horizon"; } }
    public event Action Changed;

    string _name = "Player";

    public void SetSignedIn(bool value)
    {
        IsSignedIn = value;
        var handler = Changed;
        if (handler != null) handler();
    }

    public void SetDisplayName(string name)
    {
        if (!string.IsNullOrEmpty(name)) _name = name;
        var handler = Changed;
        if (handler != null) handler();
    }

    public void SignInInteractive(Action<bool, string> onDone)
    {
        if (onDone != null) onDone(IsSignedIn, IsSignedIn ? _name : "Meta Horizon signs you in automatically");
    }

    public void SignOut()
    {
        Debug.Log("[Meta] Horizon entitlement stays with the Quest account. Sign-out is not used.");
    }

    public void SaveCloudNow() { }
}
#endif
