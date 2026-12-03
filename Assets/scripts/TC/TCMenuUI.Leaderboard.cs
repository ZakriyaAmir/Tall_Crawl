using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

/// <summary>
/// Google Play Games UI on the main menu (ported from Wordwise Solitaire StoreUI.Leaderboard):
///  - Leaderboard button beside the BEST pill, opening a Top 20 worldwide panel that ranks ONLY best distance (m).
///    Layout matches Wordwise: my-rank card (avatar, name, worldwide rank, my best, sign-in button), RANK / PLAYER /
///    DISTANCE header, scrolling Top 20 rows tinted gold / silver / bronze / me, Refresh + Back.
///  - "Sign in with Google Play" button in Settings (and inside the leaderboard card when signed out).
/// Built with the same TCUI builders as every other Tall Crawl panel, so it binds to baked scene objects by name.
/// </summary>
public partial class TCMenuUI
{
    [Header("Leaderboard References")]
    [SerializeField] GameObject leaderboardRowPrefab;
    [SerializeField] CanvasGroup leaderboardPanel;
    [SerializeField] Button leaderboardBtn;
    [SerializeField] RectTransform lbContent;
    [SerializeField] TextMeshProUGUI lbMyName, lbMyRank, lbMyScore, lbStatus, lbAvatarLetter;
    [SerializeField] RawImage lbMyAvatarImg;
    [SerializeField] Button lbSignInBtn, lbRefreshBtn, lbCloseBtn, lbTabAllTimeBtn, lbTabWeeklyBtn, lbTabDailyBtn;

    TextMeshProUGUI gpgsSettingsText, gpgsProfileName, gpgsAvatarLetter;
    Button gpgsSettingsBtn;
    GameObject gpgsProfileRow;
    RawImage gpgsAvatarImg;
    Coroutine gpgsWobbleCo;
    string loadedAvatarUrl;
    readonly List<GameObject> lbRows = new List<GameObject>();
    // All-Time / Weekly / Daily tabs (Play Games has no monthly span).
    TCLeaderboard.Range lbRange = TCLeaderboard.Range.AllTime;
    readonly List<(CanvasGroup cg, TCLeaderboard.Range range)> lbTabs = new List<(CanvasGroup, TCLeaderboard.Range)>();
    int lbRequest;
    string resolvedLocalCountry;
    readonly Dictionary<string, Texture2D> flagCache = new Dictionary<string, Texture2D>();

    static readonly Color RowGold = new Color32(255, 232, 145, 255), RowSilver = new Color32(236, 240, 246, 255),
        RowBronze = new Color32(246, 214, 184, 255), RowMe = new Color32(255, 240, 185, 255), RowDefault = new Color32(255, 252, 244, 255);

    public void BuildLeaderboardButton()
    {
        Button b = leaderboardBtn;
        if (!b && safe)
        {
            Transform existing = FindDeepChild(safe, "LeaderboardBtn");
            if (!existing)
            {
                var lb = FindDeepChild(safe, "Leaderboard");
                if (lb && !FindDeepChild(lb, "Card")) existing = lb;
            }
            b = existing ? existing.GetComponent<Button>() : null;
        }
        if (!b && !Application.isPlaying && safe)
        {
            b = TCUI.Btn("LeaderboardBtn", safe, "", TCUI.Butter, OpenLeaderboard, 40, TCUI.Icon("star"));
            TCUI.Place((RectTransform)b.transform, new Vector2(0.5f, 0.28f), new Vector2(310, 0), new Vector2(110, 110));
        }
        if (b)
        {
            leaderboardBtn = b;
            b.onClick.RemoveAllListeners();
            b.onClick.AddListener(() => { TCAudio.Click(); OpenLeaderboard(); });
        }
    }

