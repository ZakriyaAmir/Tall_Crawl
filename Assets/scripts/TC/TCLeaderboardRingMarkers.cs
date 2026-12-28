using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

/// <summary>
/// Spawns 3D milestone rings on the tree trunk for every player in the All-Time Top 20 leaderboard
/// whose score is strictly higher than the local player's personal best.
/// Each ring repeats the player's circular profile picture, rank, name, and score around all 4 quarters
/// (0°, 90°, 180°, 270°) and bursts 3D fluttering confetti particles when crossed.
/// </summary>
public class TCLeaderboardRingMarkers : MonoBehaviour
{
    public static TCLeaderboardRingMarkers Instance { get; private set; }

    static readonly Dictionary<string, Texture2D> _avatarCache = new Dictionary<string, Texture2D>();
    static readonly float[] QuarterAngles = { 0f, 90f, 180f, 270f };

    Transform _stemParent;
    Transform _playerTransform;
    player _playerScript;
    float _startPlayerY;
    float _metresPerUnit;
    int _localBest;
    bool _destroyed;

    readonly List<RingInstance> _rings = new List<RingInstance>();
    readonly List<Material> _ownedMaterials = new List<Material>();
    readonly List<Texture2D> _ownedTextures = new List<Texture2D>();

    sealed class RingInstance
    {
        public GameObject root;
        public Material ribbonMat;
        public readonly List<Transform> tagRoots = new List<Transform>();
        public readonly List<RawImage> avatarImages = new List<RawImage>();
        public readonly List<TextMeshProUGUI> initialLabels = new List<TextMeshProUGUI>();
        public int rank;
        public string playerName;
        public long targetMetres;
        public float targetHeight;
        public bool passed;
    }

    public static TCLeaderboardRingMarkers Spawn(Transform stemParent, Transform playerTr, int localBest, float metresPerUnit)
    {
        if (playerTr == null) return null;

        var go = new GameObject("Leaderboard_Ring_Markers");
        if (stemParent) go.transform.SetParent(stemParent, false);

        var mgr = go.AddComponent<TCLeaderboardRingMarkers>();
        mgr.Init(stemParent, playerTr, localBest, metresPerUnit);
        return mgr;
    }

    void Awake()
    {
        Instance = this;
    }

    void OnDestroy()
    {
        _destroyed = true;
        if (Instance == this) Instance = null;
        for (int i = 0; i < _ownedMaterials.Count; i++)
            if (_ownedMaterials[i] != null) Destroy(_ownedMaterials[i]);
        for (int i = 0; i < _ownedTextures.Count; i++)
            if (_ownedTextures[i] != null) Destroy(_ownedTextures[i]);
    }

    void Init(Transform stemParent, Transform playerTr, int localBest, float metresPerUnit)
    {
        _stemParent = stemParent;
        _playerTransform = playerTr;
        _playerScript = playerTr ? playerTr.GetComponent<player>() : null;
        _startPlayerY = playerTr ? playerTr.position.y : 0.543f;
        _metresPerUnit = Mathf.Max(1f, metresPerUnit);
        _localBest = Mathf.Max(0, localBest);

        TCLeaderboard.FetchTop20AndMyRank(TCLeaderboard.Range.AllTime, OnLeaderboardLoaded);
    }

    void OnLeaderboardLoaded(TCLeaderboard.Result res)
    {
        if (_destroyed || !res.success || res.entries == null) return;

        // Only spawn rings for other Top 20 players whose score beats the player's personal best.
        for (int i = 0; i < res.entries.Count; i++)
        {
            var e = res.entries[i];
            if (e.isLocalPlayer) continue;
            if (e.metres <= 0 || e.metres <= _localBest) continue;

            var ring = BuildPlayerRing(e);
            if (ring != null) _rings.Add(ring);
        }

        if (_rings.Count > 0)
            Debug.Log($"[LeaderboardRings] Spawned {_rings.Count} Top-20 rival ring(s) above PB {_localBest}m.");
    }

