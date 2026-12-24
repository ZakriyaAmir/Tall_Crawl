using System;
using System.Collections.Generic;
using UnityEngine;

public enum CharmCategory
{
    Legs = 0,
    Head = 1,
    Eyes = 2,
    Mouth = 3,
    Ears = 4,
    UpperBack = 5,
    LowerBack = 6
}

public enum CharmCurrency
{
    Coins = 0,
    Gems = 1
}

[Serializable]
public class CharmDef
{
    public string id;
    public string name;
    public CharmCategory category;
    public CharmCurrency currency;
    public int price;
    public Color cardTint;
    public Color accentColor;

    public CharmDef(string id, string name, CharmCategory category, CharmCurrency currency, int price, string cardHex, string accentHex)
    {
        this.id = id;
        this.name = name;
        this.category = category;
        this.currency = currency;
        this.price = price;
        ColorUtility.TryParseHtmlString(cardHex, out cardTint);
        ColorUtility.TryParseHtmlString(accentHex, out accentColor);
    }
}

/// Catalog, loadout helpers, and procedural 2D card icons for Spider Charms (22 total: 17 core + 5 extras).
/// Only one charm per CharmCategory can be equipped at a time; charms across different categories stack cleanly.
public static class TCCharms
{
    public static readonly CharmCategory[] Categories =
    {
        CharmCategory.Legs,
        CharmCategory.Head,
        CharmCategory.Eyes,
        CharmCategory.Mouth,
        CharmCategory.Ears,
        CharmCategory.UpperBack,
        CharmCategory.LowerBack
    };

    public static readonly CharmDef[] All =
    {
        // --- LEGS (worn on all 6 legs) ---
        new CharmDef("feet_mittens",   "Mittens",       CharmCategory.Legs,  CharmCurrency.Coins,  600, "#FFE4E6", "#E53935"),
        new CharmDef("feet_boxing",    "Boxing Gloves", CharmCategory.Legs,  CharmCurrency.Coins, 1500, "#FFDAD6", "#C62828"),
        new CharmDef("feet_knitted",   "Knitted Gloves",CharmCategory.Legs,  CharmCurrency.Coins,  950, "#E0F2F1", "#26A69A"),
        new CharmDef("feet_bunny",     "Bunny Slippers",CharmCategory.Legs,  CharmCurrency.Gems,    12, "#FCE4EC", "#F06292"),

        // --- HEAD ---
        new CharmDef("head_party",     "Party Hat",     CharmCategory.Head,  CharmCurrency.Coins,  500, "#FFF3E0", "#FB8C00"),
        new CharmDef("head_detective", "Detective Hat", CharmCategory.Head,  CharmCurrency.Coins, 1400, "#EFEBE9", "#6D4C41"),
        new CharmDef("head_helmet",    "Head Helmet",   CharmCategory.Head,  CharmCurrency.Coins, 1800, "#E3F2FD", "#1E88E5"),
        new CharmDef("head_siren",     "Police Siren",  CharmCategory.Head,  CharmCurrency.Gems,    20, "#E8EAF6", "#3949AB"),
        new CharmDef("head_cone",      "Road Cone",     CharmCategory.Head,  CharmCurrency.Coins, 1100, "#FFF0E0", "#FF6D00"),
        new CharmDef("head_hair",      "Girly Hair",    CharmCategory.Head,  CharmCurrency.Coins, 1300, "#FFF8E1", "#FF4081"),
        new CharmDef("head_crown",     "Royal Crown",   CharmCategory.Head,  CharmCurrency.Gems,    35, "#FFFDE7", "#FBC02D"),
        new CharmDef("head_halo",      "Angel Halo",    CharmCategory.Head,  CharmCurrency.Gems,    25, "#FFF9C4", "#FFD54F"),
        new CharmDef("head_flag",      "Country Flag",  CharmCategory.Head,  CharmCurrency.Coins,  750, "#E3F2FD", "#1565C0"),

        // --- EYES ---
        new CharmDef("eyes_goggles",   "Goggles",       CharmCategory.Eyes,  CharmCurrency.Coins,  1200, "#E0F7FA", "#00ACC1"),
        new CharmDef("eyes_shades",    "Cool Shades",   CharmCategory.Eyes,  CharmCurrency.Coins,  1600, "#ECEFF1", "#263238"),
        new CharmDef("eyes_vr_headset","VR Headset",    CharmCategory.Eyes,  CharmCurrency.Coins, 99000, "#ECEFF1", "#455A64"),

        // --- MOUTH ---
        new CharmDef("mouth_whistle",  "Party Whistle", CharmCategory.Mouth, CharmCurrency.Coins, 1000, "#F3E5F5", "#D81B60"),
        new CharmDef("mouth_pipe",     "Smoke Pipe",    CharmCategory.Mouth, CharmCurrency.Coins, 1350, "#EFEBE9", "#5D4037"),
        new CharmDef("mouth_tongue",   "Snake Tongue",  CharmCategory.Mouth, CharmCurrency.Coins, 1150, "#FCE4EC", "#E91E63"),

        // --- EARS ---
        new CharmDef("audio_headphones","Headphones",   CharmCategory.Ears,  CharmCurrency.Coins, 1700, "#FFEBEE", "#E53935"),
        new CharmDef("audio_airpods",  "Ear Pod",       CharmCategory.Ears,  CharmCurrency.Gems,    18, "#F5F7FA", "#78909C"),

        // --- UPPER BACK ---
        new CharmDef("back_bee_wings",  "Bee Wings",     CharmCategory.UpperBack, CharmCurrency.Coins,1250, "#FFFDE7", "#FBC02D"),
        new CharmDef("back_wasp_wings", "Wasp Wings",    CharmCategory.UpperBack, CharmCurrency.Coins,1650, "#FFF3E0", "#E65100"),
        new CharmDef("back_bat_wings",  "Bat Wings",     CharmCategory.UpperBack, CharmCurrency.Gems,  32, "#F3E5F5", "#6A1B9A"),
        new CharmDef("side_miniguns",   "Prop Miniguns", CharmCategory.UpperBack, CharmCurrency.Gems,  40, "#ECEFF1", "#455A64"),

        // --- LOWER BACK ---
        new CharmDef("back_jetpack",   "Jetpack Prop",  CharmCategory.LowerBack, CharmCurrency.Gems, 30, "#FBE9E7", "#FF5722"),
        new CharmDef("back_bubbles",   "Bubble Shooters", CharmCategory.LowerBack, CharmCurrency.Coins, 1450, "#E1F5FE", "#0288D1"),
    };

