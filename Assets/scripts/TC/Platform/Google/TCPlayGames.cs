#if !TALLCRAWL_META
using System;
using System.Collections;
using UnityEngine;
#if UNITY_ANDROID
using GooglePlayGames;
using GooglePlayGames.BasicApi;
#endif

/// <summary>
/// Google Play Games Services v2 sign-in for Tall Crawl (ported from Wordwise Solitaire PlayerProfile).
///  - PlayGamesPlatform.Activate() runs first, once.
///  - After the first frame and splash, silent Authenticate() on every app start unless the player signed out.
///  - On a fresh install (or after a few launches if the picker was cancelled), ManuallyAuthenticate() so the
///    native account picker slides up without opening Settings or Leaderboards.
///  - ManuallyAuthenticate() when the player taps a "Sign in with Google Play" button (always available).
/// On success: pushes the best distance to the leaderboard and syncs the Saved Games snapshot.
/// Everything is logged under TC_PGS:  adb logcat | grep -E "TC_PGS|GamesUnitySDK|PlayGamesServices|Games"
/// </summary>
public static class TCPlayGames
{
    const string LinkedKey = "tc_gpgs_linked";
    const string NameKey = "tc_gpgs_name";
    const string OptOutKey = "tc_gpgs_optout"; // set when the player taps Sign out; stops the start-up silent sign-in
    const string StartupDeclineCountKey = "tc_gpgs_startup_declines";
    const string StartupDeclineLaunchKey = "tc_gpgs_startup_decline_launch";
    const string StartupLaunchCountKey = "tc_gpgs_startup_launches";
    const int StartupRepromptAfterLaunches = 5;
    const int StartupMaxDeclines = 2;

    /// Fired on the main thread whenever sign-in state or the display name changes.
    public static event Action Changed;

    static bool _activated, _silentTried, _busy, _signedOut;
    static Runner _runner;

    /// <summary>True while the startup sign-in flow is waiting or showing the account picker.</summary>
    public static bool StartupSignInInProgress { get; private set; }

    public static bool WasLinked => PlayerPrefs.GetInt(LinkedKey, 0) == 1;
    public static string DisplayName
    {
        get
        {
            string n = PlayerPrefs.GetString(NameKey, "");
            return string.IsNullOrWhiteSpace(n) ? "Player" : n;
        }
    }

    public static bool IsSignedIn
    {
        get
        {
            if (_signedOut) return false;
#if UNITY_ANDROID && !UNITY_EDITOR
            try { return _activated && PlayGamesPlatform.Instance != null && PlayGamesPlatform.Instance.IsAuthenticated(); }
            catch { return false; }
#else
            return false;
#endif
        }
    }

    public static string UserId
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try { return IsSignedIn ? PlayGamesPlatform.Instance.GetUserId() : null; } catch { return null; }
#else
            return null;
#endif
        }
    }

    public static string AvatarUrl
    {
        get
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try { return IsSignedIn ? PlayGamesPlatform.Instance.GetUserImageUrl() : null; } catch { return null; }
#else
            return null;
#endif
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (TCAutomation.IsAutomatedRun()) return;
        // Only auto sign in on launch if the player explicitly signed in previously and has not signed out.
        if (PlayerPrefs.GetInt(OptOutKey, 0) == 1) { PgsDiagnostics.Log("startup sign-in skipped: player signed out"); return; }
        if (!WasLinked) { PgsDiagnostics.Log("startup sign-in skipped: player has not signed in previously"); return; }
        EnsureRunner();
        StartupSignInInProgress = true;
        IncrementStartupLaunchCount();
        _runner.StartCoroutine(StartupSignInRoutine());
    }

    static void EnsureRunner()
    {
        if (_runner != null) return;
        var go = new GameObject("TCPlayGamesRunner");
        UnityEngine.Object.DontDestroyOnLoad(go);
        _runner = go.AddComponent<Runner>();
    }

    class Runner : MonoBehaviour { }

    static IEnumerator StartupSignInRoutine()
    {
        try
        {
            yield return null; // first frame, so the menu can start the splash

            float t0 = Time.realtimeSinceStartup;
            while (!TCSplashScreen.HasPlayedThisSession && Time.realtimeSinceStartup - t0 < 2f)
                yield return null;
            t0 = Time.realtimeSinceStartup;
            while (TCSplashScreen.IsPlaying && Time.realtimeSinceStartup - t0 < 15f)
                yield return null;
            yield return new WaitForSecondsRealtime(0.2f);

            TrySilentSignIn(allowInteractive: ShouldOfferStartupInteractivePrompt());
            // TrySilentSignIn may still be waiting on plugin callbacks; keep the in-progress
            // flag up until those callbacks finish (they clear it).
            t0 = Time.realtimeSinceStartup;
            while (StartupSignInInProgress && Time.realtimeSinceStartup - t0 < 120f)
                yield return null;
        }
        finally
        {
            StartupSignInInProgress = false;
        }
    }

    static bool EnsureActivated()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (_activated) return PlayGamesPlatform.Instance != null;
        try
        {
            PgsDiagnostics.EnableDebugLogging();
            PgsDiagnostics.LogEnvironment();
            PlayGamesPlatform.Activate();
            _activated = true;
            PgsDiagnostics.Log("Activate done; IsAuthenticated=" + PgsDiagnostics.IsAuthenticatedText());
            return PlayGamesPlatform.Instance != null;
        }
        catch (Exception e)
        {
            PgsDiagnostics.Warn("Activate failed: " + e);
            return false;
        }
