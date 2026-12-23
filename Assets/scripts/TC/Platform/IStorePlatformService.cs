using System;

/// <summary>
/// Account sign-in and cloud save. Google Play Games implements this on the Play build.
/// Meta Quest signs the player in through the Horizon entitlement check instead of a button.
/// </summary>
public interface IStorePlatformService
{
    bool SupportsAccountSignIn { get; }
    bool IsSignedIn { get; }
    bool StartupSignInInProgress { get; }
    bool CloudSaveBusy { get; }
    string AvatarUrl { get; }
    string SignInButtonLabel { get; }
    string SignedInButtonLabel { get; }
    string SignedInSubtitle { get; }
    string ToastConnecting { get; }
    string ToastSignedIn { get; }
    string ToastSignedOut { get; }
    string ToastAlreadySignedIn { get; }
    event Action Changed;
    event Action<bool, string> CloudSyncCompleted;
    void SignInInteractive(Action<bool, string> onDone);
    void SignOut();
    void SaveCloudNow();
    void ForceOverwriteCloud(Action<bool, string> onComplete = null);
}
