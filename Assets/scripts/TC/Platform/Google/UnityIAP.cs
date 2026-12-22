#if !TALLCRAWL_META
using Firebase.Analytics;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Purchasing;

public class UnityIAP : MonoBehaviour, IStoreListener
{
    private static IStoreController m_StoreController;
    private static IExtensionProvider m_StoreExtensionProvider;
    public Action onPurchaseComplete;
    public static event Action OnIAPInitialized;
    public static UnityIAP Instance
    {
        get;
        private set;
    }
    private void Awake()
    {
        if (UnityIAP.Instance != null && UnityIAP.Instance != this)
        {
            Destroy(gameObject); // keep the first instance alive across scenes
            return;
        }
        UnityIAP.Instance = this;
        DontDestroyOnLoad(gameObject);

    }
    public string[] kProductIDs = { "com.sillycon.tallcrawl.coins_1000", "com.sillycon.tallcrawl.noads", "com.sillycon.tallcrawl.premium" };
    /// Standalone gem packs (consumable, 10 gems per USD). Dummy IDs: replace with the real Play Console IDs.
    public static readonly string[] GemProductIDs = { "com.sillycon.tallcrawl.gems_10", "com.sillycon.tallcrawl.gems_50", "com.sillycon.tallcrawl.gems_100", "com.sillycon.tallcrawl.gems_200" };
    public static readonly int[] GemPackAmounts = { 10, 50, 100, 200 };
    public static readonly float[] GemPackUsd = { 0.50f, 2.49f, 4.99f, 8.99f };
    void Start()
    {
        if (m_StoreController == null)
        {
            InitializePurchasing();
        }
    }
    public void InitializePurchasing()
    {
        if (IsInitialized())
            return;

        Debug.Log("Initializing Purchase...");

        var builder = ConfigurationBuilder.Instance(StandardPurchasingModule.Instance());
        builder.AddProduct(kProductIDs[0], ProductType.Consumable);                               //Ahmad
        builder.AddProduct(kProductIDs[1], ProductType.NonConsumable);
        builder.AddProduct(kProductIDs[2], ProductType.Consumable);
        foreach (var gemId in GemProductIDs) builder.AddProduct(gemId, ProductType.Consumable);
        /*builder.AddProduct(kProductIDs[3], ProductType.NonConsumable);
        builder.AddProduct(kProductIDs[4], ProductType.Consumable);
        builder.AddProduct(kProductIDs[5], ProductType.Consumable);
        builder.AddProduct(kProductIDs[6], ProductType.Consumable);
        builder.AddProduct(kProductIDs[7], ProductType.NonConsumable);
        builder.AddProduct(kProductIDs[8], ProductType.NonConsumable);
        builder.AddProduct(kProductIDs[9], ProductType.NonConsumable);
        builder.AddProduct(kProductIDs[10], ProductType.NonConsumable);
        builder.AddProduct(kProductIDs[11], ProductType.NonConsumable);
        builder.AddProduct(kProductIDs[12], ProductType.NonConsumable);
        builder.AddProduct(kProductIDs[13], ProductType.NonConsumable);
        builder.AddProduct(kProductIDs[14], ProductType.NonConsumable);
        builder.AddProduct(kProductIDs[15], ProductType.NonConsumable);
        builder.AddProduct(kProductIDs[16], ProductType.NonConsumable);*/
        UnityPurchasing.Initialize(this, builder);
    }
    private bool IsInitialized()
    {
        return m_StoreController != null && m_StoreExtensionProvider != null;
    }
    public void BuyGemPack(int pack) { BuyProductID(GemProductIDs[pack]); }
    /// Store-localised price string, or null before the store is initialised.
    public string LocalizedPrice(string id)
    {
        try
        {
            if (string.IsNullOrEmpty(id) || m_StoreController == null) return null;
            var p = m_StoreController.products.WithID(id);
            if (p != null && !string.IsNullOrEmpty(p.metadata.localizedPriceString))
                return p.metadata.localizedPriceString;
            return null;
        }
        catch { return null; }
    }
    public void GeneralFunctionl(int id)
    {
        BuyProductID(kProductIDs[id]);
    }
    void BuyProductID(string productId)
    {
        if (IsInitialized())
        {
            Product product = m_StoreController.products.WithID(productId);

            if (product != null && product.availableToPurchase)
            {
                m_StoreController.InitiatePurchase(product, "0.99$");
            }
            else
            {
                Debug.Log("BuyProductID: FAIL. Not purchasing product, either is not found or is not available for purchase");
            }
        }
        else
        {
            Debug.Log("BuyProductID FAIL. Not initialized.");
        }
    }
    void LogFirebaseEvent(string eventName)
    {
#if !UNITY_EDITOR
        FirebaseAnalytics.LogEvent(eventName);
#endif
    }

