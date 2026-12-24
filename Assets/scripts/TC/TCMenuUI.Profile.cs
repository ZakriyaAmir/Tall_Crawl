using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Leaderboard profile UI (Supabase leaderboard):
///  - First launch (no saved custom name): "YOUR PROFILE" popup asking for a player name + country. The country is
///    detected automatically (SIM, mobile network, phone region, then a free IP lookup) and preselected.
///  - Settings: PROFILE button (name + flag) that reopens the same popup to change name/country. Saving updates the
///    player's leaderboard row, so the new name and flag show everywhere.
///  - Country picker: searchable list of every country with its flag (flag PNGs, since Unity fonts lack flag emoji).
/// The Google Play Games account name is never used as the player name.
/// </summary>
public partial class TCMenuUI
{
    CanvasGroup profilePanel, countryPanel;
    TMP_InputField profileNameInput, countrySearchInput;
    TextMeshProUGUI profileCountryText, profileHint, profileTitleHint, settingsProfileText;
    RawImage profileFlagImg, settingsProfileFlag;
    Button profileCancelBtn, profileSaveBtn, profileGpgsBtn;
    string profileCountryDraft = "";
    bool profileFirstRun;
    Action profileAfterSave;
    RectTransform countryContent, countryViewport;
    readonly List<(GameObject go, RawImage flag, string code, string search)> countryRows = new List<(GameObject, RawImage, string, string)>();
    Action<string> countryPicked;
    static bool profilePromptHandledThisSession;

    // ---------------------------------------------------------------- first launch

    IEnumerator MaybeShowProfilePrompt()
    {
        if (profilePromptHandledThisSession || TCAutomation.IsAutomatedRun()) yield break;
        while (!splashFinished) yield return null;
        // Give Play Games sign-in + cloud save a chance to restore a name saved on another device / before reinstall.
        float t0 = Time.realtimeSinceStartup;
        while (PlatformServices.Account != null && (PlatformServices.Account.StartupSignInInProgress || PlatformServices.Account.CloudSaveBusy) && Time.realtimeSinceStartup - t0 < 12f)
            yield return null;
        yield return new WaitForSecondsRealtime(0.4f);
        while (!this || SceneManager.GetActiveScene().name != "MainMenu") yield return null;
        if (!ProfileIncomplete) { profilePromptHandledThisSession = true; yield break; }
        while (AnyMenuPanelOpen()) yield return null;
        if (!ProfileIncomplete) { profilePromptHandledThisSession = true; yield break; }
        profilePromptHandledThisSession = true;
        OpenProfilePanel(true, null);
    }

    /// Prompt when there is no custom name yet, or no country (e.g. a name restored from an older cloud save).
    static bool ProfileIncomplete => !LeaderboardProfile.HasName || LeaderboardProfile.CountryCode == "";

    bool AnyMenuPanelOpen()
    {
        foreach (var cg in new[] { dailyPanel, skinsPanel, shopPanel, settingsPanel, leaderboardPanel, consentPanel, overtakenPanel })
            if (cg && TCUI.IsOpen(cg)) return true;
        return false;
    }

    // ---------------------------------------------------------------- Settings button

