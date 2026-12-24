using System.Collections.Generic;
using UnityEngine;

/// Procedural 3D models & runtime animations for Spider Charms attached to TCCuteSpider.
public partial class TCCuteSpider
{
    Transform charmHeadMount, charmAbdMount, charmBodyMount;
    readonly List<Transform> charmFootMounts = new List<Transform>();
    [System.NonSerialized] public string previewCharmId;
    [System.NonSerialized] internal bool skinHasBuiltInWings;

    struct BubbleInstance
    {
        public Transform tf;
        public Renderer rend;
        public MaterialPropertyBlock mpb;
        public Transform nozzle;
        public Color tint;
        public float hueShift;
        public float baseDiameter;
        public float age;
        public float lifetime;
        public float driftSeed;
        public Vector3 worldPos;
        public Vector3 velocity;
        public int side;
    }

    struct SmokePuff
    {
        public Transform tf;
        public Transform emitter;
        public float age;
        public float lifetime;
        public float baseScale;
        public float seed;
        public Vector3 worldPos;
        public Vector3 velocity;
    }

    // Animated charm references
    readonly List<Transform> whistleSegs = new List<Transform>();
    readonly List<SmokePuff> smokePuffs = new List<SmokePuff>();
    readonly List<Transform> jetFlames = new List<Transform>();
    readonly List<BubbleInstance> shooterBubbles = new List<BubbleInstance>();
    Transform worldBubbleRoot, worldSmokeRoot;
    Transform bubbleNozzleL, bubbleNozzleR;
    Transform minigunRotorL, minigunRotorR;
    Material sirenMatRed, sirenMatBlue;
    Transform haloTransform;
    Vector3 haloBasePos;
    Transform snakeTonguePivot;
    Transform headFlagPivot;
    Quaternion headFlagRest = Quaternion.identity;
    Material headFlagMat;
    string headFlagCountry;

    static Mesh _ringMesh, _archMesh, _wavyFlagMesh;
    static Texture2D _fallbackFlagTex;
    static Material _soapBubbleMat;

    void OnEnable()
    {
        if (worldBubbleRoot) worldBubbleRoot.gameObject.SetActive(true);
        if (worldSmokeRoot) worldSmokeRoot.gameObject.SetActive(true);
    }
    void OnDisable()
    {
        if (worldBubbleRoot) worldBubbleRoot.gameObject.SetActive(false);
        if (worldSmokeRoot) worldSmokeRoot.gameObject.SetActive(false);
    }

    void DestroyWorldBubbles()
    {
        shooterBubbles.Clear();
        smokePuffs.Clear();
        bubbleNozzleL = bubbleNozzleR = null;
        if (worldBubbleRoot)
        {
            worldBubbleRoot.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(worldBubbleRoot.gameObject);
            else DestroyImmediate(worldBubbleRoot.gameObject);
            worldBubbleRoot = null;
        }
        if (worldSmokeRoot)
        {
            worldSmokeRoot.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(worldSmokeRoot.gameObject);
            else DestroyImmediate(worldSmokeRoot.gameObject);
            worldSmokeRoot = null;
        }
    }

    public void SetPreviewCharm(string charmId)
    {
        if (previewCharmId == charmId && charmHeadMount != null) return;
        previewCharmId = charmId;
        ApplyCharms(previewCharmId);
    }

    internal void SetupCharmMounts(Transform bodyT, Transform headT, Transform abdT, float R, float hr, Vector3 ab)
    {
        if (headT)
        {
            charmHeadMount = new GameObject("charm_head_mount").transform;
            charmHeadMount.SetParent(headT, false);
            charmHeadMount.localPosition = Vector3.zero;
            charmHeadMount.localRotation = Quaternion.identity;
            charmHeadMount.localScale = new Vector3(1f / Mathf.Max(0.01f, 1.35f * hr), 1f / Mathf.Max(0.01f, 1.15f * hr), 1f / Mathf.Max(0.01f, hr));
        }
        if (abdT)
        {
            charmAbdMount = new GameObject("charm_abd_mount").transform;
            charmAbdMount.SetParent(abdT, false);
            charmAbdMount.localPosition = Vector3.zero;
            charmAbdMount.localRotation = Quaternion.identity;
            charmAbdMount.localScale = new Vector3(R / Mathf.Max(0.001f, ab.x), R / Mathf.Max(0.001f, ab.y), R / Mathf.Max(0.001f, ab.z));
        }
        if (bodyT)
        {
            charmBodyMount = new GameObject("charm_body_mount").transform;
            charmBodyMount.SetParent(bodyT, false);
            charmBodyMount.localPosition = Vector3.zero;
            charmBodyMount.localRotation = Quaternion.identity;
            charmBodyMount.localScale = Vector3.one * R;
        }
        for (int i = 0; i < charmFootMounts.Count; i++)
        {
            if (charmFootMounts[i]) charmFootMounts[i].localScale = Vector3.one * R;
        }
    }

    static void ClearCharmChildren(Transform mount)
    {
        if (!mount) return;
        for (int i = mount.childCount - 1; i >= 0; i--)
        {
            var ch = mount.GetChild(i);
            ch.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(ch.gameObject);
            else DestroyImmediate(ch.gameObject);
        }
    }

    public void ApplyCharms(string previewId = null)
    {
        whistleSegs.Clear();
        smokePuffs.Clear();
        jetFlames.Clear();
        DestroyWorldBubbles();
        minigunRotorL = minigunRotorR = null;
        wingPivotL = wingPivotR = null;
        wingType = null;
        sirenMatRed = sirenMatBlue = null;
        haloTransform = null;
        snakeTonguePivot = null;
        headFlagPivot = null;
        headFlagMat = null;
        headFlagCountry = "";

        ClearCharmChildren(charmHeadMount);
        ClearCharmChildren(charmAbdMount);
        ClearCharmChildren(charmBodyMount);
        for (int i = 0; i < charmFootMounts.Count; i++)
            ClearCharmChildren(charmFootMounts[i]);

        var active = TCCharms.ResolveActiveCharms(previewId);
        for (int i = 0; i < active.Count; i++)
            BuildCharm3D(active[i].id);
    }

    void BuildCharm3D(string id)
    {
        switch (id)
        {
            // Feet (all 6 legs)
            case "feet_mittens":  BuildAllFeet(BuildMittenFoot); break;
            case "feet_boxing":   BuildAllFeet(BuildBoxingFoot); break;
            case "feet_knitted":  BuildAllFeet(BuildKnittedFoot); break;
            case "feet_bunny":    BuildAllFeet(BuildBunnyFoot); break;

            // Head
            case "head_party":     if (charmHeadMount) BuildPartyHat(charmHeadMount); break;
            case "head_detective": if (charmHeadMount) BuildDetectiveHat(charmHeadMount); break;
            case "head_helmet":    if (charmHeadMount) BuildHeadHelmet(charmHeadMount); break;
            case "head_siren":     if (charmHeadMount) BuildPoliceSiren(charmHeadMount); break;
            case "head_cone":      if (charmHeadMount) BuildRoadCone(charmHeadMount); break;
            case "head_hair":      if (charmHeadMount) BuildGirlyHair(charmHeadMount); break;
            case "head_crown":     if (charmHeadMount) BuildRoyalCrown(charmHeadMount); break;
            case "head_halo":      if (charmHeadMount) BuildAngelHalo(charmHeadMount); break;
            case "head_flag":      if (charmHeadMount) BuildCountryFlag(charmHeadMount); break;

            // Eyes
            case "eyes_goggles":    if (charmHeadMount) BuildGoggles(charmHeadMount); break;
            case "eyes_shades":     if (charmHeadMount) BuildCoolShades(charmHeadMount); break;
            case "eyes_vr_headset": if (charmHeadMount) BuildVRHeadset(charmHeadMount); break;

            // Mouth
            case "mouth_whistle":  if (charmHeadMount) BuildPartyWhistle(charmHeadMount); break;
            case "mouth_pipe":     if (charmHeadMount) BuildSmokePipe(charmHeadMount); break;
            case "mouth_tongue":   if (charmHeadMount) BuildSnakeTongue(charmHeadMount); break;

            // Audio
            case "audio_headphones": if (charmHeadMount) BuildHeadphones(charmHeadMount); break;
            case "audio_airpods":    if (charmHeadMount) BuildAirpods(charmHeadMount); break;

            // Upper Back
            case "back_bee_wings":  if (charmBodyMount) BuildInsectWings(charmBodyMount, false); break;
            case "back_wasp_wings": if (charmBodyMount) BuildInsectWings(charmBodyMount, true); break;
            case "back_bat_wings":  if (charmBodyMount) BuildBatWings(charmBodyMount); break;
            case "side_miniguns":   if (charmBodyMount) BuildMiniguns(charmBodyMount); break;

            // Lower Back
            case "back_jetpack":   if (charmAbdMount) BuildJetpack(charmAbdMount); break;
            case "back_bubbles":   if (charmAbdMount) BuildBubbleShooters(charmAbdMount); break;
        }
    }

    static Material CharmMat(Color c, float emission = 0f, float metallic = 0.05f, float gloss = 0.65f, bool outline = true)
    {
        var m = Flat(c, null, emission, metallic, gloss);
        if (!outline && m.HasProperty("_OutlineWidth")) m.SetFloat("_OutlineWidth", 0f);
        else if (outline && m.HasProperty("_OutlineWidth")) m.SetFloat("_OutlineWidth", 1.1f);
        return m;
    }

    static GameObject CustomMesh(Mesh mesh, Transform parent, Vector3 pos, Vector3 scale, Material mat, Quaternion? rot = null, string name = "part")
    {
        var g = new GameObject(name);
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localScale = scale;
        if (rot.HasValue) g.transform.localRotation = rot.Value;
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = g.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return g;
    }

    // ==================== FEET (6 LEGS) ====================
    void BuildAllFeet(System.Action<Transform, int> perFoot)
    {
        for (int i = 0; i < charmFootMounts.Count; i++)
        {
            if (!charmFootMounts[i]) continue;
            var root = new GameObject("foot_charm_" + i).transform;
            root.SetParent(charmFootMounts[i], false);
            perFoot(root, i);
        }
    }

    static void BuildMittenFoot(Transform p, int idx)
    {
        var red = CharmMat(new Color(0.88f, 0.16f, 0.18f));
        var cuff = CharmMat(new Color(0.98f, 0.95f, 0.90f));
        var cuffRing = Part(PrimitiveType.Cylinder, p, new Vector3(0f, 0.04f, -0.04f), new Vector3(0.22f, 0.055f, 0.22f), cuff, Quaternion.Euler(45f, 0f, 0f));
        cuffRing.name = "mitten_cuff";
        Part(PrimitiveType.Sphere, p, new Vector3(0f, -0.02f, 0.09f), new Vector3(0.24f, 0.20f, 0.30f), red);
        float thumbX = idx < 3 ? 0.11f : -0.11f;
        Part(PrimitiveType.Sphere, p, new Vector3(thumbX, 0.01f, 0.05f), new Vector3(0.11f, 0.11f, 0.15f), red);
    }

    static void BuildBoxingFoot(Transform p, int idx)
    {
        var gloveRed = CharmMat(new Color(0.82f, 0.08f, 0.12f), 0.04f, 0.15f, 0.88f);
        var wrap = CharmMat(new Color(0.96f, 0.96f, 0.96f));
        Part(PrimitiveType.Cylinder, p, new Vector3(0f, 0.05f, -0.05f), new Vector3(0.21f, 0.07f, 0.21f), wrap, Quaternion.Euler(45f, 0f, 0f));
        Part(PrimitiveType.Sphere, p, new Vector3(0f, -0.01f, 0.11f), new Vector3(0.32f, 0.28f, 0.36f), gloveRed);
        float thumbX = idx < 3 ? 0.14f : -0.14f;
        Part(PrimitiveType.Sphere, p, new Vector3(thumbX, 0.01f, 0.09f), new Vector3(0.14f, 0.14f, 0.20f), gloveRed);
        // Glossy stripe label on wrist
        var stripe = CharmMat(new Color(0.12f, 0.12f, 0.16f));
        Part(PrimitiveType.Cube, p, new Vector3(0f, 0.11f, -0.02f), new Vector3(0.14f, 0.03f, 0.09f), stripe, Quaternion.Euler(45f, 0f, 0f));
    }

