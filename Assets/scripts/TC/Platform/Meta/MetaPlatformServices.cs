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
    static bool _initializing;
    static readonly List<Action<bool, string>> _pendingSignIns = new List<Action<bool, string>>();

    public static void Boot(MetaIapService iap, MetaAccountService account)
    {
        _iap = iap;
        _account = account;
        EnsureCallbackRunner();
        StartInitialize();
    }

    static MetaCallbackRunner _callbackRunner;
    static void EnsureCallbackRunner()
    {
        if (_callbackRunner != null) return;
        var go = new GameObject("MetaCallbackRunner");
        UnityEngine.Object.DontDestroyOnLoad(go);
        _callbackRunner = go.AddComponent<MetaCallbackRunner>();
    }

    sealed class MetaCallbackRunner : MonoBehaviour
    {
        void Update()
        {
            if (Core.IsInitialized())
            {
                try { Request.RunCallbacks(); }
                catch (Exception) { }
            }

            if (_initializing && Time.realtimeSinceStartup - _initStartedAt > 6f)
            {
                _initializing = false;
                Failed = true;
                Debug.LogWarning("[Meta] AsyncInitialize timed out after 6s.");
                DrainPending(false, "Meta Horizon did not respond (timed out).");
            }
        }
    }

    static float _initStartedAt;

    static void StartInitialize()
    {
        if (_initializing || Initialized) return;
        _initializing = true;
        _initStartedAt = Time.realtimeSinceStartup;
        Failed = false;
        Debug.Log("[Meta] Starting AsyncInitialize with AppId " + MetaQuestConfig.AppId);
        try
        {
            if (Application.isEditor)
            {
                Debug.Log("[Meta] Editor play mode initialising Standalone Platform. App id " + MetaQuestConfig.AppId);
                var req = Core.AsyncInitialize(MetaQuestConfig.AppId, "standalone");
                if (req != null) req.OnComplete(OnEditorInitialized);
                else { _initializing = false; Failed = true; DrainPending(false, "Meta Platform SDK unavailable in Editor."); }
                return;
            }
            var initReq = Core.AsyncInitialize(MetaQuestConfig.AppId);
            if (initReq != null) initReq.OnComplete(OnInitialized);
            else { _initializing = false; Failed = true; DrainPending(false, "Meta Platform SDK failed to start."); }
        }
        catch (Exception e)
        {
            _initializing = false;
            Debug.LogError("[Meta] Platform init failed: " + e.Message);
            if (!Application.isEditor) Failed = true;
            DrainPending(false, "Meta sign-in unavailable: " + e.Message);
        }
    }

    static void DrainPending(bool ok, string msg)
    {
        if (_pendingSignIns.Count == 0) return;
        var list = _pendingSignIns.ToArray();
        _pendingSignIns.Clear();
        for (int i = 0; i < list.Length; i++)
        {
            try { list[i]?.Invoke(ok, msg); }
            catch (Exception e) { Debug.LogWarning("[Meta] Sign-in callback error: " + e.Message); }
        }
    }

    public static void SignInOrFetchUser(Action<bool, string> onDone)
    {
        Debug.Log("[Meta] SignInOrFetchUser called: Init=" + Initialized + " CoreInit=" + Core.IsInitialized() + " Initializing=" + _initializing + " Failed=" + Failed);
        if (_account == null)
        {
            onDone?.Invoke(false, "Meta account service is not ready yet.");
            return;
        }
        if (Initialized && Core.IsInitialized())
        {
            FetchLoggedInUser(onDone);
            return;
        }
        if (onDone != null) _pendingSignIns.Add(onDone);
        if (!_initializing) StartInitialize();
    }

    static void OnEditorInitialized(Message<PlatformInitialize> msg)
    {
        _initializing = false;
        if (msg == null || msg.IsError)
        {
            string err = ErrorText(msg);
            Debug.LogWarning("[Meta] Editor Standalone Platform init skipped: " + err + ". IAP stays mocked; analytics stay local until a test user is signed in under Meta > Platform > Edit Settings.");
            DrainPending(false, "Sign in with a Meta test user in Editor settings (Meta > Platform > Edit Settings).");
            return;
        }
        Initialized = true;
        Entitled = true;
        _account?.SetSignedIn(true);
        Debug.Log("[Meta] Editor Standalone Platform ready.");
        MetaAnalyticsService.OnPlatformReady();
        _iap?.RefreshOwnership();
        FetchLoggedInUser((ok, info) => DrainPending(ok, info));
    }

    static void OnInitialized(Message<PlatformInitialize> msg)
    {
        _initializing = false;
        if (msg == null || msg.IsError)
        {
            Failed = true;
            string err = ErrorText(msg);
            Debug.LogError("[Meta] AsyncInitialize failed: " + err);
            DrainPending(false, "Meta sign-in failed: " + err);
            return;
        }
        Initialized = true;
        Debug.Log("[Meta] Platform SDK ready. Checking Horizon entitlement.");
        MetaAnalyticsService.OnPlatformReady();
        var entReq = Entitlements.IsUserEntitledToApplication();
        if (entReq != null) entReq.OnComplete(OnEntitlement);
        else DrainPending(false, "Meta entitlement check unavailable.");
    }

    static void OnEntitlement(Message msg)
    {
        if (msg == null || msg.IsError)
        {
            Entitled = false;
            Failed = true;
            string err = ErrorText(msg);
            Debug.LogError("[Meta] User is not entitled to Tall Crawl: " + err);
            _account?.SetSignedIn(false);
            DrainPending(false, "Horizon entitlement failed: " + err);
            Application.Quit();
            return;
        }
        Entitled = true;
        _account?.SetSignedIn(true);
        Debug.Log("[Meta] Entitlement check passed.");
        _iap?.RefreshOwnership();
        FetchLoggedInUser((ok, info) => DrainPending(ok, info));
    }

    public static void FetchLoggedInUser(Action<bool, string> onDone = null)
    {
        if (!Initialized || !Core.IsInitialized())
        {
            onDone?.Invoke(_account != null && _account.IsSignedIn, "Meta Horizon is still connecting. Please try again.");
            return;
        }
        try
        {
            var req = Users.GetLoggedInUser();
            if (req == null)
            {
                onDone?.Invoke(_account != null && _account.IsSignedIn, "Could not reach Meta Horizon user profile.");
                return;
            }
            req.OnComplete(userMsg =>
            {
                if (userMsg != null && !userMsg.IsError && userMsg.Data != null)
                {
                    var u = userMsg.Data;
                    string name = !string.IsNullOrEmpty(u.DisplayName) ? u.DisplayName : (!string.IsNullOrEmpty(u.OculusID) ? u.OculusID : "Player");
                    if (_account != null)
                    {
                        _account.SetSignedIn(true);
                        _account.SetUser(u.ID, name, u.ImageURL);
                    }
                    Debug.Log("[Meta] Logged-in user: " + name + " avatar=" + (string.IsNullOrEmpty(u.ImageURL) ? "none" : "ok"));
                    onDone?.Invoke(true, name);
                }
                else
                {
                    string err = ErrorText(userMsg);
                    Debug.LogWarning("[Meta] GetLoggedInUser error: " + err);
                    onDone?.Invoke(_account != null && _account.IsSignedIn, string.IsNullOrEmpty(err) ? "Could not load Meta profile." : err);
                }
            });
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Meta] Logged-in user lookup failed: " + e.Message);
            onDone?.Invoke(_account != null && _account.IsSignedIn, e.Message);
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
    public bool SupportsAccountSignIn { get { return true; } }
    public bool IsSignedIn { get; private set; }
    public bool StartupSignInInProgress { get { return !Application.isEditor && !MetaPlatformDriver.Entitled && !MetaPlatformDriver.Failed; } }
    public bool CloudSaveBusy { get { return false; } }
    public ulong UserId { get; private set; }
    public string AvatarUrl { get { return _avatarUrl; } }
    public string SignInButtonLabel { get { return "SIGN IN WITH META"; } }
    public string SignedInButtonLabel { get { return "META HORIZON"; } }
    public string SignedInSubtitle { get { return "Signed in with Meta Horizon"; } }
    public string ToastConnecting { get { return "Connecting to Meta Horizon..."; } }
    public string ToastSignedIn { get { return "Signed in to Meta Horizon"; } }
    public string ToastSignedOut { get { return "Signed out"; } }
    public string ToastAlreadySignedIn { get { return "Signed in to Meta Horizon"; } }
    public event Action Changed;
    public event Action<bool, string> CloudSyncCompleted;

    string _name = "Player";
    string _avatarUrl;

    public MetaAccountService()
    {
        MetaCloudBackup.RestoreIfNewer();
        TCSave.Changed += SaveCloudNow;
        LeaderboardProfile.Changed += SaveCloudNow;
    }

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

    public void SetUser(ulong id, string name, string avatarUrl)
    {
        UserId = id;
        if (!string.IsNullOrEmpty(name)) _name = name;
        _avatarUrl = string.IsNullOrEmpty(avatarUrl) ? null : avatarUrl;
        var handler = Changed;
        if (handler != null) handler();
        try { LeaderboardProfile.RefreshAvatar(); } catch { }
    }

    public void SignInInteractive(Action<bool, string> onDone)
    {
        MetaPlatformDriver.SignInOrFetchUser((ok, msg) =>
        {
            if (ok)
            {
                MetaCloudBackup.RestoreIfNewer();
                SaveCloudNow();
                var syncHandler = CloudSyncCompleted;
                if (syncHandler != null) syncHandler(true, "Cloud backup synced");
            }
            if (onDone != null) onDone(ok, ok ? _name : (string.IsNullOrEmpty(msg) ? "Meta Horizon signs you in automatically" : msg));
        });
    }

    public void SignOut()
    {
        Debug.Log("[Meta] Horizon entitlement stays with the Quest account. Sign-out is not used.");
    }

    public void SaveCloudNow()
    {
        MetaCloudBackup.SaveSnapshot();
    }

    public void ForceOverwriteCloud(Action<bool, string> onComplete = null)
    {
        MetaCloudBackup.SaveSnapshot();
        if (onComplete != null) onComplete(true, "Cloud backup overwritten");
    }
}

