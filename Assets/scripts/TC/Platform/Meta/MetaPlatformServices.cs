#if TALLCRAWL_META
using System;
using System.Collections.Generic;
using Oculus.Platform;
using Oculus.Platform.Models;
using UnityEngine;
using Application = UnityEngine.Application;

/// <summary>
/// Meta Quest store services: Horizon entitlement, add-on IAP, Audience Network interstitials, and Horizon analytics.
/// Google Play Billing, AdMob, and Firebase are not referenced here.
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
        MetaAudienceInterstitial.Ensure();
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
        try
        {
            if (Application.isEditor)
            {
                Debug.Log("[Meta] Editor play mode initialising Standalone Platform. App id " + MetaQuestConfig.AppId);
                Core.AsyncInitialize(MetaQuestConfig.AppId, "standalone").OnComplete(OnEditorInitialized);
                return;
            }
            Core.AsyncInitialize(MetaQuestConfig.AppId).OnComplete(OnInitialized);
        }
        catch (Exception e)
        {
            Debug.LogError("[Meta] Platform init failed: " + e.Message);
            if (!Application.isEditor) Failed = true;
        }
    }

    static void OnEditorInitialized(Message<PlatformInitialize> msg)
    {
        if (msg == null || msg.IsError)
        {
            Debug.LogWarning("[Meta] Editor Standalone Platform init skipped: " + ErrorText(msg) + ". IAP stays mocked; analytics stay local until a test user is signed in under Meta > Platform > Edit Settings.");
            return;
        }
        Initialized = true;
        Entitled = true;
        _account.SetSignedIn(true);
        Debug.Log("[Meta] Editor Standalone Platform ready.");
        MetaAnalyticsService.OnPlatformReady();
        _iap.RefreshOwnership();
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
        MetaAnalyticsService.OnPlatformReady();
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
        if (!Core.IsInitialized()) return;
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
        if (Application.isEditor && !MetaPlatformDriver.Initialized)
        {
            Debug.Log("[Meta IAP] checkout unavailable — granting in editor for " + sku);
            GrantSku(sku, "editor-" + sku + "-" + DateTime.UtcNow.Ticks);
            if (onSuccess != null) onSuccess();
            return;
        }
        if (!MetaPlatformDriver.Initialized || !Core.IsInitialized())
        {
            Debug.LogWarning("[Meta IAP] checkout unavailable for " + sku);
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

    void GrantSku(string sku, string transactionId)
    {
        var purchase = new Purchase { Sku = sku, ID = transactionId };
        if (StoreCatalog.IsDurable(sku)) GrantDurable(purchase);
        else GrantConsumable(purchase);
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
        if (string.IsNullOrEmpty(sku) || !Core.IsInitialized()) return;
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
        if (!Core.IsInitialized())
        {
            Debug.Log("[Meta IAP] restore skipped — Platform SDK is not ready");
            return;
        }
        RefreshOwnership();
    }
}

public sealed class MetaAdsService : IStoreAdsService
{
    public MetaAdsService()
    {
        MetaAudienceInterstitial.Ensure().Boot();
    }

    public bool SupportsAds { get { return true; } }
    public bool TestMode { get { return MetaQuestConfig.InterstitialPlacementId == "YOUR_PLACEMENT_ID"; } }
    public bool IsRewardedReady() { return true; }
    public bool ShowRewarded(Action onReward)
    {
        return MetaAudienceInterstitial.Ensure().ShowForReward(onReward);
    }
    public void ShowInterstitial()
    {
        MetaAudienceInterstitial.Ensure().Show(null);
    }
    public void ShowBanner() { }
    public void HideBanner() { }
}

public sealed class MetaAnalyticsService : IStoreAnalyticsService
{
    struct Pending
    {
        public string Name;
        public float Value;
        public AnalyticsMetricType Type;
    }

    static readonly List<Pending> Queue = new List<Pending>();
    static readonly object Gate = new object();
    static int _sequence;
    static string _segmentId;
    static bool _segmentOpen;
    static bool _ready;

    public static void OnPlatformReady()
    {
        lock (Gate) { _ready = Core.IsInitialized(); }
        if (!_ready) return;
        OpenAppSegment();
        Flush();
    }

    public void Log(string eventName, (string key, object value)[] parameters)
    {
        if (string.IsNullOrEmpty(eventName)) return;
        float value = FirstNumeric(parameters, 1f);
        Debug.Log("[MetaAnalytics] " + eventName + " value=" + value + FormatParams(parameters));
        Enqueue(Sanitize(eventName), value, MetricTypeFor(eventName));
        if (parameters == null) return;
        for (int i = 0; i < parameters.Length; i++)
        {
            string key = parameters[i].key;
            if (string.IsNullOrEmpty(key)) continue;
            float paramValue;
            if (!TryNumeric(parameters[i].value, out paramValue)) continue;
            Enqueue(Sanitize(eventName + "_" + key), paramValue, MetricTypeFor(eventName));
        }
    }

    static void Enqueue(string name, float value, AnalyticsMetricType type)
    {
        bool sendNow;
        lock (Gate)
        {
            sendNow = _ready && Core.IsInitialized();
            if (!sendNow) Queue.Add(new Pending { Name = name, Value = value, Type = type });
        }
        if (sendNow) Send(name, value, type);
    }

    static void Flush()
    {
        List<Pending> pending;
        lock (Gate)
        {
            pending = new List<Pending>(Queue);
            Queue.Clear();
        }
        for (int i = 0; i < pending.Count; i++)
            Send(pending[i].Name, pending[i].Value, pending[i].Type);
        if (pending.Count > 0)
            Debug.Log("[MetaAnalytics] flushed " + pending.Count + " queued event(s).");
    }

    static void Send(string name, float value, AnalyticsMetricType type)
    {
        if (!Core.IsInitialized() || string.IsNullOrEmpty(name)) return;
        try
        {
            var inApp = InAppAnalytics.SendEvent(name, value);
            if (inApp != null)
            {
                inApp.OnComplete(msg =>
                {
                    if (msg != null && msg.IsError)
                        Debug.LogWarning("[MetaAnalytics] SendEvent failed for " + name + ": " + MetaPlatformDriver.ErrorText(msg));
                });
            }

            var metric = new AnalyticsMetricEvent();
            metric.SetTimestamp(DateTime.UtcNow);
            metric.SetMetricName(name);
            metric.SetMetricType(type);
            metric.SetValue(value);
            metric.SetSequenceNumber(++_sequence);
            metric.SetBuildVersion(Application.version);
            if (!string.IsNullOrEmpty(_segmentId)) metric.SetSegmentId(_segmentId);
            var req = Analytics.SendMetricEvent(metric);
            if (req != null)
            {
                req.OnComplete(msg =>
                {
                    if (msg != null && msg.IsError)
                        Debug.LogWarning("[MetaAnalytics] SendMetricEvent failed for " + name + ": " + MetaPlatformDriver.ErrorText(msg));
                });
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MetaAnalytics] send failed for " + name + ": " + e.Message);
        }
    }

    static void OpenAppSegment()
    {
        if (_segmentOpen || !Core.IsInitialized()) return;
        _segmentId = Guid.NewGuid().ToString();
        _segmentOpen = true;
        try
        {
            InAppAnalytics.OpenSegment("app_session");
            var segment = new AnalyticsSegmentEvent();
            segment.SetTimestamp(DateTime.UtcNow);
            segment.SetSegmentId(_segmentId);
            segment.SetSegmentName("app_session");
            segment.SetSegmentType(AnalyticsSegmentType.Main);
            segment.SetEventType(AnalyticsSegmentEventType.Start);
            segment.SetDuration(0f);
            segment.SetSequenceNumber(++_sequence);
            segment.SetBuildVersion(Application.version);
            Analytics.SendSegmentEvent(segment);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MetaAnalytics] open segment failed: " + e.Message);
        }
    }

    static AnalyticsMetricType MetricTypeFor(string eventName)
    {
        if (string.IsNullOrEmpty(eventName)) return AnalyticsMetricType.Other;
        string n = eventName.ToLowerInvariant();
        if (n.Contains("iap") || n.Contains("purchase") || n.Contains("buy")) return AnalyticsMetricType.RewardCurrency;
        if (n.Contains("reward") || n.Contains("coin") || n.Contains("gem")) return AnalyticsMetricType.RewardItems;
        if (n.Contains("unlock") || n.Contains("upgrade") || n.Contains("tutorial")) return AnalyticsMetricType.Progression;
        if (n.Contains("revive") || n.Contains("death") || n.Contains("game_over")) return AnalyticsMetricType.Death;
        if (n.Contains("metre") || n.Contains("distance") || n.Contains("boost")) return AnalyticsMetricType.Distance;
        return AnalyticsMetricType.Action;
    }

    static float FirstNumeric((string key, object value)[] parameters, float fallback)
    {
        if (parameters == null) return fallback;
        for (int i = 0; i < parameters.Length; i++)
        {
            float value;
            if (TryNumeric(parameters[i].value, out value)) return value;
        }
        return fallback;
    }

    static bool TryNumeric(object value, out float number)
    {
        number = 0f;
        if (value == null) return false;
        if (value is float f) { number = f; return true; }
        if (value is double d) { number = (float)d; return true; }
        if (value is int i) { number = i; return true; }
        if (value is long l) { number = l; return true; }
        if (value is bool b) { number = b ? 1f : 0f; return true; }
        return float.TryParse(value.ToString(), out number);
    }

    static string Sanitize(string name)
    {
        if (string.IsNullOrEmpty(name)) return "event";
        var chars = name.ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            if (!(char.IsLetterOrDigit(c) || c == '_')) chars[i] = '_';
        }
        return new string(chars);
    }

    static string FormatParams((string key, object value)[] parameters)
    {
        if (parameters == null || parameters.Length == 0) return "";
        var parts = new string[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
            parts[i] = parameters[i].key + "=" + (parameters[i].value ?? "");
        return " " + string.Join(" ", parts);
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