    static void BuildKnittedFoot(Transform p, int idx)
    {
        var knitTeal = CharmMat(new Color(0.16f, 0.62f, 0.58f));
        var oat = CharmMat(new Color(0.95f, 0.89f, 0.78f));
        var pom = CharmMat(new Color(0.92f, 0.30f, 0.28f));
        Part(PrimitiveType.Cylinder, p, new Vector3(0f, 0.05f, -0.05f), new Vector3(0.24f, 0.065f, 0.24f), oat, Quaternion.Euler(45f, 0f, 0f));
        Part(PrimitiveType.Sphere, p, new Vector3(0f, -0.02f, 0.09f), new Vector3(0.25f, 0.21f, 0.32f), knitTeal);
        // Knitted horizontal stripe + thumb
        Part(PrimitiveType.Cylinder, p, new Vector3(0f, 0.0f, 0.07f), new Vector3(0.255f, 0.03f, 0.255f), oat, Quaternion.Euler(70f, 0f, 0f));
        float thumbX = idx < 3 ? 0.11f : -0.11f;
        Part(PrimitiveType.Sphere, p, new Vector3(thumbX, 0.01f, 0.06f), new Vector3(0.11f, 0.10f, 0.15f), knitTeal);
        Part(PrimitiveType.Sphere, p, new Vector3(0f, 0.14f, -0.02f), new Vector3(0.09f, 0.09f, 0.09f), pom);
    }

    static void BuildBunnyFoot(Transform p, int idx)
    {
        var pink = CharmMat(new Color(0.98f, 0.62f, 0.76f));
        var inner = CharmMat(new Color(0.99f, 0.90f, 0.94f));
        var nose = CharmMat(new Color(0.92f, 0.22f, 0.42f));
        Part(PrimitiveType.Sphere, p, new Vector3(0f, -0.02f, 0.08f), new Vector3(0.27f, 0.21f, 0.34f), pink);
        Part(PrimitiveType.Sphere, p, new Vector3(0f, -0.01f, 0.25f), new Vector3(0.08f, 0.07f, 0.07f), nose);
        for (int e = -1; e <= 1; e += 2)
        {
            var ear = Part(PrimitiveType.Capsule, p, new Vector3(0.07f * e, 0.13f, 0.03f), new Vector3(0.08f, 0.14f, 0.045f), pink, Quaternion.Euler(-22f, 0f, -14f * e)).transform;
            Part(PrimitiveType.Capsule, ear, new Vector3(0f, 0f, 0.22f), new Vector3(0.55f, 0.70f, 0.40f), inner);
        }
    }

    // ==================== HEAD ====================
    static void BuildPartyHat(Transform mount)
    {
        if (!cone) cone = MakeCone();
        var partyRoot = new GameObject("party_hat").transform;
        partyRoot.SetParent(mount, false);
        partyRoot.localPosition = new Vector3(0f, 0.34f, 0.03f);
        partyRoot.localRotation = Quaternion.Euler(-12f, 0f, 8f);

        var magenta = CharmMat(new Color(0.94f, 0.22f, 0.54f));
        var yellow = CharmMat(new Color(1.0f, 0.82f, 0.14f), 0.08f);
        var cyan = CharmMat(new Color(0.18f, 0.80f, 0.96f));
        var cream = CharmMat(new Color(0.98f, 0.96f, 0.90f));

        CustomMesh(cone, partyRoot, Vector3.zero, new Vector3(0.46f, 0.62f, 0.46f), magenta, null, "cone_body");
        // Striped bands & pom-pom
        CustomMesh(MakeRingMesh(0.42f, 0.07f), partyRoot, new Vector3(0f, 0.03f, 0f), Vector3.one, yellow, Quaternion.identity, "brim_ring");
        Part(PrimitiveType.Sphere, partyRoot, new Vector3(0.12f, 0.22f, 0.12f), Vector3.one * 0.07f, cyan);
        Part(PrimitiveType.Sphere, partyRoot, new Vector3(-0.11f, 0.28f, 0.10f), Vector3.one * 0.07f, yellow);
        Part(PrimitiveType.Sphere, partyRoot, new Vector3(0.02f, 0.36f, -0.11f), Vector3.one * 0.07f, cyan);
        Part(PrimitiveType.Sphere, partyRoot, new Vector3(0f, 0.64f, 0f), Vector3.one * 0.16f, cream);
    }

    static void BuildDetectiveHat(Transform mount)
    {
        var detRoot = new GameObject("detective_hat").transform;
        detRoot.SetParent(mount, false);
        detRoot.localPosition = new Vector3(0f, 0.34f, 0.02f);
        detRoot.localRotation = Quaternion.Euler(-6f, 0f, 0f);

        var tweed = CharmMat(new Color(0.48f, 0.32f, 0.20f));
        var darkTrim = CharmMat(new Color(0.24f, 0.15f, 0.09f));
        var ribbon = CharmMat(new Color(0.18f, 0.12f, 0.08f));

        // Crown dome
        Part(PrimitiveType.Sphere, detRoot, new Vector3(0f, 0.06f, 0f), new Vector3(0.62f, 0.34f, 0.66f), tweed);
        Part(PrimitiveType.Cylinder, detRoot, new Vector3(0f, 0.01f, 0f), new Vector3(0.64f, 0.04f, 0.68f), ribbon);
        // Signature deerstalker front AND rear visors
        Part(PrimitiveType.Sphere, detRoot, new Vector3(0f, -0.02f, 0.34f), new Vector3(0.50f, 0.06f, 0.28f), darkTrim, Quaternion.Euler(14f, 0f, 0f));
        Part(PrimitiveType.Sphere, detRoot, new Vector3(0f, -0.02f, -0.34f), new Vector3(0.46f, 0.06f, 0.24f), darkTrim, Quaternion.Euler(-16f, 0f, 0f));
        // Side ear flaps tied up at crown
        for (int e = -1; e <= 1; e += 2)
            Part(PrimitiveType.Capsule, detRoot, new Vector3(0.32f * e, 0.08f, 0f), new Vector3(0.08f, 0.14f, 0.18f), darkTrim, Quaternion.Euler(0f, 0f, -20f * e));
        Part(PrimitiveType.Sphere, detRoot, new Vector3(0f, 0.24f, 0f), new Vector3(0.10f, 0.06f, 0.10f), darkTrim);
    }

    static void BuildHeadHelmet(Transform mount)
    {
        var helRoot = new GameObject("head_helmet").transform;
        helRoot.SetParent(mount, false);
        helRoot.localPosition = new Vector3(0f, 0.16f, 0.01f);

        var shell = CharmMat(new Color(0.14f, 0.50f, 0.94f), 0.04f, 0.35f, 0.90f);
        var stripe = CharmMat(new Color(0.98f, 0.98f, 1.0f));
        var visor = CharmMat(new Color(0.08f, 0.12f, 0.18f), 0.08f, 0.6f, 0.98f);

        // Main shell sitting snugly on top/back half of head
        Part(PrimitiveType.Sphere, helRoot, new Vector3(0f, 0.08f, -0.03f), new Vector3(0.94f, 0.72f, 0.80f), shell);
        // Center racing stripe
        Part(PrimitiveType.Sphere, helRoot, new Vector3(0f, 0.12f, -0.03f), new Vector3(0.16f, 0.70f, 0.82f), stripe);
        // Front peak visor brow
        Part(PrimitiveType.Cube, helRoot, new Vector3(0f, 0.11f, 0.33f), new Vector3(0.62f, 0.10f, 0.22f), visor, Quaternion.Euler(14f, 0f, 0f));
    }

    void BuildPoliceSiren(Transform mount)
    {
        var sRoot = new GameObject("police_siren").transform;
        sRoot.SetParent(mount, false);
        sRoot.localPosition = new Vector3(0f, 0.36f, 0.02f);

        var chrome = CharmMat(new Color(0.75f, 0.80f, 0.86f), 0f, 0.85f, 0.95f);
        sirenMatRed = new Material(CharmMat(new Color(0.98f, 0.12f, 0.14f), 0.7f, 0.1f, 0.95f));
        sirenMatBlue = new Material(CharmMat(new Color(0.12f, 0.45f, 1.0f), 0.7f, 0.1f, 0.95f));

        Part(PrimitiveType.Cube, sRoot, Vector3.zero, new Vector3(0.58f, 0.08f, 0.22f), chrome);
        Part(PrimitiveType.Cube, sRoot, new Vector3(0f, 0.08f, 0f), new Vector3(0.10f, 0.14f, 0.18f), chrome);
        Part(PrimitiveType.Capsule, sRoot, new Vector3(-0.18f, 0.10f, 0f), new Vector3(0.18f, 0.11f, 0.18f), sirenMatRed);
        Part(PrimitiveType.Capsule, sRoot, new Vector3(0.18f, 0.10f, 0f), new Vector3(0.18f, 0.11f, 0.18f), sirenMatBlue);
    }

    static void BuildRoadCone(Transform mount)
    {
        if (!cone) cone = MakeCone();
        var cRoot = new GameObject("road_cone").transform;
        cRoot.SetParent(mount, false);
        cRoot.localPosition = new Vector3(0f, 0.33f, 0.01f);
        cRoot.localRotation = Quaternion.Euler(-8f, 0f, -6f);

        var orange = CharmMat(new Color(1.0f, 0.40f, 0.04f));
        var white = CharmMat(new Color(0.98f, 0.98f, 0.98f));

        Part(PrimitiveType.Cube, cRoot, new Vector3(0f, 0.02f, 0f), new Vector3(0.54f, 0.06f, 0.54f), orange);
        CustomMesh(cone, cRoot, new Vector3(0f, 0.04f, 0f), new Vector3(0.44f, 0.62f, 0.44f), orange, null, "cone_spire");
        // Two crisp reflective white bands around cone
        Part(PrimitiveType.Cylinder, cRoot, new Vector3(0f, 0.24f, 0f), new Vector3(0.305f, 0.055f, 0.305f), white);
        Part(PrimitiveType.Cylinder, cRoot, new Vector3(0f, 0.42f, 0f), new Vector3(0.18f, 0.045f, 0.18f), white);
    }

    static void BuildGirlyHair(Transform mount)
    {
        var hRoot = new GameObject("girly_hair").transform;
        hRoot.SetParent(mount, false);
        hRoot.localPosition = new Vector3(0f, 0.18f, 0.01f);

        var blonde = CharmMat(new Color(0.98f, 0.80f, 0.26f));
        var bowPink = CharmMat(new Color(0.98f, 0.24f, 0.58f));

        // Top crown bangs + parting
        Part(PrimitiveType.Sphere, hRoot, new Vector3(-0.14f, 0.18f, 0.14f), new Vector3(0.44f, 0.22f, 0.44f), blonde, Quaternion.Euler(14f, 0f, 18f));
        Part(PrimitiveType.Sphere, hRoot, new Vector3(0.14f, 0.18f, 0.14f), new Vector3(0.44f, 0.22f, 0.44f), blonde, Quaternion.Euler(14f, 0f, -18f));
        Part(PrimitiveType.Sphere, hRoot, new Vector3(0f, 0.20f, -0.06f), new Vector3(0.76f, 0.24f, 0.56f), blonde);

        // Twin fluffy pigtails + cute pink bows
        for (int e = -1; e <= 1; e += 2)
        {
            Part(PrimitiveType.Sphere, hRoot, new Vector3(0.42f * e, 0.14f, -0.04f), Vector3.one * 0.13f, bowPink);
            Part(PrimitiveType.Sphere, hRoot, new Vector3(0.45f * e, 0.20f, -0.04f), new Vector3(0.12f, 0.08f, 0.08f), bowPink, Quaternion.Euler(0, 0, -25f * e));
            Part(PrimitiveType.Capsule, hRoot, new Vector3(0.56f * e, -0.02f, -0.06f), new Vector3(0.24f, 0.26f, 0.24f), blonde, Quaternion.Euler(0f, 0f, 22f * e));
            Part(PrimitiveType.Sphere, hRoot, new Vector3(0.62f * e, -0.22f, -0.06f), new Vector3(0.20f, 0.20f, 0.20f), blonde);
        }
    }