#else
        return false;
#endif
    }

    /// Silent sign-in (no UI). Safe to call any time; only runs once per session.
    /// When <paramref name="allowInteractive"/> is true and silent auth fails, shows the account picker once.
    public static void TrySilentSignIn(bool allowInteractive = false)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (PlayerPrefs.GetInt(OptOutKey, 0) == 1)
        {
            PgsDiagnostics.Log("TrySilentSignIn skipped: player signed out");
            StartupSignInInProgress = false;
            return;
        }
        if (_silentTried) return;
        _silentTried = true;
        if (!EnsureActivated())
        {
            StartupSignInInProgress = false;
            return;
        }
        try
        {
            if (PlayGamesPlatform.Instance.IsAuthenticated())
            {
                OnSignedIn("startup (already authenticated)");
                StartupSignInInProgress = false;
                return;
            }
            PlayGamesPlatform.Instance.Authenticate(status =>
            {
                PgsDiagnostics.Log("startup Authenticate callback SignInStatus=" + status + "; IsAuthenticated=" + PgsDiagnostics.IsAuthenticatedText());
                if (status == SignInStatus.Success)
                {
                    OnSignedIn("startup silent");
                    StartupSignInInProgress = false;
                    return;
                }

                TCServices.Log("gpgs_sign_in", ("success", 0), ("how", "startup silent"), ("status", status.ToString()));
                TCServices.Log("sign_in", ("success", 0), ("how", "startup silent"), ("status", status.ToString()));
                Changed?.Invoke();

                if (!allowInteractive || WasLinked || PlayerPrefs.GetInt(OptOutKey, 0) == 1)
                {
                    PgsDiagnostics.Log("startup: no interactive prompt (allow=" + allowInteractive
                                       + ", linked=" + WasLinked + ", status=" + status + ")");
                    StartupSignInInProgress = false;
                    return;
                }

                PgsDiagnostics.Log("startup: calling ManuallyAuthenticate (interactive picker)");
                SignInInteractive((ok, info) =>
                {
                    if (!ok) RememberStartupSignInDeclined();
                    StartupSignInInProgress = false;
                    PgsDiagnostics.Log("startup ManuallyAuthenticate finished ok=" + ok + " info=" + info);
                });
            });
        }
        catch (Exception e)
        {
            StartupSignInInProgress = false;
            PgsDiagnostics.Warn("silent Authenticate exception: " + e);
        }
#else
        StartupSignInInProgress = false;
        Debug.Log("TC_PGS Google Play Games sign-in only runs on Android devices.");
#endif
    }

    /// Interactive sign-in from a button. onComplete(success, message) runs on the main thread.
    public static void SignInInteractive(Action<bool, string> onComplete)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        if (IsSignedIn) { onComplete?.Invoke(true, DisplayName); return; }
        if (_busy) { onComplete?.Invoke(false, "Signing in..."); return; }
        if (!EnsureActivated()) { onComplete?.Invoke(false, "Google Play Games is unavailable"); return; }
        _busy = true;
        PgsDiagnostics.Log("sign-in tapped; calling ManuallyAuthenticate; IsAuthenticated=" + PgsDiagnostics.IsAuthenticatedText());
        TCServices.Log("gpgs_sign_in_tap");
        try
        {
            PlayGamesPlatform.Instance.ManuallyAuthenticate(status =>
            {
                PgsDiagnostics.Log("ManuallyAuthenticate callback SignInStatus=" + status + "; IsAuthenticated=" + PgsDiagnostics.IsAuthenticatedText());
                if (status == SignInStatus.Success)
                {
                    _busy = false;
                    OnSignedIn("manual");
                    onComplete?.Invoke(true, DisplayName);
                    return;
                }
                // Diagnostics only: ask the silent API too so the log shows both statuses.
                PlayGamesPlatform.Instance.Authenticate(s2 =>
                {
                    _busy = false;
                    PgsDiagnostics.Log("fallback Authenticate callback SignInStatus=" + s2);
                    if (s2 == SignInStatus.Success) { OnSignedIn("fallback silent"); onComplete?.Invoke(true, DisplayName); }
                    else
                    {
                        TCServices.Log("gpgs_sign_in", ("success", 0), ("status", status.ToString()));
                        TCServices.Log("sign_in", ("success", 0), ("how", "manual"), ("status", status.ToString()));
                        Changed?.Invoke();
                        onComplete?.Invoke(false, status == SignInStatus.Canceled ? "Sign-in cancelled" : "Google Play sign-in failed");
                    }
                });
            });
        }
        catch (Exception e)
        {
            _busy = false;
            PgsDiagnostics.Warn("ManuallyAuthenticate exception: " + e);
            onComplete?.Invoke(false, "Google Play sign-in failed");
        }