    public void BuildGpgsSettingsButton(RectTransform card)
    {
        var gpTf = card ? card.Find("GooglePlay") : null;
        if (gpTf != null)
        {
            gpgsSettingsBtn = gpTf.GetComponent<Button>();
            if (gpgsSettingsBtn)
            {
                gpgsSettingsBtn.onClick.RemoveAllListeners();
                gpgsSettingsBtn.onClick.AddListener(OnGpgsSettingsTapped);
                if (Application.isPlaying) TCTheme.Shine(gpgsSettingsBtn);
            }
            gpgsSettingsText = gpTf.Find("Text")?.GetComponent<TextMeshProUGUI>();
        }
        else if (!Application.isPlaying)
        {
            gpgsSettingsBtn = TCUI.Btn("GooglePlay", card, "SIGN IN WITH GOOGLE PLAY", TCUI.Mint, OnGpgsSettingsTapped, 34, TCUI.Icon("play"));
            TCUI.Place((RectTransform)gpgsSettingsBtn.transform, new Vector2(0.5f, 0.5f), new Vector2(0, -235), new Vector2(620, 90));
            gpgsSettingsText = gpgsSettingsBtn.transform.Find("Text")?.GetComponent<TextMeshProUGUI>();
        }

        var profRt = card ? card.Find("GooglePlayProfile") as RectTransform : null;
        if (profRt != null)
        {
            gpgsProfileRow = profRt.gameObject;
            gpgsProfileName = profRt.Find("Name")?.GetComponent<TextMeshProUGUI>();
            gpgsAvatarLetter = profRt.Find("AvatarBg/Letter")?.GetComponent<TextMeshProUGUI>();
            gpgsAvatarImg = profRt.Find("AvatarBg/AvatarImg")?.GetComponent<RawImage>();
            var soBtn = profRt.Find("SignOut")?.GetComponent<Button>();
            if (soBtn) { soBtn.onClick.RemoveAllListeners(); soBtn.onClick.AddListener(OnGpgsSignOutTapped); }
            gpgsProfileRow.SetActive(false);
        }
        else if (!Application.isPlaying)
        {
            profRt = TCUI.Rect("GooglePlayProfile", card);
            TCUI.Place(profRt, new Vector2(0.5f, 0.5f), new Vector2(0, -235), new Vector2(620, 92));
            gpgsProfileRow = profRt.gameObject;

            var bg = profRt.gameObject.AddComponent<Image>();
            bg.sprite = TCUI.Round; bg.type = Image.Type.Sliced; bg.color = TCUI.CreamLight;
            TCTheme.StyleChip(bg, TCUI.CreamLight, TCUI.Tan, 3f, 4f, false, false);

            var avBg = TCUI.Img("AvatarBg", profRt, TCUI.Crimson, TCUI.Circle);
            TCUI.Place(avBg.rectTransform, new Vector2(0, 0.5f), new Vector2(52, 0), new Vector2(66, 66));
            gpgsAvatarLetter = TCUI.Label("Letter", avBg.transform, "?", 34, TCUI.Cream);
            TCUI.Stretch(gpgsAvatarLetter.rectTransform);

            var avRawRt = TCUI.Rect("AvatarImg", avBg.transform);
            TCUI.Stretch(avRawRt);
            gpgsAvatarImg = avRawRt.gameObject.AddComponent<RawImage>();
            gpgsAvatarImg.enabled = false;

            gpgsProfileName = TCUI.Label("Name", profRt, "Player", 34, TCUI.Ink, TextAlignmentOptions.Left);
            TCUI.Place(gpgsProfileName.rectTransform, new Vector2(0, 0.5f), new Vector2(265, 14), new Vector2(330, 42));

            var sub = TCUI.Label("Sub", profRt, "Signed in with Google Play", 22, TCUI.Brown, TextAlignmentOptions.Left);
            TCUI.Place(sub.rectTransform, new Vector2(0, 0.5f), new Vector2(265, -18), new Vector2(330, 28));

            var signOutBtn = TCUI.Btn("SignOut", profRt, "SIGN OUT", TCUI.Coral, OnGpgsSignOutTapped, 24);
            TCUI.Place((RectTransform)signOutBtn.transform, new Vector2(1, 0.5f), new Vector2(-95, 0), new Vector2(160, 56));
            gpgsProfileRow.SetActive(false);
        }
    }

    void OnGpgsSignOutTapped()
    {
        TCPlayGames.SignOut();
        loadedAvatarUrl = null;
        if (gpgsAvatarImg) gpgsAvatarImg.enabled = false;
        RefreshGpgsUI();
        Toast("Signed out of Google Play");
    }

    void OnGpgsSettingsTapped()
    {
        if (TCPlayGames.IsSignedIn) { Toast("Signed in as " + TCPlayGames.DisplayName); return; }
        SignInWithGooglePlay(null);
    }

    void SignInWithGooglePlay(System.Action after)
    {
        Toast("Connecting to Google Play...");
        TCPlayGames.SignInInteractive((ok, info) =>
        {
            RefreshGpgsUI();
            Toast(ok ? "Signed in as " + info : info);
            if (ok) after?.Invoke();
        });
    }