    public void RestorePurchases()
    {
        if (!IsInitialized())
        {
            //GA Event
            LogFirebaseEvent("Restore" + "_Purchase" + "_failed");

            Debug.Log("RestorePurchases FAIL. Not initialized.");
            //return;
        }

        //Functionality for restore purchases
        PlayerPrefs.SetInt("noAds", 0);
        PlayerPrefs.SetInt("levelsCompleted", 0);
        //

        //GA Event
        LogFirebaseEvent("Restore" + "_Purchase" + "_success");

        if (Application.platform == RuntimePlatform.IPhonePlayer ||
             Application.platform == RuntimePlatform.OSXPlayer)
        {
            Debug.Log("RestorePurchases started ...");

            var apple = m_StoreExtensionProvider.GetExtension<IAppleExtensions>();
            apple.RestoreTransactions((result, error) =>
            {
                Debug.Log("RestorePurchases continuing: " + result + (string.IsNullOrEmpty(error) ? "" : $", error: {error}") + ". If no further messages, no purchases available to restore.");
            });
        }
        else
        {
            Debug.Log("RestorePurchases FAIL. Not supported on this platform. Current = " + Application.platform);
            //GA Event
            LogFirebaseEvent("Restore" + "_Purchase" + "_failed");
        }
    }
    /****** Unity IAP Callback Events ******/
    public void OnInitialized(IStoreController controller, IExtensionProvider extensions)
    {
        Debug.Log("OnInitialized: PASS");

        m_StoreController = controller;
        m_StoreExtensionProvider = extensions;
        // Remove-ads is a non-consumable: if the store still has its receipt, make sure it is applied and recorded.
        try
        {
            var noAds = controller.products.WithID(kProductIDs[1]);
            if (noAds != null && noAds.hasReceipt && !TCSave.NoAds)
            {
                TCSave.NoAds = true;
                TCServices.Banner(false);
                TCIapLedger.Record(noAds.definition.id, noAds.transactionID, true, 0, 0);
            }
        }
        catch (Exception e) { Debug.LogWarning("[IAP] receipt check failed: " + e.Message); }
        OnIAPInitialized?.Invoke();
    }
    public void OnInitializeFailed(InitializationFailureReason error)
    {
        Debug.Log("OnInitializeFailed InitializationFailureReason:" + error);
    }
    /// Wraps the grant so every purchase is written to TCIapLedger (product, transaction id, coins/gems granted)
    /// and pushed to the Google Play Saved Games snapshot (TCCloudSave).
    public PurchaseProcessingResult ProcessPurchase(PurchaseEventArgs args)
    {
        var product = args.purchasedProduct;
        string pid = product != null ? product.definition.id : null;
        int coinsBefore = TCSave.Coins, gemsBefore = TCSave.Gems;
        bool hadCallback = onPurchaseComplete != null;
        bool alreadyRecorded = product != null && TCIapLedger.HasTx(TCIapLedger.Current, product.transactionID);

        PurchaseProcessingResult result = ProcessPurchaseGrant(args);

        // No pending UI callback = store replay (restore of remove-ads, or a purchase that finished while the app was closed).
        if (!hadCallback && !alreadyRecorded && pid != null) GrantWithoutCallback(pid);
        try
        {
            if (pid != null)
                TCIapLedger.Record(pid, product.transactionID, product.definition.type == ProductType.NonConsumable,
                    TCSave.Coins - coinsBefore, TCSave.Gems - gemsBefore);
        }
        catch (Exception e) { Debug.LogWarning("[IAP] ledger record failed: " + e.Message); }
        return result;
    }