    public void BuildSettingsProfileButton(RectTransform card)
    {
        if (!card) return;
        var existingTf = card.Find("ProfileBtn");
        if (!existingTf && Application.isPlaying) return;

        bool existed = existingTf != null;
        var btn = existed ? existingTf.GetComponent<Button>() : TCUI.Btn("ProfileBtn", card, "PROFILE", TCUI.Tan, () => OpenProfilePanel(false, null), 36);
        if (!btn) return;
        if (existed)
        {
            btn.onClick.RemoveAllListeners();
            btn.onClick.AddListener(() => OpenProfilePanel(false, null));
        }

        var rt = (RectTransform)btn.transform;
        if (!existed && !Application.isPlaying)
        {
            // Make room above DONE: grow the card and keep every centre-anchored row at the same distance from the top.
            const float grow = 130f;
            for (int i = 0; i < card.childCount; i++)
            {
                if (!(card.GetChild(i) is RectTransform c) || c == rt) continue;
                if (c.anchorMin == new Vector2(0.5f, 0.5f) && c.anchorMax == new Vector2(0.5f, 0.5f))
                    c.anchoredPosition += new Vector2(0, grow * 0.5f);
            }
            card.sizeDelta += new Vector2(0, grow);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(620, 100);
            rt.anchoredPosition = new Vector2(0, 257);
        }
        settingsProfileText = btn.transform.Find("Text")?.GetComponent<TextMeshProUGUI>();
        if (settingsProfileText && !existed && !Application.isPlaying)
        {
            settingsProfileText.richText = false;
            var trt = settingsProfileText.rectTransform;
            trt.offsetMin = new Vector2(130, trt.offsetMin.y);
        }
        var flagRt = btn.transform.Find("ProfileFlag") as RectTransform;
        if (!flagRt && !Application.isPlaying)
        {
            flagRt = TCUI.Rect("ProfileFlag", btn.transform);
            flagRt.anchorMin = flagRt.anchorMax = new Vector2(0, 0.5f);
            flagRt.pivot = new Vector2(0.5f, 0.5f);
            flagRt.anchoredPosition = new Vector2(66, 0);
            flagRt.sizeDelta = new Vector2(78, 52);
        }
        if (flagRt)
        {
            settingsProfileFlag = flagRt.GetComponent<RawImage>();
            if (!settingsProfileFlag && !Application.isPlaying)
                settingsProfileFlag = flagRt.gameObject.AddComponent<RawImage>();
            if (settingsProfileFlag) settingsProfileFlag.raycastTarget = false;
        }
        LeaderboardProfile.Changed -= RefreshSettingsProfile;
        LeaderboardProfile.Changed += RefreshSettingsProfile;
        RefreshSettingsProfile();
    }

    void RefreshSettingsProfile()
    {
        if (!this) { LeaderboardProfile.Changed -= RefreshSettingsProfile; return; }
        if (settingsProfileText)
            settingsProfileText.text = LeaderboardProfile.HasName ? LeaderboardProfile.DisplayName : "SET YOUR NAME";
        SetFlag(settingsProfileFlag, LeaderboardProfile.CountryCode);
    }

    void SetFlag(RawImage target, string code)
    {
        if (!target) return;
        string cc = CountryCatalog.Normalize(code);
        target.enabled = false;
        if (cc == "") return;
        CountryCatalog.LoadFlag(cc, tex =>
        {
            if (!target || tex == null) return;
            target.texture = tex;
            target.color = Color.white;
            target.enabled = true;
        });
    }

    // ---------------------------------------------------------------- profile popup

    /// firstRun: shown on first launch (no cancel). after: called once a profile has been saved.
    public void OpenProfilePanel(bool firstRun, Action after)
    {
        EnsureProfilePanel();
        if (!profilePanel) return;
        profileFirstRun = firstRun;
        profileAfterSave = after;
        profileNameInput.text = LeaderboardProfile.HasName ? LeaderboardProfile.DisplayName : "";
        profileCountryDraft = LeaderboardProfile.CountryCode;
        if (profileCancelBtn) profileCancelBtn.gameObject.SetActive(!firstRun);
        var saveRt = (RectTransform)profileSaveBtn.transform;
        saveRt.anchoredPosition = new Vector2(firstRun ? 0 : 200, saveRt.anchoredPosition.y);
        if (profileTitleHint)
            profileTitleHint.text = firstRun ? "Choose the name other climbers will see on the leaderboard."
                                             : "Change your leaderboard name or country.";
        SetProfileHint("");
        RefreshProfileCountry();
        RefreshProfileGpgsButton();
        if (profileCountryDraft == "")
        {
            SetProfileHint("Finding your country...");
            CountryCatalog.Detect(cc =>
            {
                if (!this || !profilePanel) return;
                if (profileCountryDraft == "" && cc != "") { profileCountryDraft = cc; RefreshProfileCountry(); }
                SetProfileHint(profileCountryDraft == "" ? "Tap the country button to pick your country." : "");
            });
        }
        TCUI.LiftOverlay(profilePanel.transform, 96);
        TCUI.Show(this, profilePanel, pop: true, animateContents: false);
        TCServices.Log("profile_open", "first_run", firstRun ? 1 : 0);
    }