    void RefreshGpgsUI()
    {
        bool signedIn = TCPlayGames.IsSignedIn;
        if (gpgsSettingsBtn)
        {
            gpgsSettingsBtn.gameObject.SetActive(!signedIn);
            TCTheme.SetShine(gpgsSettingsBtn, !signedIn);
            if (!signedIn && Application.isPlaying && gameObject.activeInHierarchy)
            {
                if (gpgsWobbleCo == null) gpgsWobbleCo = StartCoroutine(WobbleGpgsButton());
            }
            else
            {
                if (gpgsWobbleCo != null) { StopCoroutine(gpgsWobbleCo); gpgsWobbleCo = null; }
                gpgsSettingsBtn.transform.localRotation = Quaternion.identity;
                gpgsSettingsBtn.transform.localScale = Vector3.one;
            }
        }
        if (gpgsProfileRow) gpgsProfileRow.SetActive(signedIn);
        if (signedIn)
        {
            string dn = string.IsNullOrEmpty(TCPlayGames.DisplayName) ? "Player" : TCPlayGames.DisplayName;
            if (gpgsProfileName) gpgsProfileName.text = dn;
            if (gpgsAvatarLetter) gpgsAvatarLetter.text = dn.Substring(0, 1).ToUpperInvariant();
            string url = TCPlayGames.AvatarUrl;
            if (!string.IsNullOrEmpty(url) && url != loadedAvatarUrl && gameObject.activeInHierarchy)
            {
                loadedAvatarUrl = url;
                StartCoroutine(LoadGpgsAvatar(url));
            }
        }
        if (gpgsSettingsText) gpgsSettingsText.text = signedIn ? "GOOGLE PLAY: " + TCPlayGames.DisplayName.ToUpperInvariant() : "SIGN IN WITH GOOGLE PLAY";
        if (lbSignInBtn) lbSignInBtn.gameObject.SetActive(!signedIn);
        if (lbMyName) lbMyName.text = signedIn ? TCPlayGames.DisplayName : "You";
        if (lbAvatarLetter) lbAvatarLetter.text = (lbMyName && lbMyName.text.Length > 0 ? lbMyName.text.Substring(0, 1) : "?").ToUpperInvariant();
    }

    IEnumerator WobbleGpgsButton()
    {
        while (!TCPlayGames.IsSignedIn && gpgsSettingsBtn)
        {
            if (gpgsSettingsBtn.gameObject.activeInHierarchy)
            {
                float t = Time.unscaledTime;
                float rot = Mathf.Sin(t * 4.2f) * 2.4f;
                float pulse = 1f + Mathf.Sin(t * 3.0f) * 0.025f;
                gpgsSettingsBtn.transform.localRotation = Quaternion.Euler(0, 0, rot);
                gpgsSettingsBtn.transform.localScale = new Vector3(pulse, pulse, 1f);
            }
            yield return null;
        }
        if (gpgsSettingsBtn)
        {
            gpgsSettingsBtn.transform.localRotation = Quaternion.identity;
            gpgsSettingsBtn.transform.localScale = Vector3.one;
        }
        gpgsWobbleCo = null;
    }

    IEnumerator LoadGpgsAvatar(string url)
    {
        using (var req = UnityWebRequestTexture.GetTexture(url))
        {
            yield return req.SendWebRequest();
            if (req.result == UnityWebRequest.Result.Success)
            {
                var tex = DownloadHandlerTexture.GetContent(req);
                if (gpgsAvatarImg) { gpgsAvatarImg.texture = tex; gpgsAvatarImg.enabled = true; }
                if (lbMyAvatarImg) { lbMyAvatarImg.texture = tex; lbMyAvatarImg.enabled = true; }
            }
            else
            {
                Debug.LogWarning("[Leaderboard] Avatar load failed (" + url + "): " + req.error);
            }
        }
    }

