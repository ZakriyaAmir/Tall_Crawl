using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// Tiny runtime UI kit: pastel palette, generated rounded sprites & icons, buttons with press
/// feedback, and fade/slide/pop panel transitions (unscaled time, so they work while paused).
public static class TCUI
{
    // polish4 "Autumn Glow" palette. Role names are kept from polish3 so every caller stays in the family:
    //   Crimson = primary CTA (soft orange), CrimsonDark = its burnt-orange bottom lip,
    //   Coral = secondary (olive green), CoralDark = olive lip, Tan = warm beige buttons/chips,
    //   Cream = parchment panels & light text, CreamLight = inner rows, Ink = chocolate text,
    //   Wood = ribbon headers, Border = panel rim, Accent = readable orange text on parchment.
    public static readonly Color Crimson = Hex("#F59A2E"), Cream = Hex("#F6E7CC"), Brown = Hex("#9B6B3F"), Tan = Hex("#EDCB94"), Coral = Hex("#7E9A3A"),
        Ink = Hex("#5A3820"), CrimsonDark = Hex("#B85A14"), CreamLight = Hex("#FBF2E1"), TanLight = Hex("#F1DDB8"), CoralDark = Hex("#5E7428"),
        Amber = Hex("#E07B1A"), Wood = Hex("#7A4A28"), Border = Hex("#C9A170"), Accent = Hex("#B85A14");
    // Legacy role names (pre-polish3 pastels) now resolve to palette roles so every caller stays in the palette family:
    // Mint = primary, Peach/Blush/Sky = secondary, Butter/Lilac/Grey = tertiary, Cocoa = ink.
    public static readonly Color Cocoa = Ink, Mint = Crimson, Peach = Coral, Blush = Coral, Sky = Coral, Butter = Tan, Lilac = Tan, White = Color.white,
        Dim = new Color(0.35f, 0.22f, 0.13f, 0.6f), Grey = Tan;
    public static Color Hex(string h) { ColorUtility.TryParseHtmlString(h, out var c); return c; }
    public static float Luma(Color c) => 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
    /// Auto-contrast (polish3): cream text on dark faces (crimson, brown), deep-brown ink on light faces (cream, tan, coral).
    public static Color TextOn(Color face) => TCTheme.TextOn(face);
    public static Color OutlineOn(Color face) => TCTheme.LightText(face) ? Ink : Ink;

    /// Recolour every TMP label under a button (or a whole panel) so it stays readable on its face colour.
    public static void ApplyReadable(Transform root)
    {
        if (!root) return;
        foreach (var b in root.GetComponentsInChildren<Button>(true))
        {
            var img = b.GetComponent<Image>();
            if (img) ApplyReadable(b.transform, img.color);
        }
    }
    public static void ApplyReadable(Transform root, Color face) => TCTheme.TextOnFace(root, face);

    static Sprite _round, _circle;
    public static Sprite Round { get { if (!_round && !Readable) _round = Resources.Load<Sprite>("TCUI/round"); if (!_round) _round = MakeRound(64, 26); return _round; } }
    public static Sprite Circle { get { if (!_circle && !Readable) _circle = Resources.Load<Sprite>("TCUI/circle"); if (!_circle) _circle = MakeRound(128, 64, false); return _circle; } }

    // ---------- Baked-UI support ----------
    // The editor bake (Tools > Tall Crawl > Bake UI) runs the same builders with Baking = true and saves the result in the
    // scene, every object tagged with TCBaked. At runtime the builders then *bind* to those scene objects by name instead of
    // creating them, and skip all layout/style code, so edits made in the Unity editor (position, size, colours, text) are kept.
    // Only click listeners and dynamic text/state are wired at runtime.
    public static bool Baking, Readable;
    public static Func<float, Material> BakeOutlineMat;
    static readonly System.Collections.Generic.HashSet<Transform> bound = new System.Collections.Generic.HashSet<Transform>();
    /// True when the object was created now (not bound to a baked scene object): style/layout it.
    public static bool Fresh(Component c) => c && !bound.Contains(c.transform);
    public static T Add<T>(GameObject g) where T : Component { var c = g.GetComponent<T>(); return c ? c : g.AddComponent<T>(); }
    static void ClearCaches() { _round = _circle = null; icons.Clear(); }
    public static void ResetSpriteCache() => ClearCaches();

