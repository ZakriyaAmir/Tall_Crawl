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
    // Bottom: 50% shorter fade span (-2.10m opaque -> -4.15m transparent, 2.05m span).
    const float BotFullOffset = -2.10f;
    const float BotZeroOffset = -4.15f;

    // Top: 50% shorter fade span (+3.90m opaque -> +5.46m transparent, 1.56m span).
    const float TopFullOffset = 3.90f;
    const float TopZeroOffset = 5.46f;

    static readonly int BotZeroId = Shader.PropertyToID("_QuestFadeBotZeroY");
    static readonly int BotFullId = Shader.PropertyToID("_QuestFadeBotFullY");
    static readonly int TopFullId = Shader.PropertyToID("_QuestFadeTopFullY");
    static readonly int TopZeroId = Shader.PropertyToID("_QuestFadeTopZeroY");

    struct RendererState
    {
        public Renderer renderer;
        public MeshFilter meshFilter;
        public Material[] originalMats;
        public Material[] fadeMats;
        public float halfHeight;
        public bool isTrunk;
        public bool hasFadeMat;
        public bool usingFadeMats;
        public bool wasHidden;
    }

    Material _stdTemplateMat;
    Material _preBakedTemplateMat;
    Material _fxTemplateMat;
    Material _addTemplateMat;
    Shader _stdFadeShader;
    Shader _preBakedFadeShader;
    Shader _fxFadeShader;
    Shader _addFadeShader;

    readonly Dictionary<Material, Material> _fadeMatCache = new Dictionary<Material, Material>();
    readonly Dictionary<Mesh, Mesh> _caplessMeshCache = new Dictionary<Mesh, Mesh>();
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
        if (_fxFadeShader == null)
        {
            _fxTemplateMat = Resources.Load<Material>("Quest/QuestFxParticleFadeMat");
            _fxFadeShader = _fxTemplateMat != null ? _fxTemplateMat.shader : Shader.Find("TallCrawl/QuestFxParticleFade");
        }
        if (_addFadeShader == null)
        {
            _addTemplateMat = Resources.Load<Material>("Quest/QuestAdditiveFadeMat");
            _addFadeShader = _addTemplateMat != null ? _addTemplateMat.shader : Shader.Find("TallCrawl/QuestAdditiveFade");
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
            else if (st.meshFilter != null && st.meshFilter.sharedMesh != null)
            {
                // Use live mesh bounds (critical for procedural world-space meshes like TCSnake's Body,
                // whose transform stays at (0,0,0) while its vertices move down the trunk!).
                var mb = st.meshFilter.sharedMesh.bounds;
                float cy = r.transform.TransformPoint(mb.center).y;
                float extY = Mathf.Abs(r.transform.lossyScale.y) * mb.extents.y;
                yMin = cy - extY;
                yMax = cy + extY;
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

            // Detect runtime material swaps on pooled objects (e.g. TCCoinString assigning sharedOrangeMaterial
            // to the first coin of a coin string) and re-cache so the swapped material is never overwritten!
            var curMats = r.sharedMaterials;
            if (curMats != null && curMats.Length == st.originalMats.Length)
            {
                bool externallySwapped = false;
                for (int m = 0; m < curMats.Length; m++)
                {
                    if (curMats[m] != st.originalMats[m] && curMats[m] != st.fadeMats[m])
                    {
                        externallySwapped = true;
                        break;
                    }
                }
                if (externallySwapped)
                {
                    RebuildStateMaterials(ref st, curMats);
                    st.usingFadeMats = false;
                }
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

    void RebuildStateMaterials(ref RendererState st, Material[] curMats)
    {
        var fade = new Material[curMats.Length];
        bool hasFade = false;
        for (int m = 0; m < curMats.Length; m++)
        {
            var mat = curMats[m];
            var converted = GetOrCreateFadeMaterial(mat, st.isTrunk);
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
        st.originalMats = (Material[])curMats.Clone();
        st.fadeMats = fade;
        st.hasFadeMat = hasFade;
    }

    Mesh GetOrCreateCaplessMesh(Mesh src)
    {
        if (src == null) return null;
        if (_caplessMeshCache.TryGetValue(src, out var cached) && cached != null)
            return cached;

        var verts = src.vertices;
        var tris = src.triangles;
        var b = src.bounds;
        const float eps = 0.01f;

        var keptTris = new List<int>(tris.Length);
        for (int i = 0; i < tris.Length; i += 3)
        {
            int i0 = tris[i], i1 = tris[i + 1], i2 = tris[i + 2];
            Vector3 v0 = verts[i0], v1 = verts[i1], v2 = verts[i2];
            Vector3 fn = Vector3.Cross(v1 - v0, v2 - v0);
            float len = fn.magnitude;
            float ny = len > 1e-6f ? Mathf.Abs(fn.y / len) : 0f;

            bool allTop = Mathf.Abs(v0.y - b.max.y) < eps && Mathf.Abs(v1.y - b.max.y) < eps && Mathf.Abs(v2.y - b.max.y) < eps;
            bool allBot = Mathf.Abs(v0.y - b.min.y) < eps && Mathf.Abs(v1.y - b.min.y) < eps && Mathf.Abs(v2.y - b.min.y) < eps;
            if (allTop || allBot || ny > 0.9f) continue;

            keptTris.Add(i0);
            keptTris.Add(i1);
            keptTris.Add(i2);
        }

        if (keptTris.Count == tris.Length || keptTris.Count == 0)
        {
            _caplessMeshCache[src] = src;
            return src;
        }

        var copy = Instantiate(src);
        copy.name = src.name + "_QuestCapless";
        copy.triangles = keptTris.ToArray();
        copy.RecalculateBounds();
        _caplessMeshCache[src] = copy;
        return copy;
    }

    void RegisterHierarchy(Transform root, bool isTrunk)
    {
        if (root == null) return;
        _tmpRenderers.Clear();
        root.GetComponentsInChildren(true, _tmpRenderers);
        for (int i = 0; i < _tmpRenderers.Count; i++)
        {
            var r = _tmpRenderers[i];
            if (r == null) continue;
            int id = r.GetInstanceID();
            if (_states.ContainsKey(id)) continue;

            var mf = r.GetComponent<MeshFilter>();
            if (isTrunk && mf != null && mf.sharedMesh != null)
            {
                var capless = GetOrCreateCaplessMesh(mf.sharedMesh);
                if (capless != null && capless != mf.sharedMesh)
                    mf.sharedMesh = capless;
            }

            var orig = r.sharedMaterials;
            if (orig == null || orig.Length == 0) continue;

            float halfH = r.enabled ? Mathf.Max(0.25f, r.bounds.extents.y) : 1.0f;
            var st = new RendererState
            {
                renderer = r,
                meshFilter = mf,
                halfHeight = halfH,
                isTrunk = isTrunk,
                usingFadeMats = false,
                wasHidden = !r.enabled
            };
            RebuildStateMaterials(ref st, orig);
            _states[id] = st;
        }
    }

    Material GetOrCreateFadeMaterial(Material orig, bool isTrunk)
    {
        if (orig == null || orig.shader == null) return orig;
        string sn = orig.shader.name;

        // Leave unrelated transparent/film/UI shaders untouched.
        if (sn == "TallCrawl/TCFadeEntity" || sn == "TallCrawl/TCSoapBubble"
            || sn.StartsWith("Particles/") || sn.StartsWith("Sprites/"))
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
        else if (sn == "TallCrawl/FX Particle" && _fxFadeShader != null)
        {
            mat = new Material(orig);
            mat.shader = _fxFadeShader;
            mat.name = orig.name + "_QuestFxYFade";
            mat.renderQueue = 3000;
        }
        else if (sn == "Legacy Shaders/Particles/Additive" && _addFadeShader != null)
        {
            mat = new Material(orig);
            mat.shader = _addFadeShader;
            mat.name = orig.name + "_QuestAddYFade";
            mat.renderQueue = 3000;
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
        foreach (var kv in _caplessMeshCache)
        {
            if (kv.Value != null && kv.Value != kv.Key) Destroy(kv.Value);
        }
        _caplessMeshCache.Clear();
    }
}
#endif