    void EnsureProfilePanel()
    {
        if (profilePanel || !safe) return;
        profilePanel = TCUI.Panel("PlayerProfile", safe, out var card, new Vector2(940, 1180), "YOUR PROFILE");

        profileTitleHint = TCUI.Label("Intro", card, "", 36, TCUI.Cocoa);
        TCUI.Place(profileTitleHint.rectTransform, new Vector2(0.5f, 1), new Vector2(0, -190), new Vector2(820, 110));

        var nl = TCUI.Label("NameLabel", card, "NAME", 30, TCUI.Brown, TextAlignmentOptions.MidlineLeft);
        TCUI.Place(nl.rectTransform, new Vector2(0.5f, 1), new Vector2(0, -280), new Vector2(780, 44));
        profileNameInput = BuildInput(card, "NameInput", "Enter your name", new Vector2(0, -350), new Vector2(780, 100), LeaderboardProfile.MaxNameLength);

        var cl = TCUI.Label("CountryLabel", card, "COUNTRY", 30, TCUI.Brown, TextAlignmentOptions.MidlineLeft);
        TCUI.Place(cl.rectTransform, new Vector2(0.5f, 1), new Vector2(0, -445), new Vector2(780, 44));
        var countryBtn = TCUI.Btn("CountryBtn", card, "SELECT COUNTRY", TCUI.CreamLight, () =>
            OpenCountryPicker(profileCountryDraft, cc => { profileCountryDraft = cc; RefreshProfileCountry(); SetProfileHint(""); }), 34);
        TCUI.Place((RectTransform)countryBtn.transform, new Vector2(0.5f, 1), new Vector2(0, -520), new Vector2(780, 100));
        profileCountryText = countryBtn.transform.Find("Text")?.GetComponent<TextMeshProUGUI>();
        if (profileCountryText)
        {
            profileCountryText.richText = false;
            profileCountryText.color = TCUI.Ink;
            profileCountryText.rectTransform.offsetMin = new Vector2(140, profileCountryText.rectTransform.offsetMin.y);
            profileCountryText.alignment = TextAlignmentOptions.MidlineLeft;
        }
        var fl = TCUI.Rect("Flag", countryBtn.transform);
        fl.anchorMin = fl.anchorMax = new Vector2(0, 0.5f); fl.pivot = new Vector2(0.5f, 0.5f);
        fl.anchoredPosition = new Vector2(72, 0); fl.sizeDelta = new Vector2(84, 56);
        profileFlagImg = fl.gameObject.AddComponent<RawImage>();
        profileFlagImg.raycastTarget = false;
        profileFlagImg.enabled = false;
        var chg = TCUI.Label("Change", countryBtn.transform, "CHANGE", 24, TCUI.Accent, TextAlignmentOptions.MidlineRight);
        chg.rectTransform.anchorMin = new Vector2(1, 0); chg.rectTransform.anchorMax = new Vector2(1, 1);
        chg.rectTransform.pivot = new Vector2(1, 0.5f);
        chg.rectTransform.anchoredPosition = new Vector2(-24, 0); chg.rectTransform.sizeDelta = new Vector2(140, 0);

        profileHint = TCUI.Label("Hint", card, "", 28, TCUI.Accent);
        TCUI.Place(profileHint.rectTransform, new Vector2(0.5f, 1), new Vector2(0, -615), new Vector2(800, 70));

#if UNITY_ANDROID || TALLCRAWL_META
        string profileSignInLabel = PlatformServices.Account != null ? PlatformServices.Account.SignInButtonLabel : "SIGN IN WITH GOOGLE PLAY";
        profileGpgsBtn = TCUI.Btn("GooglePlayProfile", card, profileSignInLabel, TCUI.Mint, () =>
        {
            SignInWithGooglePlay(() =>
            {
                RefreshProfileGpgsButton();
                if (profileNameInput && string.IsNullOrWhiteSpace(profileNameInput.text))
                {
                    if (LeaderboardProfile.HasName)
                        profileNameInput.text = LeaderboardProfile.DisplayName;
#if TALLCRAWL_META
                    else if (PlatformServices.Account is MetaAccountService metaAcc && !string.IsNullOrEmpty(metaAcc.DisplayName) && metaAcc.DisplayName != "Player")
                        profileNameInput.text = LeaderboardProfile.Sanitize(metaAcc.DisplayName);
#endif
                }
                if (string.IsNullOrEmpty(profileCountryDraft) && !string.IsNullOrEmpty(LeaderboardProfile.CountryCode))
                {
                    profileCountryDraft = LeaderboardProfile.CountryCode;
                    RefreshProfileCountry();
                }
            });
        }, 32, TCUI.Icon("play"));
        TCUI.Place((RectTransform)profileGpgsBtn.transform, new Vector2(0.5f, 1), new Vector2(0, -720), new Vector2(780, 100));
#endif

        profileCancelBtn = TCUI.Btn("Cancel", card, "CANCEL", TCUI.Tan, () => TCUI.Hide(this, profilePanel), 42);
        TCUI.Place((RectTransform)profileCancelBtn.transform, new Vector2(0.5f, 0), new Vector2(-200, 110), new Vector2(340, 115));
        profileSaveBtn = TCUI.Btn("Save", card, "SAVE", TCUI.Crimson, SaveProfileFromPanel, 46);
        TCUI.Place((RectTransform)profileSaveBtn.transform, new Vector2(0.5f, 0), new Vector2(200, 110), new Vector2(340, 115));
        profilePanel.gameObject.SetActive(false);
    }