    static void BuildRoyalCrown(Transform mount)
    {
        if (!cone) cone = MakeCone();
        var crRoot = new GameObject("royal_crown").transform;
        crRoot.SetParent(mount, false);
        crRoot.localPosition = new Vector3(0f, 0.35f, 0.04f);

        var gold = CharmMat(new Color(0.98f, 0.78f, 0.12f), 0.15f, 0.85f, 0.96f);
        var ruby = CharmMat(new Color(0.96f, 0.14f, 0.26f), 0.35f, 0.3f, 0.95f);
        var sapphire = CharmMat(new Color(0.14f, 0.56f, 1.0f), 0.35f, 0.3f, 0.95f);

        CustomMesh(MakeRingMesh(0.42f, 0.08f), crRoot, new Vector3(0f, 0.03f, 0f), Vector3.one, gold, Quaternion.identity, "crown_band");
        const int points = 5;
        for (int k = 0; k < points; k++)
        {
            float a = (k / (float)points) * Mathf.PI * 2f;
            float rx = Mathf.Sin(a) * 0.20f;
            float rz = Mathf.Cos(a) * 0.20f;
            var pt = CustomMesh(cone, crRoot, new Vector3(rx, 0.05f, rz), new Vector3(0.16f, 0.26f, 0.16f), gold, Quaternion.Euler(Mathf.Cos(a) * 14f, 0f, -Mathf.Sin(a) * 14f), "pt_" + k);
            Part(PrimitiveType.Sphere, pt.transform, new Vector3(0f, 0.95f, 0f), new Vector3(0.45f, 0.28f, 0.45f), (k % 2 == 0) ? ruby : sapphire);
        }
        Part(PrimitiveType.Sphere, crRoot, new Vector3(0f, 0.04f, 0.24f), new Vector3(0.10f, 0.10f, 0.07f), ruby);
    }

    void BuildAngelHalo(Transform mount)
    {
        var hRoot = new GameObject("angel_halo").transform;
        hRoot.SetParent(mount, false);
        hRoot.localPosition = new Vector3(0f, 0.58f, 0.02f);
        haloTransform = hRoot;
        haloBasePos = hRoot.localPosition;

        var glowGold = CharmMat(new Color(1.0f, 0.88f, 0.28f), 0.55f, 0.7f, 0.95f);
        CustomMesh(MakeRingMesh(0.54f, 0.09f), hRoot, Vector3.zero, Vector3.one, glowGold, Quaternion.Euler(8f, 0f, 0f), "halo_ring");
    }

    void BuildCountryFlag(Transform mount)
    {
        var fRoot = new GameObject("country_flag").transform;
        fRoot.SetParent(mount, false);
        fRoot.localPosition = new Vector3(0.05f, 0.34f, 0.02f);
        fRoot.localRotation = Quaternion.Euler(-8f, -34f, -7f);

        var capMat = CharmMat(new Color(0.32f, 0.20f, 0.12f));
        var stickMat = CharmMat(new Color(0.92f, 0.84f, 0.68f), 0f, 0.05f, 0.70f);
        var goldMat = CharmMat(new Color(0.98f, 0.80f, 0.16f), 0.10f, 0.82f, 0.94f);

        // Small mounting cap, stick, and golden finial
        Part(PrimitiveType.Cylinder, fRoot, new Vector3(0f, -0.01f, 0f), new Vector3(0.13f, 0.03f, 0.13f), capMat);
        Part(PrimitiveType.Cylinder, fRoot, new Vector3(0f, 0.24f, 0f), new Vector3(0.036f, 0.25f, 0.036f), stickMat);
        Part(PrimitiveType.Sphere, fRoot, new Vector3(0f, 0.50f, 0f), Vector3.one * 0.082f, goldMat);

        // Flag cloth material textured with the player's country flag
        var sh = Shader.Find("TallCrawl/SpiderPreBaked") ?? Shader.Find("Mobile/Diffuse");
        headFlagMat = new Material(sh);
        headFlagMat.color = Color.white;
        headFlagMat.mainTexture = MakeFallbackFlagTex();
        if (headFlagMat.HasProperty("_Brightness")) headFlagMat.SetFloat("_Brightness", 1.15f);
        if (headFlagMat.HasProperty("_CelIntensity")) headFlagMat.SetFloat("_CelIntensity", 0.14f);
        if (headFlagMat.HasProperty("_ShadowDull")) headFlagMat.SetFloat("_ShadowDull", 0.68f);
        if (headFlagMat.HasProperty("_OutlineColor")) headFlagMat.SetColor("_OutlineColor", new Color(0.12f, 0.08f, 0.10f, 1f));
        if (headFlagMat.HasProperty("_OutlineWidth")) headFlagMat.SetFloat("_OutlineWidth", 1.0f);
        if (headFlagMat.HasProperty("_EdgeThreshold")) headFlagMat.SetFloat("_EdgeThreshold", 0f);

        headFlagPivot = new GameObject("flag_cloth_pivot").transform;
        headFlagPivot.SetParent(fRoot, false);
        headFlagPivot.localPosition = new Vector3(0.014f, 0.34f, 0f);
        headFlagPivot.localRotation = Quaternion.identity;
        headFlagRest = headFlagPivot.localRotation;

        CustomMesh(MakeWavyFlagMesh(0.44f, 0.28f, 0.022f), headFlagPivot, Vector3.zero, Vector3.one, headFlagMat, null, "flag_cloth");
        SyncCountryFlagTexture();
    }

    void SyncCountryFlagTexture()
    {
        if (!headFlagMat) return;
        string cc = CountryCatalog.Normalize(LeaderboardProfile.CountryCode);
        if (string.IsNullOrEmpty(cc)) cc = CountryCatalog.DetectOffline();
        if (string.IsNullOrEmpty(cc) || cc == headFlagCountry) return;

        headFlagCountry = cc;
        var targetMat = headFlagMat;
        var cached = CountryCatalog.TryGetCachedFlag(cc);
        if (cached != null)
        {
            targetMat.mainTexture = cached;
            return;
        }

        if (Application.isPlaying)
        {
            CountryCatalog.LoadFlag(cc, tex =>
            {
                if (tex && targetMat) targetMat.mainTexture = tex;
            });
        }
    }

    static Texture2D MakeFallbackFlagTex()
    {
        if (_fallbackFlagTex) return _fallbackFlagTex;
        const int W = 48, H = 32;
        var t = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color[W * H];
        Color top = new Color(0.14f, 0.45f, 0.92f), mid = new Color(0.97f, 0.97f, 0.95f), bot = new Color(0.90f, 0.22f, 0.26f);
        for (int y = 0; y < H; y++)
        {
            Color row = y > H * 2 / 3 ? top : (y > H / 3 ? mid : bot);
            for (int x = 0; x < W; x++) px[y * W + x] = row;
        }
        t.SetPixels(px);
        t.Apply(false, false);
        _fallbackFlagTex = t;
        return _fallbackFlagTex;
    }

    // ==================== EYES ====================
    static void BuildGoggles(Transform mount)
    {
        var gRoot = new GameObject("goggles").transform;
        gRoot.SetParent(mount, false);
        gRoot.localPosition = new Vector3(0f, 0.06f, 0.39f);

        var brass = CharmMat(new Color(0.66f, 0.45f, 0.18f), 0f, 0.65f, 0.85f);
        var lens = CharmMat(new Color(0.22f, 0.88f, 0.98f), 0.28f, 0.4f, 0.98f);
        var strap = CharmMat(new Color(0.24f, 0.14f, 0.09f));

        for (int e = -1; e <= 1; e += 2)
        {
            float yaw = 20f * e;
            var g = new GameObject(e < 0 ? "goggle_L" : "goggle_R").transform;
            g.SetParent(gRoot, false);
            g.localPosition = new Vector3(0.18f * e, 0.01f, 0.02f);
            g.localRotation = Quaternion.Euler(-8f, yaw, 0f);
            Part(PrimitiveType.Cylinder, g, Vector3.zero, new Vector3(0.28f, 0.07f, 0.28f), brass, Quaternion.Euler(90f, 0f, 0f));
            Part(PrimitiveType.Sphere, g, new Vector3(0f, 0f, 0.05f), new Vector3(0.22f, 0.22f, 0.08f), lens);
        }
        Part(PrimitiveType.Cube, gRoot, new Vector3(0f, 0.02f, 0.04f), new Vector3(0.14f, 0.05f, 0.06f), brass);
        // Side headband strap wrapping back around head
        Part(PrimitiveType.Cylinder, gRoot, new Vector3(0f, 0.01f, -0.39f), new Vector3(0.88f, 0.05f, 0.64f), strap);
    }

    static void BuildCoolShades(Transform mount)
    {
        var sRoot = new GameObject("cool_shades").transform;
        sRoot.SetParent(mount, false);
        // Positioned forward of the protruding eyes & pupils (eye front ~0.43R) so eyes never clip through lenses
        sRoot.localPosition = new Vector3(0f, 0.06f, 0.46f);

        var frame = CharmMat(new Color(0.08f, 0.09f, 0.12f), 0.05f, 0.5f, 0.96f);
        var sheen = CharmMat(new Color(0.26f, 0.72f, 0.94f), 0.15f, 0.7f, 0.98f, false);

        for (int e = -1; e <= 1; e += 2)
        {
            var l = Part(PrimitiveType.Cube, sRoot, new Vector3(0.19f * e, 0f, 0.02f), new Vector3(0.28f, 0.18f, 0.05f), frame, Quaternion.Euler(0f, 14f * e, -4f * e));
            Part(PrimitiveType.Cube, l.transform, new Vector3(0.10f, 0.15f, 0.36f), new Vector3(0.55f, 0.22f, 0.35f), sheen);
            // Temple arms reaching neatly back to the head sides
            Part(PrimitiveType.Cube, sRoot, new Vector3(0.41f * e, 0.03f, -0.24f), new Vector3(0.04f, 0.045f, 0.52f), frame, Quaternion.Euler(0f, -6f * e, 0f));
        }
        Part(PrimitiveType.Cube, sRoot, new Vector3(0f, 0.04f, 0.05f), new Vector3(0.70f, 0.05f, 0.05f), frame);
    }

    static Mesh _vrShellMesh, _vrFoamMesh, _vrRimMesh, _vrVisorMesh, _vrVisorRingMesh, _vrSheenWideMesh, _vrSheenThinMesh, _vrStrapMesh, _vrArmMesh;

    static Vector2 VRGoggleContour(float t, float rx, float ry, float noseDepth, float cheekDrop)
    {
        float ct = Mathf.Cos(t);
        float st = Mathf.Sin(t);
        float p = 0.68f;
        float x = Mathf.Sign(ct) * Mathf.Pow(Mathf.Abs(ct), p) * rx;
        float y = Mathf.Sign(st) * Mathf.Pow(Mathf.Abs(st), p) * ry;
        if (st < 0f)
        {
            float nx = x / Mathf.Max(0.01f, rx);
            float nose = Mathf.Exp(-(nx * nx) / 0.11f);
            y += nose * noseDepth * (-st);
            float lobe = Mathf.Exp(-((Mathf.Abs(nx) - 0.54f) * (Mathf.Abs(nx) - 0.54f)) / 0.095f);
            y -= lobe * cheekDrop * (-st);
        }
        else
        {
            float nx = x / Mathf.Max(0.01f, rx);
            y += (1f - nx * nx) * ry * 0.08f * st;
        }
        return new Vector2(x, y);
    }

    static float VRShellDome(float x, float y, float shellRx, float shellRy, float domeAmp)
    {
        float r2 = (x * x) / (shellRx * shellRx * 1.15f) + (y * y) / (shellRy * shellRy * 1.25f);
        return domeAmp * Mathf.Clamp01(1f - r2);
    }

    static Vector3 VRBend(Vector3 p, float bendR, float frontDome = 0f)
    {
        float a = p.x / bendR;
        float r = bendR + p.z + frontDome;
        return new Vector3(Mathf.Sin(a) * r, p.y, Mathf.Cos(a) * r - bendR);
    }

    static Vector3 VRSurfacePoint(float x, float y, float zBase, float zExtra, float bendR, float shellRx, float shellRy, float domeAmp)
    {
        float d = VRShellDome(x, y, shellRx, shellRy, domeAmp);
        return VRBend(new Vector3(x, y, zBase + zExtra), bendR, d);
    }