    RingInstance BuildPlayerRing(TCLeaderboard.Entry entry)
    {
        const float ribbonRadius = 0.616f;
        const float ribbonHeight = 0.22f;

        float targetY = _startPlayerY + (float)entry.metres / _metresPerUnit;

        var ringGo = new GameObject($"LBRing_#{entry.rank}_{SafeName(entry.playerName)}");
        ringGo.transform.SetParent(transform, false);
        ringGo.transform.position = new Vector3(0f, targetY, 0f);

        Color accent = GetRankAccent(entry.rank);
        Color bodyDark = new Color(0.10f, 0.14f, 0.22f, 1f);

        // 1. Open-cylinder ribbon wrapped around the tree trunk
        var ribbonObj = new GameObject("Ribbon");
        ribbonObj.transform.SetParent(ringGo.transform, false);
        var mf = ribbonObj.AddComponent<MeshFilter>();
        mf.sharedMesh = TCHighScoreMarker.CreateRibbonCylinderMesh(ribbonRadius, ribbonHeight, 48);

        var mr = ribbonObj.AddComponent<MeshRenderer>();
        var unlitShader = Shader.Find("Universal Render Pipeline/Unlit")
            ?? Shader.Find("Mobile/Diffuse")
            ?? Shader.Find("Standard");

        var tex = CreateStripedRibbonTexture(accent, bodyDark);
        _ownedTextures.Add(tex);

        var ribbonMat = new Material(unlitShader) { name = "LBRing_Mat_" + entry.rank };
        ribbonMat.mainTexture = tex;
        if (ribbonMat.HasProperty("_Color")) ribbonMat.SetColor("_Color", Color.white);
        if (ribbonMat.HasProperty("_BaseColor")) ribbonMat.SetColor("_BaseColor", Color.white);
        _ownedMaterials.Add(ribbonMat);

        mr.sharedMaterial = ribbonMat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;

        // Accent trim rings at top and bottom of the ribbon
        CreateTrimRing(ringGo.transform, ribbonRadius + 0.003f, ribbonHeight * 0.5f, accent);
        CreateTrimRing(ringGo.transform, ribbonRadius + 0.003f, -ribbonHeight * 0.5f, accent);

        var inst = new RingInstance
        {
            root = ringGo,
            ribbonMat = ribbonMat,
            rank = entry.rank,
            playerName = string.IsNullOrWhiteSpace(entry.playerName) ? ("Player #" + entry.rank) : entry.playerName.Trim(),
            targetMetres = entry.metres,
            targetHeight = targetY
        };

        // 2. Repeated plate on each quarter of the ring (0°, 90°, 180°, 270°)
        for (int i = 0; i < QuarterAngles.Length; i++)
        {
            CreateQuarterPlate(inst, QuarterAngles[i], ribbonRadius + 0.018f, accent, bodyDark);
        }

        // 3. Load profile picture once and apply to all 4 quarter plates
        if (!string.IsNullOrEmpty(entry.avatarUrl))
        {
            if (_avatarCache.TryGetValue(entry.avatarUrl, out var cached) && cached != null)
            {
                ApplyAvatar(inst, cached);
            }
            else
            {
                StartCoroutine(LoadAvatarRoutine(entry.avatarUrl, inst));
            }
        }

        return inst;
    }

    void CreateTrimRing(Transform parent, float radius, float yPos, Color color)
    {
        var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        var col = ring.GetComponent<Collider>();
        if (col) { if (Application.isPlaying) Destroy(col); else DestroyImmediate(col); }
        ring.transform.SetParent(parent, false);
        ring.transform.localPosition = new Vector3(0f, yPos, 0f);
        ring.transform.localScale = new Vector3(radius * 2f, 0.013f, radius * 2f);

        var r = ring.GetComponent<MeshRenderer>();
        if (r)
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Standard"));
            mat.color = color;
            _ownedMaterials.Add(mat);
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
    }

    void CreateQuarterPlate(RingInstance inst, float angleDeg, float radius, Color accent, Color bodyDark)
    {
        float rad = angleDeg * Mathf.Deg2Rad;
        var plateRoot = new GameObject("QuarterPlate_" + (int)angleDeg);
        plateRoot.transform.SetParent(inst.root.transform, false);
        plateRoot.transform.localPosition = new Vector3(Mathf.Sin(rad) * radius, 0f, Mathf.Cos(rad) * radius);
        plateRoot.transform.localRotation = Quaternion.Euler(0f, angleDeg, 0f);
        inst.tagRoots.Add(plateRoot.transform);

        var plateShader = Shader.Find("Universal Render Pipeline/Simple Lit") ?? Shader.Find("Standard") ?? Shader.Find("Mobile/Diffuse");

        var frameMat = new Material(plateShader) { color = accent };
        var cardMat = new Material(plateShader) { color = bodyDark };
        _ownedMaterials.Add(frameMat);
        _ownedMaterials.Add(cardMat);

        // Slightly wider card to comfortably hold avatar + name + score on each quarter
        var frame = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var fCol = frame.GetComponent<Collider>();
        if (fCol) { if (Application.isPlaying) Destroy(fCol); else DestroyImmediate(fCol); }
        frame.transform.SetParent(plateRoot.transform, false);
        frame.transform.localPosition = Vector3.zero;
        frame.transform.localScale = new Vector3(0.72f, 0.27f, 0.032f);
        var fr = frame.GetComponent<MeshRenderer>();
        if (fr) { fr.sharedMaterial = frameMat; fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }

        var card = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var cCol = card.GetComponent<Collider>();
        if (cCol) { if (Application.isPlaying) Destroy(cCol); else DestroyImmediate(cCol); }
        card.transform.SetParent(plateRoot.transform, false);
        card.transform.localPosition = new Vector3(0f, 0f, 0.008f);
        card.transform.localScale = new Vector3(0.68f, 0.23f, 0.030f);
        var cr = card.GetComponent<MeshRenderer>();
        if (cr) { cr.sharedMaterial = cardMat; cr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; }

        // Outward-facing WorldSpace Canvas
        var canvasGo = new GameObject("QuarterCanvas");
        canvasGo.transform.SetParent(plateRoot.transform, false);
        canvasGo.transform.localPosition = new Vector3(0f, 0f, 0.026f);
        canvasGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);

        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        var rt = canvasGo.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(440f, 152f);
        rt.localScale = Vector3.one * 0.00150f;

