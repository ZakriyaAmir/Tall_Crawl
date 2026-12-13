using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// Charms tab inside the Skins panel:
///  - Permanently baked SKINS / CHARMS tabs + Category filter pills (ALL, FEET, HEAD, EYES, MOUTH, AUDIO, BACK, SIDE)
///  - Multi-category equip: 1 charm equipped per category at a time; multiple different categories stack together
///  - Purchase with Coins or Gems, equip/unequip toggle, live 3D spider preview
public partial class TCMenuUI
{
    bool isCharmsTab;
    int charmCategoryFilter = -1; // -1 = All, 0..6 = (int)CharmCategory
    string selectedCharmId = "feet_mittens";

    Button tabSkinsBtn, tabCharmsBtn, unequipAllCharmsBtn;
    RectTransform charmCategoriesBar;
    TextMeshProUGUI skinHeaderTitle;
    readonly List<(Button btn, int cat)> charmCatBtns = new List<(Button, int)>();
    readonly List<(GameObject go, Image card, Image accent, TextMeshProUGUI label, Image lockIc, Image check, string id)> charmCards
        = new List<(GameObject, Image, Image, TextMeshProUGUI, Image, Image, string)>();

    public void BuildCharmsTab(RectTransform card)
    {
        if (!card) return;
        skinHeaderTitle = card.Find("Header/Text")?.GetComponent<TextMeshProUGUI>()
            ?? card.Find("Header")?.GetComponentInChildren<TextMeshProUGUI>(true);

        // Tabs row (baked permanently in MainMenu.unity; only created in Edit Mode)
        var tSkinsTf = card.Find("TabSkins");
        if (tSkinsTf) tabSkinsBtn = tSkinsTf.GetComponent<Button>();
        else if (!Application.isPlaying)
        {
            tabSkinsBtn = TCUI.Btn("TabSkins", card, "SKINS", TCUI.Crimson, () => SetSkinsTab(false), 36);
            TCUI.Place((RectTransform)tabSkinsBtn.transform, new Vector2(0.5f, 1f), new Vector2(-190f, -196f), new Vector2(340f, 62f));
        }
        if (tabSkinsBtn)
        {
            tabSkinsBtn.onClick.RemoveAllListeners();
            tabSkinsBtn.onClick.AddListener(() => { TCAudio.Click(); SetSkinsTab(false); });
        }

        var tCharmsTf = card.Find("TabCharms");
        if (tCharmsTf) tabCharmsBtn = tCharmsTf.GetComponent<Button>();
        else if (!Application.isPlaying)
        {
            tabCharmsBtn = TCUI.Btn("TabCharms", card, "CHARMS", TCUI.Tan, () => SetSkinsTab(true), 36);
            TCUI.Place((RectTransform)tabCharmsBtn.transform, new Vector2(0.5f, 1f), new Vector2(190f, -196f), new Vector2(340f, 62f));
        }
        if (tabCharmsBtn)
        {
            tabCharmsBtn.onClick.RemoveAllListeners();
            tabCharmsBtn.onClick.AddListener(() => { TCAudio.Click(); SetSkinsTab(true); });
        }

        // Category filter bar (baked permanently in MainMenu.unity; only created in Edit Mode)
        charmCatBtns.Clear();
        charmCategoriesBar = card.Find("CharmCategories") as RectTransform;
        if (!charmCategoriesBar && !Application.isPlaying)
        {
            charmCategoriesBar = TCUI.Rect("CharmCategories", card);
            TCUI.Place(charmCategoriesBar, new Vector2(0.5f, 1f), new Vector2(0f, -692f), new Vector2(920f, 56f));
        }

        if (charmCategoriesBar)
        {
            string[] objNames = { "CatALL", "CatLEGS", "CatHEAD", "CatEYES", "CatMOUTH", "CatEARS", "CatUPPERBACK", "CatLOWERBACK" };
            string[] labels = { "ALL", "LEGS", "HEAD", "EYES", "MOUTH", "EARS", "UPPER BACK", "LOWER BACK" };
            float[] widths = { 76f, 84f, 86f, 84f, 98f, 84f, 162f, 162f };
            int[] cats = { -1, 0, 1, 2, 3, 4, 5, 6 };
            float gap = 6f, totalW = gap * (labels.Length - 1);
            for (int i = 0; i < widths.Length; i++) totalW += widths[i];
            float curX = -totalW * 0.5f;

            for (int i = 0; i < labels.Length; i++)
            {
                int cat = cats[i];
                float w = widths[i];
                float cx = curX + w * 0.5f;
                curX += w + gap;

                var existing = charmCategoriesBar.Find(objNames[i]);
                Button cb = existing ? existing.GetComponent<Button>() : null;
                if (!cb && !Application.isPlaying)
                {
                    cb = TCUI.Btn(objNames[i], charmCategoriesBar, labels[i], cat == -1 ? TCUI.Crimson : TCUI.Tan, null, 18);
                    TCUI.Place((RectTransform)cb.transform, new Vector2(0.5f, 0.5f), new Vector2(cx, 0f), new Vector2(w, 52f));
                    var tmp = cb.GetComponentInChildren<TextMeshProUGUI>(true);
                    if (tmp) { tmp.enableAutoSizing = true; tmp.fontSizeMin = 12f; tmp.fontSizeMax = 19f; tmp.enableWordWrapping = false; }
                }
                if (cb)
                {
                    cb.onClick.RemoveAllListeners();
                    cb.onClick.AddListener(() => { TCAudio.Click(); SelectCharmCategory(cat); });
                    charmCatBtns.Add((cb, cat));
                }
            }
            charmCategoriesBar.gameObject.SetActive(false);
        }

        // Baked "CLEAR ALL" button on Name row right side (only visible on Charms tab when >=1 charm equipped)
        var clrTf = card.Find("UnequipAllCharms");
        if (clrTf) unequipAllCharmsBtn = clrTf.GetComponent<Button>();
        else if (!Application.isPlaying)
        {
            unequipAllCharmsBtn = TCUI.Btn("UnequipAllCharms", card, "UNEQUIP ALL", TCUI.Coral, null, 20);
            TCUI.Place((RectTransform)unequipAllCharmsBtn.transform, new Vector2(0.5f, 1f), new Vector2(335f, -618f), new Vector2(210f, 52f));
            var tmp = unequipAllCharmsBtn.GetComponentInChildren<TextMeshProUGUI>(true);
            if (tmp) { tmp.enableAutoSizing = true; tmp.fontSizeMin = 14f; tmp.fontSizeMax = 21f; tmp.enableWordWrapping = false; }
        }
        if (unequipAllCharmsBtn)
        {
            unequipAllCharmsBtn.onClick.RemoveAllListeners();
            unequipAllCharmsBtn.onClick.AddListener(() => { TCAudio.Click(); UnequipAllCharmsClicked(); });
            unequipAllCharmsBtn.gameObject.SetActive(false);
        }

        // Dynamic list items (reusing spiderSkinListObj prefab, matching existing Skins list pattern)
        for (int i = 0; i < charmCards.Count; i++)
        {
            if (charmCards[i].go)
            {
                if (Application.isPlaying) Destroy(charmCards[i].go);
                else DestroyImmediate(charmCards[i].go);
            }
        }
        charmCards.Clear();

        if (!TCUI.Baking && Application.isPlaying)
        {
            var db = skinDatabase ? skinDatabase : SpiderSkinDatabase.Instance;
            var prefab = spiderSkinListObjPrefab;
            if (!prefab && db) prefab = db.spiderSkinListObjPrefab;
            if (!prefab && TCAssets.I) prefab = TCAssets.I.spiderSkinListObj;
            if (!prefab) prefab = Resources.Load<GameObject>("spiderSkinListObj");
            var parent = skinsListParent ? skinsListParent : card;

            for (int i = 0; i < TCCharms.All.Length; i++)
            {
                var def = TCCharms.All[i];
                GameObject itemObj = prefab
                    ? Instantiate(prefab, parent)
                    : TCUI.Btn("Charm_" + def.id, parent, "", def.cardTint, null, 24).gameObject;
                itemObj.name = "Charm_" + def.id;

                var listObj = itemObj.GetComponent<SpiderSkinListObj>();
                Button btn = listObj && listObj.button ? listObj.button : itemObj.GetComponent<Button>();
                Image cardImg = listObj && listObj.cardImage ? listObj.cardImage : itemObj.GetComponent<Image>();
                Image accentImg = listObj && listObj.accentImage ? listObj.accentImage : itemObj.transform.Find("Accent")?.GetComponent<Image>();
                TextMeshProUGUI lbl = listObj && listObj.priceLabel ? listObj.priceLabel : itemObj.transform.Find("Price")?.GetComponent<TextMeshProUGUI>();
                Image lk = listObj && listObj.lockIcon ? listObj.lockIcon : itemObj.transform.Find("Lock")?.GetComponent<Image>();
                Image ck = listObj && listObj.checkIcon ? listObj.checkIcon : itemObj.transform.Find("Check")?.GetComponent<Image>();

                if (accentImg)
                {
                    accentImg.sprite = TCCharms.Icon(def.id);
                    accentImg.color = Color.white;
                    accentImg.preserveAspect = true;
                    accentImg.rectTransform.anchoredPosition = Vector2.zero;
                    accentImg.rectTransform.sizeDelta = new Vector2(114f, 114f);
                }
                if (lbl)
                {
                    lbl.color = Color.black;
                    lbl.enableWordWrapping = false;
                    lbl.enableAutoSizing = true;
                    lbl.fontSizeMin = 14f;
                    lbl.fontSizeMax = 24f;
                }

                string cid = def.id;
                if (btn)
                {
                    btn.onClick.RemoveAllListeners();
                    btn.onClick.AddListener(() => { TCAudio.Click(); OnCharmCardClicked(cid); });
                }

                itemObj.SetActive(false);
                charmCards.Add((itemObj, cardImg, accentImg, lbl, lk, ck, cid));
            }
        }

        UpdateSkinsTabVisuals();
    }