    /// Same grants as the Shop buttons (TCMenuUI.BuildShop), used when ProcessPurchase runs without a UI callback.
    void GrantWithoutCallback(string pid)
    {
        int gemPack = Array.IndexOf(GemProductIDs, pid);
        if (gemPack >= 0) { TCSave.Gems += GemPackAmounts[gemPack]; return; }
        if (pid == kProductIDs[0]) { TCSave.Coins += 1000; return; }
        if (pid == kProductIDs[1]) { TCSave.NoAds = true; TCSave.Gems += 20; TCServices.Banner(false); return; }
        if (pid == kProductIDs[2]) { TCSave.Coins += 5000; TCSave.Gems += 50; return; }
    }

    PurchaseProcessingResult ProcessPurchaseGrant(PurchaseEventArgs args)
    {
        if (Array.IndexOf(GemProductIDs, args.purchasedProduct.definition.id) >= 0)
        {
            var cb = onPurchaseComplete; onPurchaseComplete = null; cb?.Invoke();
            return PurchaseProcessingResult.Complete;
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[0], StringComparison.Ordinal))       //Ahmad
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[1], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[2], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        /*if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[3], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }

        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[4], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[5], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[6], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[7], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[8], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[9], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[10], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[11], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[12], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[13], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[14], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[15], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }
        if (String.Equals(args.purchasedProduct.definition.id, kProductIDs[16], StringComparison.Ordinal))
        {
            if (this.onPurchaseComplete != null)
            {
                this.onPurchaseComplete();
                this.onPurchaseComplete = null;
            }
        }*/
        return PurchaseProcessingResult.Complete;
    }
    public void OnPurchaseFailed(Product product, PurchaseFailureReason failureReason)
    {
        Debug.Log(string.Format("OnPurchaseFailed: FAIL. Product: '{0}', PurchaseFailureReason: {1}", product.definition.storeSpecificId, failureReason));
    }

    public void OnInitializeFailed(InitializationFailureReason error, string message)
    {
        throw new NotImplementedException();
    }
    /****** Unity IAP Callback Events ******/

    public void Coins5000(int inAppProductIdIndex)
    {
        onPurchaseComplete = delegate
        {
            economyManager.Instance.addMoney(5000000);
            //GA Event
            LogFirebaseEvent("IAP_5000Coins" + "_Bought");
        };
        GeneralFunctionl(inAppProductIdIndex);
    }

    public void NoAds(int inAppProductIdIndex)
    {
        onPurchaseComplete = delegate
        {
            PlayerPrefs.SetInt("noAds", 1);
            AdsManager.Instance.HideBanner();
            AdsManager.Instance.HideMRecAd();
            //GA Event
            LogFirebaseEvent("IAP_NoAds" + "_Bought");
        };
        GeneralFunctionl(inAppProductIdIndex);
    }

    public void premiumBundle(int inAppProductIdIndex)
    {
        onPurchaseComplete = delegate
        {
            economyManager.Instance.addMoney(5000);

            //GA Event
            LogFirebaseEvent("IAP_PremiumBundle" + "_Bought");
        };
        GeneralFunctionl(inAppProductIdIndex);
    }
}

#else
using System;
using UnityEngine;
public class UnityIAP : MonoBehaviour
{
    public static UnityIAP Instance { get; private set; }
    public string[] kProductIDs = StoreCatalog.CoreIds;
    public static readonly string[] GemProductIDs = StoreCatalog.GemIds;
    public static readonly int[] GemPackAmounts = StoreCatalog.GemAmounts;
    public static readonly float[] GemPackUsd = { 0.50f, 2.49f, 4.99f, 8.99f };
    public Action onPurchaseComplete;
    public static event Action OnIAPInitialized;
    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }
    public string LocalizedPrice(string id) { return null; }
    public void GeneralFunctionl(int id) { }
    public void BuyGemPack(int pack) { }
    public void RestorePurchases() { }
}
#endif
