#if TALLCRAWL_META
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>Stick / Motion toggle in the main Settings card and the pause card.</summary>
public static class QuestControlSettings
{
    public static void Register()
    {
        TCSettingsExtras.BuildMenu = BuildMenu;
        TCSettingsExtras.BuildPause = null;
        TCSteerInput.ModeChanged += RefreshLabels;
        QuestPassthrough.Changed += _ => RefreshPassthroughCheckbox();
    }

    static void RefreshPassthroughCheckbox()
    {
        bool on = QuestPassthrough.Enabled;
        var buttons = Object.FindObjectsOfType<Button>(true);
        for (int i = 0; i < buttons.Length; i++)
        {
            if (buttons[i] == null || buttons[i].name != "PassthroughToggle") continue;
            var img = buttons[i].GetComponent<Image>();
            if (img != null) img.color = on ? TCUI.Mint : TCUI.CreamLight;
            var mark = buttons[i].transform.Find("Check")?.GetComponent<TextMeshProUGUI>();
            if (mark != null) mark.text = on ? "✓" : "";
        }
    }

    static void RefreshLabels()
    {
        var buttons = Object.FindObjectsOfType<Button>(true);
        for (int i = 0; i < buttons.Length; i++)
        {
            if (buttons[i] != null && buttons[i].name == "QuestControls")
            {
                MatchPrivacy(buttons[i].transform.parent as RectTransform, buttons[i]);
                SetLabel(buttons[i]);
            }
        }
    }

    static void BuildMenu(RectTransform card)
    {
        if (card == null) return;
        var existing = card.Find("QuestControls");
        if (existing)
        {
            MatchPrivacy(card, existing.GetComponent<Button>());
            EnsurePassthroughRow(card);
            RefreshLabels();
            RefreshPassthroughCheckbox();
            return;
        }
        const float grow = 270f;
        card.sizeDelta += new Vector2(0, grow);
        for (int i = 0; i < card.childCount; i++)
        {
            var child = card.GetChild(i) as RectTransform;
            if (child == null) continue;
            if (child.anchorMin == new Vector2(0.5f, 0.5f) && child.anchorMax == new Vector2(0.5f, 0.5f))
                child.anchoredPosition += new Vector2(0, grow * 0.5f);
        }
        float lowest = float.MaxValue;
        for (int i = 0; i < card.childCount; i++)
        {
            var child = card.GetChild(i) as RectTransform;
            if (child == null) continue;
            if (child.anchorMin != new Vector2(0.5f, 0.5f)) continue;
            float bottom = child.anchoredPosition.y - child.sizeDelta.y * 0.5f;
            if (bottom < lowest) lowest = bottom;
        }
        if (lowest > 10000f) lowest = -200f;
        Vector2 size = PrivacySize(card);
        float font = PrivacyFont(card);
        var btn = TCUI.Btn("QuestControls", card, Label(), TCUI.Coral, Toggle, font);
        TCUI.Place((RectTransform)btn.transform, new Vector2(0.5f, 0.5f), new Vector2(0, lowest - size.y * 0.5f - 18f), size);
        MatchPrivacy(card, btn);
        SetLabel(btn);
        EnsurePassthroughRow(card);
        RefreshPassthroughCheckbox();
    }