    void OnCharmCardClicked(string charmId)
    {
        if (selectedCharmId == charmId && TCCharms.IsOwned(charmId) && TCCharms.IsEquipped(charmId))
        {
            var def = TCCharms.Get(charmId);
            TCCharms.Unequip(charmId);
            ApplyCharmPreview(null);
            if (def != null) Toast("Unequipped " + def.name);
            RefreshCharmsGrid();
            return;
        }
        selectedCharmId = charmId;
        ApplyCharmPreview(charmId);
        RefreshCharmsGrid();
    }

    void UnequipAllCharmsClicked()
    {
        TCCharms.UnequipAll();
        ApplyCharmPreview(null);
        Toast("Removed all charms");
        RefreshCharmsGrid();
    }

    public void SetSkinsTab(bool charmsTab)
    {
        isCharmsTab = charmsTab;
        if (!isCharmsTab)
        {
            ApplyCharmPreview(null);
            ApplyPreview(selectedCard);
            RefreshSkinGrid();
        }
        else
        {
            if (TCCharms.Get(selectedCharmId) == null && TCCharms.All.Length > 0)
                selectedCharmId = TCCharms.All[0].id;
            ApplyCharmPreview(selectedCharmId);
            RefreshCharmsGrid();
        }
        UpdateSkinsTabVisuals();
    }