    public void BuildLeaderboard()
    {
        Transform existingPanel = leaderboardPanel ? leaderboardPanel.transform : null;
        if (!existingPanel && safe)
        {
            var found = FindDeepChild(safe, "Leaderboard");
            if (found && FindDeepChild(found, "Card")) existingPanel = found;
        }

        if (existingPanel != null)
        {
            leaderboardPanel = existingPanel.GetComponent<CanvasGroup>() ?? existingPanel.gameObject.AddComponent<CanvasGroup>();
            var existingAv = FindDeepChild(existingPanel, "Avatar");
            if (!lbAvatarLetter) lbAvatarLetter = (existingAv ? FindDeepChild(existingAv, "Letter") : FindDeepChild(existingPanel, "Letter"))?.GetComponent<TextMeshProUGUI>();
            if (!lbMyAvatarImg) lbMyAvatarImg = (existingAv ? FindDeepChild(existingAv, "AvatarImg") : FindDeepChild(existingPanel, "AvatarImg"))?.GetComponent<RawImage>();
            if (!lbMyName) lbMyName = FindDeepChild(existingPanel, "MyName")?.GetComponent<TextMeshProUGUI>();
            if (!lbMyRank) lbMyRank = FindDeepChild(existingPanel, "MyRank")?.GetComponent<TextMeshProUGUI>();
            if (!lbMyScore) lbMyScore = FindDeepChild(existingPanel, "MyScore")?.GetComponent<TextMeshProUGUI>();
            if (!lbSignInBtn) lbSignInBtn = FindDeepChild(existingPanel, "GpgsSignInBtn")?.GetComponent<Button>();
            if (lbSignInBtn)
            {
                lbSignInBtn.onClick.RemoveAllListeners();
                lbSignInBtn.onClick.AddListener(() => { TCAudio.Click(); SignInWithGooglePlay(RefreshLeaderboard); });
            }

            lbTabs.Clear();
            BindLbTab(existingPanel, lbTabAllTimeBtn, "TabAllTime", TCLeaderboard.Range.AllTime);
            BindLbTab(existingPanel, lbTabWeeklyBtn, "TabWeekly", TCLeaderboard.Range.Weekly);
            BindLbTab(existingPanel, lbTabDailyBtn, "TabDaily", TCLeaderboard.Range.Daily);
            UpdateLbTabs();

            if (!lbContent) lbContent = FindDeepChild(existingPanel, "Content") as RectTransform;
            if (!lbStatus) lbStatus = FindDeepChild(existingPanel, "StatusText")?.GetComponent<TextMeshProUGUI>();

            if (!lbRefreshBtn) lbRefreshBtn = FindDeepChild(existingPanel, "Refresh")?.GetComponent<Button>();
            if (lbRefreshBtn) { lbRefreshBtn.onClick.RemoveAllListeners(); lbRefreshBtn.onClick.AddListener(() => { TCAudio.Click(); RefreshLeaderboard(); }); }
            if (!lbCloseBtn) lbCloseBtn = FindDeepChild(existingPanel, "Close")?.GetComponent<Button>();
            if (lbCloseBtn) { lbCloseBtn.onClick.RemoveAllListeners(); lbCloseBtn.onClick.AddListener(() => { TCAudio.Click(); TCUI.Hide(this, leaderboardPanel); }); }
            return;
        }

        if (Application.isPlaying || !safe) return;

        leaderboardPanel = TCUI.Panel("Leaderboard", safe, out var card, new Vector2(980, 1640), "LEADERBOARD");

        // My rank card (avatar, name, worldwide rank, my best distance, sign-in)
        var my = TCUI.Img("MyRankCard", card, TCUI.CreamLight);
        TCUI.Place(my.rectTransform, new Vector2(0.5f, 1), new Vector2(0, -215), new Vector2(900, 230));
        var av = TCUI.Img("Avatar", my.transform, TCUI.Tan, TCUI.Circle);
        TCUI.Place(av.rectTransform, new Vector2(0, 1), new Vector2(80, -70), new Vector2(104, 104));
        lbAvatarLetter = TCUI.Label("Letter", av.transform, "?", 56, TCUI.Cream); TCUI.Stretch(lbAvatarLetter.rectTransform);
        var lbAvRt = TCUI.Rect("AvatarImg", av.transform); TCUI.Stretch(lbAvRt);
        lbMyAvatarImg = lbAvRt.gameObject.AddComponent<RawImage>(); lbMyAvatarImg.enabled = false;
        lbMyName = TCUI.Label("MyName", my.transform, "You", 42, TCUI.Cocoa, TextAlignmentOptions.MidlineLeft);
        TCUI.Place(lbMyName.rectTransform, new Vector2(0, 1), new Vector2(150 + 230, -45), new Vector2(460, 60));
        lbMyName.enableWordWrapping = false; lbMyName.overflowMode = TextOverflowModes.Ellipsis;
        lbMyRank = TCUI.Label("MyRank", my.transform, "Worldwide Rank: --", 32, TCUI.Brown, TextAlignmentOptions.MidlineLeft);
        TCUI.Place(lbMyRank.rectTransform, new Vector2(0, 1), new Vector2(150 + 230, -100), new Vector2(460, 50));
        lbMyRank.enableAutoSizing = true; lbMyRank.fontSizeMin = 22; lbMyRank.fontSizeMax = 34;
        lbMyScore = TCUI.Label("MyScore", my.transform, "0 m", 46, TCUI.Accent, TextAlignmentOptions.MidlineRight);
        TCUI.Place(lbMyScore.rectTransform, new Vector2(1, 1), new Vector2(-150, -72), new Vector2(260, 90));
        lbMyScore.enableAutoSizing = true; lbMyScore.fontSizeMin = 26; lbMyScore.fontSizeMax = 46;
        lbSignInBtn = TCUI.Btn("GpgsSignInBtn", my.transform, "SIGN IN WITH GOOGLE PLAY", TCUI.Mint, () => SignInWithGooglePlay(RefreshLeaderboard), 30, TCUI.Icon("play"));
        TCUI.Place((RectTransform)lbSignInBtn.transform, new Vector2(0.5f, 0), new Vector2(0, 52), new Vector2(760, 76));

        // Time span tabs
        lbTabs.Clear();
        AddLbTab(card, "ALL-TIME", TCLeaderboard.Range.AllTime, -295);
        AddLbTab(card, "WEEKLY", TCLeaderboard.Range.Weekly, 0);
        AddLbTab(card, "DAILY", TCLeaderboard.Range.Daily, 295);
        UpdateLbTabs();

        // Column header (aligned with row columns inside 868px row width)
        var hdr = TCUI.Rect("ListHeader", card); TCUI.Place(hdr, new Vector2(0.5f, 1), new Vector2(0, -462), new Vector2(868, 52));
        var hr = TCUI.Label("HRank", hdr, "RANK", 24, TCUI.Brown, TextAlignmentOptions.MidlineLeft);
        TCUI.Place(hr.rectTransform, new Vector2(0, 0.5f), new Vector2(70, 0), new Vector2(100, 46));
        hr.enableWordWrapping = false;
        var hp = TCUI.Label("HPlayer", hdr, "PLAYER", 24, TCUI.Brown, TextAlignmentOptions.MidlineLeft);
        TCUI.Place(hp.rectTransform, new Vector2(0, 0.5f), new Vector2(290, 0), new Vector2(180, 46));
        hp.enableWordWrapping = false;
        var hf = TCUI.Label("HFlag", hdr, "COUNTRY", 24, TCUI.Brown, TextAlignmentOptions.Center);
        TCUI.Place(hf.rectTransform, new Vector2(1, 0.5f), new Vector2(-275, 0), new Vector2(170, 46));
        hf.enableWordWrapping = false;
        var hs = TCUI.Label("HScore", hdr, "DISTANCE", 24, TCUI.Brown, TextAlignmentOptions.MidlineRight);
        TCUI.Place(hs.rectTransform, new Vector2(1, 0.5f), new Vector2(-115, 0), new Vector2(190, 46));
        hs.enableWordWrapping = false;

        // Scrolling Top 20 list
        var scroll = TCUI.Img("Scroll", card, new Color(TCUI.CreamLight.r, TCUI.CreamLight.g, TCUI.CreamLight.b, 0.92f));
        var srt = scroll.rectTransform;
        if (TCUI.Fresh(scroll)) { srt.anchorMin = new Vector2(0.5f, 0); srt.anchorMax = new Vector2(0.5f, 1); srt.pivot = new Vector2(0.5f, 0.5f); srt.offsetMin = new Vector2(-450, 200); srt.offsetMax = new Vector2(450, -500); }
        scroll.raycastTarget = true;
        TCUI.Add<RectMask2D>(scroll.gameObject);
        var sr = TCUI.Add<ScrollRect>(scroll.gameObject);
        lbContent = TCUI.Rect("Content", srt);
        if (TCUI.Fresh(lbContent)) { lbContent.anchorMin = new Vector2(0, 1); lbContent.anchorMax = new Vector2(1, 1); lbContent.pivot = new Vector2(0.5f, 1); lbContent.anchoredPosition = Vector2.zero; lbContent.sizeDelta = Vector2.zero; }
        var vlg = TCUI.Add<VerticalLayoutGroup>(lbContent.gameObject);
        vlg.spacing = 12; vlg.padding = new RectOffset(16, 16, 16, 16);
        vlg.childControlWidth = true; vlg.childControlHeight = false; vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;
        TCUI.Add<ContentSizeFitter>(lbContent.gameObject).verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        sr.viewport = srt; sr.content = lbContent; sr.horizontal = false; sr.vertical = true; sr.movementType = ScrollRect.MovementType.Clamped;
        lbStatus = TCUI.Label("StatusText", srt, "Loading Top 20...", 36, TCUI.Brown); TCUI.Stretch(lbStatus.rectTransform, 40, 40, 40, 40);

        // Bottom buttons
        TCUI.Place((RectTransform)TCUI.Btn("Refresh", card, "REFRESH", TCUI.Tan, RefreshLeaderboard, 44).transform, new Vector2(0.5f, 0), new Vector2(-200, 100), new Vector2(340, 120));
        TCUI.Place((RectTransform)TCUI.Btn("Close", card, "BACK", TCUI.Coral, () => TCUI.Hide(this, leaderboardPanel), 44).transform, new Vector2(0.5f, 0), new Vector2(200, 100), new Vector2(340, 120));
    }