    public static string CategoryLabel(CharmCategory cat) => cat switch
    {
        CharmCategory.Legs => "LEGS",
        CharmCategory.Head => "HEAD",
        CharmCategory.Eyes => "EYES",
        CharmCategory.Mouth => "MOUTH",
        CharmCategory.Ears => "EARS",
        CharmCategory.UpperBack => "UPPER BACK",
        CharmCategory.LowerBack => "LOWER BACK",
        _ => ""
    };

    public static CharmDef Get(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        for (int i = 0; i < All.Length; i++)
            if (All[i].id == id) return All[i];
        return null;
    }

    public static bool IsOwned(string id) => TCSave.CharmOwned(id);
    public static void Unlock(string id) => TCSave.UnlockCharm(id);

    public static string GetEquipped(CharmCategory cat) => TCSave.CharmEquipped(cat);

    public static bool IsEquipped(string id)
    {
        var def = Get(id);
        return def != null && TCSave.CharmEquipped(def.category) == def.id;
    }

    public static void Equip(string id)
    {
        var def = Get(id);
        if (def == null) return;
        TCSave.SetCharmEquipped(def.category, def.id);
    }

    public static void Unequip(string id)
    {
        var def = Get(id);
        if (def == null) return;
        if (TCSave.CharmEquipped(def.category) == def.id)
            TCSave.SetCharmEquipped(def.category, "");
    }

    public static void UnequipAll()
    {
        for (int i = 0; i < Categories.Length; i++)
            TCSave.SetCharmEquipped(Categories[i], "");
    }

    public static int EquippedCount()
    {
        int count = 0;
        for (int i = 0; i < Categories.Length; i++)
            if (!string.IsNullOrEmpty(TCSave.CharmEquipped(Categories[i]))) count++;
        return count;
    }

    /// Returns equipped charm per category, optionally overriding that charm's category slot for live preview.
    public static List<CharmDef> ResolveActiveCharms(string previewCharmId = null)
    {
        var previewDef = Get(previewCharmId);
        var list = new List<CharmDef>(Categories.Length);
        for (int i = 0; i < Categories.Length; i++)
        {
            var cat = Categories[i];
            if (previewDef != null && previewDef.category == cat)
            {
                list.Add(previewDef);
                continue;
            }
            string eqId = TCSave.CharmEquipped(cat);
            var def = Get(eqId);
            if (def != null && def.category == cat && IsOwned(def.id))
                list.Add(def);
        }
        return list;
    }

    // ---------- Procedural crisp 2D card icons ----------
    static readonly Dictionary<string, Sprite> iconCache = new Dictionary<string, Sprite>();
    static readonly Color Ink = new Color(0.28f, 0.17f, 0.10f, 1f);
    static Texture2D _countryFlagTex;
    static string _countryFlagCode = "";

    public static void SetCountryFlagIconTex(string code, Texture2D tex)
    {
        string cc = (code ?? "").Trim().ToUpperInvariant();
        if (_countryFlagCode == cc && _countryFlagTex == tex) return;
        _countryFlagCode = cc;
        _countryFlagTex = tex;
        iconCache.Remove("head_flag");
    }