/// <summary>
/// Saves and restores player progress as JSON inside Application.persistentDataPath,
/// which Meta Horizon OS Cloud Backup automatically syncs to Meta servers when enabled
/// in the Meta Horizon Developer Dashboard (CloudStorage2 was removed in Platform SDK 210).
/// </summary>
static class MetaCloudBackup
{
    static readonly string BackupPath = System.IO.Path.Combine(Application.persistentDataPath, "tc_meta_cloud_save.json");
    static bool _restoring;

    [Serializable] class IntKV { public string k; public int v; }
    [Serializable] class FloatKV { public string k; public float v; }
    [Serializable] class StrKV { public string k; public string v; }

    [Serializable]
    class Snapshot
    {
        public int version = 1;
        public long savedAtUtcMs;
        public List<IntKV> ints = new List<IntKV>();
        public List<FloatKV> floats = new List<FloatKV>();
        public List<StrKV> strings = new List<StrKV>();
        public string lbProfile = "";
    }

    static readonly string[] MaxIntKeys =
    {
        "tc_best", "highscore", "tc_runs", "tc_life_coins",
        "tc_kills_bee", "tc_kills_wasp", "tc_kills_squirrel", "tc_knocks_bat", "tc_knocks_snake",
        "tc_tut", "tc_init", "tc_booted_before", "consent", "tc_noads", "noAds", "levelsCompleted", "firstTime",
    };
    static readonly string[] PrimaryIntKeys =
    {
        "tc_coins", "tc_gems", "money", "TotalMoney", "skin_sel", "tc_daily_streak",
        "DisableSound", "DisableHaptic", "tc_music_off", "tc_menu_entrance_style",
    };
    static readonly string[] FloatKeys = { "tc_sens", "soundVolume", "musicVolume" };
    static readonly string[] StringKeys = { "tc_daily_last", "charm_eq_0", "charm_eq_1", "charm_eq_2", "charm_eq_3", "charm_eq_4", "charm_eq_5", "charm_eq_6" };
    static readonly string[] MaxIntPrefixes = { "upg_", "skin_own_", "skin_ads_", "charm_own_" };