    void SelectCharmCategory(int catFilter)
    {
        charmCategoryFilter = catFilter;
        // Auto-select the first visible charm in this category if current selection is filtered out
        var cur = TCCharms.Get(selectedCharmId);
        if (catFilter >= 0 && (cur == null || (int)cur.category != catFilter))
        {
            for (int i = 0; i < TCCharms.All.Length; i++)
            {
                if ((int)TCCharms.All[i].category == catFilter)
                {
                    selectedCharmId = TCCharms.All[i].id;
                    break;
                }
            }
        }
        ApplyCharmPreview(selectedCharmId);
        UpdateCategoryFilterVisuals();
        RefreshCharmsGrid();
        if (skinsScrollRect) skinsScrollRect.verticalNormalizedPosition = 1f;
    }

    void UpdateSkinsTabVisuals()
    {
        if (skinHeaderTitle) skinHeaderTitle.text = isCharmsTab ? "CHARMS" : "SKINS";

        if (tabSkinsBtn)
        {
            TCTheme.SetFace(tabSkinsBtn, !isCharmsTab ? TCUI.Crimson : TCUI.Tan);
            tabSkinsBtn.transform.localScale = !isCharmsTab ? Vector3.one : Vector3.one * 0.94f;
        }
        if (tabCharmsBtn)
        {
            TCTheme.SetFace(tabCharmsBtn, isCharmsTab ? TCUI.Crimson : TCUI.Tan);
            tabCharmsBtn.transform.localScale = isCharmsTab ? Vector3.one : Vector3.one * 0.94f;
        }
        if (charmCategoriesBar)
        {
            charmCategoriesBar.anchoredPosition = new Vector2(0f, -692f);
            charmCategoriesBar.sizeDelta = new Vector2(920f, 56f);
            charmCategoriesBar.gameObject.SetActive(isCharmsTab);
        }
        if (unequipAllCharmsBtn)
        {
            var urt = (RectTransform)unequipAllCharmsBtn.transform;
            urt.anchoredPosition = new Vector2(335f, -618f);
            urt.sizeDelta = new Vector2(210f, 52f);
            unequipAllCharmsBtn.gameObject.SetActive(isCharmsTab && TCCharms.EquippedCount() > 0);
        }
        if (skinName)
        {
            skinName.rectTransform.anchoredPosition = new Vector2(0f, -618f);
            skinName.rectTransform.sizeDelta = new Vector2(isCharmsTab ? 450f : 840f, 58f);
            skinName.enableWordWrapping = false;
            skinName.enableAutoSizing = true;
            skinName.fontSizeMin = 26f;
            skinName.fontSizeMax = 44f;
        }
        if (skinAction)
        {
            TCTheme.SetFace(skinAction, (!isCharmsTab || !TCCharms.IsEquipped(selectedCharmId)) ? TCUI.Crimson : TCUI.Coral);
        }

        // Keep full UI row stack squeezed cleanly below spider preview without overlap
        if (skinsScrollRect)
        {
            var srt = (RectTransform)skinsScrollRect.transform;
            if (isCharmsTab)
            {
                srt.anchoredPosition = new Vector2(0f, -736f);
                srt.sizeDelta = new Vector2(920f, 576f);
            }
            else
            {
                srt.anchoredPosition = new Vector2(0f, -666f);
                srt.sizeDelta = new Vector2(920f, 646f);
            }
        }

        // Toggle skin vs charm list items in the shared grid container
        foreach (var sc in skinCards)
            if (sc.card) sc.card.gameObject.SetActive(!isCharmsTab);

        UpdateCategoryFilterVisuals();
        RefreshVisibleCharmCards();
    }