    static Mesh BuildVRBodyMesh(float rx, float ry, float noseDepth, float cheekDrop, float zBack, float zFront, float bendR, float domeAmp, bool closeFront, bool closeBack, int segs = 64)
    {
        float zMid = (zBack + zFront) * 0.5f;
        float len = zFront - zBack;
        var rings = new (float s, float z, float d)[]
        {
            (0.86f, zBack, 0f),
            (0.97f, zBack + len * 0.14f, 0f),
            (1.00f, zMid, domeAmp * 0.25f),
            (0.985f, zFront - len * 0.16f, domeAmp * 0.65f),
            (0.93f, zFront - len * 0.04f, domeAmp * 0.90f),
            (0.89f, zFront, domeAmp)
        };

        var verts = new List<Vector3>();
        var tris = new List<int>();
        int ringCount = rings.Length;
        int stride = segs + 1;

        for (int ri = 0; ri < ringCount; ri++)
        {
            float sc = rings[ri].s;
            float z = rings[ri].z;
            float dScale = rings[ri].d;
            for (int si = 0; si <= segs; si++)
            {
                float t = (si / (float)segs) * Mathf.PI * 2f;
                Vector2 c = VRGoggleContour(t, rx * sc, ry * sc, noseDepth * sc, cheekDrop * sc);
                float d = VRShellDome(c.x, c.y, rx, ry, dScale);
                verts.Add(VRBend(new Vector3(c.x, c.y, z), bendR, d));
            }
        }

        for (int ri = 0; ri < ringCount - 1; ri++)
        {
            int rowA = ri * stride;
            int rowB = (ri + 1) * stride;
            for (int si = 0; si < segs; si++)
            {
                int a = rowA + si, b = rowA + si + 1;
                int c = rowB + si, d = rowB + si + 1;
                tris.Add(a); tris.Add(b); tris.Add(c);
                tris.Add(b); tris.Add(d); tris.Add(c);
            }
        }

        if (closeFront)
        {
            // Subdivide front face into 3 concentric rings so the curved cylinder + dome stays smooth
            int innerRings = 3;
            int prevRow = (ringCount - 1) * stride;
            for (int ir = 1; ir <= innerRings; ir++)
            {
                float frac = 1f - ir / (float)(innerRings + 1);
                float sc = 0.89f * frac;
                int curRow = verts.Count;
                for (int si = 0; si <= segs; si++)
                {
                    float t = (si / (float)segs) * Mathf.PI * 2f;
                    Vector2 c = VRGoggleContour(t, rx * sc, ry * sc, noseDepth * sc, cheekDrop * sc);
                    float d = VRShellDome(c.x, c.y, rx, ry, domeAmp);
                    verts.Add(VRBend(new Vector3(c.x, c.y, zFront), bendR, d));
                }
                for (int si = 0; si < segs; si++)
                {
                    int a = prevRow + si, b = prevRow + si + 1;
                    int c = curRow + si, d = curRow + si + 1;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
                prevRow = curRow;
            }
            int center = verts.Count;
            verts.Add(VRSurfacePoint(0f, 0.01f, zFront, 0f, bendR, rx, ry, domeAmp));
            for (int si = 0; si < segs; si++)
            {
                tris.Add(center);
                tris.Add(prevRow + si);
                tris.Add(prevRow + si + 1);
            }
        }

        if (closeBack)
        {
            int center = verts.Count;
            verts.Add(VRBend(new Vector3(0f, 0.01f, zBack), bendR, 0f));
            for (int si = 0; si < segs; si++)
            {
                tris.Add(center);
                tris.Add(si + 1);
                tris.Add(si);
            }
        }

        var m = new Mesh { name = "VRBodyMesh" };
        m.SetVertices(verts);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    static Mesh BuildVRContourRingMesh(float rx, float ry, float noseDepth, float cheekDrop, float thickness, float zFront, float zExtra, float bendR, float shellRx, float shellRy, float domeAmp, int segs = 64)
    {
        var verts = new List<Vector3>();
        var tris = new List<int>();
        for (int i = 0; i <= segs; i++)
        {
            float t = (i / (float)segs) * Mathf.PI * 2f;
            Vector2 outer = VRGoggleContour(t, rx, ry, noseDepth, cheekDrop);
            float scaleIn = 1f - thickness;
            Vector2 inner = VRGoggleContour(t, rx * scaleIn, ry * scaleIn, noseDepth * scaleIn, cheekDrop * scaleIn);
            verts.Add(VRSurfacePoint(outer.x, outer.y, zFront, zExtra, bendR, shellRx, shellRy, domeAmp));
            verts.Add(VRSurfacePoint(inner.x, inner.y, zFront, zExtra, bendR, shellRx, shellRy, domeAmp));
        }
        for (int i = 0; i < segs; i++)
        {
            int a = i * 2, b = a + 1, c = a + 2, d = a + 3;
            tris.Add(a); tris.Add(c); tris.Add(b);
            tris.Add(b); tris.Add(c); tris.Add(d);
        }
        var m = new Mesh { name = "VRRimMesh" };
        m.SetVertices(verts);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // Subdivided rounded-stadium strip that hugs the EXACT curved dome surface (zero poke-through!)
    static Mesh BuildVRCurvedVisorMesh(float hw, float hh, float yCenter, float zFront, float zExtra, float bendR, float shellRx, float shellRy, float domeAmp, int cols = 28, int rows = 8)
    {
        var verts = new List<Vector3>();
        var tris = new List<int>();
        float cornerR = Mathf.Min(hw, hh);
        float straightX = Mathf.Max(0.001f, hw - cornerR);

        for (int r = 0; r <= rows; r++)
        {
            float vr = r / (float)rows; // 0 bottom .. 1 top
            float ly = Mathf.Lerp(-hh, hh, vr);
            // Half-width shrinks cleanly along semicircular rounded ends
            float cap = Mathf.Sqrt(Mathf.Max(0f, 1f - (ly * ly) / Mathf.Max(1e-5f, cornerR * cornerR)));
            float rowHW = straightX + cornerR * cap;

            for (int c = 0; c <= cols; c++)
            {
                float uc = c / (float)cols;
                float lx = Mathf.Lerp(-rowHW, rowHW, uc);
                // Very slight upward bow matching the goggles top arch
                float bow = (1f - (lx / hw) * (lx / hw)) * hh * 0.14f;
                verts.Add(VRSurfacePoint(lx, yCenter + ly + bow, zFront, zExtra, bendR, shellRx, shellRy, domeAmp));
            }
        }

        int stride = cols + 1;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                int a = r * stride + c;
                int b = a + 1;
                int d = (r + 1) * stride + c;
                int e = d + 1;
                // Cross(b - a, d - a) = (+X) x (+Y) = +Z (outward front)
                tris.Add(a); tris.Add(b); tris.Add(d);
                tris.Add(b); tris.Add(e); tris.Add(d);
            }
        }

        var m = new Mesh { name = "VRCurvedVisor" };
        m.SetVertices(verts);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    // Slanted glossy reflection stripe conforming cleanly onto the curved visor
    static Mesh BuildVRCurvedSheenMesh(float xCenter, float halfW, float hh, float yCenter, float skew, float zFront, float zExtra, float bendR, float shellRx, float shellRy, float domeAmp, int rows = 8)
    {
        var verts = new List<Vector3>();
        var tris = new List<int>();
        for (int r = 0; r <= rows; r++)
        {
            float vr = r / (float)rows;
            float ly = Mathf.Lerp(-hh * 0.90f, hh * 0.90f, vr);
            float sx = xCenter + ly * skew;
            float bowL = (1f - ((sx - halfW) / 0.30f) * ((sx - halfW) / 0.30f)) * hh * 0.14f;
            float bowR = (1f - ((sx + halfW) / 0.30f) * ((sx + halfW) / 0.30f)) * hh * 0.14f;
            verts.Add(VRSurfacePoint(sx - halfW, yCenter + ly + bowL, zFront, zExtra, bendR, shellRx, shellRy, domeAmp));
            verts.Add(VRSurfacePoint(sx + halfW, yCenter + ly + bowR, zFront, zExtra, bendR, shellRx, shellRy, domeAmp));
        }
        for (int r = 0; r < rows; r++)
        {
            int a = r * 2, b = a + 1, c = a + 2, d = a + 3;
            tris.Add(a); tris.Add(b); tris.Add(c);
            tris.Add(b); tris.Add(d); tris.Add(c);
        }
        var m = new Mesh { name = "VRSheen" };
        m.SetVertices(verts);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    static Mesh BuildVRHeadStrapMesh(float rx, float rz, float halfH, float thickness, float zCenter, int segs = 40)
    {
        var verts = new List<Vector3>();
        var tris = new List<int>();
        float startA = -10f * Mathf.Deg2Rad;
        float endA = 190f * Mathf.Deg2Rad;
        for (int i = 0; i <= segs; i++)
        {
            float t = i / (float)segs;
            float ang = Mathf.Lerp(startA, endA, t);
            float cx = Mathf.Cos(ang);
            float cz = -Mathf.Sin(ang);
            float h = halfH * Mathf.Lerp(0.82f, 1.08f, Mathf.Sin(t * Mathf.PI));
            Vector3 pOut = new Vector3(cx * (rx + thickness), 0f, zCenter + cz * (rz + thickness));
            Vector3 pIn  = new Vector3(cx * rx, 0f, zCenter + cz * rz);
            verts.Add(pOut + new Vector3(0f,  h, 0f));
            verts.Add(pOut + new Vector3(0f, -h, 0f));
            verts.Add(pIn  + new Vector3(0f,  h, 0f));
            verts.Add(pIn  + new Vector3(0f, -h, 0f));
        }
        for (int i = 0; i < segs; i++)
        {
            int a = i * 4, b = (i + 1) * 4;
            tris.Add(a + 0); tris.Add(a + 1); tris.Add(b + 0);
            tris.Add(a + 1); tris.Add(b + 1); tris.Add(b + 0);
            tris.Add(a + 2); tris.Add(b + 2); tris.Add(a + 3);
            tris.Add(a + 3); tris.Add(b + 2); tris.Add(b + 3);
            tris.Add(a + 0); tris.Add(b + 0); tris.Add(a + 2);
            tris.Add(a + 2); tris.Add(b + 0); tris.Add(b + 2);
            tris.Add(a + 1); tris.Add(a + 3); tris.Add(b + 1);
            tris.Add(a + 3); tris.Add(b + 3); tris.Add(b + 1);
        }
        var m = new Mesh { name = "VRStrapMesh" };
        m.SetVertices(verts);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    static Mesh BuildVRArmMesh(float len, float halfH, float thickness, int cornerSegs = 8)
    {
        var pts = new List<Vector2>();
        float ix = Mathf.Max(0.01f, len * 0.5f - halfH);
        Vector2[] centers = { new Vector2(ix, 0f), new Vector2(-ix, 0f) };
        float[] start = { -90f, 90f };
        for (int c = 0; c < 2; c++)
            for (int s = 0; s <= cornerSegs; s++)
            {
                float a = (start[c] + 180f * s / cornerSegs) * Mathf.Deg2Rad;
                pts.Add(new Vector2(centers[c].x + Mathf.Cos(a) * halfH, centers[c].y + Mathf.Sin(a) * halfH));
            }

        var verts = new List<Vector3>();
        var tris = new List<int>();
        int n = pts.Count;
        verts.Add(new Vector3(thickness * 0.5f, 0f, 0f));
        verts.Add(new Vector3(-thickness * 0.5f, 0f, 0f));
        for (int i = 0; i < n; i++)
        {
            verts.Add(new Vector3(thickness * 0.5f, pts[i].y, pts[i].x));
            verts.Add(new Vector3(-thickness * 0.5f, pts[i].y, pts[i].x));
        }
        for (int i = 0; i < n; i++)
        {
            int next = (i + 1) % n;
            int f0 = 2 + i * 2, b0 = f0 + 1;
            int f1 = 2 + next * 2, b1 = f1 + 1;
            tris.Add(0); tris.Add(f1); tris.Add(f0);
            tris.Add(1); tris.Add(b0); tris.Add(b1);
            tris.Add(f0); tris.Add(f1); tris.Add(b0);
            tris.Add(f1); tris.Add(b1); tris.Add(b0);
        }
        var m = new Mesh { name = "VRArmMesh" };
        m.SetVertices(verts);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        return m;
    }

    static void BuildVRHeadset(Transform mount)
    {
        var vRoot = new GameObject("vr_headset").transform;
        vRoot.SetParent(mount, false);
        vRoot.localPosition = new Vector3(0f, 0.06f, 0.44f);

        const float rx = 0.40f, ry = 0.205f, nose = 0.105f, cheek = 0.025f, bendR = 0.62f, dome = 0.048f;
        const float zBack = -0.055f, zFront = 0.098f;
        if (!_vrShellMesh)     _vrShellMesh     = BuildVRBodyMesh(rx, ry, nose, cheek, zBack, zFront, bendR, dome, true, true);
        if (!_vrFoamMesh)      _vrFoamMesh      = BuildVRBodyMesh(rx * 0.945f, ry * 0.94f, nose * 0.95f, cheek * 0.9f, -0.155f, -0.025f, bendR, dome * 0.15f, false, true);
        if (!_vrRimMesh)       _vrRimMesh       = BuildVRContourRingMesh(rx * 0.90f, ry * 0.90f, nose * 0.92f, cheek * 0.9f, 0.022f, zFront, 0.005f, bendR, rx, ry, dome);
        // Medium sleek black horizontal visor stripe (~36% of shell height, crisp curved stadium pill)
        if (!_vrVisorRingMesh) _vrVisorRingMesh = BuildVRCurvedVisorMesh(0.299f, 0.069f, 0.046f, zFront, 0.007f, bendR, rx, ry, dome);
        if (!_vrVisorMesh)     _vrVisorMesh     = BuildVRCurvedVisorMesh(0.292f, 0.063f, 0.046f, zFront, 0.010f, bendR, rx, ry, dome);
        if (!_vrSheenWideMesh) _vrSheenWideMesh = BuildVRCurvedSheenMesh(0.118f, 0.024f, 0.061f, 0.046f, -0.42f, zFront, 0.013f, bendR, rx, ry, dome);
        if (!_vrSheenThinMesh) _vrSheenThinMesh = BuildVRCurvedSheenMesh(0.062f, 0.010f, 0.061f, 0.046f, -0.42f, zFront, 0.0135f, bendR, rx, ry, dome);
        if (!_vrStrapMesh)     _vrStrapMesh     = BuildVRHeadStrapMesh(0.42f, 0.37f, 0.060f, 0.024f, -0.125f);
        if (!_vrArmMesh)       _vrArmMesh       = BuildVRArmMesh(0.22f, 0.072f, 0.042f);

        var whiteShell = CharmMat(new Color(0.96f, 0.955f, 0.97f), 0.05f, 0.04f, 0.65f);
        var whiteBezel = CharmMat(new Color(0.985f, 0.98f, 0.99f), 0.05f, 0.02f, 0.65f, false);
        var seamDark   = CharmMat(new Color(0.26f, 0.24f, 0.30f), 0f, 0.08f, 0.35f, false);
        var strapGray  = CharmMat(new Color(0.84f, 0.82f, 0.88f), 0f, 0.04f, 0.48f);
        var foamDark   = CharmMat(new Color(0.11f, 0.105f, 0.135f), 0f, 0.02f, 0.18f);
        // Deep sleek glossy black stripe (low metallic so it stays rich black instead of turning silver!)
        var visorGlass = CharmMat(new Color(0.07f, 0.065f, 0.085f), 0f, 0.14f, 0.78f, false);
        var visorSheen = CharmMat(new Color(0.30f, 0.25f, 0.29f), 0.04f, 0.10f, 0.85f, false);
        var lensRing   = CharmMat(new Color(0.18f, 0.18f, 0.22f), 0f, 0.28f, 0.65f, false);
        var camLens    = CharmMat(new Color(0.04f, 0.05f, 0.09f), 0f, 0.22f, 0.95f, false);
        var camGlint   = CharmMat(new Color(0.60f, 0.82f, 1.00f), 0.65f, 0.1f, 1.0f, false);

        // Sculpted matte black foam facial interface behind the shell
        CustomMesh(_vrFoamMesh, vRoot, Vector3.zero, Vector3.one, foamDark, null, "vr_foam");

        // Smooth curved ski-goggle white outer shell
        CustomMesh(_vrShellMesh, vRoot, Vector3.zero, Vector3.one, whiteShell, null, "vr_shell");

        // Crisp dark front perimeter seam groove
        CustomMesh(_vrRimMesh, vRoot, Vector3.zero, Vector3.one, seamDark, null, "vr_seam");

        // Medium curved black glossy visor stripe & warm diagonal sheen streaks
        CustomMesh(_vrVisorRingMesh, vRoot, Vector3.zero, Vector3.one, seamDark, null, "vr_visor_rim");
        CustomMesh(_vrVisorMesh, vRoot, Vector3.zero, Vector3.one, visorGlass, null, "vr_visor");
        CustomMesh(_vrSheenWideMesh, vRoot, Vector3.zero, Vector3.one, visorSheen, null, "vr_sheen_wide");
        CustomMesh(_vrSheenThinMesh, vRoot, Vector3.zero, Vector3.one, visorSheen, null, "vr_sheen_thin");

        // Dual lower front passthrough camera pods with crisp almond bezels
        for (int e = -1; e <= 1; e += 2)
        {
            float cx = 0.155f * e;
            float cy = -0.070f;
            Vector3 podPos = VRSurfacePoint(cx, cy, zFront, 0.001f, bendR, rx, ry, dome);
            float yaw = Mathf.Rad2Deg * (cx / bendR);

            var pod = new GameObject(e < 0 ? "cam_L" : "cam_R").transform;
            pod.SetParent(vRoot, false);
            pod.localPosition = podPos;
            pod.localRotation = Quaternion.Euler(8f, yaw, 0f);

            // Flush almond bezel outline + raised white teardrop pad
            Part(PrimitiveType.Sphere, pod, new Vector3(0.012f * e, 0f, -0.002f), new Vector3(0.132f, 0.080f, 0.014f), seamDark);
            Part(PrimitiveType.Sphere, pod, new Vector3(0.012f * e, 0f,  0.001f), new Vector3(0.124f, 0.072f, 0.016f), whiteBezel);
            // Recessed dark camera ring, deep black lens & crisp blue-white specular glint
            Part(PrimitiveType.Cylinder, pod, new Vector3(0f, 0f, 0.006f), new Vector3(0.074f, 0.006f, 0.074f), seamDark, Quaternion.Euler(90f, 0f, 0f));
            Part(PrimitiveType.Cylinder, pod, new Vector3(0f, 0f, 0.009f), new Vector3(0.060f, 0.006f, 0.060f), lensRing, Quaternion.Euler(90f, 0f, 0f));
            Part(PrimitiveType.Sphere,   pod, new Vector3(0f, 0f, 0.012f), new Vector3(0.048f, 0.048f, 0.014f), camLens);
            Part(PrimitiveType.Sphere,   pod, new Vector3(0.011f, 0.011f, 0.018f), new Vector3(0.013f, 0.013f, 0.006f), camGlint);

            // Upper corner angled tracking sensor dot
            float sx = 0.320f * e;
            float sy = 0.105f;
            Vector3 sensPos = VRSurfacePoint(sx, sy, zFront, 0.010f, bendR, rx, ry, dome);
            float sensYaw = Mathf.Rad2Deg * (sx / bendR);
            Part(PrimitiveType.Sphere, vRoot, sensPos, new Vector3(0.052f, 0.038f, 0.018f), seamDark, Quaternion.Euler(-12f, sensYaw, -18f * e));

            // Thick flat-rounded side hinge arm
            var arm = CustomMesh(_vrArmMesh, vRoot, new Vector3(0.405f * e, -0.012f, -0.105f), Vector3.one, whiteShell, Quaternion.Euler(4f, 8f * e, 0f), e < 0 ? "arm_L" : "arm_R");
            Part(PrimitiveType.Sphere, arm.transform, new Vector3(0.006f * e, 0f, 0.045f), new Vector3(0.030f, 0.050f, 0.050f), strapGray);
        }

        // Subtle side lower micro-sensor recess (left side detail from reference)
        Vector3 portPos = VRSurfacePoint(-0.355f, -0.052f, zFront, -0.035f, bendR, rx, ry, dome);
        Part(PrimitiveType.Sphere, vRoot, portPos, new Vector3(0.018f, 0.042f, 0.026f), seamDark, Quaternion.Euler(0f, -40f, 12f));

        // Smooth wide curved rear strap ribbon arching around the spider's head
        CustomMesh(_vrStrapMesh, vRoot, Vector3.zero, Vector3.one, strapGray, null, "vr_strap");
    }

    // ==================== MOUTH (ANIMATED!) ====================
    void BuildPartyWhistle(Transform mount)
    {
        var wRoot = new GameObject("party_whistle").transform;
        wRoot.SetParent(mount, false);
        wRoot.localPosition = new Vector3(0f, -0.16f, 0.30f);
        wRoot.localRotation = Quaternion.Euler(-8f, 0f, 0f);

        var mouthpiece = CharmMat(new Color(0.98f, 0.80f, 0.12f));
        var paperA = CharmMat(new Color(0.94f, 0.16f, 0.54f));
        var paperB = CharmMat(new Color(0.18f, 0.78f, 0.98f));

        Part(PrimitiveType.Cylinder, wRoot, new Vector3(0f, 0f, 0.05f), new Vector3(0.10f, 0.07f, 0.10f), mouthpiece, Quaternion.Euler(90f, 0f, 0f));

        // 7 articulated segments that curl into a spiral roll and inflate outward smoothly!
        Transform cur = wRoot;
        float segLen = 0.09f;
        for (int i = 0; i < 7; i++)
        {
            var pivot = new GameObject("whistle_seg_" + i).transform;
            pivot.SetParent(cur, false);
            pivot.localPosition = (i == 0) ? new Vector3(0f, 0f, 0.11f) : new Vector3(0f, 0f, segLen);
            var segMat = (i % 2 == 0) ? paperA : paperB;
            Part(PrimitiveType.Cube, pivot, new Vector3(0f, 0f, segLen * 0.5f), new Vector3(0.11f, 0.028f, segLen * 1.05f), segMat);
            whistleSegs.Add(pivot);
            cur = pivot;
        }
        Part(PrimitiveType.Cylinder, cur, new Vector3(0f, 0.025f, segLen), new Vector3(0.07f, 0.06f, 0.07f), mouthpiece, Quaternion.Euler(0f, 0f, 90f));
    }

    void BuildSmokePipe(Transform mount)
    {
        var pRoot = new GameObject("smoke_pipe").transform;
        pRoot.SetParent(mount, false);
        pRoot.localPosition = new Vector3(0.12f, -0.18f, 0.30f);
        pRoot.localRotation = Quaternion.Euler(8f, 24f, 0f);

        var briar = CharmMat(new Color(0.46f, 0.24f, 0.12f), 0f, 0.15f, 0.75f);
        var stem = CharmMat(new Color(0.14f, 0.12f, 0.14f));
        var ember = CharmMat(new Color(1.0f, 0.42f, 0.08f), 0.75f);
        var smokeMat = CharmMat(new Color(0.95f, 0.96f, 1.0f, 0.85f), 0.1f, 0f, 0.4f, false);

        Part(PrimitiveType.Cylinder, pRoot, new Vector3(0f, -0.02f, 0.14f), new Vector3(0.055f, 0.15f, 0.055f), stem, Quaternion.Euler(100f, 0f, 0f));
        Part(PrimitiveType.Cylinder, pRoot, new Vector3(0f, -0.02f, 0.30f), new Vector3(0.15f, 0.10f, 0.15f), briar);
        Part(PrimitiveType.Sphere, pRoot, new Vector3(0f, 0.07f, 0.30f), new Vector3(0.11f, 0.04f, 0.11f), ember);

        var emitter = new GameObject("smoke_emitter").transform;
        emitter.SetParent(pRoot, false);
        emitter.localPosition = new Vector3(0f, 0.09f, 0.30f);
        emitter.localRotation = Quaternion.identity;

        var wsGo = new GameObject("spider_world_smoke_" + GetInstanceID());
        wsGo.layer = gameObject.layer;
        if (!Application.isPlaying) wsGo.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
        else
        {
            wsGo.transform.SetParent(null, false);
            if (gameObject.scene.IsValid()) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(wsGo, gameObject.scene);
        }
        wsGo.transform.position = Vector3.zero;
        wsGo.transform.rotation = Quaternion.identity;
        wsGo.transform.localScale = Vector3.one;
        wsGo.SetActive(gameObject.activeInHierarchy);
        worldSmokeRoot = wsGo.transform;

        const int puffCount = 6;
        const float puffLife = 0.90f;
        for (int i = 0; i < puffCount; i++)
        {
            var puffGo = Part(PrimitiveType.Sphere, worldSmokeRoot, emitter.position, Vector3.one * 0.01f, smokeMat);
            puffGo.name = "smoke_puff_" + i;
            puffGo.layer = gameObject.layer;
            var sp = new SmokePuff
            {
                tf = puffGo.transform,
                emitter = emitter,
                lifetime = puffLife,
                baseScale = Random.Range(0.085f, 0.135f),
                seed = i * 1.7f + Random.Range(0f, 1.5f)
            };
            RespawnSmokePuff(ref sp);
            StepSmokePuff(ref sp, (i / (float)puffCount) * puffLife, Time.unscaledTime, 0f);
            smokePuffs.Add(sp);
        }
    }

    static void RespawnSmokePuff(ref SmokePuff p, float leftoverAge = 0f)
    {
        Transform e = p.emitter;
        float s = Mathf.Clamp(e.lossyScale.x, 0.03f, 10f);
        p.worldPos = e.position;
        p.velocity = (e.up * Random.Range(0.45f, 0.72f)
                      + e.right * Random.Range(-0.14f, 0.14f)
                      - e.forward * 0.12f) * s;
        p.age = leftoverAge;
    }

    static void StepSmokePuff(ref SmokePuff p, float stepDt, float ut, float climbSpeed)
    {
        if (!p.tf || !p.emitter) return;
        float rate = 1f + climbSpeed * 0.72f;
        p.age += stepDt * rate;
        if (p.age >= p.lifetime)
            RespawnSmokePuff(ref p, Mathf.Repeat(p.age, p.lifetime));

        float s = Mathf.Clamp(p.emitter.lossyScale.x, 0.03f, 10f);
        p.velocity *= Mathf.Exp(-1.8f * stepDt);

        float phaseTime = ut + p.age * 0.6f;
        Vector3 sway = new Vector3(
            Mathf.Sin(phaseTime * 3.2f + p.seed),
            0.10f,
            Mathf.Cos(phaseTime * 2.8f + p.seed)) * (0.14f * s);
        p.worldPos += (p.velocity + sway) * stepDt;

        float norm = Mathf.Clamp01(p.age / Mathf.Max(0.01f, p.lifetime));
        float size = p.baseScale * s * (0.65f + norm * 0.75f) * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((1f - norm) * 4.5f));
        p.tf.position = p.worldPos;
        p.tf.localScale = Vector3.one * Mathf.Max(0.002f, size);
    }

    void BuildSnakeTongue(Transform mount)
    {
        var tRoot = new GameObject("snake_tongue").transform;
        tRoot.SetParent(mount, false);
        tRoot.localPosition = new Vector3(0f, -0.17f, 0.30f);
        tRoot.localRotation = Quaternion.Euler(14f, 0f, 0f);
        snakeTonguePivot = tRoot;

        var crimsonPink = CharmMat(new Color(0.95f, 0.16f, 0.38f), 0.10f, 0.05f, 0.85f);
        // Main tongue stalk extending forward & downward
        Part(PrimitiveType.Capsule, tRoot, new Vector3(0f, -0.02f, 0.14f), new Vector3(0.065f, 0.14f, 0.065f), crimsonPink, Quaternion.Euler(90f, 0f, 0f));
        // Forked V tips
        for (int e = -1; e <= 1; e += 2)
        {
            Part(PrimitiveType.Capsule, tRoot, new Vector3(0.055f * e, -0.02f, 0.31f), new Vector3(0.042f, 0.10f, 0.042f), crimsonPink, Quaternion.Euler(90f, 24f * e, 0f));
        }
    }

    // ==================== AUDIO ====================
    static void BuildHeadphones(Transform mount)
    {
        var hRoot = new GameObject("headphones").transform;
        hRoot.SetParent(mount, false);
        hRoot.localPosition = new Vector3(0f, 0.06f, -0.01f);

        var bandRed = CharmMat(new Color(0.90f, 0.20f, 0.22f), 0.04f, 0.25f, 0.85f);
        var padDark = CharmMat(new Color(0.16f, 0.17f, 0.20f));
        var silver = CharmMat(new Color(0.78f, 0.82f, 0.88f), 0f, 0.8f, 0.9f);

        // Smooth semicircular headband over crown
        CustomMesh(MakeArchMesh(0.47f, 0.055f), hRoot, new Vector3(0f, -0.02f, 0f), new Vector3(1f, 0.94f, 1.3f), bandRed, Quaternion.identity, "headband");
        for (int e = -1; e <= 1; e += 2)
        {
            Part(PrimitiveType.Cylinder, hRoot, new Vector3(0.47f * e, -0.01f, 0f), new Vector3(0.24f, 0.06f, 0.26f), padDark, Quaternion.Euler(0f, 0f, 90f));
            Part(PrimitiveType.Sphere, hRoot, new Vector3(0.51f * e, -0.01f, 0f), new Vector3(0.10f, 0.22f, 0.22f), bandRed);
            Part(PrimitiveType.Cylinder, hRoot, new Vector3(0.55f * e, -0.01f, 0f), new Vector3(0.12f, 0.02f, 0.12f), silver, Quaternion.Euler(0f, 0f, 90f));
        }
    }

    static void BuildAirpods(Transform mount)
    {
        var aRoot = new GameObject("airpods").transform;
        aRoot.SetParent(mount, false);
        aRoot.localPosition = new Vector3(0f, 0.03f, 0.03f);

        var glossWhite = CharmMat(new Color(0.97f, 0.98f, 1.0f), 0.05f, 0.1f, 0.95f);
        var tipDark = CharmMat(new Color(0.20f, 0.24f, 0.28f));

        for (int e = -1; e <= 1; e += 2)
        {
            var pod = new GameObject(e < 0 ? "airpod_L" : "airpod_R").transform;
            pod.SetParent(aRoot, false);
            pod.localPosition = new Vector3(0.45f * e, 0f, 0f);
            pod.localRotation = Quaternion.Euler(14f, 0f, -10f * e);
            Part(PrimitiveType.Sphere, pod, new Vector3(-0.02f * e, 0.02f, 0f), new Vector3(0.13f, 0.13f, 0.14f), glossWhite);
            Part(PrimitiveType.Capsule, pod, new Vector3(0.03f * e, -0.10f, 0.02f), new Vector3(0.055f, 0.11f, 0.055f), glossWhite);
            Part(PrimitiveType.Cylinder, pod, new Vector3(0.03f * e, -0.20f, 0.02f), new Vector3(0.05f, 0.015f, 0.05f), tipDark);
        }
    }

    // ==================== BACK ====================
    void BuildJetpack(Transform mount)
    {
        // Split twin boosters wide onto the left/right flanks of the lower back (abdomen)
        // so dorsal center spikes/jewels remain completely unobstructed and flames point straight back (-Z).
        var jRoot = new GameObject("jetpack").transform;
        jRoot.SetParent(mount, false);
        jRoot.localPosition = new Vector3(0f, 0.24f, -0.06f);
        jRoot.localRotation = Quaternion.Euler(96f, 0f, 0f);

        var tankRed = CharmMat(new Color(0.88f, 0.22f, 0.16f), 0.05f, 0.45f, 0.85f);
        var chrome = CharmMat(new Color(0.76f, 0.80f, 0.86f), 0f, 0.85f, 0.92f);
        var flameOuter = CharmMat(new Color(1.0f, 0.56f, 0.10f), 0.9f, 0f, 0.9f, false);
        var flameCore = CharmMat(new Color(0.32f, 0.88f, 1.0f), 1.0f, 0f, 0.95f, false);

        if (!cone) cone = MakeCone();
        for (int e = -1; e <= 1; e += 2)
        {
            var pod = new GameObject(e < 0 ? "booster_L" : "booster_R").transform;
            pod.SetParent(jRoot, false);
            pod.localPosition = new Vector3(0.50f * e, 0f, 0f);
            pod.localRotation = Quaternion.Euler(0f, 0f, -14f * e);

            // Side mounting strut connecting cleanly into the outer flank of the abdomen
            Part(PrimitiveType.Cube, pod, new Vector3(-0.14f * e, 0.02f, 0.02f), new Vector3(0.24f, 0.16f, 0.10f), chrome);
            Part(PrimitiveType.Capsule, pod, new Vector3(0f, 0.04f, -0.02f), new Vector3(0.22f, 0.34f, 0.22f), tankRed);
            Part(PrimitiveType.Cylinder, pod, new Vector3(0f, 0.22f, -0.02f), new Vector3(0.23f, 0.03f, 0.23f), chrome);
            CustomMesh(cone, pod, new Vector3(0f, -0.34f, -0.02f), new Vector3(0.22f, 0.16f, 0.22f), chrome, null, "nozzle_" + e);

            var flamePivot = new GameObject("flame_" + e).transform;
            flamePivot.SetParent(pod, false);
            flamePivot.localPosition = new Vector3(0f, -0.34f, -0.02f);
            CustomMesh(cone, flamePivot, Vector3.zero, new Vector3(0.20f, 0.48f, 0.20f), flameOuter, Quaternion.Euler(180f, 0f, 0f), "outer");
            CustomMesh(cone, flamePivot, new Vector3(0f, -0.01f, 0f), new Vector3(0.11f, 0.30f, 0.11f), flameCore, Quaternion.Euler(180f, 0f, 0f), "core");
            jetFlames.Add(flamePivot);
        }
    }

    static Material LoadTransparentWingMat(string resourcePath, string editorPath)
    {
        var tex = Resources.Load<Texture2D>(resourcePath);
#if UNITY_EDITOR
        if (!tex) tex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>(editorPath);
#endif
        var sh = Shader.Find("TallCrawl/TCFadeEntity")
            ?? Shader.Find("Unlit/Transparent")
            ?? Shader.Find("Mobile/Particles/Alpha Blended")
            ?? Shader.Find("Sprites/Default");
        var mat = new Material(sh);
        if (tex) mat.mainTexture = tex;
        mat.color = Color.white;
        return mat;
    }

    void BuildInsectWings(Transform mount, bool isWasp)
    {
        var root = new GameObject(isWasp ? "wasp_wings" : "bee_wings").transform;
        root.SetParent(mount, false);
        root.localPosition = Vector3.zero;

        var mat = isWasp
            ? LoadTransparentWingMat("Enemies/Wasp_Wing", "Assets/TC/Resources/Enemies/Wasp_Wing.png")
            : LoadTransparentWingMat("Enemies/Bee_Wing", "Assets/TC/Resources/Enemies/Bee_Wing.png");

        float y = isWasp ? 0.25f : 0.26f;
        Vector3 rot = isWasp ? new Vector3(12f, 14f, 22f) : new Vector3(14f, 16f, 26f);

        for (int e = -1; e <= 1; e += 2)
        {
            bool isLeft = e < 0;
            var pivot = new GameObject((isWasp ? "wasp" : "bee") + "_wing_pivot_" + (isLeft ? "L" : "R")).transform;
            pivot.SetParent(root, false);
            pivot.localPosition = new Vector3(0.15f * e, y, 0.05f);
            pivot.localRotation = Quaternion.Euler(rot.x, rot.y * e, rot.z * e);

            var mesh = isWasp ? MakeWaspWingMesh(isLeft) : MakeBeeWingMesh(isLeft);
            CustomMesh(mesh, pivot, Vector3.zero, Vector3.one * 2.5f, mat, null, "wing_mesh_" + (isLeft ? "L" : "R"));

            if (isLeft) { wingPivotL = pivot; wingRestL = pivot.localRotation; }
            else { wingPivotR = pivot; wingRestR = pivot.localRotation; }
        }
        wingType = isWasp ? "Wasp" : "Bee";
    }

    void BuildBatWings(Transform mount)
    {
        var root = new GameObject("bat_wings").transform;
        root.SetParent(mount, false);
        root.localPosition = Vector3.zero;

        var batTex = Resources.Load<Texture2D>("Enemies/Bat_Texture");
#if UNITY_EDITOR
        if (!batTex) batTex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/TC/Resources/Enemies/Bat_Texture.png");
#endif
        var batWingMat = Flat(new Color(0.28f, 0.22f, 0.36f, 1f), null, 0.28f, 0.1f, 0.85f);
        if (batTex) batWingMat.mainTexture = batTex;
        if (batWingMat.HasProperty("_OutlineWidth")) batWingMat.SetFloat("_OutlineWidth", 1.4f);
        if (batWingMat.HasProperty("_OutlineColor")) batWingMat.SetColor("_OutlineColor", new Color(0.38f, 0.14f, 0.52f, 1f));

        for (int e = -1; e <= 1; e += 2)
        {
            bool isLeft = e < 0;
            var pivot = new GameObject("bat_wing_pivot_" + (isLeft ? "L" : "R")).transform;
            pivot.SetParent(root, false);
            pivot.localPosition = new Vector3(0.28f * e, 0.30f, 0.06f);
            pivot.localRotation = Quaternion.Euler(22f, 16f * e, 24f * e);

            // Note: Bat_WingR.obj extends toward -X (spider's left) and Bat_WingL.obj toward +X (spider's right).
            var mesh = TCEnemy.GetBatMesh(isLeft ? "WingR" : "WingL") ?? TCEnemy.MakeBatWingMesh(isLeft);
            CustomMesh(mesh, pivot, Vector3.zero, Vector3.one * 2.56f, batWingMat,
                null,
                "wing_mesh_" + (isLeft ? "L" : "R"));

            if (isLeft) { wingPivotL = pivot; wingRestL = pivot.localRotation; }
            else { wingPivotR = pivot; wingRestR = pivot.localRotation; }
        }
        wingType = "Bat";
    }

    static Material SoapBubbleMat()
    {
        if (_soapBubbleMat) return _soapBubbleMat;
        var res = Resources.Load<Material>("TCSoapBubbleMat");
        if (res) { _soapBubbleMat = res; return _soapBubbleMat; }
        var sh = Shader.Find("TallCrawl/SoapBubble") ?? Shader.Find("Sprites/Default");
        _soapBubbleMat = new Material(sh);
        return _soapBubbleMat;
    }

    static readonly int PropBubbleColor = Shader.PropertyToID("_Color");
    static readonly int PropBubbleHueShift = Shader.PropertyToID("_HueShift");
    static readonly int PropBubbleFade = Shader.PropertyToID("_Fade");

    void BuildBubbleShooters(Transform mount)
    {
        // Positioned on left/right abdomen flanks identically to Jetpack boosters so dorsal spikes never overlap them.
        var bRoot = new GameObject("bubble_shooters").transform;
        bRoot.SetParent(mount, false);
        bRoot.localPosition = new Vector3(0f, 0.24f, -0.06f);
        bRoot.localRotation = Quaternion.Euler(96f, 0f, 0f);

        var slate = CharmMat(new Color(0.28f, 0.34f, 0.42f), 0f, 0.65f, 0.85f);
        var aquaGun = CharmMat(new Color(0.10f, 0.78f, 0.96f), 0.08f, 0.20f, 0.90f);
        var magenta = CharmMat(new Color(0.96f, 0.24f, 0.58f), 0.08f, 0.15f, 0.85f);
        var yellowTrim = CharmMat(new Color(1.0f, 0.84f, 0.18f), 0.05f, 0.30f, 0.85f);
        var wandRing = CharmMat(new Color(0.86f, 0.92f, 0.98f), 0.05f, 0.80f, 0.92f);

        Color[] palette =
        {
            new Color(0.56f, 0.94f, 1.00f),
            new Color(1.00f, 0.68f, 0.92f),
            new Color(0.65f, 1.00f, 0.88f),
            new Color(0.80f, 0.74f, 1.00f),
        };
        float[] diameters = { 0.16f, 0.62f, 0.28f, 0.72f, 0.20f, 0.46f };

        var wbGo = new GameObject("spider_world_bubbles_" + GetInstanceID());
        wbGo.layer = gameObject.layer;
        if (!Application.isPlaying) wbGo.hideFlags = HideFlags.DontSaveInEditor | HideFlags.DontSaveInBuild;
        else
        {
            wbGo.transform.SetParent(null, false);
            if (gameObject.scene.IsValid()) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(wbGo, gameObject.scene);
        }
        wbGo.transform.position = Vector3.zero;
        wbGo.transform.rotation = Quaternion.identity;
        wbGo.transform.localScale = Vector3.one;
        wbGo.SetActive(gameObject.activeInHierarchy);
        worldBubbleRoot = wbGo.transform;

        var bubbleMat = SoapBubbleMat();
        if (!cone) cone = MakeCone();

        for (int e = -1; e <= 1; e += 2)
        {
            var pod = new GameObject(e < 0 ? "shooter_L" : "shooter_R").transform;
            pod.SetParent(bRoot, false);
            pod.localPosition = new Vector3(0.50f * e, 0f, 0f);
            pod.localRotation = Quaternion.Euler(0f, 0f, -14f * e);

            // Side mounting strut connecting cleanly into the outer flank of the abdomen
            Part(PrimitiveType.Cube, pod, new Vector3(-0.14f * e, 0.02f, 0.02f), new Vector3(0.24f, 0.15f, 0.10f), slate);
            // Blaster barrel + yellow rear band
            Part(PrimitiveType.Capsule, pod, new Vector3(0f, 0.03f, -0.02f), new Vector3(0.22f, 0.31f, 0.22f), aquaGun);
            Part(PrimitiveType.Cylinder, pod, new Vector3(0f, 0.20f, -0.02f), new Vector3(0.23f, 0.035f, 0.23f), yellowTrim);
            // Dorsal soap reservoir bulb (-Z in pod frame points UP on spider back)
            Part(PrimitiveType.Sphere, pod, new Vector3(0f, 0.06f, -0.17f), new Vector3(0.21f, 0.21f, 0.21f), magenta);
            Part(PrimitiveType.Cylinder, pod, new Vector3(0f, 0.06f, -0.08f), new Vector3(0.11f, 0.04f, 0.11f), yellowTrim, Quaternion.Euler(90f, 0f, 0f));
            // Flared bubble wand nozzle pointing backward (-Y in pod frame)
            CustomMesh(cone, pod, new Vector3(0f, -0.32f, -0.02f), new Vector3(0.27f, 0.19f, 0.27f), magenta, null, "bubble_nozzle_" + e);
            var ring = Part(PrimitiveType.Cylinder, pod, new Vector3(0f, -0.40f, -0.02f), new Vector3(0.24f, 0.015f, 0.24f), wandRing);

            var nozzle = new GameObject("nozzle_" + e).transform;
            nozzle.SetParent(pod, false);
            nozzle.localPosition = ring.transform.localPosition;
            nozzle.localRotation = Quaternion.identity;

            if (e < 0) bubbleNozzleL = nozzle;
            else bubbleNozzleR = nozzle;

            // Pool of world-space shiny soap bubbles of varying radii streaming out from the nozzle
            for (int b = 0; b < diameters.Length; b++)
            {
                var col = palette[(b + (e > 0 ? 2 : 0)) % palette.Length];
                var bGo = Part(PrimitiveType.Sphere, worldBubbleRoot, nozzle.position, Vector3.one * 0.01f, bubbleMat);
                bGo.name = $"bubble_{e}_{b}";
                bGo.layer = gameObject.layer;

                float life = Random.Range(0.70f, 0.96f);
                var inst = new BubbleInstance
                {
                    tf = bGo.transform,
                    rend = bGo.GetComponent<Renderer>(),
                    mpb = new MaterialPropertyBlock(),
                    nozzle = nozzle,
                    tint = col,
                    hueShift = Random.Range(0f, 6.28f),
                    baseDiameter = diameters[b],
                    lifetime = life,
                    driftSeed = Random.Range(0f, 50f),
                    side = e
                };
                RespawnWorldBubble(ref inst, diameters[b]);
                // Stagger independently per shooter so left and right streams emit asymmetrically from frame 1
                float preAge = ((b + Random.Range(0.15f, 0.85f)) / diameters.Length) * life;
                StepWorldBubble(ref inst, preAge, Time.unscaledTime, 0f);
                shooterBubbles.Add(inst);
            }
        }
    }

    static float PickRandomBubbleDiameter()
    {
        int bucket = Random.Range(0, 3);
        if (bucket == 0) return Random.Range(0.15f, 0.24f);
        if (bucket == 1) return Random.Range(0.32f, 0.44f);
        return Random.Range(0.56f, 0.72f);
    }

    static void RespawnWorldBubble(ref BubbleInstance b, float? fixedDiameter = null)
    {
        Transform n = b.nozzle;
        float s = Mathf.Clamp(n.lossyScale.x, 0.05f, 10f);
        b.baseDiameter = fixedDiameter ?? PickRandomBubbleDiameter();
        b.lifetime = Random.Range(0.68f, 0.98f);
        b.driftSeed = Random.Range(0f, 50f);
        b.hueShift = Random.Range(0f, 6.28f);
        b.worldPos = n.position;
        b.velocity = (-n.up * Random.Range(1.55f, 2.55f)
                      + n.right * (Random.Range(0.22f, 0.85f) * b.side + Random.Range(-0.16f, 0.16f))
                      - n.forward * Random.Range(0.30f, 0.68f)) * s;
        b.age = 0f;
    }

    static void StepWorldBubble(ref BubbleInstance b, float stepDt, float ut, float climbSpeed)
    {
        if (!b.tf || !b.nozzle) return;
        float rate = 1f + climbSpeed * 0.72f;
        b.age += stepDt * rate;
        if (b.age >= b.lifetime)
            RespawnWorldBubble(ref b);

        if (b.age < 0f)
        {
            if (b.rend && b.rend.enabled) b.rend.enabled = false;
            return;
        }
        if (b.rend && !b.rend.enabled) b.rend.enabled = true;

        float s = Mathf.Clamp(b.nozzle.lossyScale.x, 0.05f, 10f);
        b.velocity *= Mathf.Exp(-2.0f * stepDt);

        float phaseTime = ut + b.age * 0.65f;
        Vector3 sway = new Vector3(
            Mathf.Sin(phaseTime * 3.8f + b.driftSeed),
            Mathf.Cos(phaseTime * 2.9f + b.driftSeed),
            Mathf.Cos(phaseTime * 3.4f + b.driftSeed)) * (0.24f * s);
        b.worldPos += (b.velocity + sway) * stepDt;

        float p = Mathf.Clamp01(b.age / Mathf.Max(0.01f, b.lifetime));
        // Spawn immediately at intended full size (no inflating from zero); subtle swell only near pop
        float swell = 1.0f + (p > 0.85f ? (p - 0.85f) * 0.8f : 0f);
        float fade = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((1f - p) * 6.5f));

        b.tf.position = b.worldPos;
        b.tf.localScale = Vector3.one * Mathf.Max(0.005f, b.baseDiameter * s * swell);

        if (b.rend != null && b.mpb != null)
        {
            b.mpb.SetColor(PropBubbleColor, b.tint);
            b.mpb.SetFloat(PropBubbleHueShift, b.hueShift);
            b.mpb.SetFloat(PropBubbleFade, fade);
            b.rend.SetPropertyBlock(b.mpb);
        }
    }

    // ==================== SIDE (LEFT & RIGHT MINIGUNS) ====================
    void BuildMiniguns(Transform mount)
    {
        var gRoot = new GameObject("prop_miniguns").transform;
        gRoot.SetParent(mount, false);
        gRoot.localPosition = new Vector3(0f, 0.10f, 0.12f);

        var gunmetal = CharmMat(new Color(0.26f, 0.30f, 0.35f), 0f, 0.75f, 0.85f);
        var barrelSteel = CharmMat(new Color(0.68f, 0.72f, 0.78f), 0f, 0.90f, 0.95f);
        var brass = CharmMat(new Color(0.92f, 0.72f, 0.20f), 0.05f, 0.75f, 0.88f);

        for (int e = -1; e <= 1; e += 2)
        {
            var sideGun = new GameObject(e < 0 ? "minigun_L" : "minigun_R").transform;
            sideGun.SetParent(gRoot, false);
            sideGun.localPosition = new Vector3(0.66f * e, 0f, 0.04f);

            // Mounting bracket arm connecting smoothly into cephalothorax side
            Part(PrimitiveType.Cube, sideGun, new Vector3(-0.18f * e, -0.02f, -0.04f), new Vector3(0.28f, 0.10f, 0.14f), gunmetal);
            // Main receiver housing + ammo drum
            Part(PrimitiveType.Cylinder, sideGun, new Vector3(0f, 0f, -0.04f), new Vector3(0.22f, 0.18f, 0.22f), gunmetal, Quaternion.Euler(90f, 0f, 0f));
            Part(PrimitiveType.Cylinder, sideGun, new Vector3(0.06f * e, -0.14f, -0.06f), new Vector3(0.18f, 0.10f, 0.18f), brass, Quaternion.Euler(0f, 0f, 90f));

            // Rotating 6-barrel cluster!
            var rotor = new GameObject(e < 0 ? "rotor_L" : "rotor_R").transform;
            rotor.SetParent(sideGun, false);
            rotor.localPosition = new Vector3(0f, 0f, 0.14f);
            for (int b = 0; b < 6; b++)
            {
                float a = b * Mathf.PI * 2f / 6f;
                float r = 0.065f;
                Part(PrimitiveType.Cylinder, rotor, new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0.22f), new Vector3(0.042f, 0.24f, 0.042f), barrelSteel, Quaternion.Euler(90f, 0f, 0f));
            }
            Part(PrimitiveType.Cylinder, rotor, new Vector3(0f, 0f, 0.36f), new Vector3(0.20f, 0.03f, 0.20f), gunmetal, Quaternion.Euler(90f, 0f, 0f));
            if (e < 0) minigunRotorL = rotor;
            else minigunRotorR = rotor;
        }
    }

    // ==================== ANIMATION LOOP ====================
    void UpdateCharmsAnimation(float time, float dt)
    {
        float ut = Time.unscaledTime;

        // 1. Party whistle: animated curl roll-out and roll-back-in loop!
        if (whistleSegs.Count > 0)
        {
            float cycle = Mathf.PingPong(ut * 1.15f, 1.0f);
            float extend = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((cycle - 0.12f) / 0.72f));
            // Negative X rotation curls the roll upward cleanly instead of drooping upside down
            float curlPerSeg = Mathf.Lerp(-56f, 3f * Mathf.Sin(ut * 24f), extend);
            for (int i = 0; i < whistleSegs.Count; i++)
            {
                if (!whistleSegs[i]) continue;
                whistleSegs[i].localRotation = Quaternion.Euler(curlPerSeg, 0f, 0f);
            }
        }

        // 2. Smoke pipe puffs drifting in world space
        if (smokePuffs.Count > 0)
        {
            if (worldSmokeRoot && !worldSmokeRoot.gameObject.activeSelf) worldSmokeRoot.gameObject.SetActive(true);
            float stepDt = Mathf.Min(0.05f, Time.timeScale > 0.001f ? dt : Time.unscaledDeltaTime);
            var plComp = GetComponentInParent<player>();
            float climbSpeed = (plComp != null && !plComp.paused && !plComp.GameOver) ? Mathf.Max(0f, plComp.calcSpeed) : 0f;
            for (int i = 0; i < smokePuffs.Count; i++)
            {
                var sp = smokePuffs[i];
                StepSmokePuff(ref sp, stepDt, ut, climbSpeed);
                smokePuffs[i] = sp;
            }
        }

        // 3. Prop minigun barrels spinning continuously
        float spin = ut * 540f;
        if (minigunRotorL) minigunRotorL.localRotation = Quaternion.Euler(0f, 0f, spin);
        if (minigunRotorR) minigunRotorR.localRotation = Quaternion.Euler(0f, 0f, -spin);

        // 4. Police siren alternating red / blue flashers
        if (sirenMatRed && sirenMatBlue)
        {
            bool redOn = Mathf.Repeat(ut * 3.4f, 1f) < 0.5f;
            if (sirenMatRed.HasProperty("_EmissionColor"))
                sirenMatRed.SetColor("_EmissionColor", redOn ? new Color(1.0f, 0.12f, 0.14f) * 1.4f : new Color(0.25f, 0.02f, 0.02f));
            if (sirenMatBlue.HasProperty("_EmissionColor"))
                sirenMatBlue.SetColor("_EmissionColor", !redOn ? new Color(0.14f, 0.52f, 1.0f) * 1.4f : new Color(0.02f, 0.08f, 0.25f));
        }

        // 5. Jetpack thrusters flickering flame
        for (int i = 0; i < jetFlames.Count; i++)
        {
            var jf = jetFlames[i];
            if (!jf) continue;
            float pulse = 0.82f + 0.30f * Mathf.Sin(ut * 32f + i * 1.7f);
            jf.localScale = new Vector3(1f, pulse, 1f);
        }

        // 6. Angel halo gentle float
        if (haloTransform)
        {
            haloTransform.localPosition = haloBasePos + new Vector3(0f, Mathf.Sin(ut * 3.0f) * 0.04f, 0f);
        }

        // 8. Snake tongue lively flick & wiggle
        if (snakeTonguePivot)
        {
            float flick = Mathf.Sin(ut * 14f) * 12f;
            float poke = 0.92f + 0.18f * Mathf.Abs(Mathf.Sin(ut * 4.5f));
            snakeTonguePivot.localRotation = Quaternion.Euler(14f + flick, Mathf.Sin(ut * 9f) * 8f, 0f);
            snakeTonguePivot.localScale = new Vector3(1f, 1f, poke);
        }

        // 9. Bubble shooters emitting shiny transparent world-space bubbles of varying radii
        if (shooterBubbles.Count > 0)
        {
            if (worldBubbleRoot && !worldBubbleRoot.gameObject.activeSelf) worldBubbleRoot.gameObject.SetActive(true);
            float stepDt = Mathf.Min(0.05f, Time.timeScale > 0.001f ? dt : Time.unscaledDeltaTime);
            var plComp = GetComponentInParent<player>();
            float climbSpeed = (plComp != null && !plComp.paused && !plComp.GameOver) ? Mathf.Max(0f, plComp.calcSpeed) : 0f;
            for (int i = 0; i < shooterBubbles.Count; i++)
            {
                var b = shooterBubbles[i];
                StepWorldBubble(ref b, stepDt, ut, climbSpeed);
                shooterBubbles[i] = b;
            }
        }

        // 10. Country flag gentle breeze flutter + hot-refresh if country changes
        if (headFlagPivot)
        {
            float breeze = Mathf.Sin(ut * 4.4f) * 8f;
            float lift = Mathf.Sin(ut * 3.1f) * 2.5f;
            headFlagPivot.localRotation = headFlagRest * Quaternion.Euler(0f, breeze, lift);
            SyncCountryFlagTexture();
        }
    }