#else
        onComplete?.Invoke(false, "Google Play Games works on Android devices");
#endif
    }

    public static void SignOut()
    {
        _signedOut = true;
        PlayerPrefs.SetInt(OptOutKey, 1);
        PlayerPrefs.SetInt(LinkedKey, 0);
        SuppressStartupSignInPrompt();
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    static void IncrementStartupLaunchCount()
    {
        int n = PlayerPrefs.GetInt(StartupLaunchCountKey, 0) + 1;
        PlayerPrefs.SetInt(StartupLaunchCountKey, n);
        PlayerPrefs.Save();
    }

    static bool ShouldOfferStartupInteractivePrompt()
    {
        if (WasLinked) return false;
        if (PlayerPrefs.GetInt(OptOutKey, 0) == 1) return false;
        int declines = PlayerPrefs.GetInt(StartupDeclineCountKey, 0);
        if (declines >= StartupMaxDeclines) return false;
        if (declines <= 0) return true;
        int launchAtDecline = PlayerPrefs.GetInt(StartupDeclineLaunchKey, 0);
        int launches = PlayerPrefs.GetInt(StartupLaunchCountKey, 0);
        return launches - launchAtDecline >= StartupRepromptAfterLaunches;
    }

    static void RememberStartupSignInDeclined()
    {
        int declines = PlayerPrefs.GetInt(StartupDeclineCountKey, 0) + 1;
        PlayerPrefs.SetInt(StartupDeclineCountKey, declines);
        PlayerPrefs.SetInt(StartupDeclineLaunchKey, PlayerPrefs.GetInt(StartupLaunchCountKey, 0));
        PlayerPrefs.Save();
        PgsDiagnostics.Log("startup: player declined or cancelled sign-in (count=" + declines + ")");
    }

    static void ClearStartupSignInDecline()
    {
        PlayerPrefs.DeleteKey(StartupDeclineCountKey);
        PlayerPrefs.DeleteKey(StartupDeclineLaunchKey);
        PlayerPrefs.SetInt(OptOutKey, 0);
    }

    static void SuppressStartupSignInPrompt()
    {
        PlayerPrefs.SetInt(StartupDeclineCountKey, StartupMaxDeclines);
        PlayerPrefs.SetInt(StartupDeclineLaunchKey, PlayerPrefs.GetInt(StartupLaunchCountKey, 0));
    }

    static void OnSignedIn(string how)
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        _signedOut = false;
        string name = null;
        try { name = PlayGamesPlatform.Instance.GetUserDisplayName(); } catch { }
        if (!string.IsNullOrWhiteSpace(name)) PlayerPrefs.SetString(NameKey, name.Trim());
        PlayerPrefs.SetInt(LinkedKey, 1);
        ClearStartupSignInDecline();
        PlayerPrefs.Save();
        PgsDiagnostics.Log("signed in (" + how + ") as " + DisplayName);
        TCServices.Log("gpgs_sign_in", ("success", 1), ("how", how));
        TCServices.Log("sign_in", ("success", 1), ("how", how));
        Changed?.Invoke();
        // Cloud save first (it may raise the local best), then push only if a new best hasn't been submitted yet.
        TCCloudSave.SyncWithCloud((ok, msg) => TCLeaderboard.SubmitBestIfNeeded());
#endif
    }
}

#endif

/// Batch-mode / capture / playtest runs must never touch Play Games, cloud saves or notification prompts.
public static class TCAutomation
{
    public static bool IsAutomatedRun()
    {
        if (UnityEngine.Application.isBatchMode) return true;
        try
        {
            foreach (var a in System.Environment.GetCommandLineArgs())
                if (a == "-tccapture" || a == "-tcplaytest" || a == "-tcselftest") return true;
        }
        catch { }
        return false;
    }
}
