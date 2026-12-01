using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Creates Assets/TC/Resources/TCUI/LeaderboardRow.prefab and places the
/// Leaderboard button and Leaderboard panel into MainMenu.unity without overwriting other UI.
/// </summary>
[InitializeOnLoad]
public static class TCPlaceLeaderboardUI
{
    const string PrefabPath = "Assets/TC/Resources/TCUI/LeaderboardRow.prefab";

    static TCPlaceLeaderboardUI()
    {
        EditorApplication.delayCall += PlaceIfMissing;
    }

    [MenuItem("Tools/Tall Crawl/Place Leaderboard In MainMenu")]
    public static void PlaceMenuCommand()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (SceneManager.GetActiveScene().name != "MainMenu")
            EditorSceneManager.OpenScene("Assets/Scenes/MainMenu.unity", OpenSceneMode.Single);
        PlaceIfMissing();
    }

    public static void PlaceIfMissing()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;

        var prefab = EnsureRowPrefab();

        var active = SceneManager.GetActiveScene();
        if (active.name != "MainMenu") return;

        var menu = Object.FindObjectOfType<TCMenuUI>(true);
        if (!menu) { Debug.LogWarning("[TCPlaceLeaderboardUI] TCMenuUI not found in MainMenu."); return; }

        Transform safe = null;
        foreach (var rt in Resources.FindObjectsOfTypeAll<RectTransform>())
        {
            if (rt.gameObject.scene == active && rt.name == "Safe" && rt.parent != null && rt.parent.name == "TC_MenuUI")
            {
                safe = rt;
                break;
            }
        }
        if (!safe) { Debug.LogWarning("[TCPlaceLeaderboardUI] TC_MenuUI/Safe not found in MainMenu."); return; }

        bool changed = false;
        var safeField = typeof(TCMenuUI).GetField("safe", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        if (safeField != null && safeField.GetValue(menu) == null)
            safeField.SetValue(menu, safe);

        if (safe.Find("LeaderboardBtn") == null && (safe.Find("Leaderboard") == null || safe.Find("Leaderboard").Find("Card") != null))
        {
            menu.BuildLeaderboardButton();
            changed = true;
        }

        bool hasPanel = false;
        for (int i = 0; i < safe.childCount; i++)
        {
            var ch = safe.GetChild(i);
            if (ch.name == "Leaderboard" && ch.Find("Card") != null) { hasPanel = true; break; }
        }
        if (!hasPanel)
        {
            menu.BuildLeaderboard();
            changed = true;
        }

        var prefabField = typeof(TCMenuUI).GetField("leaderboardRowPrefab", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        if (prefabField != null && prefab != null && prefabField.GetValue(menu) == null)
        {
            prefabField.SetValue(menu, prefab);
            EditorUtility.SetDirty(menu);
            changed = true;
        }

        if (!changed) return;
        EditorSceneManager.MarkSceneDirty(active);
        EditorSceneManager.SaveScene(active);
        Debug.Log("[TCPlaceLeaderboardUI] Placed LeaderboardBtn, Leaderboard panel, and LeaderboardRow prefab in MainMenu.unity.");
    }

    static GameObject EnsureRowPrefab()
    {
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (existing != null) return existing;

        var go = new GameObject("LeaderboardRow", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        var img = go.GetComponent<Image>();
        img.sprite = TCUI.Round;
        img.type = Image.Type.Sliced;
        img.raycastTarget = false;
        img.color = Color.white;
        var le = go.GetComponent<LayoutElement>();
        le.preferredHeight = 96;
        le.minHeight = 96;
        ((RectTransform)go.transform).sizeDelta = new Vector2(868, 96);
        var ol = go.AddComponent<Outline>();
        ol.effectColor = new Color(TCUI.Tan.r, TCUI.Tan.g, TCUI.Tan.b, 0.9f);
        ol.effectDistance = new Vector2(3, -3);

        var rank = CreateLabel("Rank", go.transform, "#1", 36, TCUI.Cocoa, TextAlignmentOptions.MidlineLeft);
        Anchor(rank.rectTransform, 0, 0, 20, 115);

        var avBg = TCUI.Img("Avatar", go.transform, TCUI.Tan, TCUI.Circle);
        TCUI.Place(avBg.rectTransform, new Vector2(0, 0.5f), new Vector2(150, 0), new Vector2(64, 64));
        var lt = CreateLabel("Letter", avBg.transform, "?", 30, TCUI.Cream, TextAlignmentOptions.Center);
        TCUI.Stretch(lt.rectTransform);
        var rawRt = TCUI.Rect("AvatarImg", avBg.transform);
        TCUI.Stretch(rawRt);
        var raw = rawRt.gameObject.AddComponent<RawImage>();
        raw.raycastTarget = false;
        raw.enabled = false;

        var name = CreateLabel("Name", go.transform, "Player", 34, TCUI.Cocoa, TextAlignmentOptions.MidlineLeft);
        Anchor(name.rectTransform, 0, 1, 200, -340);
        name.overflowMode = TextOverflowModes.Ellipsis;
        name.enableWordWrapping = false;

        var flag = CreateLabel("Flag", go.transform, "--", 26, TCUI.Brown, TextAlignmentOptions.Center);
        Anchor(flag.rectTransform, 1, 1, -330, -220);
        var flagRt = TCUI.Rect("FlagImg", go.transform);
        TCUI.Place(flagRt, new Vector2(1, 0.5f), new Vector2(-275, 0), new Vector2(56, 38));
        var flagImg = flagRt.gameObject.AddComponent<RawImage>();
        flagImg.raycastTarget = false;
        flagImg.enabled = false;

        var score = CreateLabel("Score", go.transform, "0 m", 36, TCUI.Ink, TextAlignmentOptions.MidlineRight);
        Anchor(score.rectTransform, 1, 1, -220, -20);

        var saved = PrefabUtility.SaveAsPrefabAsset(go, PrefabPath);
        Object.DestroyImmediate(go);
        AssetDatabase.SaveAssets();
        return saved;
    }

    static TextMeshProUGUI CreateLabel(string name, Transform parent, string text, float size, Color c, TextAlignmentOptions align)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<TextMeshProUGUI>();
        if (TCAssets.I.font) t.font = TCAssets.I.font;
        t.text = text; t.fontSize = size; t.color = c; t.alignment = align; t.raycastTarget = false; t.fontStyle = FontStyles.Bold;
        t.enableAutoSizing = true; t.fontSizeMax = size; t.fontSizeMin = size * 0.55f;
        return t;
    }

    static void Anchor(RectTransform rt, float xMin, float xMax, float left, float right)
    {
        rt.anchorMin = new Vector2(xMin, 0);
        rt.anchorMax = new Vector2(xMax, 1);
        rt.offsetMin = new Vector2(left, 6);
        rt.offsetMax = new Vector2(right, -6);
    }
}