    static Sprite MakeRound(int size, int radius, bool slice = true)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float cx = Mathf.Clamp(x + 0.5f, radius, size - radius), cy = Mathf.Clamp(y + 0.5f, radius, size - radius);
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, cy));
                byte a = (byte)(Mathf.Clamp01(radius - d + 0.5f) * 255);
                px[y * size + x] = new Color32(255, 255, 255, a);
            }
        tex.SetPixels32(px); tex.Apply(false, !Readable);
        return Sprite.Create(tex, new Rect(0, 0, size, size), Vector2.one * 0.5f, 100, 0, SpriteMeshType.FullRect,
            slice ? new Vector4(radius, radius, radius, radius) : Vector4.zero);
    }

    // ---------- Icons (signed-distance drawn, cached) ----------
    static readonly System.Collections.Generic.Dictionary<string, Sprite> icons = new System.Collections.Generic.Dictionary<string, Sprite>();
    public static Sprite Icon(string name)
    {
        if (icons.TryGetValue(name, out var s) && s) return s;
        if (!Readable) { s = Resources.Load<Sprite>("TCUI/icon_" + name); if (s) { icons[name] = s; return s; } }
        const int N = 128;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                Vector2 p = new Vector2((x + 0.5f) / N * 2 - 1, (y + 0.5f) / N * 2 - 1);
                px[y * N + x] = Shade(name, p);
            }
        tex.SetPixels(px); tex.Apply(false, !Readable);
        s = Sprite.Create(tex, new Rect(0, 0, N, N), Vector2.one * 0.5f);
        icons[name] = s; return s;
    }
    static Color Fill(float d, Color c) { c.a *= Mathf.Clamp01(-d * 64f + 0.5f); return c; }
    static Color Over(Color a, Color b) { float o = b.a + a.a * (1 - b.a); if (o < 1e-4f) return Color.clear; var r = (b * b.a + a * a.a * (1 - b.a)) / o; r.a = o; return r; }
    static Color Shade(string n, Vector2 p)
    {
        Color outline = Cocoa;
        switch (n)
        {
            case "coin":
            {
                float d = p.magnitude - 0.9f;
                var c = Over(Fill(d, Hex("#E0A93B")), Fill(p.magnitude - 0.72f, Hex("#FFD45E")));
                var bar = new Vector2(Mathf.Abs(p.x) - 0.12f, Mathf.Abs(p.y) - 0.42f);
                return Over(c, Fill(Mathf.Max(bar.x, bar.y), Hex("#F2B544")));
            }
            case "gem":
            {
                float d = Mathf.Abs(p.x) * 1.0f + Mathf.Abs(p.y + 0.05f) * 0.85f - 0.8f;
                var c = Fill(d, Hex("#7FD6F5"));
                return Over(c, Fill(Mathf.Abs(p.x) + Mathf.Abs(p.y - 0.25f) * 1.6f - 0.35f, new Color(1, 1, 1, 0.7f)));
            }
            case "heart":
            {
                var q = new Vector2(Mathf.Abs(p.x), p.y + 0.05f);
                float d = Mathf.Min(Vector2.Distance(q, new Vector2(0.38f, 0.32f)) - 0.42f, Mathf.Max(q.x + q.y * 0.9f - 0.62f + 0.0f, -q.y - 0.95f) );
                d = Mathf.Min(d, (q.x * 0.85f - q.y * 0.6f) > 0 ? 9 : (q.x + -q.y * 0.9f - 0.85f));
                float h = HeartSdf(p);
                return Over(Fill(h, Hex("#FF6F8E")), Fill(Vector2.Distance(p, new Vector2(-0.35f, 0.35f)) - 0.12f, new Color(1, 1, 1, 0.8f)));
            }
            case "heartEmpty": return Fill(HeartSdf(p), new Color(0.3f, 0.25f, 0.27f, 0.35f));
            case "pause":
            {
                var q = new Vector2(Mathf.Abs(Mathf.Abs(p.x) - 0.3f) - 0.13f, Mathf.Abs(p.y) - 0.55f);
                return Fill(Mathf.Max(q.x, q.y), Cocoa);
            }
            case "gear":
            {
                float a = Mathf.Atan2(p.y, p.x); float r = p.magnitude;
                float teeth = 0.72f + 0.14f * Mathf.Clamp(Mathf.Sin(a * 8) * 3, -1, 1);
                return Over(Fill(r - teeth, Cocoa), Fill(r - 0.3f, Color.white));
            }
            case "play":
            {
                float d = Mathf.Max(-p.x - 0.45f, Mathf.Abs(p.y) * 1.3f + p.x * 0.75f - 0.55f);
                return Fill(d, Color.white);
            }
            case "lock":
            {
                var body = new Vector2(Mathf.Abs(p.x) - 0.5f, Mathf.Abs(p.y + 0.25f) - 0.4f);
                float ring = Mathf.Abs(Vector2.Distance(p, new Vector2(0, 0.2f)) - 0.32f) - 0.09f;
                if (p.y < 0.15f) ring = 9;
                return Over(Fill(ring, Cocoa), Fill(Mathf.Max(body.x, body.y), Cocoa));
            }
            case "check":
            {
                float d1 = SegDist(p, new Vector2(-0.55f, 0), new Vector2(-0.15f, -0.4f)) - 0.13f;
                float d2 = SegDist(p, new Vector2(-0.15f, -0.4f), new Vector2(0.6f, 0.45f)) - 0.13f;
                return Fill(Mathf.Min(d1, d2), Color.white);
            }
            case "hand":
            {
                float d = Mathf.Min(Vector2.Distance(p, new Vector2(0, -0.3f)) - 0.42f, SegDist(p, new Vector2(0, -0.2f), new Vector2(0, 0.6f)) - 0.16f);
                return Over(Fill(d - 0.06f, Cocoa), Fill(d, Color.white));
            }
            case "bolt":
            {
                float d = Mathf.Min(SegDist(p, new Vector2(0.25f, 0.8f), new Vector2(-0.25f, 0f)), SegDist(p, new Vector2(-0.25f, 0f), new Vector2(0.25f, 0f)));
                d = Mathf.Min(d, SegDist(p, new Vector2(0.25f, 0f), new Vector2(-0.25f, -0.8f))) - 0.14f;
                return Fill(d, Hex("#FFB13B"));
            }
            case "chilli":
            {
                // Curved red pepper body + green stem cap
                Vector2 cp = p; cp.x -= cp.y * cp.y * 0.45f;
                float dBody = Mathf.Max(Mathf.Abs(cp.x) - (0.38f - cp.y * 0.28f), Mathf.Abs(cp.y + 0.1f) - 0.65f);
                float dTip = Vector2.Distance(p, new Vector2(0.35f, -0.72f)) - 0.08f;
                float dPepper = Mathf.Min(dBody, dTip);
                var cPepper = Fill(dPepper, Hex("#FF3B30"));
                float dStem = Mathf.Min(SegDist(p, new Vector2(-0.05f, 0.55f), new Vector2(-0.25f, 0.82f)) - 0.1f, Vector2.Distance(p, new Vector2(0f, 0.55f)) - 0.22f);
                return Over(cPepper, Fill(dStem, Hex("#4CD964")));
            }
            case "cooldown":
            case "clock":
            {
                // Stylized cyan stopwatch / clock with hands and top pin
                float dRing = Mathf.Abs(p.magnitude - 0.72f) - 0.12f;
                var cFace = Over(Fill(p.magnitude - 0.84f, Hex("#3A9BDC")), Fill(p.magnitude - 0.62f, Hex("#EAF7FF")));
                // Top pin
                var pin = new Vector2(Mathf.Abs(p.x) - 0.12f, Mathf.Abs(p.y - 0.88f) - 0.10f);
                cFace = Over(Fill(Mathf.Max(pin.x, pin.y), Hex("#2C689C")), cFace);
                // Center hub + clock hands pointing to ~10:10
                float hub = p.magnitude - 0.10f;
                float hand1 = SegDist(p, Vector2.zero, new Vector2(-0.35f, 0.28f)) - 0.08f;
                float hand2 = SegDist(p, Vector2.zero, new Vector2(0.38f, 0.22f)) - 0.07f;
                float hands = Mathf.Min(hub, Mathf.Min(hand1, hand2));
                return Over(cFace, Fill(hands, Hex("#2C689C")));
            }
            case "magnet":
            {
                // Horseshoe magnet with Red (North) and Blue (South) poles and shining silver tips
                float dU = (p.y < -0.05f)
                    ? (Mathf.Abs(Vector2.Distance(p, new Vector2(0f, -0.05f)) - 0.40f) - 0.15f)
                    : (SegDist(new Vector2(Mathf.Abs(p.x), p.y), new Vector2(0.40f, -0.05f), new Vector2(0.40f, 0.55f)) - 0.15f);

                Color bodyCol = (p.x < 0) ? Hex("#FF2A55") : Hex("#0077FF"); // Red left, Blue right
                if (p.y < -0.22f) bodyCol = Hex("#E2E8F0"); // Chrome base arch
                if (p.y > 0.28f) bodyCol = Hex("#FFFFFF");  // Shining pole tips
                var cMag = Fill(dU, bodyCol);

                float dLine = Mathf.Max(dU, Mathf.Abs(p.y - 0.28f) - 0.025f);
                return Over(Fill(dLine, Hex("#1E2430")), cMag);
            }
            case "star":
            {
                float a = Mathf.Atan2(p.y, p.x) + Mathf.PI / 2; float r = p.magnitude;
                float k = Mathf.Cos(Mathf.Floor(0.5f + a / (2 * Mathf.PI / 5)) * (2 * Mathf.PI / 5) - a);
                return Fill(r * k * 1.0f - 0.45f - 0.0f + (1 - k) * 0.6f * 0, Hex("#FFD45E"));
            }
            case "gift":
            {
                var b = new Vector2(Mathf.Abs(p.x) - 0.7f, Mathf.Abs(p.y + 0.15f) - 0.55f);
                var c = Fill(Mathf.Max(b.x, b.y), Hex("#F6E7CC"));
                c = Over(c, Fill(Mathf.Max(Mathf.Abs(p.x) - 0.12f, b.y), Hex("#E07B1A")));
                c = Over(c, Fill(Mathf.Max(Mathf.Abs(p.y - 0.12f) - 0.1f, b.x), Hex("#E07B1A")));
                return Over(c, Fill(Mathf.Min(Vector2.Distance(p, new Vector2(-0.22f, 0.55f)), Vector2.Distance(p, new Vector2(0.22f, 0.55f))) - 0.2f, Hex("#E07B1A")));
            }
            case "bag":
            {
                var b = new Vector2(Mathf.Abs(p.x) - 0.62f, Mathf.Abs(p.y + 0.2f) - 0.55f);
                float handle = Mathf.Abs(Vector2.Distance(p, new Vector2(0, 0.38f)) - 0.3f) - 0.08f; if (p.y < 0.38f) handle = 9;
                return Over(Fill(handle, Cocoa), Over(Fill(Mathf.Max(b.x, b.y) - 0.06f, Cocoa), Fill(Mathf.Max(b.x, b.y) + 0.0f, Hex("#F6E7CC"))));
            }
            case "shirt":
            {
                var b = new Vector2(Mathf.Abs(p.x) - 0.45f, Mathf.Abs(p.y + 0.1f) - 0.6f);
                var s = new Vector2(Mathf.Abs(Mathf.Abs(p.x) - 0.6f) - 0.2f, Mathf.Abs(p.y - 0.25f) - 0.25f);
                return Fill(Mathf.Min(Mathf.Max(b.x, b.y), Mathf.Max(s.x, s.y)), Hex("#F6E7CC"));
            }
            case "home":
            {
                // Roof triangle + house body + door
                float roof = Mathf.Max(-p.y - 0.1f, Mathf.Abs(p.x) * 1.15f + p.y * 1.1f - 0.8f);
                var body = new Vector2(Mathf.Abs(p.x) - 0.52f, Mathf.Abs(p.y + 0.32f) - 0.48f);
                var door = new Vector2(Mathf.Abs(p.x) - 0.2f, Mathf.Abs(p.y + 0.48f) - 0.32f);
                float h = Mathf.Min(roof, Mathf.Max(body.x, body.y));
                return Over(Fill(h, Color.white), Fill(Mathf.Max(door.x, door.y), Cocoa));
            }
            case "restart":
            {
                // Circular arrow: arc ring + arrowhead triangle
                float r = p.magnitude;
                float arc = Mathf.Abs(r - 0.58f) - 0.13f;
                float ang = Mathf.Atan2(p.y, p.x);
                // Cut a 75 degree gap for the arrow tip
                if (ang > 0.3f && ang < 1.6f) arc = 9f;
                // Arrowhead pointing clockwise
                var ap = p - new Vector2(0.35f, 0.55f);
                float tip = Mathf.Max(Mathf.Abs(ap.x) * 1.2f - (ap.y + 0.22f) * 0.9f, Mathf.Abs(ap.y) - 0.25f);
                return Fill(Mathf.Min(arc, tip), Color.white);
            }
            case "help":
            {
                // Question mark: top arc + hook + stem + dot
                Vector2 c1 = new Vector2(0f, 0.30f);
                float dist_c1 = Vector2.Distance(p, c1);
                float arc = Mathf.Abs(dist_c1 - 0.28f) - 0.10f;
                if (p.x < -0.05f && p.y < 0.30f) arc = 9f;
                float hook = SegDist(p, new Vector2(0.28f, 0.30f), new Vector2(0f, 0.08f)) - 0.10f;
                float stem = SegDist(p, new Vector2(0f, 0.08f), new Vector2(0f, -0.16f)) - 0.10f;
                float dot = Vector2.Distance(p, new Vector2(0f, -0.48f)) - 0.11f;
                float d = Mathf.Min(Mathf.Min(arc, hook), Mathf.Min(stem, dot));
                return Fill(d, Color.white);
            }
        }
        return Color.clear;
    }
    static float HeartSdf(Vector2 p)
    {
        p.y = -p.y * 1.1f + 0.15f; p.x = Mathf.Abs(p.x);
        p *= 1.15f;
        if (p.y + p.x > 1.0f) return Mathf.Sqrt(Dot2(p - new Vector2(0.25f, 0.75f))) - Mathf.Sqrt(2.0f) / 4.0f;
        return Mathf.Sqrt(Mathf.Min(Dot2(p - new Vector2(0.00f, 1.00f)), Dot2(p - 0.5f * Mathf.Max(p.x + p.y, 0.0f) * Vector2.one))) * Mathf.Sign(p.x - p.y);
    }
    static float Dot2(Vector2 v) => Vector2.Dot(v, v);
    static float SegDist(Vector2 p, Vector2 a, Vector2 b) { var pa = p - a; var ba = b - a; float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Vector2.Dot(ba, ba)); return (pa - ba * h).magnitude; }

    // ---------- Builders ----------
    public static Canvas MakeCanvas(string name, int order)
    {
        if (!Baking)
            foreach (var bc in UnityEngine.Object.FindObjectsOfType<Canvas>())
                if (bc.name == name && bc.GetComponent<TCBaked>()) { bound.Add(bc.transform); return bc; }
        var go = new GameObject(name, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var c = go.GetComponent<Canvas>(); c.renderMode = RenderMode.ScreenSpaceOverlay; c.sortingOrder = order;
        var s = go.GetComponent<CanvasScaler>(); s.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize; s.referenceResolution = new Vector2(1080, 1920);
        // Expand: the 1080x1920 design always fits. match=0.5 made panels wider than the screen on
        // tall 9:20+ phones and taller than the screen on 3:4 tablets.
        s.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        if (!UnityEngine.Object.FindObjectOfType<EventSystem>()) new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        if (Baking) go.AddComponent<TCBaked>();
        return c;
    }

    /// Safe-area root that also leaves room at the bottom for the banner ad.
    public static RectTransform SafeRoot(Transform canvas, float bannerReserve = 170)
    {
        var rt = Rect("Safe", canvas); if (!Fresh(rt)) return rt; Stretch(rt);
        var sa = rt.gameObject.AddComponent<TCSafeArea>(); sa.bottomReserve = bannerReserve;
        return rt;
    }

    public static RectTransform Rect(string name, Transform parent)
    {
        if (!Baking && parent)
            foreach (Transform c in parent)
                if (c.name == name && !bound.Contains(c) && c.GetComponent<TCBaked>() && c is RectTransform r) { bound.Add(c); return r; }
        var go = new GameObject(name, typeof(RectTransform)); go.transform.SetParent(parent, false);
        if (Baking) go.AddComponent<TCBaked>();
        return (RectTransform)go.transform;
    }
    public static void Stretch(RectTransform rt, float l = 0, float r = 0, float t = 0, float b = 0)
    { if (!Fresh(rt)) return; rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = new Vector2(l, b); rt.offsetMax = new Vector2(-r, -t); }
    public static RectTransform Place(RectTransform rt, Vector2 anchor, Vector2 pos, Vector2 size)
    { if (!Fresh(rt)) return rt; rt.anchorMin = rt.anchorMax = anchor; rt.pivot = new Vector2(0.5f, 0.5f); rt.anchoredPosition = pos; rt.sizeDelta = size; return rt; }

    public static Image Img(string name, Transform parent, Color c, Sprite s = null)
    {
        var rt = Rect(name, parent); if (!Fresh(rt)) return Add<Image>(rt.gameObject);
        var i = rt.gameObject.AddComponent<Image>(); i.sprite = s ? s : Round; i.color = c;
        if (i.sprite == Round) i.type = Image.Type.Sliced; else i.preserveAspect = true;
        i.raycastTarget = false; return i;
    }

    public static TextMeshProUGUI Label(string name, Transform parent, string text, float size, Color c, TextAlignmentOptions align = TextAlignmentOptions.Center)
    {
        var rt = Rect(name, parent); if (!Fresh(rt)) return Add<TextMeshProUGUI>(rt.gameObject);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (TCAssets.I.font) t.font = TCAssets.I.font;
        t.text = text; t.fontSize = size; t.color = c; t.alignment = align; t.raycastTarget = false; t.enableWordWrapping = true;
        t.fontStyle = FontStyles.Bold;
        return t;
    }

    /// Chunky pastel button: drop "shadow" layer + face + label; squish on press, click sound.
    public static Button Btn(string name, Transform parent, string text, Color face, Action onClick, float fontSize = 52, Sprite icon = null)
    {
        var rt = Rect(name, parent);
        if (!Fresh(rt))
        {
            var bb = Add<Button>(rt.gameObject);
            bb.onClick.RemoveAllListeners();
            bb.onClick.AddListener(() => { TCAudio.Click(); onClick?.Invoke(); });
            return bb;
        }
        var shadow = Img("Shadow", rt, new Color(Ink.r, Ink.g, Ink.b, 0.55f)); Stretch(shadow.rectTransform, 0, 0, 10, -10);
        var img = rt.gameObject.AddComponent<Image>(); img.sprite = Round; img.type = Image.Type.Sliced; img.color = face;
        var b = rt.gameObject.AddComponent<Button>(); b.targetGraphic = img;
        shadow.transform.SetAsFirstSibling();
        // face is the root image; the shadow is a sibling right behind it that follows the button's rect
        shadow.transform.SetParent(rt.parent, false); shadow.transform.SetSiblingIndex(rt.GetSiblingIndex());
        shadow.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        var follow = shadow.gameObject.AddComponent<TCFollowRect>(); follow.target = rt; follow.offset = new Vector2(0, -10);
        if (icon)
        {
            var ic = Img("Icon", rt, Color.white, icon);
            if (string.IsNullOrEmpty(text)) { Stretch(ic.rectTransform, 22, 22, 22, 22); }
            else { ic.rectTransform.anchorMin = new Vector2(0, 0.5f); ic.rectTransform.anchorMax = new Vector2(0, 0.5f); ic.rectTransform.sizeDelta = new Vector2(fontSize * 1.3f, fontSize * 1.3f); ic.rectTransform.anchoredPosition = new Vector2(fontSize * 1.1f, 0); }
        }
        if (!string.IsNullOrEmpty(text))
        {
            var l = Label("Text", rt, text, fontSize, TextOn(face)); Stretch(l.rectTransform, icon ? fontSize * 1.9f : 16, 16, 6, 6);
            l.enableAutoSizing = true; l.fontSizeMax = fontSize; l.fontSizeMin = fontSize * 0.5f;
        }
        // polish3: rim, deep-brown drop shadow, bevel/gloss, readable text, squash press, shine on primary CTAs
        TCTheme.StyleButton(b, face, TCTheme.PrimaryNames.Contains(name) && face == Crimson);
        b.onClick.AddListener(() => { TCAudio.Click(); onClick?.Invoke(); });
        return b;
    }

    /// <summary>
    /// Shows a modal confirmation dialogue with custom title, message, Confirm, and optional Cancel buttons.
    /// Paints on top of all existing UI panels (overlay order 95).
    /// </summary>
    public static void Confirm(MonoBehaviour host, Transform parent, string title, string message, string confirmText, Action onConfirm, string cancelText = "CANCEL", Action onCancel = null)
    {
        if (!host || !parent) return;

        var cg = Panel("ConfirmDialog", parent, out var card, new Vector2(860, 560), title);
        LiftOverlay(cg.transform, 95);

        // Clear any old runtime children inside Card except the Header and outline/shadow
        for (int i = card.childCount - 1; i >= 0; i--)
        {
            var child = card.GetChild(i);
            if (child.name != "Header" && !child.name.StartsWith("Deco"))
                UnityEngine.Object.Destroy(child.gameObject);
        }

        var msg = Label("Message", card, message, 38, Cocoa, TextAlignmentOptions.Center);
        Place(msg.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0, 35), new Vector2(760, 240));
        msg.enableWordWrapping = true;

        bool hasCancel = !string.IsNullOrEmpty(cancelText);

        if (hasCancel)
        {
            var cancelBtn = Btn("CancelBtn", card, cancelText, Grey, () =>
            {
                Hide(host, cg, () =>
                {
                    onCancel?.Invoke();
                    UnityEngine.Object.Destroy(cg.gameObject);
                });
            }, 40);
            Place((RectTransform)cancelBtn.transform, new Vector2(0.5f, 0), new Vector2(-190, 115), new Vector2(340, 105));

            var okBtn = Btn("ConfirmBtn", card, confirmText, Mint, () =>
            {
                Hide(host, cg, () =>
                {
                    onConfirm?.Invoke();
                    UnityEngine.Object.Destroy(cg.gameObject);
                });
            }, 40);
            Place((RectTransform)okBtn.transform, new Vector2(0.5f, 0), new Vector2(190, 115), new Vector2(340, 105));
        }
        else
        {
            var okBtn = Btn("ConfirmBtn", card, confirmText, Mint, () =>
            {
                Hide(host, cg, () =>
                {
                    onConfirm?.Invoke();
                    UnityEngine.Object.Destroy(cg.gameObject);
                });
            }, 44);
            Place((RectTransform)okBtn.transform, new Vector2(0.5f, 0), new Vector2(0, 115), new Vector2(460, 110));
        }

        Show(host, cg, true);
    }

    public static CanvasGroup Panel(string name, Transform parent, out RectTransform card, Vector2 size, string title)
    {
        var root = Rect(name, parent);
        if (!Fresh(root))
        {
            var bc = root.Find("Card"); card = bc ? (RectTransform)bc : root; if (bc) bound.Add(bc);
            LiftOverlay(root, 80);
            return Add<CanvasGroup>(root.gameObject);
        }
        Stretch(root);
        var cg = root.gameObject.AddComponent<CanvasGroup>();
        var dim = Img("Dim", root, Dim); Stretch(dim.rectTransform); dim.raycastTarget = true; dim.sprite = null; dim.type = Image.Type.Simple;
        card = Img("Card", root, Cream).rectTransform; Place(card, new Vector2(0.5f, 0.5f), new Vector2(0, 0), size);
        card.GetComponent<Image>().raycastTarget = true;
        var head = Img("Header", card, Crimson); var hr = head.rectTransform; hr.anchorMin = new Vector2(0.5f, 1); hr.anchorMax = new Vector2(0.5f, 1); hr.sizeDelta = new Vector2(size.x * 0.7f, 120); hr.anchoredPosition = new Vector2(0, 0);
        var ht = Label("Title", hr, title, 64, Cream); Outline(ht, 0.3f); Stretch(ht.rectTransform, 24, 24, 0, 0); ht.enableWordWrapping = false; ht.enableAutoSizing = true; ht.fontSizeMin = 30; ht.fontSizeMax = 64;
        TCTheme.StylePanel(root); // polish3: cream card + gradient + inner tan border + crimson ribbon header
        root.gameObject.SetActive(false);
        LiftOverlay(root, 80);
        return cg;
    }

    /// Put a panel on its own canvas so it always paints above HUD FX (flying coins use order 15).
    public static void LiftOverlay(Transform root, int order = 80)
    {
        if (!root) return;
        var c = root.GetComponent<Canvas>();
        if (!c) c = root.gameObject.AddComponent<Canvas>();
        c.overrideSorting = true;
        c.sortingOrder = order;
        if (root.Find("Card"))
        {
            var fit = Add<TCPanelFit>(root.gameObject); // polish4: shrink-to-fit on short / notched / banner screens
            fit.overlayOrder = order;
        }
        if (!root.GetComponent<UnityEngine.UI.GraphicRaycaster>())
            root.gameObject.AddComponent<UnityEngine.UI.GraphicRaycaster>();
        RefreshModalRaycasts(root);
    }

    public static bool IsModal(CanvasGroup cg) => cg && cg.transform.Find("Card") && cg.transform.Find("Dim");
    public static bool IsModalVisible(CanvasGroup cg) => IsModal(cg) && cg.gameObject.activeInHierarchy;

    /// Topmost open overlay panel under a canvas (Daily, Settings, Profile, ...).
    public static CanvasGroup TopModal(Transform root)
    {
        if (!root) return null;
        CanvasGroup best = null; int bestOrder = int.MinValue, bestSib = int.MinValue;
        foreach (var cg in root.GetComponentsInChildren<CanvasGroup>(false))
        {
            if (!IsModalVisible(cg)) continue;
            var c = cg.GetComponent<Canvas>();
            var fit = cg.GetComponent<TCPanelFit>();
            int order = fit ? fit.overlayOrder : (c && c.overrideSorting ? c.sortingOrder : 80);
            int sib = cg.transform.GetSiblingIndex();
            if (best == null || order > bestOrder || (order == bestOrder && sib >= bestSib))
            { best = cg; bestOrder = order; bestSib = sib; }
        }
        return best;
    }

    /// True when a modal is open and this transform is not part of that top panel.
    public static bool BlockedByModal(Transform t)
    {
        if (!t) return false;
        var canvas = t.GetComponentInParent<Canvas>();
        if (!canvas) return false;
        var root = canvas.rootCanvas ? canvas.rootCanvas.transform : canvas.transform;
        var modal = TopModal(root);
        return modal && t != modal.transform && !t.IsChildOf(modal.transform);
    }

    /// Root canvas raycasts would still hit Play / menu buttons under an open panel.
    public static void RefreshModalRaycasts(Transform any)
    {
        if (!any) return;
        var canvas = any.GetComponentInParent<Canvas>();
        if (!canvas) canvas = any.GetComponent<Canvas>();
        if (!canvas) return;
        var root = canvas.rootCanvas ? canvas.rootCanvas : canvas;
        var ray = root.GetComponent<GraphicRaycaster>();
        if (ray) ray.enabled = TopModal(root.transform) == null;
    }

    // ---------- Transitions ----------
    public static void Show(MonoBehaviour host, CanvasGroup cg, bool pop = true, bool animateContents = true)
    {
        hiding.Remove(cg);
        int order = 80;
        var fit = cg.GetComponent<TCPanelFit>();
        var existing = cg.GetComponent<Canvas>();
        if (fit && fit.overlayOrder > order) order = fit.overlayOrder;
        else if (existing && existing.overrideSorting && existing.sortingOrder > order) order = existing.sortingOrder;
        LiftOverlay(cg.transform, order);
        AttachClickSounds(cg.transform);
        cg.gameObject.SetActive(true); cg.transform.SetAsLastSibling();
        LiftOverlay(cg.transform, order); // re-apply after activate: nested WorldSpace canvases can drop sorting
        // Do not animate UI buttons/contents for Shop and Skins panels when opened
        if (cg != null && (cg.name == "Shop" || cg.name == "Skins")) animateContents = false;
        host.StartCoroutine(Anim(cg, true, pop, null, animateContents));
    }
    public static void Outline(TMP_Text t, float w)
    {
        if (!Fresh(t)) return;
        if (Baking && BakeOutlineMat != null) { var bm = BakeOutlineMat(w); if (bm) { t.fontSharedMaterial = bm; return; } }
        try { var m = t.fontMaterial; m.EnableKeyword("OUTLINE_ON"); m.SetFloat("_OutlineWidth", w); m.SetColor("_OutlineColor", Ink); }
        catch (Exception) { }
    }
    // Panels currently animating out: a second Hide (double tap, timer + button) used to run the
    // close callback twice (e.g. results shown twice) and fight the first animation.
    static readonly System.Collections.Generic.HashSet<CanvasGroup> hiding = new System.Collections.Generic.HashSet<CanvasGroup>();
    public static bool IsOpen(CanvasGroup cg) => cg && cg.gameObject.activeSelf && !hiding.Contains(cg);
    public static void Hide(MonoBehaviour host, CanvasGroup cg, Action done = null)
    {
        if (!cg.gameObject.activeSelf) { done?.Invoke(); return; }
        if (!hiding.Add(cg)) return;
        host.StartCoroutine(Anim(cg, false, true, () => { hiding.Remove(cg); done?.Invoke(); }));
    }
    static readonly System.Collections.Generic.Dictionary<RectTransform, Vector2> cardBase = new System.Collections.Generic.Dictionary<RectTransform, Vector2>();
    static IEnumerator Anim(CanvasGroup cg, bool show, bool pop, Action done = null, bool animateContents = true)
    {
        var card = cg.transform.Find("Card");
        cg.interactable = false; cg.blocksRaycasts = true;
        // polish2: jelly card pop (squash & stretch) + optional staggered pop-in of the card's contents
        Transform[] kids = null; Vector3[] kidBase = null;
        if (card && pop && show && animateContents)
        {
            kids = new Transform[card.childCount]; kidBase = new Vector3[card.childCount];
            for (int i = 0; i < card.childCount; i++) { var ch = card.GetChild(i); kids[i] = ch.name.StartsWith("Deco") ? null : ch; kidBase[i] = ch.localScale; }
        }
        float dur = show ? 0.42f : 0.18f, total = dur + (kids != null ? Mathf.Min(0.36f, kids.Length * 0.035f) : 0f);
        // polish3: the card also rises into place (and sinks a little on close); the ribbon header swings in
        var cardRt = card as RectTransform; Vector2 cardPos = Vector2.zero;
        if (cardRt) { if (!cardBase.TryGetValue(cardRt, out cardPos)) { cardPos = cardRt.anchoredPosition; cardBase[cardRt] = cardPos; } }
        Transform header = kids != null && card ? card.Find("Header") : null;
        for (float t = 0; t < total; t += Time.unscaledDeltaTime)
        {
            if (!show && !hiding.Contains(cg)) yield break; // re-opened mid-close
            float k = Mathf.Clamp01(t / dur);
            cg.alpha = show ? EaseOut(Mathf.Clamp01(k * 1.6f)) : 1 - k;
            if (card && pop)
            {
                if (show) { float e = Elastic(k); card.localScale = new Vector3(Mathf.LerpUnclamped(0.7f, 1f, e), Mathf.LerpUnclamped(0.7f, 1f, Elastic(Mathf.Clamp01(k * 1.1f - 0.04f))), 1); }
                else card.localScale = Vector3.one * Mathf.Lerp(1f, 0.86f, EaseOut(k));
                if (cardRt) cardRt.anchoredPosition = cardPos + new Vector2(0, show ? -90f * (1 - EaseOutBack(Mathf.Clamp01(k * 1.25f))) : -50f * EaseOut(k));
            }
            if (kids != null)
                for (int i = 0; i < kids.Length; i++)
                {
                    if (!kids[i]) continue;
                    float kk = Mathf.Clamp01((t - 0.06f - i * 0.035f) / 0.28f);
                    kids[i].localScale = kidBase[i] * Mathf.LerpUnclamped(0.5f, 1f, EaseOutBack(kk));
                    if (kids[i] == header) header.localRotation = Quaternion.Euler(0, 0, Mathf.Sin(kk * Mathf.PI * 2.2f) * 7f * (1 - kk));
                }
            yield return null;
        }
        if (!show && !hiding.Contains(cg)) yield break;
        if (kids != null) for (int i = 0; i < kids.Length; i++) if (kids[i]) kids[i].localScale = kidBase[i];
        if (header) header.localRotation = Quaternion.identity;
        if (cardRt) cardRt.anchoredPosition = cardPos;
        cg.alpha = show ? 1 : 0; if (card) card.localScale = Vector3.one;
        cg.interactable = show; cg.blocksRaycasts = show;
        if (!show) cg.gameObject.SetActive(false);
        RefreshModalRaycasts(cg.transform);
        done?.Invoke();
    }
    public static float EaseOut(float k) => 1 - (1 - k) * (1 - k);
    /// Bouncy elastic ease-out (0..1), small overshoot - the "jelly" pop of hypercasual panels.
    public static float Elastic(float k) { if (k <= 0) return 0; if (k >= 1) return 1; return Mathf.Pow(2, -9 * k) * Mathf.Sin((k * 7.5f - 0.75f) * (2 * Mathf.PI / 3f)) + 1; }
    public static float EaseOutBack(float k) { const float c1 = 1.70158f, c3 = c1 + 1; return 1 + c3 * Mathf.Pow(k - 1, 3) + c1 * Mathf.Pow(k - 1, 2); }

    public static IEnumerator Punch(Transform t, float amount = 0.2f, float dur = 0.25f)
    {
        for (float x = 0; x < dur; x += Time.unscaledDeltaTime) { if (!t) yield break; t.localScale = Vector3.one * (1 + amount * Mathf.Sin(x / dur * Mathf.PI)); yield return null; }
        if (t) t.localScale = Vector3.one;
    }

    /// Ensures every Button under root plays TCAudio.Click() on pointer click or submit,
    /// even if its onClick listeners were cleared or rebuilt at runtime.
    public static void AttachClickSounds(Transform root)
    {
        if (!root || !Application.isPlaying) return;
        var buttons = root.GetComponentsInChildren<Button>(true);
        for (int i = 0; i < buttons.Length; i++)
        {
            var b = buttons[i];
            if (b != null && !b.GetComponent<TCButtonClickSfx>())
                b.gameObject.AddComponent<TCButtonClickSfx>();
        }
    }
}

public sealed class TCButtonClickSfx : MonoBehaviour, IPointerClickHandler, ISubmitHandler
{
    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData != null && eventData.button != PointerEventData.InputButton.Left) return;
        PlayIfInteractable();
    }

    public void OnSubmit(BaseEventData eventData) => PlayIfInteractable();

    void PlayIfInteractable()
    {
        var sel = GetComponent<Selectable>();
        if (sel != null && !sel.IsInteractable()) return;
        TCAudio.Click();
    }
}