    public static void SaveSnapshot()
    {
        if (_restoring) return;
        try
        {
            var snap = new Snapshot { savedAtUtcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() };
            for (int i = 0; i < MaxIntKeys.Length; i++) AddInt(snap, MaxIntKeys[i]);
            for (int i = 0; i < PrimaryIntKeys.Length; i++) AddInt(snap, PrimaryIntKeys[i]);
            for (int p = 0; p < MaxIntPrefixes.Length; p++)
            {
                if (MaxIntPrefixes[p] == "charm_own_")
                {
                    CharmDef[] charms = null;
                    try { charms = TCCharms.All; } catch { }
                    if (charms != null)
                        for (int c = 0; c < charms.Length; c++)
                            AddInt(snap, "charm_own_" + charms[c].id);
                    continue;
                }
                int limit = MaxIntPrefixes[p] == "upg_" ? 10 : 40;
                for (int idx = 0; idx < limit; idx++) AddInt(snap, MaxIntPrefixes[p] + idx);
            }
            for (int i = 0; i < FloatKeys.Length; i++)
                if (PlayerPrefs.HasKey(FloatKeys[i]))
                    snap.floats.Add(new FloatKV { k = FloatKeys[i], v = PlayerPrefs.GetFloat(FloatKeys[i]) });
            for (int i = 0; i < StringKeys.Length; i++)
                if (PlayerPrefs.HasKey(StringKeys[i]))
                    snap.strings.Add(new StrKV { k = StringKeys[i], v = PlayerPrefs.GetString(StringKeys[i]) });
            try { snap.lbProfile = LeaderboardProfile.ExportJson(); } catch { }

            System.IO.File.WriteAllText(BackupPath, JsonUtility.ToJson(snap));
            PlayerPrefs.Save();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MetaCloudBackup] Save failed: " + e.Message);
        }
    }

    public static void RestoreIfNewer()
    {
        try
        {
            if (!System.IO.File.Exists(BackupPath)) return;
            string json = System.IO.File.ReadAllText(BackupPath);
            var snap = JsonUtility.FromJson<Snapshot>(json);
            if (snap == null) return;

            _restoring = true;
            // Only merge monotonic progress so spending or newer local data is never undone.
            for (int i = 0; i < snap.ints.Count; i++)
            {
                var kv = snap.ints[i];
                if (IsMaxKey(kv.k))
                {
                    int cur = PlayerPrefs.GetInt(kv.k, 0);
                    if (kv.v > cur) PlayerPrefs.SetInt(kv.k, kv.v);
                }
                else if (!PlayerPrefs.HasKey(kv.k))
                {
                    PlayerPrefs.SetInt(kv.k, kv.v);
                }
            }
            for (int i = 0; i < snap.floats.Count; i++)
            {
                var kv = snap.floats[i];
                if (!PlayerPrefs.HasKey(kv.k)) PlayerPrefs.SetFloat(kv.k, kv.v);
            }
            for (int i = 0; i < snap.strings.Count; i++)
            {
                var kv = snap.strings[i];
                if (!PlayerPrefs.HasKey(kv.k)) PlayerPrefs.SetString(kv.k, kv.v);
            }
            if (!string.IsNullOrEmpty(snap.lbProfile))
                try { LeaderboardProfile.ImportJson(snap.lbProfile); } catch { }

            PlayerPrefs.Save();
            Debug.Log("[MetaCloudBackup] Merged cloud backup from " + BackupPath);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MetaCloudBackup] Restore failed: " + e.Message);
        }
        finally
        {
            _restoring = false;
        }
    }

    static bool IsMaxKey(string key)
    {
        for (int i = 0; i < MaxIntKeys.Length; i++) if (MaxIntKeys[i] == key) return true;
        for (int i = 0; i < MaxIntPrefixes.Length; i++) if (key.StartsWith(MaxIntPrefixes[i])) return true;
        return false;
    }

    static void AddInt(Snapshot snap, string key)
    {
        if (PlayerPrefs.HasKey(key))
            snap.ints.Add(new IntKV { k = key, v = PlayerPrefs.GetInt(key) });
    }
}
#endif