    // ==================== PROCEDURAL MESHES ====================
    static Mesh MakeRingMesh(float diameter, float tubeDia)
    {
        if (_ringMesh && Mathf.Approximately(diameter, 0.42f)) return _ringMesh;
        const int segU = 24, segV = 10;
        float R = diameter * 0.5f, r = tubeDia * 0.5f;
        var verts = new List<Vector3>();
        var tris = new List<int>();
        for (int i = 0; i <= segU; i++)
        {
            float u = i / (float)segU * Mathf.PI * 2f;
            Vector3 radial = new Vector3(Mathf.Cos(u), 0f, Mathf.Sin(u));
            for (int j = 0; j <= segV; j++)
            {
                float v = j / (float)segV * Mathf.PI * 2f;
                verts.Add(radial * (R + r * Mathf.Cos(v)) + Vector3.up * (r * Mathf.Sin(v)));
            }
        }
        for (int i = 0; i < segU; i++)
            for (int j = 0; j < segV; j++)
            {
                int a = i * (segV + 1) + j, b = a + segV + 1;
                tris.Add(a); tris.Add(a + 1); tris.Add(b);
                tris.Add(a + 1); tris.Add(b + 1); tris.Add(b);
            }
        var m = new Mesh { name = "charm_ring" };
        m.SetVertices(verts); m.SetTriangles(tris, 0); m.RecalculateNormals(); m.RecalculateBounds();
        if (Mathf.Approximately(diameter, 0.42f)) _ringMesh = m;
        return m;
    }