    void BindLbTab(Transform root, Button assignedBtn, string tabName, TCLeaderboard.Range range)
    {
        var b = assignedBtn ? assignedBtn : FindDeepChild(root, tabName)?.GetComponent<Button>();
        if (!b) return;
        b.onClick.RemoveAllListeners();
        b.onClick.AddListener(() => { TCAudio.Click(); SelectLbRange(range); });
        lbTabs.Add((TCUI.Add<CanvasGroup>(b.gameObject), range));
    }

    static Transform FindDeepChild(Transform root, string childName)
    {
        if (!root) return null;
        for (int i = 0; i < root.childCount; i++)
        {
            var ch = root.GetChild(i);
            if (ch.name == childName) return ch;
            var deep = FindDeepChild(ch, childName);
            if (deep != null) return deep;
        }
        return null;
    }

    void AddLbTab(RectTransform card, string label, TCLeaderboard.Range range, float x)
    {
        var b = TCUI.Btn("Tab" + range, card, label, TCUI.Sky, () => SelectLbRange(range), 36);
        TCUI.Place((RectTransform)b.transform, new Vector2(0.5f, 1), new Vector2(x, -385), new Vector2(270, 80));
        lbTabs.Add((TCUI.Add<CanvasGroup>(b.gameObject), range));
    }