    void UpdateCategoryFilterVisuals()
    {
        for (int i = 0; i < charmCatBtns.Count; i++)
        {
            var item = charmCatBtns[i];
            if (!item.btn) continue;
            bool on = item.cat == charmCategoryFilter;
            TCTheme.SetFace(item.btn, on ? TCUI.Crimson : TCUI.Tan);
            item.btn.transform.localScale = on ? Vector3.one : Vector3.one * 0.93f;
        }
    }

    void RefreshVisibleCharmCards()
    {
        for (int i = 0; i < charmCards.Count; i++)
        {
            var c = charmCards[i];
            if (!c.go) continue;
            if (!isCharmsTab)
            {
                c.go.SetActive(false);
                continue;
            }
            var def = TCCharms.Get(c.id);
            bool show = def != null && (charmCategoryFilter < 0 || (int)def.category == charmCategoryFilter);
            c.go.SetActive(show);
        }
    }

    void RefreshCharmsGrid()
    {
        RefreshVisibleCharmCards();
        for (int i = 0; i < charmCards.Count; i++)
        {
            var c = charmCards[i];
            var def = TCCharms.Get(c.id);
            if (def == null) continue;
            bool owned = TCCharms.IsOwned(def.id);
            bool equipped = TCCharms.IsEquipped(def.id);

            if (c.lockIc) c.lockIc.gameObject.SetActive(!owned);
            if (c.check) { c.check.gameObject.SetActive(equipped); c.check.color = TCUI.Coral; }
            if (c.label)
            {
                c.label.color = Color.black;
                if (owned) c.label.text = equipped ? "ON" : "";
                else c.label.text = def.currency == CharmCurrency.Gems ? (def.price + " Gems") : def.price.ToString();
            }
            if (c.card)
                c.card.color = c.id == selectedCharmId ? Color.Lerp(def.cardTint, Color.white, 0.35f) : def.cardTint;

            if (Application.isPlaying && def.id == "head_flag" && c.accent)
                SyncCountryFlagCardIcon(c.accent);
        }

        var sel = TCCharms.Get(selectedCharmId);
        if (sel != null)
        {
            if (skinName) skinName.text = sel.name;
            bool own = TCCharms.IsOwned(sel.id);
            bool eq = TCCharms.IsEquipped(sel.id);
            if (skinAction && skinActionText)
            {
                skinAction.interactable = true;
                if (own)
                    skinActionText.text = eq ? "UNEQUIP" : "EQUIP";
                else if (sel.currency == CharmCurrency.Gems)
                    skinActionText.text = "BUY " + sel.price + " GEMS";
                else
                    skinActionText.text = "BUY " + sel.price;
                TCTheme.SetFace(skinAction, (own && eq) ? TCUI.Coral : TCUI.Crimson);
            }
        }
        if (unequipAllCharmsBtn)
        {
            bool showClear = isCharmsTab && TCCharms.EquippedCount() > 0;
            unequipAllCharmsBtn.gameObject.SetActive(showClear);
        }
    }

