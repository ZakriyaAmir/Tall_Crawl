#if TALLCRAWL_META
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Smart hybrid per-pixel world-space Y cross-fade for Meta Quest only (TALLCRAWL_META).
/// - Zero overlay cylinders and zero skybox mismatch.
/// - Objects completely inside the playable band (-10% below to +50% above spider) keep
///   their 100% original untouched materials, shaders, lighting, shadows, and outlines.
/// - Objects crossing or beyond the fade margin switch to exact PBR (QuestStandardFade) or
///   exact cel+outline (QuestPreBakedFade) clones and cross-fade smoothly pixel-by-pixel
///   along world Y into the real skybox behind them.
/// </summary>
public sealed class QuestTreeFade : MonoBehaviour
{
    // Relative to spider Y:
    // Bottom: opaque down to 10% below spider (-0.35m), fully transparent by -2.80m (before despawn at -3.5m).
    const float BotFullOffset = -0.35f;
    const float BotZeroOffset = -2.80f;

    // Top: opaque up to 50% of 12m spawn range (+6.00m), fully transparent by +10.80m (before spawn at +12m..+16m).
    const float TopFullOffset = 6.00f;
    const float TopZeroOffset = 10.80f;

    static readonly int BotZeroId = Shader.PropertyToID("_QuestFadeBotZeroY");
    static readonly int BotFullId = Shader.PropertyToID("_QuestFadeBotFullY");
    static readonly int TopFullId = Shader.PropertyToID("_QuestFadeTopFullY");
    static readonly int TopZeroId = Shader.PropertyToID("_QuestFadeTopZeroY");

    struct RendererState
    {
        public Renderer renderer;
        public Material[] originalMats;
        public Material[] fadeMats;
        public float halfHeight;
        public bool hasFadeMat;
        public bool usingFadeMats;
        public bool wasHidden;
    }

    Material _stdTemplateMat;
    Material _preBakedTemplateMat;
    Shader _stdFadeShader;
    Shader _preBakedFadeShader;

    readonly Dictionary<Material, Material> _fadeMatCache = new Dictionary<Material, Material>();
    readonly Dictionary<int, RendererState> _states = new Dictionary<int, RendererState>(512);
    readonly List<int> _keyList = new List<int>(512);
    readonly List<Renderer> _tmpRenderers = new List<Renderer>(128);
    float _nextScanTime;

    void Awake()
    {
        EnsureShaders();
    }

    void EnsureShaders()
    {
        if (_stdFadeShader == null)
        {
            _stdTemplateMat = Resources.Load<Material>("Quest/QuestStandardFadeMat");
            _stdFadeShader = _stdTemplateMat != null ? _stdTemplateMat.shader : Shader.Find("TallCrawl/QuestStandardFade");
        }
        if (_preBakedFadeShader == null)
        {
            _preBakedTemplateMat = Resources.Load<Material>("Quest/QuestPreBakedFadeMat");
            _preBakedFadeShader = _preBakedTemplateMat != null ? _preBakedTemplateMat.shader : Shader.Find("TallCrawl/QuestPreBakedFade");
        }
    }

    void LateUpdate()
    {
        var body = player.Instance != null ? player.Instance.p1 : null;
        var track = TCTrack.Instance;
        if (body == null || track == null) return;

        EnsureShaders();
        if (_stdFadeShader == null && _preBakedFadeShader == null) return;

        float py = body.position.y;
        float botZero = py + BotZeroOffset;
        float botFull = py + BotFullOffset;
        float topFull = py + TopFullOffset;
        float topZero = py + TopZeroOffset;

        Shader.SetGlobalFloat(BotZeroId, botZero);
        Shader.SetGlobalFloat(BotFullId, botFull);
        Shader.SetGlobalFloat(TopFullId, topFull);
        Shader.SetGlobalFloat(TopZeroId, topZero);

        if (Time.unscaledTime >= _nextScanTime)
        {
            _nextScanTime = Time.unscaledTime + 0.15f;
            RegisterHierarchy(track.stemParent, true);
            RegisterHierarchy(track.hazardParent, false);
            RegisterHierarchy(track.bonusParent, false);
        }

        List<int> deadKeys = null;
        _keyList.Clear();
        _keyList.AddRange(_states.Keys);

        for (int i = 0; i < _keyList.Count; i++)
        {
            int id = _keyList[i];
            var st = _states[id];
            var r = st.renderer;
            if (r == null)
            {
                if (deadKeys == null) deadKeys = new List<int>();
                deadKeys.Add(id);
                continue;
            }
            if (!r.gameObject.activeInHierarchy) continue;

            float yMin, yMax;
            if (!st.wasHidden)
            {
                var b = r.bounds;
                yMin = b.min.y;
                yMax = b.max.y;
            }
            else
            {
                float cy = r.transform.position.y;
                yMin = cy - st.halfHeight;
                yMax = cy + st.halfHeight;
            }

            // 1. Completely beyond transparent boundary: disable renderer (zero overdraw).
            if (yMax < botZero || yMin > topZero)
            {
                if (!st.wasHidden)
                {
                    r.enabled = false;
                    st.wasHidden = true;
                }
                _states[id] = st;
                continue;
            }

            if (st.wasHidden)
            {
                r.enabled = true;
                st.wasHidden = false;
            }

            if (!st.hasFadeMat)
            {
                _states[id] = st;
                continue;
            }

            // 2. Completely inside opaque playable zone: keep 100% original untouched materials.
            bool needsFade = yMin < botFull || yMax > topFull;
            if (!needsFade)
            {
                if (st.usingFadeMats)
                {
                    r.sharedMaterials = st.originalMats;
                    st.usingFadeMats = false;
                }
            }
            else
            {
                if (!st.usingFadeMats)
                {
                    r.sharedMaterials = st.fadeMats;
                    st.usingFadeMats = true;
                }
            }

            _states[id] = st;
        }

        if (deadKeys != null)
        {
            for (int i = 0; i < deadKeys.Count; i++)
                _states.Remove(deadKeys[i]);
        }
    }