    void SelectLbRange(TCLeaderboard.Range range)
    {
        if (range == lbRange) return;
        lbRange = range;
        UpdateLbTabs();
        TCServices.Log("leaderboard_range", "range", range.ToString());
        RefreshLeaderboard();
    }

    void UpdateLbTabs()
    {
        foreach (var t in lbTabs)
        {
            if (!t.cg) continue;
            bool on = t.range == lbRange;
            // polish4: active tab = orange, others = warm beige (full opacity so labels stay readable)
            t.cg.alpha = 1f;
            TCTheme.SetFace(t.cg.GetComponent<Button>(), on ? TCUI.Crimson : TCUI.Tan);
            t.cg.transform.localScale = on ? Vector3.one : Vector3.one * 0.94f;
        }
    }

    public void OpenLeaderboard()
    {
        if (!leaderboardPanel) return;
        lbRange = TCLeaderboard.Range.AllTime; // default view
        UpdateLbTabs();
        TCServices.Log("leaderboard_open", "signed_in", TCPlayGames.IsSignedIn ? 1 : 0);
        TCServices.Log("menu_leaderboard", "signed_in", TCPlayGames.IsSignedIn ? 1 : 0);
        TCUI.Show(this, leaderboardPanel, pop: true, animateContents: false);
        RefreshLeaderboard();
    }

    public void RefreshLeaderboard()
    {
        RefreshGpgsUI();
        var range = lbRange;
        string rankLabel = TCLeaderboard.RangeLabel(range) + " Rank: ";
        if (lbMyScore) lbMyScore.text = range == TCLeaderboard.Range.AllTime ? TCLeaderboard.FormatMetres(TCSave.Best) : "--";
        if (lbMyRank) lbMyRank.text = rankLabel + (TCPlayGames.IsSignedIn ? "loading..." : "sign in required");
        SetLbStatus(TCPlayGames.IsSignedIn ? "Fetching " + TCLeaderboard.RangeLabel(range).ToLowerInvariant() + " Top 20..." : "Sign in with Google Play to see the Top 20 climbers.");
        ClearLbRows();
        int request = ++lbRequest;
        if (!TCPlayGames.IsSignedIn) return;

        void Show(TCLeaderboard.Result res)
        {
            if (!this || !leaderboardPanel || request != lbRequest) return; // a newer tab/refresh superseded this one
            RefreshGpgsUI();
            long showMetres = range == TCLeaderboard.Range.AllTime
                ? Math.Max(res.localPlayerMetres, TCSave.Best)
                : res.localPlayerMetres;
            if (lbMyScore) lbMyScore.text = showMetres > 0 ? TCLeaderboard.FormatMetres(showMetres) : "--";
            if (lbMyRank)
                lbMyRank.text = rankLabel + (!res.isAuthenticated ? "sign in required"
                    : res.localPlayerRank > 0 ? "#" + res.localPlayerRank : showMetres > 0 ? "Top 20+" : "unranked");
            ClearLbRows();
            if (!res.success || res.entries == null || res.entries.Count == 0)
            {
                string empty = range == TCLeaderboard.Range.Weekly ? "No climbs this week yet. Be the first on the board!"
                    : range == TCLeaderboard.Range.Daily ? "No climbs today yet. Claim #1 now!"
                    : "No distances yet. Climb to claim #1!";
                if (res.missingPublicRank && !string.IsNullOrEmpty(res.statusMessage))
                    SetLbStatus(res.statusMessage);
                else
                    SetLbStatus(res.success || string.IsNullOrEmpty(res.statusMessage) ? empty : res.statusMessage);
                return;
            }
            SetLbStatus(string.IsNullOrEmpty(res.statusMessage) ? null : res.statusMessage);
            foreach (var e in res.entries) SpawnLbRow(e);
        }

        if (TCLeaderboard.HasPendingBestToday)
        {
            TCLeaderboard.SubmitBestIfNeeded(_ =>
            {
                if (!this || !leaderboardPanel || request != lbRequest) return;
                TCLeaderboard.FetchTop20AndMyRank(range, Show);
            });
            return;
        }
        TCLeaderboard.FetchTop20AndMyRank(range, Show);
    }