    void CharmAction()
    {
        var def = TCCharms.Get(selectedCharmId);
        if (def == null) return;

        if (TCCharms.IsOwned(def.id))
        {
            if (TCCharms.IsEquipped(def.id))
            {
                TCCharms.Unequip(def.id);
                ApplyCharmPreview(null);
                Toast("Unequipped " + def.name);
                TCServices.Log("charm_unequip", ("charm_id", def.id), ("category", def.category.ToString()));
            }
            else
            {
                TCCharms.Equip(def.id);
                ApplyCharmPreview(def.id);
                Toast(def.name + " equipped!");
                TCServices.Log("charm_equip", ("charm_id", def.id), ("category", def.category.ToString()));
            }
        }
        else if (def.currency == CharmCurrency.Coins)
        {
            if (TCSave.Coins >= def.price)
            {
                TCSave.Coins -= def.price;
                TCCharms.Unlock(def.id);
                TCCharms.Equip(def.id);
                ApplyCharmPreview(def.id);
                TCAudio.Play(TCAssets.I.purchase);
                Toast("Unlocked " + def.name + "!");
                TCServices.Log("charm_buy", ("charm_id", def.id), ("coins", def.price));
            }
            else
            {
                Toast("Insufficient coins");
                if (skinAction) StartCoroutine(TCUI.Punch(skinAction.transform, 0.3f, 0.22f));
            }
        }
        else if (def.currency == CharmCurrency.Gems)
        {
            if (TCSave.Gems >= def.price)
            {
                TCSave.Gems -= def.price;
                TCCharms.Unlock(def.id);
                TCCharms.Equip(def.id);
                ApplyCharmPreview(def.id);
                TCAudio.Play(TCAssets.I.purchase);
                Toast("Unlocked " + def.name + "!");
                TCServices.Log("charm_buy_gems", ("charm_id", def.id), ("gems", def.price));
            }
            else
            {
                Toast("Insufficient gems");
                if (skinAction) StartCoroutine(TCUI.Punch(skinAction.transform, 0.3f, 0.22f));
            }
        }
        RefreshCharmsGrid();
    }

    void ApplyCharmPreview(string charmId)
    {
        if (!previewSpider) return;
        var cs = previewSpider.GetComponent<TCCuteSpider>();
        if (cs) cs.SetPreviewCharm(charmId);
    }

    static void SyncCountryFlagCardIcon(Image img)
    {
        string cc = CountryCatalog.Normalize(LeaderboardProfile.CountryCode);
        if (string.IsNullOrEmpty(cc)) cc = CountryCatalog.DetectOffline();
        if (string.IsNullOrEmpty(cc)) return;
        CountryCatalog.LoadFlag(cc, tex =>
        {
            if (tex && img)
            {
                TCCharms.SetCountryFlagIconTex(cc, tex);
                img.sprite = TCCharms.Icon("head_flag");
            }
        });
    }
}
