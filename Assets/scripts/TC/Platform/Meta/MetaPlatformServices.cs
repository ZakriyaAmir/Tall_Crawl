#if TALLCRAWL_META
using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Facebook.Unity;
using Oculus.Platform;
using Oculus.Platform.Models;
using UnityEngine;
using UnityEngine.Networking;
using Application = UnityEngine.Application;
using Purchase = Oculus.Platform.Models.Purchase;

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
        bool _loggedCallbackError;

        void Start()
        {
            if (!Initialized && !_initializing)
                StartInitialize();
        }

        void Update()
        {
            if (Core.IsInitialized())
            {
                try { Request.RunCallbacks(); }
                catch (Exception e)
                {
                    if (!_loggedCallbackError)
                    {
                        _loggedCallbackError = true;
                        Debug.LogError("[Meta] Request.RunCallbacks error: " + e.Message);
                    }
                }
            }

            if (_initializing && Time.realtimeSinceStartup - _initStartedAt > 8f)
            {
                _initializing = false;
                Failed = true;
                Debug.LogWarning("[Meta] AsyncInitialize timed out after 8s.");
                DrainPending(false, "Meta Horizon did not respond (init timeout).");
            }
            else if (_pendingSignIns.Count > 0 && !_initializing && Time.realtimeSinceStartup - _pendingStartedAt > 8f)
            {
                Debug.LogWarning("[Meta] Sign-in callback timed out after 8s.");
                DrainPending(false, "Meta Horizon did not respond. Check app release channel & login.");
            }
        }
    }

    static float _initStartedAt;
    static float _pendingStartedAt;

    static void StartInitialize()
    {
        if (_initializing || Initialized) return;
        _initializing = true;
        _initStartedAt = Time.realtimeSinceStartup;
        Failed = false;
        Debug.Log("[Meta] Starting Initialize with AppId " + MetaQuestConfig.AppId);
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

            // Use synchronous Core.Initialize on Quest device (matches Meta Platform SDK v210
            // EntitlementCheck sample). Core.AsyncInitialize calls AndroidClient.InitAsync inside an
            // unawaited Task.Run that swallows status.ThrowIfError() exceptions, leaving Core
            // uninitialized with no callback or error message.
            HorizonStatus status = Core.Initialize(MetaQuestConfig.AppId);
            _initializing = false;
            if (status != null && status.IsSuccess() && Core.IsInitialized())
            {
                Debug.Log("[Meta] Core.Initialize succeeded. CoreInit=" + Core.IsInitialized());
                OnInitializedSuccess();
            }
            else
            {
                Failed = true;
                string err = status != null
                    ? ("code=" + status.Code() + " ctx=" + status.GetContext())
                    : "null status";
                Debug.LogError("[Meta] Core.Initialize failed: " + err + " CoreInit=" + Core.IsInitialized());
                DrainPending(false, "Meta sign-in failed: " + err);
            }
        }
        catch (Exception e)
        {
            _initializing = false;
            string detail = e.Message;
#if UNITY_ANDROID && !UNITY_EDITOR
            string diag = DiagnoseAndroidInit(MetaQuestConfig.AppId);
            if (!string.IsNullOrEmpty(diag))
                detail = diag;
#endif
            Debug.LogError("[Meta] Platform init threw: " + detail + " | outer=" + e);
            if (!Application.isEditor) Failed = true;
            DrainPending(false, "Meta sign-in failed: " + detail);
        }
    }