    void SetLbStatus(string msg)
    {
        if (!lbStatus) return;
        lbStatus.gameObject.SetActive(!string.IsNullOrEmpty(msg));
        lbStatus.text = msg ?? "";
    }

    void ClearLbRows()
    {
        foreach (var r in lbRows) if (r) Destroy(r);
        lbRows.Clear();
    }

    void SpawnLbRow(TCLeaderboard.Entry e)
    {
        if (!lbContent) return;
        var prefab = leaderboardRowPrefab ? leaderboardRowPrefab : Resources.Load<GameObject>("TCUI/LeaderboardRow");
        if (!prefab)
        {
            Debug.LogWarning("[Leaderboard] Missing LeaderboardRow prefab (Resources/TCUI/LeaderboardRow).");
            return;
        }
        var go = Instantiate(prefab, lbContent, false);
        go.name = "Row_" + e.rank;
        var img = go.GetComponent<Image>();
        if (img) img.color = e.isLocalPlayer ? RowMe : e.rank == 1 ? RowGold : e.rank == 2 ? RowSilver : e.rank == 3 ? RowBronze : RowDefault;

        var rank = FindDeepChild(go.transform, "Rank")?.GetComponent<TextMeshProUGUI>();
        if (rank) { rank.text = "#" + e.rank; rank.color = e.rank <= 3 ? TCUI.Accent : TCUI.Cocoa; }

        var av = FindDeepChild(go.transform, "Avatar");
        var lt = (av ? FindDeepChild(av, "Letter") : FindDeepChild(go.transform, "Letter"))?.GetComponent<TextMeshProUGUI>();
        var raw = (av ? FindDeepChild(av, "AvatarImg") : FindDeepChild(go.transform, "AvatarImg"))?.GetComponent<RawImage>();
        string init = !string.IsNullOrEmpty(e.playerName) ? e.playerName.Substring(0, 1).ToUpperInvariant() : "?";
        if (lt) lt.text = init;
        if (raw)
        {
            if (e.avatar != null)
            {
                raw.texture = e.avatar;
                raw.enabled = true;
                if (lt) lt.enabled = false;
            }
            else
            {
                raw.enabled = false;
                if (lt) lt.enabled = true;
                if (!string.IsNullOrEmpty(e.avatarUrl) && gameObject.activeInHierarchy)
                    StartCoroutine(LoadRowAvatar(e.avatarUrl, raw, lt));
            }
        }

        var name = FindDeepChild(go.transform, "Name")?.GetComponent<TextMeshProUGUI>();
        if (name)
        {
            name.text = e.playerName;
            name.fontStyle = e.isLocalPlayer ? FontStyles.Bold | FontStyles.Underline : FontStyles.Bold;
        }

        var flagFallback = FindDeepChild(go.transform, "Flag")?.GetComponent<TextMeshProUGUI>();
        var flagImg = FindDeepChild(go.transform, "FlagImg")?.GetComponent<RawImage>();
        if (flagImg)
        {
            flagImg.enabled = false;
            if (flagFallback) flagFallback.enabled = true;
            string code = TCLeaderboard.IsValidCountryCode(e.countryCode) ? e.countryCode
                : (e.isLocalPlayer ? (!string.IsNullOrEmpty(resolvedLocalCountry) ? resolvedLocalCountry : TCLeaderboard.GetLocalCountryCode()) : "");
            if (TCLeaderboard.IsValidCountryCode(code))
            {
                string cc = code.ToLowerInvariant();
                if (flagCache.TryGetValue(cc, out var cachedFlag) && cachedFlag != null)
                {
                    ApplyFlagTexture(cachedFlag, flagImg, flagFallback);
                }
                else if (gameObject.activeInHierarchy)
                {
                    StartCoroutine(LoadFlagImage(cc, flagImg, flagFallback));
                }
            }
            else if (e.isLocalPlayer && gameObject.activeInHierarchy)
            {
                StartCoroutine(ResolveLocalCountryAndLoadFlag(flagImg, flagFallback));
            }
        }

        var score = FindDeepChild(go.transform, "Score")?.GetComponent<TextMeshProUGUI>();
        if (score) score.text = TCLeaderboard.FormatMetres(e.metres);
        lbRows.Add(go);
    }