    static void EnsurePassthroughRow(RectTransform card)
    {
        if (card == null || card.Find("PassthroughRow")) return;
        var qc = card.Find("QuestControls") as RectTransform;
        float rowY = qc != null ? (qc.anchoredPosition.y - qc.sizeDelta.y * 0.5f - 68f) : -460f;
        float rowW = qc != null ? qc.sizeDelta.x : 620f;

        var row = TCUI.Rect("PassthroughRow", card);
        TCUI.Place(row, new Vector2(0.5f, 0.5f), new Vector2(0f, rowY), new Vector2(rowW, 92f));

        var lbl = TCUI.Label("Label", row, "Passthrough", 40, TCUI.Cocoa, TextAlignmentOptions.MidlineLeft);
        lbl.enableAutoSizing = true;
        lbl.fontSizeMin = 24f;
        lbl.fontSizeMax = 40f;
        TCUI.Place(lbl.rectTransform, new Vector2(0f, 0.5f), new Vector2(rowW * 0.36f, 0f), new Vector2(rowW * 0.72f, 80f));

        var box = TCUI.Btn("PassthroughToggle", row, "", QuestPassthrough.Enabled ? TCUI.Mint : TCUI.CreamLight, () =>
        {
            QuestPassthrough.Enabled = !QuestPassthrough.Enabled;
            RefreshPassthroughCheckbox();
        }, 42);
        var boxRt = (RectTransform)box.transform;
        TCUI.Place(boxRt, new Vector2(1f, 0.5f), new Vector2(-46f, 0f), new Vector2(84f, 84f));
        var boxOutline = TCUI.Add<Outline>(box.gameObject);
        boxOutline.effectColor = TCUI.Cocoa;
        boxOutline.effectDistance = new Vector2(3f, -3f);

        var check = TCUI.Label("Check", box.transform, QuestPassthrough.Enabled ? "✓" : "", 54, TCUI.Cream, TextAlignmentOptions.Center);
        check.raycastTarget = false;
        TCUI.Stretch(check.rectTransform, 4, 4, 4, 4);
    }

    static Vector2 PrivacySize(RectTransform card)
    {
        var privacy = card != null ? card.Find("Privacy") as RectTransform : null;
        if (privacy != null && privacy.sizeDelta.x > 10f && privacy.sizeDelta.y > 10f)
            return privacy.sizeDelta;
        return new Vector2(620f, 105f);
    }

    static float PrivacyFont(RectTransform card)
    {
        var privacy = card != null ? card.Find("Privacy") : null;
        var text = privacy != null ? privacy.GetComponentInChildren<TextMeshProUGUI>() : null;
        if (text != null)
        {
            if (text.enableAutoSizing && text.fontSizeMax > 1f) return text.fontSizeMax;
            if (text.fontSize > 1f) return text.fontSize;
        }
        return 42f;
    }

    static void MatchPrivacy(RectTransform card, Button btn)
    {
        if (btn == null) return;
        var rt = btn.transform as RectTransform;
        Vector2 size = PrivacySize(card);
        if (rt != null) rt.sizeDelta = size;
        var img = btn.GetComponent<Image>();
        if (img != null) img.color = TCUI.Coral;
        TCTheme.StyleButton(btn, TCUI.Coral, false);
        float font = PrivacyFont(card);
        var text = btn.GetComponentInChildren<TextMeshProUGUI>();
        if (text != null)
        {
            text.enableAutoSizing = true;
            text.fontSizeMax = font;
            text.fontSizeMin = font * 0.5f;
            text.fontSize = font;
        }
    }

    static void BuildPause(RectTransform card)
    {
        if (card == null || card.Find("QuestControls")) { RefreshLabels(); return; }
        var btn = TCUI.Btn("QuestControls", card, Label(), TCUI.Sky, Toggle, 32);
        TCUI.Place((RectTransform)btn.transform, new Vector2(0.5f, 0.5f), new Vector2(0, -510), new Vector2(600, 84));
        SetLabel(btn);
    }

    static void Toggle()
    {
        TCAudio.Click();
        TCSteerInput.MotionMode = !TCSteerInput.MotionMode;
        RefreshLabels();
    }

    static string Label()
    {
        return TCSteerInput.MotionMode ? "CONTROLS: MOTION" : "CONTROLS: STICK";
    }

    static void SetLabel(Button btn)
    {
        if (btn == null) return;
        var text = btn.GetComponentInChildren<TextMeshProUGUI>();
        if (text) text.text = Label();
    }
}
#endif
