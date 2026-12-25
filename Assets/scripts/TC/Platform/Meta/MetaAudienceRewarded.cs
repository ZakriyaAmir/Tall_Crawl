#if TALLCRAWL_META
using System;
using AudienceNetwork;
using UnityEngine;

/// <summary>
/// Meta Audience Network rewarded video ads using the official AudienceNetwork Unity SDK.
/// Rewards are granted only when RewardedVideoAdComplete / RewardedVideoAdDidSucceed fires.
/// </summary>
public sealed class MetaAudienceRewarded : MonoBehaviour
{
    public static MetaAudienceRewarded Instance { get; private set; }

    public static bool IsReady
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            return Instance != null && Instance.CheckReady();
#else
            return true;
#endif
        }
    }

    bool _started;
    bool _loading;
    bool _ready;
    bool _showing;
    bool _rewardEarned;
    Action _pendingReward;
    RewardedVideoAd _ad;

    public static MetaAudienceRewarded Ensure()
    {
        if (Instance != null) return Instance;
        var go = new GameObject("MetaAudienceRewarded");
        DontDestroyOnLoad(go);
        return go.AddComponent<MetaAudienceRewarded>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    void Start()
    {
        Boot();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        DestroyAd();
    }

    public void Boot()
    {
        if (_started) return;
        _started = true;
#if UNITY_ANDROID && !UNITY_EDITOR
        Load();
#else
        Debug.Log("[Meta Ads] Rewarded Video is device-only (mocked ready in Editor).");
#endif
    }

    public void Load()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_loading || _showing) return;
        if (string.IsNullOrEmpty(MetaQuestConfig.RewardedPlacementId) || MetaQuestConfig.RewardedPlacementId == "YOUR_REWARDED_PLACEMENT_ID")
        {
            Debug.Log("[Meta Ads] Rewarded placement id not configured yet.");
            return;
        }
        try
        {
            DestroyAd();
            _loading = true;
            _ready = false;
            _ad = new RewardedVideoAd(MetaQuestConfig.RewardedPlacementId);
            _ad.Register(gameObject);
            _ad.RewardedVideoAdDidLoad = HandleLoaded;
            _ad.RewardedVideoAdDidFailWithError = HandleError;
            _ad.RewardedVideoAdComplete = HandleCompleted;
            _ad.RewardedVideoAdDidSucceed = HandleCompleted;
            _ad.RewardedVideoAdDidClose = HandleClosed;
            _ad.RewardedVideoAdActivityDestroyed = HandleDestroyed;
            _ad.LoadAd();
            Debug.Log("[Meta Ads] Loading rewarded video " + MetaQuestConfig.RewardedPlacementId);
        }
        catch (Exception e)
        {
            _loading = false;
            _ready = false;
            Debug.LogWarning("[Meta Ads] Rewarded load failed: " + e.Message);
        }
#endif
    }

    bool CheckReady()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_showing || !_ready || _ad == null) return false;
        try { return _ad.IsValid(); }
        catch (Exception) { return false; }
#else
        return true;
#endif
    }

    public bool Show(Action onReward)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_showing) return false;
        if (!CheckReady())
        {
            Load();
            return false;
        }
        try
        {
            _pendingReward = onReward;
            _rewardEarned = false;
            _showing = true;
            _ready = false;
            bool shown = _ad.Show();
            if (!shown)
            {
                _showing = false;
                _pendingReward = null;
                _rewardEarned = false;
                Load();
                return false;
            }
            Debug.Log("[Meta Ads] Showing rewarded video.");
            return true;
        }
        catch (Exception e)
        {
            _showing = false;
            _pendingReward = null;
            _rewardEarned = false;
            Debug.LogWarning("[Meta Ads] Rewarded show failed: " + e.Message);
            Load();
            return false;
        }
#else
        if (onReward != null) onReward();
        return true;
#endif
    }

    void HandleLoaded()
    {
        _loading = false;
        _ready = true;
        Debug.Log("[Meta Ads] Rewarded video loaded.");
    }

    void HandleError(string error)
    {
        _loading = false;
        _ready = false;
        _showing = false;
        _rewardEarned = false;
        _pendingReward = null;
        Debug.LogWarning("[Meta Ads] Rewarded error: " + error);
        DestroyAd();
    }

    void HandleCompleted()
    {
        _rewardEarned = true;
        Debug.Log("[Meta Ads] Rewarded video completed.");
    }

    void HandleClosed()
    {
        _showing = false;
        var reward = _rewardEarned ? _pendingReward : null;
        _pendingReward = null;
        _rewardEarned = false;
        Debug.Log("[Meta Ads] Rewarded video closed (earned=" + (reward != null) + ").");
        DestroyAd();
        if (reward != null)
        {
            try { reward(); }
            catch (Exception e) { Debug.LogException(e); }
        }
        Load();
    }

    void HandleDestroyed()
    {
        if (_showing) HandleClosed();
        else DestroyAd();
    }

    void DestroyAd()
    {
        try { if (_ad != null) _ad.Dispose(); }
        catch (Exception) { }
        _ad = null;
        _ready = false;
        _loading = false;
    }
}
#endif
