using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// In-game steps panel asking the player to make their Play Games profile public.
/// There is no supported API to read or flip that setting; this only lists Google's official steps.
public partial class TCMenuUI
{
    const string PublicProfileTitle = "Make your Play Games profile public";
    const string PublicProfileIntro =
        "Other players won't see you on the leaderboard while your Play Games profile is private. Your score is still saved.";
    static readonly string[] PublicProfileSteps =
    {
        "Open the Google Play Store app",
        "Tap your profile icon (top right)",
        "Tap Settings, then General, then Play Games profile",
        "Tap Privacy & Settings",
        "Uncheck \"Make profile private\"*"
    };
    const string PublicProfileAltNote =
        "You can also go to your device Settings > Google account > All Services > Play Games > Privacy & Settings > Public profile.";

    static bool publicProfilePromptHandledThisSession;
    CanvasGroup publicProfilePanel;

    IEnumerator MaybeShowPublicProfilePrompt()
    {
        if (publicProfilePromptHandledThisSession || TCAutomation.IsAutomatedRun()) yield break;

        while (!splashFinished)
            yield return null;
        while (TCPlayGames.StartupSignInInProgress)
            yield return null;

        int loadFailures = 0;
        while (!publicProfilePromptHandledThisSession)
        {
            while (!TCPlayGames.IsSignedIn)
                yield return null;
            if (publicProfilePromptHandledThisSession) yield break;

            if (TCLeaderboard.HasPendingBestToday)
            {
                bool submitDone = false;
                TCLeaderboard.SubmitBestIfNeeded(_ => submitDone = true);
                float t0 = Time.realtimeSinceStartup;
                while (!submitDone && Time.realtimeSinceStartup - t0 < 20f)
                    yield return null;
            }

            while (SceneManager.GetActiveScene().name != "MainMenu" || !this)
                yield return null;

            var visibility = TCLeaderboard.PublicProfileVisibility.Inconclusive;
            bool checkDone = false;
            TCLeaderboard.CheckPublicProfileVisibility(v => { visibility = v; checkDone = true; });
            float wait = Time.realtimeSinceStartup;
            while (!checkDone && Time.realtimeSinceStartup - wait < 30f)
                yield return null;
            if (!checkDone)
                visibility = TCLeaderboard.PublicProfileVisibility.Inconclusive;

            if (visibility == TCLeaderboard.PublicProfileVisibility.Public)
                yield break;

            if (visibility == TCLeaderboard.PublicProfileVisibility.LikelyPrivate)
            {
                while (PublicProfilePromptBlocked())
                    yield return null;
                if (!this || SceneManager.GetActiveScene().name != "MainMenu") continue;
                if (publicProfilePromptHandledThisSession) yield break;
                ShowPublicProfilePrompt();
                yield break;
            }

            // Inconclusive: do not prompt. Retry after a confirmed score appears, or after a failed load.
            if (!TCLeaderboard.HasConfirmedScore())
            {
                while (!TCLeaderboard.HasConfirmedScore() && TCPlayGames.IsSignedIn)
                    yield return null;
                continue;
            }

            loadFailures++;
            if (loadFailures >= 3) yield break;
            yield return new WaitForSecondsRealtime(2f);
        }
    }

    bool PublicProfilePromptBlocked()
    {
        if (!splashFinished) return true;
        if (TCPlayGames.StartupSignInInProgress) return true;
        if (SceneManager.GetActiveScene().name != "MainMenu") return true;
        foreach (var cg in new[] { overtakenPanel, leaderboardPanel, dailyPanel, skinsPanel, shopPanel, settingsPanel, consentPanel })
            if (cg && cg.gameObject.activeSelf && cg.alpha > 0.5f) return true;
        var confirm = safe ? safe.Find("ConfirmDialog") : null;
        if (confirm && confirm.gameObject.activeSelf) return true;
        return false;
    }

    void ShowPublicProfilePrompt()
    {
        publicProfilePromptHandledThisSession = true;
        if (publicProfilePanel == null)
        {
            publicProfilePanel = TCUI.Panel("PublicProfilePrompt", safe, out var card, new Vector2(980, 1320), PublicProfileTitle);

            var intro = TCUI.Label("Intro", card, PublicProfileIntro, 34, TCUI.Cocoa, TextAlignmentOptions.Center);
            TCUI.Place(intro.rectTransform, new Vector2(0.5f, 1), new Vector2(0, -200), new Vector2(860, 130));
            intro.enableWordWrapping = true;
            intro.enableAutoSizing = true;
            intro.fontSizeMin = 24;
            intro.fontSizeMax = 34;

            float stepTop = -340f;
            const float stepH = 108f;
            for (int i = 0; i < PublicProfileSteps.Length; i++)
                AddPublicProfileStep(card, i + 1, PublicProfileSteps[i], stepTop - i * stepH);

            var note = TCUI.Label("AltNote", card, PublicProfileAltNote, 28, TCUI.Cocoa, TextAlignmentOptions.Center);
            TCUI.Place(note.rectTransform, new Vector2(0.5f, 0), new Vector2(0, 250), new Vector2(860, 120));
            note.enableWordWrapping = true;
            note.enableAutoSizing = true;
            note.fontSizeMin = 22;
            note.fontSizeMax = 28;
            var noteColor = TCUI.Cocoa;
            noteColor.a = 0.85f;
            note.color = noteColor;

            void Dismiss()
            {
                if (publicProfilePanel) TCUI.Hide(this, publicProfilePanel);
            }

            TCUI.Place((RectTransform)TCUI.Btn("NotNowBtn", card, "NOT NOW", TCUI.Grey, Dismiss, 36).transform,
                new Vector2(0.5f, 0), new Vector2(-200, 115), new Vector2(360, 105));
            TCUI.Place((RectTransform)TCUI.Btn("GotItBtn", card, "GOT IT", TCUI.Mint, Dismiss, 36).transform,
                new Vector2(0.5f, 0), new Vector2(200, 115), new Vector2(360, 105));
        }
        TCUI.LiftOverlay(publicProfilePanel.transform, 96);
        TCUI.Show(this, publicProfilePanel);
        try { TCServices.Log("gpgs_public_profile_prompt", ("shown", 1)); } catch { }
    }

    static void AddPublicProfileStep(RectTransform card, int number, string text, float yFromTop)
    {
        var row = TCUI.Rect("Step" + number, card);
        TCUI.Place(row, new Vector2(0.5f, 1), new Vector2(0, yFromTop), new Vector2(860, 100));

        var badge = TCUI.Img("Num", row, TCUI.Mint);
        TCUI.Place(badge.rectTransform, new Vector2(0, 0.5f), new Vector2(50, 0), new Vector2(64, 64));
        var num = TCUI.Label("N", badge.transform, number.ToString(), 36, TCUI.Cream, TextAlignmentOptions.Center);
        TCUI.Stretch(num.rectTransform);
        num.enableAutoSizing = true;
        num.fontSizeMin = 24;
        num.fontSizeMax = 36;

        var label = TCUI.Label("Text", row, text, 34, TCUI.Cocoa, TextAlignmentOptions.MidlineLeft);
        TCUI.Place(label.rectTransform, new Vector2(0, 0.5f), new Vector2(470, 0), new Vector2(740, 96));
        label.enableWordWrapping = true;
        label.enableAutoSizing = true;
        label.fontSizeMin = 24;
        label.fontSizeMax = 34;
        label.margin = new Vector4(8, 0, 8, 0);
    }
}