    void RegisterHierarchy(Transform root, bool isTrunk)
    {
        if (root == null) return;
        _tmpRenderers.Clear();
        root.GetComponentsInChildren(true, _tmpRenderers);
        for (int i = 0; i < _tmpRenderers.Count; i++)
        {
            var r = _tmpRenderers[i];
            if (r == null || r is ParticleSystemRenderer) continue;
            int id = r.GetInstanceID();
            if (_states.ContainsKey(id)) continue;

            var orig = r.sharedMaterials;
            if (orig == null || orig.Length == 0) continue;

            var fade = new Material[orig.Length];
            bool hasFade = false;
            for (int m = 0; m < orig.Length; m++)
            {
                var mat = orig[m];
                var converted = GetOrCreateFadeMaterial(mat, isTrunk);
                if (converted != null && converted != mat)
                {
                    fade[m] = converted;
                    hasFade = true;
                }
                else
                {
                    fade[m] = mat;
                }
            }

            float halfH = r.enabled ? Mathf.Max(0.25f, r.bounds.extents.y) : 1.0f;
            _states[id] = new RendererState
            {
                renderer = r,
                originalMats = (Material[])orig.Clone(),
                fadeMats = fade,
                halfHeight = halfH,
                hasFadeMat = hasFade,
                usingFadeMats = false,
                wasHidden = !r.enabled
            };
        }
    }

    Material GetOrCreateFadeMaterial(Material orig, bool isTrunk)
    {
        if (orig == null || orig.shader == null) return orig;
        string sn = orig.shader.name;

        // Leave existing transparent/particle/FX shaders untouched.
        if (sn == "TallCrawl/TCFadeEntity" || sn == "TallCrawl/TCSoapBubble"
            || sn.StartsWith("Particles/") || sn.StartsWith("Sprites/")
            || sn.StartsWith("Legacy Shaders/Particles/") || sn == "TallCrawl/FX Particle")
            return orig;

        if (_fadeMatCache.TryGetValue(orig, out var cached) && cached != null)
            return cached;

        Material mat = null;
        if (sn == "Standard" && _stdFadeShader != null)
        {
            mat = _stdTemplateMat != null ? new Material(_stdTemplateMat) : new Material(_stdFadeShader);
            mat.name = orig.name + "_QuestStdYFade";

            if (orig.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", orig.GetTexture("_MainTex"));
                mat.SetTextureScale("_MainTex", orig.GetTextureScale("_MainTex"));
                mat.SetTextureOffset("_MainTex", orig.GetTextureOffset("_MainTex"));
            }
            if (orig.HasProperty("_Color"))
                mat.SetColor("_Color", orig.GetColor("_Color"));

            if (orig.HasProperty("_BumpMap") && orig.GetTexture("_BumpMap") != null)
            {
                mat.SetTexture("_BumpMap", orig.GetTexture("_BumpMap"));
                mat.SetTextureScale("_BumpMap", orig.GetTextureScale("_BumpMap"));
                mat.SetTextureOffset("_BumpMap", orig.GetTextureOffset("_BumpMap"));
                if (orig.HasProperty("_BumpScale"))
                    mat.SetFloat("_BumpScale", orig.GetFloat("_BumpScale"));
            }

            if (orig.HasProperty("_Glossiness")) mat.SetFloat("_Glossiness", orig.GetFloat("_Glossiness"));
            if (orig.HasProperty("_Metallic")) mat.SetFloat("_Metallic", orig.GetFloat("_Metallic"));

            bool useEmission = orig.IsKeywordEnabled("_EMISSION");
            mat.SetFloat("_UseEmission", useEmission ? 1f : 0f);
            if (useEmission)
            {
                if (orig.HasProperty("_EmissionColor")) mat.SetColor("_EmissionColor", orig.GetColor("_EmissionColor"));
                if (orig.HasProperty("_EmissionMap") && orig.GetTexture("_EmissionMap") != null)
                    mat.SetTexture("_EmissionMap", orig.GetTexture("_EmissionMap"));
            }

            bool useCutoff = orig.IsKeywordEnabled("_ALPHATEST_ON") || (orig.HasProperty("_Mode") && Mathf.Approximately(orig.GetFloat("_Mode"), 1f));
            mat.SetFloat("_UseCutoff", useCutoff ? 1f : 0f);
            if (useCutoff && orig.HasProperty("_Cutoff"))
                mat.SetFloat("_Cutoff", orig.GetFloat("_Cutoff"));

            mat.renderQueue = isTrunk ? 2990 : 2995;
        }
        else if (sn == "TallCrawl/SpiderPreBaked" && _preBakedFadeShader != null)
        {
            mat = new Material(orig);
            mat.shader = _preBakedFadeShader;
            mat.name = orig.name + "_QuestPreBakedYFade";
            mat.renderQueue = 2998;
        }

        if (mat != null)
        {
            _fadeMatCache[orig] = mat;
            return mat;
        }
        return orig;
    }

    void OnDestroy()
    {
        foreach (var kv in _states)
        {
            var st = kv.Value;
            if (st.renderer != null)
            {
                if (st.usingFadeMats) st.renderer.sharedMaterials = st.originalMats;
                if (st.wasHidden) st.renderer.enabled = true;
            }
        }
        _states.Clear();
        foreach (var kv in _fadeMatCache)
        {
            if (kv.Value != null) Destroy(kv.Value);
        }
        _fadeMatCache.Clear();
    }
}
#endif