#if UNITY_ANDROID && !UNITY_EDITOR
    static string DiagnoseAndroidInit(string appId)
    {
        string step = "unityPlayer";
        try
        {
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            {
                step = "currentActivity";
                using (var currentActivity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                {
                    if (currentActivity == null)
                        return "step=currentActivity is null";

                    step = "HorizonPlatformCore";
                    using (var bridge = new AndroidJavaObject("horizonos.supplement.hzplatformclientcore.HorizonPlatformCore"))
                    {
                        step = "AndroidHorizonPlatformConfig";
                        using (var config = new AndroidJavaObject(
                            "horizonos.supplement.hzplatformclientcore.AndroidHorizonPlatformConfig",
                            currentActivity,
                            appId))
                        {
                            step = "setup";
                            bridge.Call("setup", config);

                            step = "getGlobalSessionId";
                            long sid = bridge.Call<long>("getGlobalSessionId");
                            return "step=diag_ok sid=" + sid;
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            return "step=" + step + " " + ex.GetType().Name + ": " + ex.Message;
        }
    }
#endif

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
        Debug.Log("[Meta] SignInOrFetchUser called: Init=" + Initialized + " CoreInit=" + Core.IsInitialized() + " Initializing=" + _initializing + " Failed=" + Failed + " Entitled=" + Entitled);
        if (_account == null)
        {
            onDone?.Invoke(false, "Meta account service is not ready yet.");
            return;
        }
        if (Initialized && !Core.IsInitialized())
            Initialized = false;
        if (Initialized && Core.IsInitialized())
        {
            if (onDone != null)
            {
                _pendingStartedAt = Time.realtimeSinceStartup;
                _pendingSignIns.Add(onDone);
            }
            FetchLoggedInUser((ok, info) => DrainPending(ok, info));
            return;
        }
        if (onDone != null)
        {
            _pendingStartedAt = Time.realtimeSinceStartup;
            _pendingSignIns.Add(onDone);
        }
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
        Debug.Log("[Meta] Editor Standalone Platform ready.");
        MetaAnalyticsService.OnPlatformReady();
        _iap?.RefreshOwnership();
        if (MetaAccountService.ShouldAutoSignIn || _pendingSignIns.Count > 0)
            FetchLoggedInUser((ok, info) => DrainPending(ok, info));
        else
            Debug.Log("[Meta] Editor init complete. Waiting for player to sign in.");
    }

    static void OnInitializedSuccess()
    {
        Initialized = true;
        Debug.Log("[Meta] Platform SDK ready. Checking Horizon entitlement.");
        MetaAnalyticsService.OnPlatformReady();
        try
        {
            var entReq = Entitlements.IsUserEntitledToApplication();
            if (entReq != null) entReq.OnComplete(OnEntitlement);
            else DrainPending(false, "Meta entitlement check unavailable.");
        }
        catch (Exception e)
        {
            Debug.LogError("[Meta] Entitlement request threw: " + e.Message);
            DrainPending(false, "Meta entitlement error: " + e.Message);
        }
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
        Debug.Log("[Meta] Entitlement check passed.");
        _iap?.RefreshOwnership();
        DrainPending(true, "Meta Horizon ready");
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
                    string avatar = !string.IsNullOrEmpty(u.ImageURL) ? u.ImageURL : u.SmallImageUrl;
                    if (_account != null)
                    {
                        _account.SetSignedIn(true);
                        _account.SetUser(u.ID, name, avatar);
                    }
                    Debug.Log("[Meta] Logged-in user: " + name + " avatar=" + (string.IsNullOrEmpty(avatar) ? "none" : "ok"));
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
    public const string OptInKey = "tc_meta_optin";
    public const string OptOutKey = "tc_meta_optout";

    public static bool ShouldAutoSignIn
    {
        get { return PlayerPrefs.GetInt(OptInKey, 0) == 1 && PlayerPrefs.GetInt(OptOutKey, 0) == 0; }
    }

    public bool SupportsAccountSignIn { get { return true; } }
    public bool IsSignedIn { get; private set; }
    public bool StartupSignInInProgress { get { return ShouldAutoSignIn && !IsSignedIn && !_startupDone; } }
    public bool CloudSaveBusy { get { return MetaCloudBackup.IsRemoteBusy; } }
    public ulong UserId { get; private set; }
    public string FacebookUserId { get; private set; }
    public string DisplayName { get { return _name; } }
    public string AvatarUrl { get { return _avatarUrl; } }
    public string SignInButtonLabel { get { return "SIGN IN WITH FACEBOOK"; } }
    public string SignedInButtonLabel { get { return "FACEBOOK"; } }
    public string SignedInSubtitle { get { return "Signed in with Facebook"; } }
    public string ToastConnecting { get { return "Connecting to Facebook..."; } }
    public string ToastSignedIn { get { return "Signed in with Facebook"; } }
    public string ToastSignedOut { get { return "Signed out"; } }
    public string ToastAlreadySignedIn { get { return "Signed in with Facebook"; } }
    public event Action Changed;
    public event Action<bool, string> CloudSyncCompleted;

    string _name = "Player";
    string _avatarUrl;
    bool _startupDone;

    public MetaAccountService()
    {
        TCSave.Changed += SaveCloudNow;
        LeaderboardProfile.Changed += SaveCloudNow;
        if (ShouldAutoSignIn)
        {
            MetaCloudBackup.RestoreIfNewer(allowOverwritePrimary: false);
            InitFacebook(() =>
            {
                if (FB.IsInitialized && FB.IsLoggedIn)
                    FetchFacebookProfileAndSync((ok, msg) => { _startupDone = true; });
                else
                    _startupDone = true;
            });
        }
        else
        {
            _startupDone = true;
        }
    }

    static void InitFacebook(Action onReady)
    {
        try
        {
            if (FB.IsInitialized)
            {
                FB.ActivateApp();
                onReady?.Invoke();
                return;
            }
            FB.Init(() =>
            {
                if (FB.IsInitialized) FB.ActivateApp();
                onReady?.Invoke();
            });
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Facebook] FB.Init failed: " + e.Message);
            onReady?.Invoke();
        }
    }

    public void NotifyCloudSync(bool ok, string msg)
    {
        var syncHandler = CloudSyncCompleted;
        if (syncHandler != null) syncHandler(ok, msg);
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
        PlayerPrefs.SetInt(OptInKey, 1);
        PlayerPrefs.SetInt(OptOutKey, 0);
        PlayerPrefs.Save();

        InitFacebook(() =>
        {
            if (!FB.IsInitialized)
            {
                onDone?.Invoke(false, "Facebook SDK failed to initialize.");
                return;
            }
            if (FB.IsLoggedIn)
            {
                FetchFacebookProfileAndSync(onDone);
                return;
            }
            FB.LogInWithReadPermissions(new[] { "public_profile" }, result =>
            {
                if (result == null || result.Cancelled)
                {
                    onDone?.Invoke(false, "Facebook sign-in cancelled.");
                    return;
                }
                if (!string.IsNullOrEmpty(result.Error))
                {
                    onDone?.Invoke(false, "Facebook sign-in failed: " + result.Error);
                    return;
                }
                if (FB.IsLoggedIn)
                {
                    FetchFacebookProfileAndSync(onDone);
                }
                else
                {
                    onDone?.Invoke(false, "Facebook sign-in did not complete.");
                }
            });
        });
    }

    void FetchFacebookProfileAndSync(Action<bool, string> onDone)
    {
        FB.API("me?fields=id,name,picture.type(large)", HttpMethod.GET, res =>
        {
            string fbId = AccessToken.CurrentAccessToken != null ? AccessToken.CurrentAccessToken.UserId : null;
            string fbName = null;
            string fbAvatar = null;

            if (res != null && string.IsNullOrEmpty(res.Error) && res.ResultDictionary != null)
            {
                var dict = res.ResultDictionary;
                if (dict.TryGetValue("id", out var idObj) && idObj != null)
                    fbId = idObj.ToString();
                if (dict.TryGetValue("name", out var nameObj) && nameObj != null)
                    fbName = nameObj.ToString();
                if (dict.TryGetValue("picture", out var picObj) && picObj is Dictionary<string, object> picDict
                    && picDict.TryGetValue("data", out var dataObj) && dataObj is Dictionary<string, object> dataDict
                    && dataDict.TryGetValue("url", out var urlObj) && urlObj != null)
                {
                    fbAvatar = urlObj.ToString();
                }
            }
            else if (res != null && !string.IsNullOrEmpty(res.Error))
            {
                Debug.LogWarning("[Facebook] Graph API /me error: " + res.Error);
            }

            FacebookUserId = fbId;
            if (ulong.TryParse(fbId, out ulong parsedId)) UserId = parsedId;
            if (!string.IsNullOrEmpty(fbName)) _name = fbName;
            _avatarUrl = string.IsNullOrEmpty(fbAvatar) ? null : fbAvatar;

            Debug.Log("[Facebook] Signed in: id=" + fbId + " name=" + _name + " avatar=" + (string.IsNullOrEmpty(_avatarUrl) ? "none" : "ok"));
            SetSignedIn(true);
            try { LeaderboardProfile.RefreshAvatar(); } catch { }

            SyncFromCloud((syncOk, syncMsg) =>
            {
                onDone?.Invoke(true, _name);
            });
        });
    }

    string CloudAccountKey => !string.IsNullOrEmpty(FacebookUserId) ? FacebookUserId : (UserId != 0 ? UserId.ToString() : null);

    public void SyncFromCloud(Action<bool, string> onDone)
    {
        MetaCloudBackup.RestoreIfNewer(allowOverwritePrimary: true);
        string key = CloudAccountKey;
        if (string.IsNullOrEmpty(key))
        {
            NotifyCloudSync(true, "Local backup checked");
            onDone?.Invoke(true, "Local backup checked");
            return;
        }

        MetaCloudBackup.DownloadAndMerge(key, (ok, found, remoteSavedAt, err) =>
        {
            if (!ok)
            {
                Debug.LogWarning("[MetaCloud] Remote download failed: " + err);
                NotifyCloudSync(false, err);
                onDone?.Invoke(false, err);
                return;
            }

            if (found)
            {
                MetaCloudBackup.SaveSnapshot();
                if (MetaCloudBackup.LastSavedAtMs > remoteSavedAt)
                    MetaCloudBackup.UploadNow(key, null);
                NotifyCloudSync(true, "Cloud save loaded from Facebook account");
                onDone?.Invoke(true, "Cloud save loaded");
            }
            else
            {
                string json = MetaCloudBackup.SaveSnapshot();
                if (!string.IsNullOrEmpty(json))
                    MetaCloudBackup.UploadNow(key, (upOk, upErr) =>
                    {
                        NotifyCloudSync(upOk, upOk ? "Saved to cloud" : upErr);
                        onDone?.Invoke(upOk, upOk ? "Saved to cloud" : upErr);
                    });
                else
                {
                    NotifyCloudSync(true, "Cloud ready");
                    onDone?.Invoke(true, "Cloud ready");
                }
            }
        });
    }

    public void SignOut()
    {
        PlayerPrefs.SetInt(OptOutKey, 1);
        PlayerPrefs.SetInt(OptInKey, 0);
        PlayerPrefs.Save();

        MetaCloudBackup.CancelPendingUpload();
        try { if (FB.IsInitialized && FB.IsLoggedIn) FB.LogOut(); } catch { }
        FacebookUserId = null;
        UserId = 0;
        _name = "Player";
        _avatarUrl = null;
        SetSignedIn(false);
        Debug.Log("[Facebook] Signed out.");
    }

    public void SaveCloudNow()
    {
        if (!IsSignedIn && !ShouldAutoSignIn) return;
        MetaCloudBackup.SaveSnapshot();
        string key = CloudAccountKey;
        if (IsSignedIn && !string.IsNullOrEmpty(key))
            MetaCloudBackup.ScheduleUpload(key);
    }

    public void ForceOverwriteCloud(Action<bool, string> onComplete = null)
    {
        MetaCloudBackup.SaveSnapshot();
        string key = CloudAccountKey;
        if (IsSignedIn && !string.IsNullOrEmpty(key))
        {
            MetaCloudBackup.UploadNow(key, (ok, err) =>
            {
                NotifyCloudSync(ok, ok ? "Cloud save overwritten" : err);
                onComplete?.Invoke(ok, ok ? "Cloud save overwritten" : err);
            });
            return;
        }
        onComplete?.Invoke(true, "Local backup overwritten");
    }
}

/// <summary>
/// Persists player progress per Meta Horizon User ID using Supabase RPCs (meta_save_get / meta_save_put)
/// plus a local cache file in Application.persistentDataPath (Meta Platform SDK v210 removed CloudStorage2).
/// Apply docs/supabase_meta_cloud_saves.sql in Supabase SQL Editor once to enable remote sync.
/// </summary>
static class MetaCloudBackup
{
    static readonly string BackupPath = System.IO.Path.Combine(Application.persistentDataPath, "tc_meta_cloud_save.json");
    const string LastSyncedTsKey = "tc_meta_cloud_synced_ts";
    static bool _restoring;
    static SyncRunner _runner;
    static Coroutine _debounceCo;
    static int _busyCount;

    public static bool IsRemoteBusy => _busyCount > 0;
    public static long LastSavedAtMs { get; private set; }

    sealed class SyncRunner : MonoBehaviour { }
    static SyncRunner EnsureRunner()
    {
        if (_runner != null) return _runner;
        var go = new GameObject("MetaCloudSyncRunner");
        UnityEngine.Object.DontDestroyOnLoad(go);
        _runner = go.AddComponent<SyncRunner>();
        return _runner;
    }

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

    [Serializable]
    class RemoteGetResp
    {
        public bool found;
        public string payload_json;
        public long saved_at_ms;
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

    public static string SaveSnapshot()
    {
        if (_restoring) return null;
        try
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var snap = new Snapshot { savedAtUtcMs = now };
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

            string json = JsonUtility.ToJson(snap);
            LastSavedAtMs = now;
            System.IO.File.WriteAllText(BackupPath, json);
            PlayerPrefs.Save();
            return json;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MetaCloudBackup] Save failed: " + e.Message);
            return null;
        }
    }

    public static void RestoreIfNewer(bool allowOverwritePrimary = false)
    {
        try
        {
            if (!System.IO.File.Exists(BackupPath)) return;
            string json = System.IO.File.ReadAllText(BackupPath);
            MergeJson(json, allowOverwritePrimary, "local");
        }
        catch (Exception e)
        {
            Debug.LogWarning("[MetaCloudBackup] Restore failed: " + e.Message);
        }
    }

    static bool MergeJson(string json, bool allowOverwritePrimary, string source)
    {
        if (string.IsNullOrEmpty(json)) return false;
        var snap = JsonUtility.FromJson<Snapshot>(json);
        if (snap == null) return false;

        long lastSynced = 0;
        long.TryParse(PlayerPrefs.GetString(LastSyncedTsKey, "0"), out lastSynced);
        bool backupIsNewer = snap.savedAtUtcMs > lastSynced;
        bool localEmpty = PlayerPrefs.GetInt("tc_best", 0) == 0 && PlayerPrefs.GetInt("tc_coins", 0) == 0;
        bool overwritePrimary = allowOverwritePrimary && (backupIsNewer || localEmpty || source == "remote");

        _restoring = true;
        try
        {
            for (int i = 0; i < snap.ints.Count; i++)
            {
                var kv = snap.ints[i];
                if (IsMaxKey(kv.k))
                {
                    int cur = PlayerPrefs.GetInt(kv.k, 0);
                    if (kv.v > cur) PlayerPrefs.SetInt(kv.k, kv.v);
                }
                else if (overwritePrimary || !PlayerPrefs.HasKey(kv.k))
                {
                    PlayerPrefs.SetInt(kv.k, kv.v);
                }
            }
            for (int i = 0; i < snap.floats.Count; i++)
            {
                var kv = snap.floats[i];
                if (overwritePrimary || !PlayerPrefs.HasKey(kv.k)) PlayerPrefs.SetFloat(kv.k, kv.v);
            }
            for (int i = 0; i < snap.strings.Count; i++)
            {
                var kv = snap.strings[i];
                if (overwritePrimary || !PlayerPrefs.HasKey(kv.k)) PlayerPrefs.SetString(kv.k, kv.v);
            }
            if (!string.IsNullOrEmpty(snap.lbProfile))
                try { LeaderboardProfile.ImportJson(snap.lbProfile); } catch { }

            if (snap.savedAtUtcMs > lastSynced)
                PlayerPrefs.SetString(LastSyncedTsKey, snap.savedAtUtcMs.ToString());

            PlayerPrefs.Save();
            if (source == "remote")
                try { System.IO.File.WriteAllText(BackupPath, json); } catch { }
            Debug.Log("[MetaCloudBackup] Merged " + source + " save (ts=" + snap.savedAtUtcMs + " overwritePrimary=" + overwritePrimary + ")");
            return true;
        }
        finally
        {
            _restoring = false;
        }
    }

    public static void CancelPendingUpload()
    {
        if (_debounceCo != null && _runner != null)
        {
            _runner.StopCoroutine(_debounceCo);
            _debounceCo = null;
        }
    }

    public static void ScheduleUpload(string metaUserId)
    {
        if (_restoring || string.IsNullOrEmpty(metaUserId)) return;
        var r = EnsureRunner();
        if (_debounceCo != null) r.StopCoroutine(_debounceCo);
        _debounceCo = r.StartCoroutine(DebouncedUploadCo(metaUserId));
    }

    static IEnumerator DebouncedUploadCo(string metaUserId)
    {
        yield return new WaitForSecondsRealtime(2.0f);
        _debounceCo = null;
        UploadNow(metaUserId, null);
    }

    public static void UploadNow(string metaUserId, Action<bool, string> onDone)
    {
        if (string.IsNullOrEmpty(metaUserId)) { onDone?.Invoke(false, "Missing Meta user id"); return; }
        string json = SaveSnapshot();
        if (string.IsNullOrEmpty(json)) { onDone?.Invoke(false, "Could not build save snapshot"); return; }
        CancelPendingUpload();
        string body = "{\"p_game\":" + Quote(SupabaseLeaderboard.GameId)
            + ",\"p_meta_user_id\":" + Quote(metaUserId)
            + ",\"p_payload_json\":" + Quote(json)
            + ",\"p_saved_at_ms\":" + LastSavedAtMs + "}";
        EnsureRunner().StartCoroutine(PostRpc("meta_save_put", body, (ok, resp) =>
        {
            if (ok)
            {
                PlayerPrefs.SetString(LastSyncedTsKey, LastSavedAtMs.ToString());
                PlayerPrefs.Save();
                Debug.Log("[MetaCloudBackup] Uploaded save to Supabase for Meta user " + metaUserId + " (ts=" + LastSavedAtMs + ")");
            }
            onDone?.Invoke(ok, ok ? "Uploaded" : resp);
        }));
    }

    public static void DownloadAndMerge(string metaUserId, Action<bool, bool, long, string> onDone)
    {
        if (string.IsNullOrEmpty(metaUserId)) { onDone?.Invoke(false, false, 0, "Missing Meta user id"); return; }
        string body = "{\"p_game\":" + Quote(SupabaseLeaderboard.GameId)
            + ",\"p_meta_user_id\":" + Quote(metaUserId) + "}";
        EnsureRunner().StartCoroutine(PostRpc("meta_save_get", body, (ok, resp) =>
        {
            if (!ok) { onDone?.Invoke(false, false, 0, resp); return; }
            try
            {
                var parsed = JsonUtility.FromJson<RemoteGetResp>(resp);
                if (parsed == null || !parsed.found || string.IsNullOrEmpty(parsed.payload_json))
                {
                    Debug.Log("[MetaCloudBackup] No remote save found yet for Meta user " + metaUserId);
                    onDone?.Invoke(true, false, 0, "");
                    return;
                }
                bool merged = MergeJson(parsed.payload_json, allowOverwritePrimary: true, source: "remote");
                onDone?.Invoke(merged, true, parsed.saved_at_ms, merged ? "" : "Could not parse remote save");
            }
            catch (Exception e)
            {
                onDone?.Invoke(false, false, 0, "Remote save parse error: " + e.Message);
            }
        }));
    }

    static IEnumerator PostRpc(string rpc, string jsonBody, Action<bool, string> onDone)
    {
        _busyCount++;
        try
        {
            string url = SupabaseLeaderboard.ProjectUrl + "/rest/v1/rpc/" + rpc;
            using (var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(jsonBody));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.SetRequestHeader("Accept", "application/json");
                req.SetRequestHeader("apikey", SupabaseLeaderboard.PublishableKey);
                req.timeout = 12;
                yield return req.SendWebRequest();
                string text = req.downloadHandler != null ? req.downloadHandler.text : "";
                bool ok = req.result == UnityWebRequest.Result.Success && req.responseCode >= 200 && req.responseCode < 300;
                if (!ok)
                    Debug.LogWarning("[MetaCloudBackup] " + rpc + " failed (" + req.responseCode + " " + req.error + "): " + text);
                onDone?.Invoke(ok, ok ? text : (string.IsNullOrEmpty(text) ? req.error : text));
            }
        }
        finally
        {
            _busyCount = Mathf.Max(0, _busyCount - 1);
        }
    }

    static string Quote(string s)
    {
        if (s == null) return "null";
        var sb = new StringBuilder(s.Length + 8);
        sb.Append('"');
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"':  sb.Append("\\\""); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                    else sb.Append(c);
                    break;
            }
        }
        sb.Append('"');
        return sb.ToString();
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