    void RefreshProfileCountry()
    {
        string name = CountryCatalog.NameOf(profileCountryDraft);
        if (profileCountryText) profileCountryText.text = string.IsNullOrEmpty(name) ? "SELECT COUNTRY" : name;
        SetFlag(profileFlagImg, profileCountryDraft);
    }

    void RefreshProfileGpgsButton()
    {
        if (!profileGpgsBtn) return;
#if UNITY_ANDROID || TALLCRAWL_META
        var account = PlatformServices.Account;
        bool supports = account == null || account.SupportsAccountSignIn;
        bool signedIn = account != null && account.IsSignedIn;
        bool show = supports && !signedIn;
        profileGpgsBtn.gameObject.SetActive(show);
        TCTheme.SetShine(profileGpgsBtn, show);
#else
        profileGpgsBtn.gameObject.SetActive(false);
#endif
    }

    void SetProfileHint(string msg)
    {
        if (!profileHint) return;
        profileHint.text = msg ?? "";
    }

    void SaveProfileFromPanel()
    {
        string clean = LeaderboardProfile.Sanitize(profileNameInput ? profileNameInput.text : "");
        if (string.IsNullOrEmpty(clean) || string.Equals(clean, "Player", StringComparison.OrdinalIgnoreCase))
        {
            SetProfileHint("Please enter your name.");
            return;
        }
        if (CountryCatalog.Normalize(profileCountryDraft) == "")
        {
            SetProfileHint("Please pick your country.");
            return;
        }
        bool wasFirst = profileFirstRun;
        var after = profileAfterSave;
        profileAfterSave = null;
        LeaderboardProfile.SetProfile(clean, profileCountryDraft, (ok, msg) =>
        {
            if (!ok) Debug.LogWarning("[Profile] leaderboard update failed (will retry): " + msg);
            else TCLeaderboard.SubmitBestIfNeeded();
        });
        TCServices.Log("profile_saved", ("first_run", wasFirst ? 1 : 0), ("country", profileCountryDraft));
        RefreshGpgsUI();
        TCUI.Hide(this, profilePanel, () => after?.Invoke());
        Toast(wasFirst ? "Welcome, " + clean + "!" : "Profile updated");
    }