    public static Sprite Icon(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (iconCache.TryGetValue(id, out var cached) && cached != null) return cached;

        var resSp = Resources.Load<Sprite>("Charms/" + id);
        if (resSp != null) { iconCache[id] = resSp; return resSp; }
        var resTex = Resources.Load<Texture2D>("Charms/" + id);
        if (resTex != null)
        {
            var texSp = Sprite.Create(resTex, new Rect(0, 0, resTex.width, resTex.height), Vector2.one * 0.5f);
            iconCache[id] = texSp;
            return texSp;
        }

        const int N = 192;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                Vector2 p = new Vector2((x + 0.5f) / N * 2f - 1f, (y + 0.5f) / N * 2f - 1f);
                px[y * N + x] = ShadeIcon(id, p * 0.88f);
            }
        tex.SetPixels(px);
        tex.Apply(false, false);
        var sp = Sprite.Create(tex, new Rect(0, 0, N, N), Vector2.one * 0.5f);
        iconCache[id] = sp;
        return sp;
    }

    static Color Fill(float d, Color c) { c.a *= Mathf.Clamp01(-d * 92f + 0.5f); return c; }
    static Color Over(Color a, Color b) { float o = b.a + a.a * (1f - b.a); if (o < 1e-4f) return Color.clear; var r = (b * b.a + a * a.a * (1f - b.a)) / o; r.a = o; return r; }
    static float SdBox(Vector2 p, Vector2 b) { Vector2 d = new Vector2(Mathf.Abs(p.x) - b.x, Mathf.Abs(p.y) - b.y); return new Vector2(Mathf.Max(d.x, 0f), Mathf.Max(d.y, 0f)).magnitude + Mathf.Min(Mathf.Max(d.x, d.y), 0f); }
    static float SdCapsule(Vector2 p, Vector2 a, Vector2 b, float r) { Vector2 pa = p - a, ba = b - a; float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(1e-5f, Vector2.Dot(ba, ba))); return (pa - ba * h).magnitude - r; }
    static float SdTri(Vector2 p, float h, float w)
    {
        float ny = Mathf.Clamp((p.y + h * 0.5f) / h, 0f, 1f);
        float half = w * (1f - ny);
        float dx = Mathf.Abs(p.x) - half;
        float dy = Mathf.Max(-h * 0.5f - p.y, p.y - h * 0.5f);
        return Mathf.Max(dx, dy);
    }

    static Color Outlined(float d, Color fill)
    {
        var baseC = Fill(d - 0.042f, Ink);
        return Over(baseC, Fill(d, fill));
    }

    static Color Shaded(float d, Color baseCol, Vector2 p, float shine = 0.25f)
    {
        float grad = Mathf.Clamp01(0.5f + (-p.x * 0.35f + p.y * 0.55f));
        Color lo = Color.Lerp(baseCol, Ink, 0.24f);
        Color hi = Color.Lerp(baseCol, Color.white, shine);
        Color shaded = Color.Lerp(lo, hi, grad);
        float rim = Mathf.Clamp01((-d - 0.02f) * 14f);
        shaded = Color.Lerp(shaded, Color.Lerp(baseCol, Color.white, shine * 1.4f), rim * 0.16f);
        return Outlined(d, shaded);
    }

    static Color ShadeIcon(string id, Vector2 p)
    {
        Color red = new Color(0.92f, 0.22f, 0.22f);
        Color cream = new Color(0.98f, 0.94f, 0.85f);
        Color gold = new Color(1.0f, 0.80f, 0.16f);
        Color blue = new Color(0.20f, 0.56f, 0.96f);
        Color pink = new Color(0.98f, 0.42f, 0.65f);
        Color teal = new Color(0.16f, 0.68f, 0.64f);
        Color brown = new Color(0.52f, 0.31f, 0.18f);
        Color orange = new Color(1.0f, 0.46f, 0.08f);
        Color steel = new Color(0.58f, 0.64f, 0.70f);
        Color inkDark = new Color(0.14f, 0.16f, 0.20f);
        Color cyan = new Color(0.22f, 0.88f, 0.98f);

        switch (id)
        {
            case "feet_mittens":
            {
                float body = SdCapsule(p, new Vector2(0.04f, -0.34f), new Vector2(0.04f, 0.34f), 0.38f);
                float thumb = SdCapsule(p, new Vector2(-0.24f, -0.06f), new Vector2(-0.50f, 0.18f), 0.16f);
                Color c = Shaded(Mathf.Min(body, thumb), red, p, 0.32f);
                // Gloss shine arc + thumb seam
                c = Over(c, Fill(SdCapsule(p, new Vector2(0.18f, 0.22f), new Vector2(0.22f, 0.44f), 0.055f), new Color(1f, 0.88f, 0.88f, 0.65f)));
                float cuff = SdBox(p - new Vector2(0.04f, -0.48f), new Vector2(0.37f, 0.14f)) - 0.03f;
                c = Over(c, Shaded(cuff, cream, p, 0.15f));
                // Knitted cuff rib lines
                for (float rx = -0.22f; rx <= 0.30f; rx += 0.13f)
                    c = Over(c, Fill(SdCapsule(p, new Vector2(rx, -0.58f), new Vector2(rx, -0.38f), 0.015f), new Color(0.75f, 0.68f, 0.58f, 0.65f)));
                return c;
            }
            case "feet_boxing":
            {
                float glove = (new Vector2((p.x - 0.05f) * 0.92f, p.y - 0.12f)).magnitude - 0.48f;
                float thumb = SdCapsule(p, new Vector2(-0.34f, -0.06f), new Vector2(-0.52f, 0.22f), 0.16f);
                Color c = Shaded(Mathf.Min(glove, thumb), red, p, 0.38f);
                c = Over(c, Fill(SdCapsule(p, new Vector2(0.18f, 0.24f), new Vector2(0.28f, 0.40f), 0.06f), new Color(1f, 0.85f, 0.85f, 0.72f)));
                float cuff = SdBox(p - new Vector2(0.05f, -0.46f), new Vector2(0.32f, 0.16f)) - 0.02f;
                c = Over(c, Shaded(cuff, cream, p, 0.15f));
                // Boxing cuff label & cross laces
                c = Over(c, Outlined(SdBox(p - new Vector2(0.05f, -0.46f), new Vector2(0.20f, 0.055f)), inkDark));
                return c;
            }
            case "feet_knitted":
            {
                float d = SdCapsule(p, new Vector2(0.02f, -0.26f), new Vector2(0.02f, 0.36f), 0.36f);
                d = Mathf.Min(d, SdCapsule(p, new Vector2(-0.22f, -0.02f), new Vector2(-0.48f, 0.18f), 0.15f));
                Color knitPat = (Mathf.Abs(Mathf.Repeat((p.x + p.y) * 5.0f, 1f) - 0.5f) < 0.16f) ? Color.Lerp(teal, cream, 0.38f) : teal;
                Color c = Shaded(d, knitPat, p, 0.22f);
                c = Over(c, Fill(SdBox(p - new Vector2(0.02f, 0.04f), new Vector2(0.34f, 0.06f)), cream));
                c = Over(c, Shaded(SdBox(p - new Vector2(0.02f, -0.44f), new Vector2(0.35f, 0.14f)) - 0.03f, cream, p, 0.15f));
                c = Over(c, Shaded((p - new Vector2(0.26f, -0.44f)).magnitude - 0.12f, red, p, 0.3f));
                return c;
            }
            case "feet_bunny":
            {
                float earL = SdCapsule(p, new Vector2(-0.20f, 0.20f), new Vector2(-0.36f, 0.70f), 0.13f);
                float earR = SdCapsule(p, new Vector2(0.20f, 0.20f), new Vector2(0.36f, 0.70f), 0.13f);
                float head = (p - new Vector2(0f, -0.08f)).magnitude - 0.44f;
                Color c = Shaded(Mathf.Min(head, Mathf.Min(earL, earR)), pink, p, 0.28f);
                // Cream inner ears
                c = Over(c, Fill(SdCapsule(p, new Vector2(-0.21f, 0.24f), new Vector2(-0.34f, 0.62f), 0.055f), cream));
                c = Over(c, Fill(SdCapsule(p, new Vector2(0.21f, 0.24f), new Vector2(0.34f, 0.62f), 0.055f), cream));
                // Eyes + shine + blush + button nose
                c = Over(c, Fill((p - new Vector2(-0.15f, -0.02f)).magnitude - 0.055f, inkDark));
                c = Over(c, Fill((p - new Vector2(0.15f, -0.02f)).magnitude - 0.055f, inkDark));
                c = Over(c, Fill((p - new Vector2(-0.13f, 0f)).magnitude - 0.02f, Color.white));
                c = Over(c, Fill((p - new Vector2(0.17f, 0f)).magnitude - 0.02f, Color.white));
                c = Over(c, Fill((p - new Vector2(0f, -0.14f)).magnitude - 0.09f, red));
                return c;
            }
            case "head_party":
            {
                float tri = SdTri(p - new Vector2(0f, -0.08f), 1.08f, 0.54f);
                Color stripeCol = Mathf.Repeat((p.y + p.x * 0.4f + 0.8f) * 3.8f, 1f) < 0.46f ? gold : pink;
                Color c = Shaded(tri, stripeCol, p, 0.30f);
                // Confetti dots & scalloped gold brim
                c = Over(c, Fill((p - new Vector2(-0.14f, -0.24f)).magnitude - 0.06f, cyan));
                c = Over(c, Fill((p - new Vector2(0.16f, -0.10f)).magnitude - 0.055f, cyan));
                c = Over(c, Fill((p - new Vector2(-0.04f, 0.14f)).magnitude - 0.05f, cream));
                c = Over(c, Shaded(SdBox(p - new Vector2(0f, -0.58f), new Vector2(0.52f, 0.07f)) - 0.03f, gold, p, 0.35f));
                c = Over(c, Shaded((p - new Vector2(0f, 0.52f)).magnitude - 0.16f, cream, p, 0.30f));
                return c;
            }
            case "head_detective":
            {
                float brim = SdCapsule(p, new Vector2(-0.66f, -0.22f), new Vector2(0.66f, -0.22f), 0.11f);
                float dome = (new Vector2(p.x * 0.88f, p.y + 0.04f)).magnitude - 0.46f;
                Color plaid = (Mathf.Abs(Mathf.Repeat(p.x * 5f, 1f) - 0.5f) < 0.12f || Mathf.Abs(Mathf.Repeat(p.y * 5f, 1f) - 0.5f) < 0.12f)
                    ? Color.Lerp(brown, Ink, 0.25f) : brown;
                Color c = Shaded(Mathf.Min(brim, dome), plaid, p, 0.20f);
                c = Over(c, Outlined(SdBox(p - new Vector2(0f, -0.12f), new Vector2(0.47f, 0.07f)), new Color(0.24f, 0.14f, 0.08f)));
                c = Over(c, Shaded((p - new Vector2(0f, 0.44f)).magnitude - 0.07f, brown, p, 0.25f));
                return c;
            }
            case "head_helmet":
            {
                float dome = (p - new Vector2(0f, -0.02f)).magnitude - 0.58f;
                Color c = Shaded(dome, blue, p, 0.42f);
                // Racing stripe & curved tinted visor with diagonal reflection
                c = Over(c, Fill(Mathf.Max(dome, SdBox(p - new Vector2(0f, 0.18f), new Vector2(0.11f, 0.42f))), cream));
                float visor = SdBox(p - new Vector2(0.08f, -0.06f), new Vector2(0.42f, 0.18f)) - 0.05f;
                c = Over(c, Shaded(visor, inkDark, p, 0.35f));
                float gleam = SdCapsule(p, new Vector2(-0.08f, -0.14f), new Vector2(0.14f, 0.08f), 0.035f);
                c = Over(c, Fill(gleam, new Color(0.75f, 0.94f, 1f, 0.72f)));
                return c;
            }
            case "head_siren":
            {
                float baseBar = SdBox(p - new Vector2(0f, -0.28f), new Vector2(0.64f, 0.13f)) - 0.03f;
                Color c = Shaded(baseBar, steel, p, 0.45f);
                float redDome = SdCapsule(p, new Vector2(-0.30f, -0.12f), new Vector2(-0.30f, 0.22f), 0.21f);
                float blueDome = SdCapsule(p, new Vector2(0.30f, -0.12f), new Vector2(0.30f, 0.22f), 0.21f);
                c = Over(c, Shaded(redDome, red, p, 0.45f));
                c = Over(c, Shaded(blueDome, blue, p, 0.45f));
                // Glowing light cores & flare streaks
                c = Over(c, Fill((p - new Vector2(-0.30f, 0.10f)).magnitude - 0.09f, new Color(1f, 0.82f, 0.78f, 0.9f)));
                c = Over(c, Fill((p - new Vector2(0.30f, 0.10f)).magnitude - 0.09f, new Color(0.78f, 0.92f, 1f, 0.9f)));
                c = Over(c, Fill(SdBox(p - new Vector2(0f, -0.28f), new Vector2(0.10f, 0.14f)), inkDark));
                return c;
            }
            case "head_cone":
            {
                float tri = SdTri(p - new Vector2(0f, 0.04f), 1.04f, 0.46f);
                float b = SdBox(p - new Vector2(0f, -0.50f), new Vector2(0.62f, 0.10f)) - 0.02f;
                Color c = Shaded(Mathf.Min(tri, b), orange, p, 0.34f);
                float stripe1 = Mathf.Max(tri, SdBox(p - new Vector2(0f, -0.16f), new Vector2(0.55f, 0.10f)));
                float stripe2 = Mathf.Max(tri, SdBox(p - new Vector2(0f, 0.16f), new Vector2(0.35f, 0.08f)));
                c = Over(c, Fill(Mathf.Min(stripe1, stripe2), cream));
                return c;
            }
            case "head_hair":
            {
                float l = (p - new Vector2(-0.48f, -0.16f)).magnitude - 0.28f;
                float r = (p - new Vector2(0.48f, -0.16f)).magnitude - 0.28f;
                float top = (new Vector2(p.x * 0.78f, p.y - 0.26f)).magnitude - 0.40f;
                Color c = Shaded(Mathf.Min(top, Mathf.Min(l, r)), gold, p, 0.35f);
                // Twin detailed pink bows
                for (int s = -1; s <= 1; s += 2)
                {
                    float bx = 0.38f * s;
                    float b1 = (p - new Vector2(bx - 0.09f, 0.24f)).magnitude - 0.10f;
                    float b2 = (p - new Vector2(bx + 0.09f, 0.24f)).magnitude - 0.10f;
                    c = Over(c, Shaded(Math.Min(b1, b2), pink, p, 0.30f));
                    c = Over(c, Outlined((p - new Vector2(bx, 0.24f)).magnitude - 0.055f, cream));
                }
                return c;
            }
            case "head_crown":
            {
                float band = SdBox(p - new Vector2(0f, -0.28f), new Vector2(0.56f, 0.17f)) - 0.02f;
                float p1 = SdTri(p - new Vector2(-0.36f, 0.08f), 0.52f, 0.20f);
                float p2 = SdTri(p - new Vector2(0f, 0.18f), 0.64f, 0.22f);
                float p3 = SdTri(p - new Vector2(0.36f, 0.08f), 0.52f, 0.20f);
                Color c = Shaded(Mathf.Min(band, Mathf.Min(p1, Mathf.Min(p2, p3))), gold, p, 0.48f);
                // Top crown orbs + faceted jewels
                c = Over(c, Shaded((p - new Vector2(-0.36f, 0.35f)).magnitude - 0.075f, gold, p, 0.5f));
                c = Over(c, Shaded((p - new Vector2(0f, 0.50f)).magnitude - 0.09f, gold, p, 0.5f));
                c = Over(c, Shaded((p - new Vector2(0.36f, 0.35f)).magnitude - 0.075f, gold, p, 0.5f));
                c = Over(c, Outlined((p - new Vector2(0f, -0.25f)).magnitude - 0.10f, red));
                c = Over(c, Outlined((p - new Vector2(-0.32f, -0.25f)).magnitude - 0.08f, blue));
                c = Over(c, Outlined((p - new Vector2(0.32f, -0.25f)).magnitude - 0.08f, blue));
                return c;
            }
            case "head_halo":
            {
                Vector2 q = new Vector2(p.x, p.y * 2.0f);
                float ring = Mathf.Abs(q.magnitude - 0.56f) - 0.13f;
                Color glow = Fill(ring - 0.10f, new Color(1f, 0.90f, 0.35f, 0.35f));
                Color c = Over(glow, Shaded(ring, gold, p, 0.55f));
                // Twin 4-point sparkles
                c = Over(c, Fill((p - new Vector2(-0.54f, 0.32f)).magnitude - 0.06f, Color.white));
                c = Over(c, Fill((p - new Vector2(0.50f, -0.28f)).magnitude - 0.045f, Color.white));
                return c;
            }
            case "head_flag":
            {
                // Waving country flag on a small stick with golden finial & base cap
                float wave = Mathf.Sin((p.x + 0.32f) * 6.8f) * 0.055f;
                Vector2 fp = new Vector2(p.x - 0.12f, p.y - 0.22f - wave);
                float cloth = SdBox(fp, new Vector2(0.42f, 0.26f)) - 0.02f;

                Color clothFill;
                if (_countryFlagTex != null && _countryFlagTex.isReadable)
                {
                    float u = Mathf.Clamp01((p.x + 0.30f) / 0.84f);
                    float v = Mathf.Clamp01((fp.y + 0.26f) / 0.52f);
                    Color texCol = _countryFlagTex.GetPixelBilinear(u, v);
                    float foldShade = 0.90f + 0.12f * Mathf.Cos((p.x + 0.32f) * 6.8f);
                    texCol = new Color(Mathf.Clamp01(texCol.r * foldShade), Mathf.Clamp01(texCol.g * foldShade), Mathf.Clamp01(texCol.b * foldShade), 1f);
                    clothFill = Fill(cloth, texCol);
                    Color rim = Fill(cloth - 0.036f, Ink);
                    clothFill = Over(rim, clothFill);
                }
                else
                {
                    float bandY = fp.y;
                    Color stripe = bandY > 0.09f ? blue : (bandY < -0.09f ? red : cream);
                    clothFill = Shaded(cloth, stripe, p, 0.30f);
                }

                float cap = SdBox(p - new Vector2(-0.34f, -0.52f), new Vector2(0.14f, 0.05f)) - 0.02f;
                float stick = SdCapsule(p, new Vector2(-0.34f, -0.50f), new Vector2(-0.34f, 0.54f), 0.048f);
                float finial = (p - new Vector2(-0.34f, 0.58f)).magnitude - 0.085f;

                Color c = clothFill;
                c = Over(c, Shaded(cap, brown, p, 0.20f));
                c = Over(c, Shaded(stick, cream, p, 0.32f));
                c = Over(c, Shaded(finial, gold, p, 0.52f));
                return c;
            }
            case "eyes_goggles":
            {
                float l = (p - new Vector2(-0.33f, 0f)).magnitude - 0.32f;
                float r = (p - new Vector2(0.33f, 0f)).magnitude - 0.32f;
                float bridge = SdBox(p, new Vector2(0.18f, 0.08f));
                Color c = Shaded(Mathf.Min(bridge, Mathf.Min(l, r)), brown, p, 0.30f);
                float lLens = (p - new Vector2(-0.33f, 0f)).magnitude - 0.22f;
                float rLens = (p - new Vector2(0.33f, 0f)).magnitude - 0.22f;
                c = Over(c, Shaded(lLens, cyan, p, 0.45f));
                c = Over(c, Shaded(rLens, cyan, p, 0.45f));
                // Crisp diagonal glass highlights
                c = Over(c, Fill(SdCapsule(p, new Vector2(-0.42f, 0.02f), new Vector2(-0.26f, 0.14f), 0.03f), new Color(1f, 1f, 1f, 0.85f)));
                c = Over(c, Fill(SdCapsule(p, new Vector2(0.24f, 0.02f), new Vector2(0.40f, 0.14f), 0.03f), new Color(1f, 1f, 1f, 0.85f)));
                return c;
            }
            case "eyes_shades":
            {
                float l = SdBox(p - new Vector2(-0.33f, 0.02f), new Vector2(0.27f, 0.19f)) - 0.05f;
                float r = SdBox(p - new Vector2(0.33f, 0.02f), new Vector2(0.27f, 0.19f)) - 0.05f;
                float b = SdBox(p - new Vector2(0f, 0.14f), new Vector2(0.68f, 0.06f)) - 0.02f;
                Color c = Shaded(Mathf.Min(b, Mathf.Min(l, r)), inkDark, p, 0.35f);
                // Gloss cyan lens sheen bars
                c = Over(c, Fill(SdCapsule(p, new Vector2(-0.44f, -0.06f), new Vector2(-0.22f, 0.12f), 0.04f), new Color(0.35f, 0.82f, 1f, 0.72f)));
                c = Over(c, Fill(SdCapsule(p, new Vector2(0.22f, -0.06f), new Vector2(0.44f, 0.12f), 0.04f), new Color(0.35f, 0.82f, 1f, 0.72f)));
                return c;
            }
            case "mouth_whistle":
            {
                float tube = SdCapsule(p, new Vector2(-0.62f, -0.14f), new Vector2(0.40f, 0.16f), 0.13f);
                float curl = (p - new Vector2(0.46f, 0.16f)).magnitude - 0.25f;
                Color stripe = Mathf.Repeat((p.x + 1f) * 3.5f, 1f) < 0.5f ? pink : cyan;
                Color c = Shaded(Mathf.Min(tube, curl), stripe, p, 0.30f);
                c = Over(c, Shaded(SdBox(p - new Vector2(-0.54f, -0.11f), new Vector2(0.14f, 0.12f)) - 0.02f, gold, p, 0.45f));
                c = Over(c, Fill(Mathf.Abs((p - new Vector2(0.46f, 0.16f)).magnitude - 0.12f) - 0.025f, Ink));
                return c;
            }
            case "mouth_pipe":
            {
                float stem = SdCapsule(p, new Vector2(-0.58f, 0.26f), new Vector2(0.16f, -0.28f), 0.085f);
                float bowl = SdCapsule(p, new Vector2(0.30f, -0.28f), new Vector2(0.34f, 0.14f), 0.23f);
                Color c = Shaded(stem, inkDark, p, 0.25f);
                c = Over(c, Shaded(bowl, brown, p, 0.32f));
                // Brass collar & glowing embers & smoke puffs
                c = Over(c, Outlined(SdCapsule(p, new Vector2(-0.16f, -0.05f), new Vector2(-0.08f, -0.10f), 0.095f), gold));
                c = Over(c, Fill((p - new Vector2(0.34f, 0.18f)).magnitude - 0.10f, orange));
                c = Over(c, Fill((p - new Vector2(0.38f, 0.44f)).magnitude - 0.11f, new Color(0.95f, 0.96f, 1f, 0.85f)));
                c = Over(c, Fill((p - new Vector2(0.46f, 0.64f)).magnitude - 0.08f, new Color(0.95f, 0.96f, 1f, 0.68f)));
                return c;
            }
            case "mouth_tongue":
            {
                float stalk = SdCapsule(p, new Vector2(-0.58f, 0.10f), new Vector2(0.14f, 0.0f), 0.12f);
                float forkU = SdCapsule(p, new Vector2(0.12f, 0.0f), new Vector2(0.62f, 0.26f), 0.075f);
                float forkD = SdCapsule(p, new Vector2(0.12f, 0.0f), new Vector2(0.62f, -0.26f), 0.075f);
                Color c = Shaded(Mathf.Min(stalk, Mathf.Min(forkU, forkD)), pink, p, 0.38f);
                // Dark central cleft line & wet shine
                c = Over(c, Fill(SdCapsule(p, new Vector2(-0.42f, 0.07f), new Vector2(0.08f, 0.0f), 0.025f), new Color(0.55f, 0.08f, 0.22f, 0.7f)));
                return c;
            }
            case "audio_headphones":
            {
                Vector2 q = p - new Vector2(0f, -0.06f);
                float band = Mathf.Max(-q.y, Mathf.Abs(q.magnitude - 0.54f) - 0.085f);
                float cupL = SdCapsule(p, new Vector2(-0.54f, -0.36f), new Vector2(-0.54f, -0.04f), 0.18f);
                float cupR = SdCapsule(p, new Vector2(0.54f, -0.36f), new Vector2(0.54f, -0.04f), 0.18f);
                Color c = Shaded(Mathf.Min(band, Mathf.Min(cupL, cupR)), red, p, 0.35f);
                // Dark inner pads & silver ear discs
                c = Over(c, Fill(SdCapsule(p, new Vector2(-0.42f, -0.32f), new Vector2(-0.42f, -0.08f), 0.08f), inkDark));
                c = Over(c, Fill(SdCapsule(p, new Vector2(0.42f, -0.32f), new Vector2(0.42f, -0.08f), 0.08f), inkDark));
                c = Over(c, Outlined((p - new Vector2(-0.58f, -0.20f)).magnitude - 0.08f, steel));
                c = Over(c, Outlined((p - new Vector2(0.58f, -0.20f)).magnitude - 0.08f, steel));
                return c;
            }
            case "audio_airpods":
            {
                float stemL = SdCapsule(p, new Vector2(-0.34f, 0.12f), new Vector2(-0.34f, -0.48f), 0.085f);
                float budL = (p - new Vector2(-0.24f, 0.20f)).magnitude - 0.19f;
                float stemR = SdCapsule(p, new Vector2(0.34f, 0.12f), new Vector2(0.34f, -0.48f), 0.085f);
                float budR = (p - new Vector2(0.24f, 0.20f)).magnitude - 0.19f;
                Color c = Shaded(Mathf.Min(Mathf.Min(stemL, budL), Mathf.Min(stemR, budR)), new Color(0.96f, 0.98f, 1.0f), p, 0.50f);
                // Speaker mesh vents & silver charging tips
                c = Over(c, Fill(SdCapsule(p, new Vector2(-0.18f, 0.20f), new Vector2(-0.14f, 0.24f), 0.04f), inkDark));
                c = Over(c, Fill(SdCapsule(p, new Vector2(0.18f, 0.20f), new Vector2(0.14f, 0.24f), 0.04f), inkDark));
                c = Over(c, Fill(SdBox(p - new Vector2(-0.34f, -0.51f), new Vector2(0.06f, 0.04f)), steel));
                c = Over(c, Fill(SdBox(p - new Vector2(0.34f, -0.51f), new Vector2(0.06f, 0.04f)), steel));
                return c;
            }
            case "back_jetpack":
            {
                float tankL = SdCapsule(p, new Vector2(-0.26f, -0.18f), new Vector2(-0.26f, 0.40f), 0.20f);
                float tankR = SdCapsule(p, new Vector2(0.26f, -0.18f), new Vector2(0.26f, 0.40f), 0.20f);
                float flameL = SdTri(new Vector2(p.x + 0.26f, -p.y - 0.46f), 0.36f, 0.16f);
                float flameR = SdTri(new Vector2(p.x - 0.26f, -p.y - 0.46f), 0.36f, 0.16f);
                Color c = Outlined(Mathf.Min(flameL, flameR), gold);
                c = Over(c, Fill(SdTri(new Vector2(p.x + 0.26f, -p.y - 0.42f), 0.20f, 0.08f), cyan));
                c = Over(c, Fill(SdTri(new Vector2(p.x - 0.26f, -p.y - 0.42f), 0.20f, 0.08f), cyan));
                c = Over(c, Outlined(SdBox(p - new Vector2(0f, 0.10f), new Vector2(0.34f, 0.12f)), steel));
                c = Over(c, Shaded(Mathf.Min(tankL, tankR), red, p, 0.38f));
                return c;
            }
            case "back_bee_wings":
            {
                // Rounded translucent honeybee forewings + lower lobes with amber venation
                float topL = SdCapsule(p, new Vector2(-0.08f, 0.02f), new Vector2(-0.56f, 0.36f), 0.22f);
                float topR = SdCapsule(p, new Vector2(0.08f, 0.02f), new Vector2(0.56f, 0.36f), 0.22f);
                float botL = SdCapsule(p, new Vector2(-0.08f, -0.14f), new Vector2(-0.42f, -0.26f), 0.14f);
                float botR = SdCapsule(p, new Vector2(0.08f, -0.14f), new Vector2(0.42f, -0.26f), 0.14f);
                Color wingTint = new Color(0.84f, 0.96f, 1.0f);
                Color veinCol = new Color(0.88f, 0.62f, 0.14f);
                Color c = Shaded(Mathf.Min(botL, botR), wingTint, p, 0.38f);
                c = Over(c, Shaded(Mathf.Min(topL, topR), wingTint, p, 0.48f));
                // Cellular veins & amber shoulder joints
                c = Over(c, Fill(SdCapsule(p, new Vector2(-0.10f, 0.02f), new Vector2(-0.58f, 0.34f), 0.024f), veinCol));
                c = Over(c, Fill(SdCapsule(p, new Vector2(0.10f, 0.02f), new Vector2(0.58f, 0.34f), 0.024f), veinCol));
                c = Over(c, Fill(SdCapsule(p, new Vector2(-0.14f, -0.02f), new Vector2(-0.48f, 0.08f), 0.018f), veinCol));
                c = Over(c, Fill(SdCapsule(p, new Vector2(0.14f, -0.02f), new Vector2(0.48f, 0.08f), 0.018f), veinCol));
                c = Over(c, Shaded((p - new Vector2(0f, -0.04f)).magnitude - 0.12f, gold, p, 0.45f));
                return c;
            }
            case "back_wasp_wings":
            {
                // Sleek swept angular hornet dagger wings with dark costal leading edge & amber membrane
                float bL = SdCapsule(p, new Vector2(-0.06f, -0.06f), new Vector2(-0.68f, 0.40f), 0.16f);
                float bR = SdCapsule(p, new Vector2(0.06f, -0.06f), new Vector2(0.68f, 0.40f), 0.16f);
                float sL = SdCapsule(p, new Vector2(-0.08f, -0.14f), new Vector2(-0.48f, -0.08f), 0.11f);
                float sR = SdCapsule(p, new Vector2(0.08f, -0.14f), new Vector2(0.48f, -0.08f), 0.11f);
                Color smokeAmber = new Color(0.76f, 0.64f, 0.50f);
                Color c = Shaded(Mathf.Min(Mathf.Min(bL, bR), Mathf.Min(sL, sR)), smokeAmber, p, 0.40f);
                // Sharp dark leading costal spars
                c = Over(c, Fill(SdCapsule(p, new Vector2(-0.06f, 0.02f), new Vector2(-0.70f, 0.46f), 0.032f), inkDark));
                c = Over(c, Fill(SdCapsule(p, new Vector2(0.06f, 0.02f), new Vector2(0.70f, 0.46f), 0.032f), inkDark));
                c = Over(c, Fill(SdCapsule(p, new Vector2(-0.14f, -0.04f), new Vector2(-0.52f, 0.12f), 0.020f), orange));
                c = Over(c, Fill(SdCapsule(p, new Vector2(0.14f, -0.04f), new Vector2(0.52f, 0.12f), 0.020f), orange));
                c = Over(c, Shaded((p - new Vector2(0f, -0.04f)).magnitude - 0.11f, orange, p, 0.40f));
                return c;
            }
            case "back_bat_wings":
            {
                // Scalloped violet bat wing membranes with spiked upper spars
                float mL = SdCapsule(p, new Vector2(-0.06f, -0.04f), new Vector2(-0.66f, 0.34f), 0.24f);
                float mR = SdCapsule(p, new Vector2(0.06f, -0.04f), new Vector2(0.66f, 0.34f), 0.24f);
                float cutL1 = (p - new Vector2(-0.34f, -0.26f)).magnitude - 0.14f;
                float cutL2 = (p - new Vector2(-0.58f, -0.12f)).magnitude - 0.13f;
                float cutR1 = (p - new Vector2(0.34f, -0.26f)).magnitude - 0.14f;
                float cutR2 = (p - new Vector2(0.58f, -0.12f)).magnitude - 0.13f;
                float wingD = Mathf.Max(Mathf.Min(mL, mR), -Mathf.Min(Mathf.Min(cutL1, cutL2), Mathf.Min(cutR1, cutR2)));
                Color plum = new Color(0.44f, 0.24f, 0.68f);
                Color darkBone = new Color(0.20f, 0.10f, 0.30f);
                Color c = Shaded(wingD, plum, p, 0.36f);
                // Wing bone spars & thumb spikes
                c = Over(c, Fill(SdCapsule(p, new Vector2(-0.06f, 0.04f), new Vector2(-0.68f, 0.42f), 0.032f), darkBone));
                c = Over(c, Fill(SdCapsule(p, new Vector2(0.06f, 0.04f), new Vector2(0.68f, 0.42f), 0.032f), darkBone));
                c = Over(c, Fill(SdCapsule(p, new Vector2(-0.30f, 0.18f), new Vector2(-0.46f, -0.14f), 0.022f), darkBone));
                c = Over(c, Fill(SdCapsule(p, new Vector2(0.30f, 0.18f), new Vector2(0.46f, -0.14f), 0.022f), darkBone));
                c = Over(c, Outlined(SdTri(p - new Vector2(-0.38f, 0.34f), 0.14f, 0.05f), plum));
                c = Over(c, Outlined(SdTri(p - new Vector2(0.38f, 0.34f), 0.14f, 0.05f), plum));
                return c;
            }
            case "back_bubbles":
            {
                // Angled aqua bubble blaster with pink soap reservoir & bubbles of varying radii streaming out
                float grip = SdCapsule(p, new Vector2(-0.46f, -0.34f), new Vector2(-0.34f, -0.06f), 0.11f);
                float barrel = SdCapsule(p, new Vector2(-0.48f, -0.04f), new Vector2(-0.04f, 0.08f), 0.17f);
                float tank = (p - new Vector2(-0.34f, 0.22f)).magnitude - 0.16f;
                float nozzle = SdCapsule(p, new Vector2(-0.04f, 0.08f), new Vector2(0.08f, 0.12f), 0.21f);
                Color c = Shaded(grip, inkDark, p, 0.20f);
                c = Over(c, Shaded(barrel, cyan, p, 0.42f));
                c = Over(c, Shaded(tank, pink, p, 0.48f));
                c = Over(c, Shaded(nozzle, pink, p, 0.36f));
                c = Over(c, Outlined(SdBox(p - new Vector2(-0.18f, 0.04f), new Vector2(0.06f, 0.16f)), gold));

                // Bubbles of different radii streaming out to the right
                (Vector2 pos, float rad, Color tint)[] bubs =
                {
                    (new Vector2(0.24f, 0.14f), 0.085f, cyan),
                    (new Vector2(0.42f, 0.28f), 0.145f, pink),
                    (new Vector2(0.36f, -0.10f), 0.105f, gold),
                    (new Vector2(0.62f, 0.06f), 0.190f, cyan),
                    (new Vector2(0.56f, 0.48f), 0.095f, pink),
                };
                for (int i = 0; i < bubs.Length; i++)
                {
                    float bd = (p - bubs[i].pos).magnitude - bubs[i].rad;
                    Color bc = Shaded(bd, Color.Lerp(bubs[i].tint, cream, 0.45f), p, 0.65f);
                    bc = Over(bc, Fill((p - (bubs[i].pos + new Vector2(-bubs[i].rad * 0.34f, bubs[i].rad * 0.34f))).magnitude - bubs[i].rad * 0.26f, cream));
                    c = Over(c, bc);
                }
                return c;
            }
            case "side_miniguns":
            {
                float body = SdBox(p - new Vector2(-0.24f, 0f), new Vector2(0.28f, 0.25f)) - 0.03f;
                float b1 = SdCapsule(p, new Vector2(0.06f, 0.14f), new Vector2(0.66f, 0.14f), 0.065f);
                float b2 = SdCapsule(p, new Vector2(0.06f, 0f), new Vector2(0.70f, 0f), 0.065f);
                float b3 = SdCapsule(p, new Vector2(0.06f, -0.14f), new Vector2(0.66f, -0.14f), 0.065f);
                Color c = Shaded(Mathf.Min(b1, Mathf.Min(b2, b3)), steel, p, 0.45f);
                c = Over(c, Outlined(SdBox(p - new Vector2(0.38f, 0f), new Vector2(0.06f, 0.22f)), inkDark));
                c = Over(c, Shaded(body, inkDark, p, 0.28f));
                c = Over(c, Shaded((p - new Vector2(-0.22f, -0.26f)).magnitude - 0.12f, gold, p, 0.4f));
                return c;
            }
        }
        return Fill(p.magnitude - 0.5f, gold);
    }
}