    static Mesh MakeArchMesh(float radius, float tubeRadius)
    {
        if (_archMesh) return _archMesh;
        const int segU = 18, segV = 10;
        var verts = new List<Vector3>();
        var tris = new List<int>();
        for (int i = 0; i <= segU; i++)
        {
            float u = i / (float)segU * Mathf.PI;
            Vector3 center = new Vector3(Mathf.Cos(u) * radius, Mathf.Sin(u) * radius, 0f);
            Vector3 radial = new Vector3(Mathf.Cos(u), Mathf.Sin(u), 0f);
            for (int j = 0; j <= segV; j++)
            {
                float v = j / (float)segV * Mathf.PI * 2f;
                verts.Add(center + radial * (tubeRadius * Mathf.Cos(v)) + Vector3.forward * (tubeRadius * Mathf.Sin(v)));
            }
        }
        for (int i = 0; i < segU; i++)
            for (int j = 0; j < segV; j++)
            {
                int a = i * (segV + 1) + j, b = a + segV + 1;
                tris.Add(a); tris.Add(b); tris.Add(a + 1);
                tris.Add(a + 1); tris.Add(b); tris.Add(b + 1);
            }
        _archMesh = new Mesh { name = "charm_arch" };
        _archMesh.SetVertices(verts); _archMesh.SetTriangles(tris, 0); _archMesh.RecalculateNormals(); _archMesh.RecalculateBounds();
        return _archMesh;
    }