    IEnumerator LoadRowAvatar(string url, RawImage target, TextMeshProUGUI fallbackLetter)
    {
        using (var req = UnityWebRequestTexture.GetTexture(url))
        {
            yield return req.SendWebRequest();
            if (req.result == UnityWebRequest.Result.Success && target)
            {
                target.texture = DownloadHandlerTexture.GetContent(req);
                target.enabled = true;
                if (fallbackLetter) fallbackLetter.enabled = false;
            }
            else
            {
                Debug.LogWarning("[Leaderboard] Row avatar load failed (" + url + "): " + req.error);
            }
        }
    }

    [Serializable]
    class CountryIsResponse { public string country; }

    IEnumerator ResolveLocalCountryAndLoadFlag(RawImage target, TextMeshProUGUI fallback)
    {
        string cc = "";

        using (var req = UnityWebRequest.Get("https://get.geojs.io/v1/ip/country"))
        {
            req.timeout = 6;
            yield return req.SendWebRequest();
            if (req.result == UnityWebRequest.Result.Success)
            {
                string cand = (req.downloadHandler.text ?? "").Trim();
                if (TCLeaderboard.IsValidCountryCode(cand)) cc = cand;
            }
            else
            {
                Debug.LogWarning("[Leaderboard] geojs country lookup failed: " + req.error);
            }
        }

        if (string.IsNullOrEmpty(cc))
        {
            using (var req = UnityWebRequest.Get("https://api.country.is/"))
            {
                req.timeout = 6;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    try
                    {
                        var parsed = JsonUtility.FromJson<CountryIsResponse>(req.downloadHandler.text ?? "");
                        if (parsed != null && TCLeaderboard.IsValidCountryCode(parsed.country))
                            cc = parsed.country.Trim();
                    }
                    catch { }
                }
                else
                {
                    Debug.LogWarning("[Leaderboard] country.is lookup failed: " + req.error);
                }
            }
        }

        if (TCLeaderboard.IsValidCountryCode(cc))
        {
            resolvedLocalCountry = cc.ToUpperInvariant();
            TCLeaderboard.SetCachedCountryCode(resolvedLocalCountry);
            yield return LoadFlagImage(resolvedLocalCountry.ToLowerInvariant(), target, fallback);
        }
    }

    IEnumerator LoadFlagImage(string codeLower, RawImage target, TextMeshProUGUI fallback)
    {
        if (flagCache.TryGetValue(codeLower, out var cached) && cached != null)
        {
            ApplyFlagTexture(cached, target, fallback);
            yield break;
        }

        string[] urls =
        {
            "https://flagcdn.com/w80/" + codeLower + ".png",
            "https://flagsapi.com/" + codeLower.ToUpperInvariant() + "/flat/64.png"
        };

        for (int i = 0; i < urls.Length; i++)
        {
            string url = urls[i];
            using (var req = UnityWebRequestTexture.GetTexture(url, true))
            {
                req.timeout = 8;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    var tex = DownloadHandlerTexture.GetContent(req);
                    if (tex != null && !(tex.width == 8 && tex.height == 8))
                    {
                        flagCache[codeLower] = tex;
                        ApplyFlagTexture(tex, target, fallback);
                        yield break;
                    }
                    Debug.LogWarning("[Leaderboard] Flag decoded invalid placeholder (" + url + ")");
                }
                else
                {
                    Debug.LogWarning("[Leaderboard] Flag load failed (" + url + "): " + req.error);
                }
            }
        }
    }

    static void ApplyFlagTexture(Texture2D tex, RawImage target, TextMeshProUGUI fallback)
    {
        if (target)
        {
            target.color = Color.white;
            target.texture = tex;
            target.enabled = true;
        }
        if (fallback) fallback.enabled = false;
    }

    static TextMeshProUGUI RowLabel(string n, Transform parent, string text, float size, Color c, TextAlignmentOptions align)
    {
        var go = new GameObject(n, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<TextMeshProUGUI>();
        if (TCAssets.I.font) t.font = TCAssets.I.font;
        t.text = text; t.fontSize = size; t.color = c; t.alignment = align; t.raycastTarget = false; t.fontStyle = FontStyles.Bold;
        t.enableAutoSizing = true; t.fontSizeMax = size; t.fontSizeMin = size * 0.55f;
        return t;
    }

    /// Horizontal anchors xMin/xMax (0..1) with left/right pixel offsets; full row height.
    static void Anchor(RectTransform rt, float xMin, float xMax, float left, float right)
    {
        rt.anchorMin = new Vector2(xMin, 0); rt.anchorMax = new Vector2(xMax, 1);
        rt.offsetMin = new Vector2(left, 6); rt.offsetMax = new Vector2(right, -6);
    }
}