    TMP_InputField BuildInput(RectTransform parent, string name, string placeholder, Vector2 pos, Vector2 size, int limit)
    {
        var bg = TCUI.Img(name, parent, TCUI.CreamLight);
        TCUI.Place(bg.rectTransform, new Vector2(0.5f, 1), pos, size);
        bg.raycastTarget = true;
        TCTheme.StyleChip(bg, TCUI.CreamLight, TCUI.Tan, 3f, 4f, false, false);
        var area = TCUI.Rect("TextArea", bg.transform);
        area.anchorMin = Vector2.zero; area.anchorMax = Vector2.one; area.offsetMin = new Vector2(28, 8); area.offsetMax = new Vector2(-28, -8);
        area.gameObject.AddComponent<RectMask2D>();
        var ph = RowLabel("Placeholder", area, placeholder, 36, new Color(TCUI.Brown.r, TCUI.Brown.g, TCUI.Brown.b, 0.6f), TextAlignmentOptions.MidlineLeft);
        ph.enableAutoSizing = false; ph.fontStyle = FontStyles.Normal;
        Stretch(ph.rectTransform);
        var tx = RowLabel("Text", area, "", 38, TCUI.Ink, TextAlignmentOptions.MidlineLeft);
        tx.enableAutoSizing = false; tx.richText = false;
        Stretch(tx.rectTransform);
        var input = bg.gameObject.AddComponent<TMP_InputField>();
        input.textViewport = area;
        input.textComponent = tx;
        input.placeholder = ph;
        input.characterLimit = limit;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.richText = false;
        input.targetGraphic = bg;
        input.onValidateInput = (text, index, c) => c == '<' || c == '>' || char.IsControl(c) ? '\0' : c;
        return input;
    }

    static void Stretch(RectTransform rt) { rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero; }

    // ---------------------------------------------------------------- country picker

    void OpenCountryPicker(string current, Action<string> picked)
    {
        EnsureCountryPanel();
        if (!countryPanel) return;
        countryPicked = picked;
        if (countrySearchInput) countrySearchInput.text = "";
        FilterCountries("");
        foreach (var r in countryRows)
        {
            var img = r.go.GetComponent<Image>();
            if (img) img.color = r.code == current ? TCUI.Tan : TCUI.CreamLight;
        }
        TCUI.LiftOverlay(countryPanel.transform, 97);
        TCUI.Show(this, countryPanel, pop: true, animateContents: false);
        StartCoroutine(ScrollToCountry(current));
    }

    IEnumerator ScrollToCountry(string code)
    {
        yield return null;
        Canvas.ForceUpdateCanvases();
        if (countryContent && countryViewport && !string.IsNullOrEmpty(code))
        {
            foreach (var r in countryRows)
            {
                if (r.code != code) continue;
                var rowRt = (RectTransform)r.go.transform;
                float y = -rowRt.anchoredPosition.y - rowRt.rect.height;
                float max = Mathf.Max(0, countryContent.rect.height - countryViewport.rect.height);
                countryContent.anchoredPosition = new Vector2(0, Mathf.Clamp(y - countryViewport.rect.height * 0.4f, 0, max));
                break;
            }
        }
        LoadVisibleFlags();
    }

