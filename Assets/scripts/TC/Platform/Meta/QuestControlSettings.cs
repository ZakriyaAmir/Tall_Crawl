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
        TCSettingsExtras.BuildPause = BuildPause;
        TCSteerInput.ModeChanged += RefreshLabels;
    }

    static void RefreshLabels()
    {
        var buttons = Object.FindObjectsOfType<Button>(true);
        for (int i = 0; i < buttons.Length; i++)
        {
            if (buttons[i] != null && buttons[i].name == "QuestControls")
                SetLabel(buttons[i]);
        }
    }

    static void BuildMenu(RectTransform card)
    {
        if (card == null || card.Find("QuestControls")) { RefreshLabels(); return; }
        const float grow = 150f;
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
        var btn = TCUI.Btn("QuestControls", card, Label(), TCUI.Sky, Toggle, 32);
        TCUI.Place((RectTransform)btn.transform, new Vector2(0.5f, 0.5f), new Vector2(0, lowest - 70f), new Vector2(620, 100));
        SetLabel(btn);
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