        // Left side: circular avatar ring + photo (or initial letter fallback)
        var avFrame = TCUI.Img("AvatarFrame", canvasGo.transform, accent, TCUI.Circle);
        avFrame.raycastTarget = false;
        TCUI.Place(avFrame.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(-148f, 0f), new Vector2(118f, 118f));

        var avMaskGo = TCUI.Rect("AvatarMask", avFrame.transform);
        TCUI.Place(avMaskGo, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(104f, 104f));
        var avMaskImg = avMaskGo.gameObject.AddComponent<Image>();
        avMaskImg.sprite = TCUI.Circle;
        avMaskImg.color = new Color(0.18f, 0.24f, 0.34f, 1f);
        avMaskImg.raycastTarget = false;
        var mask = avMaskGo.gameObject.AddComponent<Mask>();
        mask.showMaskGraphic = true;

        string initial = !string.IsNullOrEmpty(inst.playerName)
            ? inst.playerName.Substring(0, 1).ToUpperInvariant()
            : "#";
        var initLbl = TCUI.Label("Initial", avMaskGo, initial, 54, Color.white);
        initLbl.fontStyle = FontStyles.Bold;
        initLbl.raycastTarget = false;
        TCUI.Place(initLbl.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(96f, 96f));
        inst.initialLabels.Add(initLbl);

        var rawGo = TCUI.Rect("AvatarImg", avMaskGo);
        TCUI.Place(rawGo, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(104f, 104f));
        var raw = rawGo.gameObject.AddComponent<RawImage>();
        raw.raycastTarget = false;
        raw.enabled = false;
        inst.avatarImages.Add(raw);

        // Right side top: "#{rank} {name}"
        string headerStr = $"#{inst.rank} {inst.playerName}";
        var nameLbl = TCUI.Label("Name", canvasGo.transform, headerStr, 30, accent, TextAlignmentOptions.Left);
        nameLbl.richText = false;
        nameLbl.fontStyle = FontStyles.Bold;
        nameLbl.enableAutoSizing = true;
        nameLbl.fontSizeMin = 18f;
        nameLbl.fontSizeMax = 30f;
        nameLbl.overflowMode = TextOverflowModes.Ellipsis;
        nameLbl.raycastTarget = false;
        TCUI.Place(nameLbl.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(66f, 30f), new Vector2(280f, 44f));