    void EnsureCountryPanel()
    {
        if (countryPanel || !safe) return;
        countryPanel = TCUI.Panel("CountryPicker", safe, out var card, new Vector2(940, 1560), "COUNTRY");
        countrySearchInput = BuildInput(card, "Search", "Search country", new Vector2(0, -175), new Vector2(820, 96), 40);
        countrySearchInput.onValueChanged.AddListener(FilterCountries);

        var scroll = TCUI.Img("Scroll", card, new Color(TCUI.CreamLight.r, TCUI.CreamLight.g, TCUI.CreamLight.b, 0.92f));
        var srt = scroll.rectTransform;
        srt.anchorMin = new Vector2(0.5f, 0); srt.anchorMax = new Vector2(0.5f, 1); srt.pivot = new Vector2(0.5f, 0.5f);
        srt.offsetMin = new Vector2(-430, 190); srt.offsetMax = new Vector2(430, -245);
        scroll.raycastTarget = true;
        scroll.gameObject.AddComponent<RectMask2D>();
        countryViewport = srt;
        var sr = scroll.gameObject.AddComponent<ScrollRect>();
        countryContent = TCUI.Rect("Content", srt);
        countryContent.anchorMin = new Vector2(0, 1); countryContent.anchorMax = new Vector2(1, 1); countryContent.pivot = new Vector2(0.5f, 1);
        countryContent.anchoredPosition = Vector2.zero; countryContent.sizeDelta = Vector2.zero;
        var vlg = countryContent.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 8; vlg.padding = new RectOffset(14, 14, 14, 14);
        vlg.childControlWidth = true; vlg.childControlHeight = false; vlg.childForceExpandWidth = true; vlg.childForceExpandHeight = false;
        countryContent.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        sr.viewport = srt; sr.content = countryContent; sr.horizontal = false; sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped; sr.scrollSensitivity = 30;
        sr.onValueChanged.AddListener(_ => LoadVisibleFlags());

        countryRows.Clear();
        foreach (var c in CountryCatalog.All)
        {
            var row = new GameObject("C_" + c.code, typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
            row.transform.SetParent(countryContent, false);
            ((RectTransform)row.transform).sizeDelta = new Vector2(0, 92);
            row.GetComponent<LayoutElement>().preferredHeight = 92;
            var img = row.GetComponent<Image>();
            img.sprite = TCUI.Round; img.type = Image.Type.Sliced; img.color = TCUI.CreamLight;
            var b = row.GetComponent<Button>(); b.targetGraphic = img;
            string code = c.code;
            b.onClick.AddListener(() => { TCAudio.Click(); OnCountryChosen(code); });
            var fr = new GameObject("Flag", typeof(RectTransform), typeof(RawImage));
            fr.transform.SetParent(row.transform, false);
            var frt = (RectTransform)fr.transform;
            frt.anchorMin = frt.anchorMax = new Vector2(0, 0.5f); frt.pivot = new Vector2(0.5f, 0.5f);
            frt.anchoredPosition = new Vector2(62, 0); frt.sizeDelta = new Vector2(72, 48);
            var raw = fr.GetComponent<RawImage>(); raw.enabled = false; raw.raycastTarget = false;
            var lbl = RowLabel("Name", row.transform, c.name, 34, TCUI.Ink, TextAlignmentOptions.MidlineLeft);
            lbl.richText = false;
            var lrt = lbl.rectTransform; lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
            lrt.offsetMin = new Vector2(120, 4); lrt.offsetMax = new Vector2(-20, -4);
            countryRows.Add((row, raw, code, (c.name + " " + c.code).ToLowerInvariant()));
        }

        TCUI.Place((RectTransform)TCUI.Btn("Close", card, "BACK", TCUI.Coral, () => TCUI.Hide(this, countryPanel), 44).transform,
            new Vector2(0.5f, 0), new Vector2(0, 100), new Vector2(360, 115));
        countryPanel.gameObject.SetActive(false);
    }

    void FilterCountries(string q)
    {
        string s = (q ?? "").Trim().ToLowerInvariant();
        foreach (var r in countryRows) r.go.SetActive(s == "" || r.search.Contains(s));
        if (countryContent) countryContent.anchoredPosition = Vector2.zero;
        if (Application.isPlaying && gameObject.activeInHierarchy) StartCoroutine(LoadVisibleFlagsNextFrame());
    }

    IEnumerator LoadVisibleFlagsNextFrame() { yield return null; LoadVisibleFlags(); }

    readonly Vector3[] _corners = new Vector3[4];

    /// Downloads flags only for rows inside the scroll viewport (cached afterwards).
    void LoadVisibleFlags()
    {
        if (!countryViewport) return;
        countryViewport.GetWorldCorners(_corners);
        float top = _corners[1].y, bottom = _corners[0].y;
        foreach (var r in countryRows)
        {
            if (!r.go.activeSelf || r.flag.enabled) continue;
            var rt = (RectTransform)r.go.transform;
            rt.GetWorldCorners(_corners);
            if (_corners[0].y > top || _corners[1].y < bottom) continue;
            var target = r.flag;
            CountryCatalog.LoadFlag(r.code, tex =>
            {
                if (!target || tex == null) return;
                target.texture = tex; target.enabled = true;
            });
        }
    }

    void OnCountryChosen(string code)
    {
        var cb = countryPicked;
        countryPicked = null;
        TCUI.Hide(this, countryPanel);
        cb?.Invoke(code);
    }
}