    static Mesh MakeWavyFlagMesh(float width, float height, float depth)
    {
        if (_wavyFlagMesh) return _wavyFlagMesh;
        const int segX = 12;
        float halfH = height * 0.5f;
        float halfD = depth * 0.5f;

        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        // 1. Front (-Z) & Back (+Z) curved surfaces with hoist (u=0) at stick (x=0)
        int frontStart = verts.Count;
        for (int ix = 0; ix <= segX; ix++)
        {
            float u = ix / (float)segX;
            float x = u * width;
            float zWave = Mathf.Sin(u * Mathf.PI * 2.1f) * (0.036f * u);
            verts.Add(new Vector3(x, -halfH, zWave - halfD)); uvs.Add(new Vector2(u, 0f));
            verts.Add(new Vector3(x,  halfH, zWave - halfD)); uvs.Add(new Vector2(u, 1f));
        }
        int backStart = verts.Count;
        for (int ix = 0; ix <= segX; ix++)
        {
            float u = ix / (float)segX;
            float x = u * width;
            float zWave = Mathf.Sin(u * Mathf.PI * 2.1f) * (0.036f * u);
            verts.Add(new Vector3(x, -halfH, zWave + halfD)); uvs.Add(new Vector2(u, 0f));
            verts.Add(new Vector3(x,  halfH, zWave + halfD)); uvs.Add(new Vector2(u, 1f));
        }

        for (int ix = 0; ix < segX; ix++)
        {
            int f0 = frontStart + ix * 2, f1 = f0 + 1, f2 = f0 + 2, f3 = f0 + 3;
            tris.Add(f0); tris.Add(f1); tris.Add(f3);
            tris.Add(f0); tris.Add(f3); tris.Add(f2);

            int b0 = backStart + ix * 2, b1 = b0 + 1, b2 = b0 + 2, b3 = b0 + 3;
            tris.Add(b0); tris.Add(b3); tris.Add(b1);
            tris.Add(b0); tris.Add(b2); tris.Add(b3);
        }

        // 2. Closed top, bottom, hoist, and fly edge caps so SpiderPreBaked normals/outlines wrap seamlessly
        void AddEdgeQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
        {
            int idx = verts.Count;
            verts.Add(a); uvs.Add(ua);
            verts.Add(b); uvs.Add(ub);
            verts.Add(c); uvs.Add(uc);
            verts.Add(d); uvs.Add(ud);
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
            tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
        }

        for (int ix = 0; ix < segX; ix++)
        {
            float u0 = ix / (float)segX, u1 = (ix + 1) / (float)segX;
            float x0 = u0 * width, x1 = u1 * width;
            float z0 = Mathf.Sin(u0 * Mathf.PI * 2.1f) * (0.036f * u0);
            float z1 = Mathf.Sin(u1 * Mathf.PI * 2.1f) * (0.036f * u1);
            // Top (+Y)
            AddEdgeQuad(
                new Vector3(x0, halfH, z0 - halfD), new Vector3(x0, halfH, z0 + halfD),
                new Vector3(x1, halfH, z1 + halfD), new Vector3(x1, halfH, z1 - halfD),
                new Vector2(u0, 0.99f), new Vector2(u0, 0.99f), new Vector2(u1, 0.99f), new Vector2(u1, 0.99f));
            // Bottom (-Y)
            AddEdgeQuad(
                new Vector3(x0, -halfH, z0 + halfD), new Vector3(x0, -halfH, z0 - halfD),
                new Vector3(x1, -halfH, z1 - halfD), new Vector3(x1, -halfH, z1 + halfD),
                new Vector2(u0, 0.01f), new Vector2(u0, 0.01f), new Vector2(u1, 0.01f), new Vector2(u1, 0.01f));
        }

        float zEnd = Mathf.Sin(Mathf.PI * 2.1f) * 0.036f;
        // Fly edge (+X)
        AddEdgeQuad(
            new Vector3(width, -halfH, zEnd - halfD), new Vector3(width, halfH, zEnd - halfD),
            new Vector3(width, halfH, zEnd + halfD), new Vector3(width, -halfH, zEnd + halfD),
            new Vector2(0.99f, 0f), new Vector2(0.99f, 1f), new Vector2(0.99f, 1f), new Vector2(0.99f, 0f));
        // Hoist edge (-X)
        AddEdgeQuad(
            new Vector3(0f, -halfH, halfD), new Vector3(0f, halfH, halfD),
            new Vector3(0f, halfH, -halfD), new Vector3(0f, -halfH, -halfD),
            new Vector2(0.01f, 0f), new Vector2(0.01f, 1f), new Vector2(0.01f, 1f), new Vector2(0.01f, 0f));

        _wavyFlagMesh = new Mesh { name = "wavy_flag" };
        _wavyFlagMesh.SetVertices(verts);
        _wavyFlagMesh.SetUVs(0, uvs);
        _wavyFlagMesh.SetTriangles(tris, 0);
        _wavyFlagMesh.RecalculateNormals();
        _wavyFlagMesh.RecalculateBounds();
        return _wavyFlagMesh;
    }
}