        // Right side bottom: "{score} M"
        var scoreLbl = TCUI.Label("Score", canvasGo.transform, inst.targetMetres.ToString("N0") + " M", 48, Color.white, TextAlignmentOptions.Left);
        scoreLbl.fontStyle = FontStyles.Bold;
        scoreLbl.enableAutoSizing = true;
        scoreLbl.fontSizeMin = 26f;
        scoreLbl.fontSizeMax = 50f;
        scoreLbl.raycastTarget = false;
        TCUI.Outline(scoreLbl, 0.25f);
        TCUI.Place(scoreLbl.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(66f, -24f), new Vector2(280f, 64f));
    }

    IEnumerator LoadAvatarRoutine(string url, RingInstance inst)
    {
        using (var req = UnityWebRequestTexture.GetTexture(url))
        {
            req.timeout = 10;
            yield return req.SendWebRequest();
            if (_destroyed || req.result != UnityWebRequest.Result.Success) yield break;
            var tex = DownloadHandlerTexture.GetContent(req);
            if (!tex) yield break;
            _avatarCache[url] = tex;
            ApplyAvatar(inst, tex);
        }
    }

    static void ApplyAvatar(RingInstance inst, Texture2D tex)
    {
        if (inst == null || !tex) return;
        for (int i = 0; i < inst.avatarImages.Count; i++)
        {
            var raw = inst.avatarImages[i];
            if (!raw) continue;
            raw.texture = tex;
            raw.enabled = true;
        }
        for (int i = 0; i < inst.initialLabels.Count; i++)
        {
            var lbl = inst.initialLabels[i];
            if (lbl) lbl.enabled = false;
        }
    }

    void Update()
    {
        if (_rings.Count == 0) return;

        if (_playerTransform == null)
        {
            var pl = FindObjectOfType<player>();
            if (pl != null) { _playerTransform = pl.transform; _playerScript = pl; }
        }
        if (_playerTransform == null) return;

        float py = _playerTransform.position.y;
        float curScore = _playerScript != null ? _playerScript.currentScore : -1f;

        for (int i = 0; i < _rings.Count; i++)
        {
            var r = _rings[i];
            if (r.passed) continue;

            if (py >= r.targetHeight || curScore >= r.targetMetres)
            {
                r.passed = true;
                OnRingCrossed(r);
            }
        }
    }

    void OnRingCrossed(RingInstance r)
    {
        TCSfx.Play("celebrate", 0.90f);
        TCServices.Haptic();
        TCFx.Shake(0.14f);

        Vector3 origin = _playerTransform != null ? _playerTransform.position : new Vector3(0f, r.targetHeight, 0f);
        StartCoroutine(TCHighScoreMarker.Spawn3DConfettiRoutine(origin, r.targetHeight, 48));

        if (TCGameUI.Instance != null)
        {
            Vector3 popPos = origin + Vector3.up * 0.45f;
            TCGameUI.Instance.Pop($"PASSED #{r.rank} {r.playerName}!", popPos, TCUI.Mint);
        }

        StartCoroutine(RingFlashRoutine(r));
    }

    IEnumerator RingFlashRoutine(RingInstance r)
    {
        for (int i = 0; i < r.tagRoots.Count; i++)
            if (r.tagRoots[i]) StartCoroutine(PunchTransform(r.tagRoots[i], 0.32f, 1.22f));

        Color baseCol = Color.white;
        Color flashCol = new Color(1.45f, 1.45f, 1.45f, 1f);
        const float duration = 1.4f;
        for (float t = 0; t < duration; t += Time.deltaTime)
        {
            float k = Mathf.Sin(t * 10f) * 0.5f + 0.5f;
            Color c = Color.Lerp(baseCol, flashCol, k * (1f - t / duration));
            if (r.ribbonMat)
            {
                if (r.ribbonMat.HasProperty("_Color")) r.ribbonMat.SetColor("_Color", c);
                if (r.ribbonMat.HasProperty("_BaseColor")) r.ribbonMat.SetColor("_BaseColor", c);
            }
            yield return null;
        }
    }

    IEnumerator PunchTransform(Transform t, float dur, float scaleMult)
    {
        if (!t) yield break;
        Vector3 orig = t.localScale;
        for (float e = 0; e < dur; e += Time.deltaTime)
        {
            if (!t) yield break;
            float s = 1f + Mathf.Sin((e / dur) * Mathf.PI) * (scaleMult - 1f);
            t.localScale = orig * s;
            yield return null;
        }
        if (t) t.localScale = orig;
    }

    static Color GetRankAccent(int rank)
    {
        if (rank == 1) return new Color(1.0f, 0.84f, 0.18f, 1f); // Gold #1
        if (rank == 2) return new Color(0.82f, 0.88f, 0.96f, 1f); // Silver #2
        if (rank == 3) return new Color(0.95f, 0.58f, 0.28f, 1f); // Bronze #3
        return (rank % 2 == 0)
            ? new Color(0.22f, 0.78f, 0.96f, 1f)  // Vivid Cyan
            : new Color(0.98f, 0.42f, 0.58f, 1f); // Coral Pink
    }

    static Texture2D CreateStripedRibbonTexture(Color accent, Color dark)
    {
        const int w = 128, h = 64;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
        {
            name = "Leaderboard_Ribbon_Tex",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear
        };

        for (int y = 0; y < h; y++)
        {
            bool isTrim = y < 8 || y >= h - 8;
            for (int x = 0; x < w; x++)
            {
                if (isTrim)
                {
                    tex.SetPixel(x, y, accent);
                }
                else
                {
                    int stripe = ((x + y) / 16) % 2;
                    tex.SetPixel(x, y, stripe == 0 ? dark : Color.Lerp(dark, accent, 0.45f));
                }
            }
        }
        tex.Apply();
        return tex;
    }

    static string SafeName(string n)
    {
        if (string.IsNullOrEmpty(n)) return "Player";
        return n.Length > 16 ? n.Substring(0, 16) : n;
    }
}
