using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// polish4 "Autumn Glow": migrates the baked canvases TC_MenuUI (MainMenu.unity) and TC_GameUI (gameplay.unity)
/// from the polish3 crimson palette to the autumn palette IN PLACE. Only colours / effect colours / text outline
/// materials change - positions, sizes, sprites and every editor tweak are kept. Re-running is harmless.
/// Batchmode: -executeMethod TCPolish4Bake.All
public static class TCPolish4Bake
{
    [MenuItem("Tools/Tall Crawl/Polish4/Apply Autumn Glow To Scenes")]
    public static void All()
    {
        TCTheme.ClearCache(); TCUI.ResetSpriteCache();
        TCPolish3Bake.ImportSprites();
        TCTheme.MatFor = TCPolish3Bake.TextMat;
        bool wasBaking = TCUI.Baking; TCUI.Baking = false;
        try
        {
            foreach (var g in AssetDatabase.FindAssets("t:Material P3Text_", new[] { "Assets/TC/UI" }))
            {
                var m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g));
                if (m && m.HasProperty(ShaderUtilities.ID_OutlineColor)) { m.SetColor(ShaderUtilities.ID_OutlineColor, TCUI.Ink); EditorUtility.SetDirty(m); }
            }
            Migrate("Assets/Scenes/MainMenu.unity", "TC_MenuUI");
            Migrate("Assets/Scenes/gameplay.unity", "TC_GameUI");
        }
        finally { TCTheme.MatFor = null; TCUI.Baking = wasBaking; }
        AssetDatabase.SaveAssets();
        Debug.Log("TCPolish4Bake: done");
    }

    static List<(Color o, Color n)> map;
    static void BuildMap()
    {
        var P = new List<(Color, Color)>
        {
            (TCTheme.P3.Crimson, TCUI.Crimson), (TCTheme.P3.CrimsonDark, TCUI.CrimsonDark), (TCTheme.P3.Cream, TCUI.Cream), (TCTheme.P3.CreamLight, TCUI.CreamLight),
            (TCTheme.P3.Tan, TCUI.Tan), (TCTheme.P3.TanLight, TCUI.TanLight), (TCTheme.P3.Coral, TCUI.Coral), (TCTheme.P3.CoralDark, TCUI.CoralDark),
            (TCTheme.P3.Brown, TCUI.Brown), (TCTheme.P3.Ink, TCUI.Ink),
        };
        map = new List<(Color, Color)>(P);
        foreach (var (o, n) in P)
            foreach (var k in new[] { 0.42f, 0.45f, 0.5f })
                map.Add((Color.Lerp(o, TCTheme.P3.Ink, k), Color.Lerp(n, TCUI.Ink, k)));
    }
    static bool TryMap(Color c, out Color r)
    {
        r = c; float best = 0.03f; bool hit = false;
        foreach (var (o, n) in map)
        {
            float d = Mathf.Max(Mathf.Abs(c.r - o.r), Mathf.Abs(c.g - o.g), Mathf.Abs(c.b - o.b));
            if (d < best) { best = d; r = new Color(n.r, n.g, n.b, c.a); hit = true; }
        }
        return hit;
    }
    static bool Excluded(Transform t)
    {
        if (t.GetComponentInParent<SpiderSkinListObj>(true)) return true;
        for (var p = t; p; p = p.parent) if (p.name == "Preview" || p.name == "Logo") return true;
        return false;
    }

    static void Migrate(string scenePath, string canvasName)
    {
        BuildMap();
        var sc = EditorSceneManager.OpenScene(scenePath);
        Canvas canvas = null;
        foreach (var c in Object.FindObjectsOfType<Canvas>(true)) if (c && c.name == canvasName && c.transform.parent == null) { canvas = c; break; }
        if (!canvas) { Debug.LogWarning("TCPolish4Bake: no " + canvasName); return; }
        var root = canvas.transform;
        int nCol = 0, nBtn = 0;

        // 1) palette swap of every graphic + effect colour
        foreach (var g in root.GetComponentsInChildren<Graphic>(true))
        {
            if (Excluded(g.transform)) continue;
            if (TryMap(g.color, out var nc)) { g.color = nc; nCol++; }
            foreach (var s in g.GetComponents<Shadow>()) if (TryMap(s.effectColor, out var ec)) s.effectColor = ec;
        }

        // 2) panels: parchment card with warm rim, wood ribbon
        foreach (var cg in root.GetComponentsInChildren<CanvasGroup>(true))
        {
            var card = cg.transform.Find("Card"); if (!card) continue;
            var ci = card.GetComponent<Image>();
            if (ci) { ci.color = TCUI.Cream; foreach (var o in ci.GetComponents<Outline>()) o.effectColor = TCUI.Border; foreach (var s in ci.GetComponents<Shadow>()) if (!(s is Outline)) s.effectColor = TCTheme.A(TCUI.Ink, 0.35f); }
            var ring = card.Find("DecoRing")?.GetComponent<Image>(); if (ring) ring.color = TCTheme.A(TCUI.Border, 0.9f);
            var head = card.Find("Header"); var hi = head ? head.GetComponent<Image>() : null;
            if (hi)
            {
                hi.color = TCUI.Wood;
                foreach (var o in hi.GetComponents<Outline>()) o.effectColor = TCTheme.Shade(TCUI.Wood, 0.45f);
                var tt = head.Find("Title")?.GetComponent<TextMeshProUGUI>(); if (tt) TCTheme.StyleText(tt, TCUI.Cream, 0.3f, true);
            }
        }

        // 3) buttons: role faces, 3D lip, readable labels, glyphs
        foreach (var b in root.GetComponentsInChildren<Button>(true))
        {
            if (Excluded(b.transform) || TCTheme.SkipButton(b, true)) continue;
            var img = b.GetComponent<Image>(); if (!img) continue;
            string par = b.transform.parent ? b.transform.parent.name : "";
            var cardT = b.transform.parent; string panel = cardT && cardT.parent ? cardT.parent.name : "";
            Color face = TCTheme.RoleFace(b.name, par, panel, img.color);
            img.color = face;
            TCTheme.SetLip(b, face);
            if (face.a > 0.05f) TCTheme.TextOnFace(b.transform, face);
            TCTheme.Glyphs(b, face);
            nBtn++;
        }

        // 4) named chips / accents / text
        foreach (var img in root.GetComponentsInChildren<Image>(true))
        {
            if (Excluded(img.transform)) continue;
            string n = img.name, par = img.transform.parent ? img.transform.parent.name : "";
            switch (n)
            {
                case "ScorePill": img.color = TCUI.Amber; Rim(img, TCUI.CrimsonDark); break;
                case "Badge": img.color = TCUI.Amber; Rim(img, TCUI.CreamLight); break;
                case "PriceBanner": img.color = TCUI.Amber; Rim(img, TCUI.CrimsonDark); break;
                case "Best": if (par == "Safe") { img.color = TCTheme.A(TCUI.Cream, 0.97f); Rim(img, TCUI.Border); } break;
                case "BestBadge": img.color = TCUI.Tan; Rim(img, TCUI.Border); break;
                case "Coins": case "Gems": case "LivesBg": case "SpeedChilliPanel": Rim(img, TCUI.Border); break;
            }
            if (n.StartsWith("Upg") && par == "Card" || n.StartsWith("Day") && par == "Card" || n == "Coins Gathered" || n == "Distance Bonus" || n == "Total Coins Earned") Rim(img, TCUI.Border);
        }
        foreach (var t in root.GetComponentsInChildren<TextMeshProUGUI>(true))
        {
            if (Excluded(t.transform)) continue;
            if (t.name == "HTPLabel") { TCTheme.StyleText(t, TCUI.Cream, 0.22f, true); continue; } // label plate on the wood base
            if (t.GetComponentInParent<Button>(true) || t.transform.parent && t.transform.parent.name == "Header") continue;
            if (t.transform.parent && (t.transform.parent.name == "ScorePill" || t.transform.parent.name == "PriceBanner")) continue;
            if (!TCTheme.Near(t.color, TCUI.Crimson, 0.03f)) continue;
            string n = t.name;
            var col = n == "H" || n == "HG" || n == "H2" ? TCUI.Wood : n == "P" ? TCUI.Brown : TCUI.Accent;
            TCTheme.StyleText(t, col, 0.08f, false);
        }

        // 5) glue every follow-shadow (button lip) to its button in the saved scene too, so the lip is already in place
        //    on the first rendered frame and in the editor (TCFollowRect keeps it there at runtime)
        foreach (var f in root.GetComponentsInChildren<TCFollowRect>(true))
        {
            if (!f.target) continue; var me = (RectTransform)f.transform; var t = f.target;
            me.anchorMin = t.anchorMin; me.anchorMax = t.anchorMax; me.pivot = t.pivot; me.sizeDelta = t.sizeDelta;
            me.anchoredPosition = t.anchoredPosition + f.offset; me.localScale = t.localScale;
        }

        EditorSceneManager.MarkSceneDirty(sc); EditorSceneManager.SaveScene(sc);
        Debug.Log($"TCPolish4Bake: {canvasName}: {nCol} colours, {nBtn} buttons restyled");
    }
    static void Rim(Image img, Color rim) { foreach (var o in img.GetComponents<Outline>()) o.effectColor = rim; }
}
