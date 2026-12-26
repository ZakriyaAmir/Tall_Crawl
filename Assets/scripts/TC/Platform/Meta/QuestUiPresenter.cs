#if TALLCRAWL_META
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Places all canvases cleanly in 3D WorldSpace (never glued to the player's head):
/// - MainMenu: fixed at one world position in front of initial eye pose; player can look around freely.
/// - Gameplay: anchored to QuestViewRig's orbit frame around the trunk, not HMD head rotation.
/// </summary>
[DefaultExecutionOrder(110)]
public sealed class QuestUiPresenter : MonoBehaviour
{
    const float MenuDistance = 1.95f;
    const float MenuWidth = 1.18f;
    const float HudDistance = 2.45f;
    const float HudWidth = 2.45f;
    const int UiOverlayQueueBase = 4000;

    static readonly Dictionary<int, Material> _overlayMatCache = new Dictionary<int, Material>();
    static readonly Dictionary<Material, int> _overlayMatQueues = new Dictionary<Material, int>();
    static Shader _uiOverlayShader;
    static Shader _tmpMobileOverlayShader;
    static Shader _tmpFullOverlayShader;
    static bool _shadersLookedUp;

    Transform _anchor;
    Transform _menuOrigin;
    bool _menuAnchorLocked;
    float _menuLockTimer;
    float _nextHudOverlayRefresh;
    float _nextFxOverlayRefresh;

    void OnEnable()
    {
        SceneManager.sceneLoaded += OnScene;
    }

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnScene;
    }

    void OnScene(Scene scene, LoadSceneMode mode)
    {
        _anchor = null;
        _menuOrigin = null;
        _menuAnchorLocked = false;
        _menuLockTimer = 0f;
    }

    void LateUpdate()
    {
        var cam = Camera.main;
        if (cam == null) return;

        bool isGameplay = player.Instance != null;
        if (!isGameplay)
        {
            EnsureMenuCameraTracking(cam);
            QuestPassthrough.Apply(cam);
        }

        EnsureAnchor(cam, isGameplay);
        var canvases = FindObjectsOfType<Canvas>(true);
        for (int i = 0; i < canvases.Length; i++)
            Present(canvases[i], cam, isGameplay);

        if (isGameplay)
            PositionGameplayAnchor(cam);
    }

    void EnsureMenuCameraTracking(Camera cam)
    {
        if (_menuOrigin == null && cam.transform.parent == null)
        {
            _menuOrigin = new GameObject("QuestMenuOrigin").transform;
            _menuOrigin.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            cam.transform.SetParent(_menuOrigin, false);
            cam.transform.localPosition = Vector3.zero;
            cam.transform.localRotation = Quaternion.identity;
            cam.clearFlags = QuestPassthrough.Enabled ? CameraClearFlags.SolidColor : CameraClearFlags.Skybox;
            if (QuestPassthrough.Enabled) cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 500f;
            cam.stereoTargetEye = StereoTargetEyeMask.Both;
        }
        QuestViewRig.EnsureHeadTracking(cam);
    }

    void EnsureAnchor(Camera cam, bool isGameplay)
    {
        if (_anchor == null)
        {
            var go = new GameObject("QuestUiAnchor");
            _anchor = go.transform;
            if (isGameplay) PositionGameplayAnchor(cam);
            else PositionInitialMenuAnchor(cam);
        }
        if (!isGameplay && !_menuAnchorLocked)
        {
            _menuLockTimer += Time.unscaledDeltaTime;
            PositionInitialMenuAnchor(cam);
            if (cam.transform.localPosition.y > 0.25f || cam.transform.localRotation != Quaternion.identity || _menuLockTimer > 0.35f)
                _menuAnchorLocked = true;
        }
    }

    void PositionInitialMenuAnchor(Camera cam)
    {
        if (_anchor == null || cam == null) return;
        float eyeY = cam.transform.position.y > 0.25f ? cam.transform.position.y : 1.35f;
        Vector3 flat = cam.transform.forward;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
        _anchor.SetPositionAndRotation(new Vector3(cam.transform.position.x, eyeY, cam.transform.position.z), Quaternion.LookRotation(flat.normalized, Vector3.up));
    }

    void PositionGameplayAnchor(Camera cam)
    {
        if (_anchor == null || cam == null) return;
        // Anchor to QuestViewRig's orbit frame (play area facing the trunk), NOT HMD head orientation!
        var viewRig = GetComponent<QuestViewRig>();
        Transform space = (viewRig != null && viewRig.RigTransform != null)
            ? viewRig.RigTransform
            : (cam.transform.parent != null ? cam.transform.parent : cam.transform);

        Vector3 flat = space.forward;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
        flat.Normalize();
        float eyeY = cam.transform.position.y;
        _anchor.SetPositionAndRotation(new Vector3(space.position.x, eyeY, space.position.z), Quaternion.LookRotation(flat, Vector3.up));
    }

    void Present(Canvas canvas, Camera cam, bool isGameplay)
    {
        if (canvas == null || !canvas.isRootCanvas || canvas.name == "QuestPointer") return;
        bool hud = canvas.name == "TC_GameUI";
        bool fx = canvas.name == "TC_FX";
        bool menu = canvas.name == "TC_MenuUI" || canvas.name.StartsWith("TC_");
        if (!hud && !menu) return;
        if (canvas.name == "TC_MenuUI")
        {
            var bg = canvas.transform.Find("BG");
            if (bg != null)
            {
                bool showBg = !QuestPassthrough.Enabled;
                if (bg.gameObject.activeSelf != showBg) bg.gameObject.SetActive(showBg);
            }
        }
        var rt = canvas.transform as RectTransform;
        if (rt == null) return;
        var scaler = canvas.GetComponent<CanvasScaler>();
        Vector2 size = scaler != null ? scaler.referenceResolution : new Vector2(1080f, 1920f);
        if (size.x < 10f) size = new Vector2(1080f, 1920f);
        if (canvas.renderMode != RenderMode.WorldSpace) canvas.renderMode = RenderMode.WorldSpace;
        if (canvas.worldCamera != cam) canvas.worldCamera = cam;
        rt.sizeDelta = size;
        float width = hud ? HudWidth : MenuWidth;
        float distance = hud ? HudDistance : MenuDistance;
        float scale = width / size.x;
        rt.localScale = Vector3.one * scale;
        if (rt.parent != _anchor) rt.SetParent(_anchor, false);
        rt.localRotation = Quaternion.identity;
        rt.localPosition = new Vector3(0f, 0f, distance);
        var raycaster = canvas.GetComponent<GraphicRaycaster>();
        if (raycaster != null) raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;

        if (isGameplay && hud && Time.unscaledTime >= _nextHudOverlayRefresh)
        {
            _nextHudOverlayRefresh = Time.unscaledTime + 0.15f;
            ApplyAlwaysOnTop(canvas);
        }
        else if (isGameplay && fx && Time.unscaledTime >= _nextFxOverlayRefresh)
        {
            _nextFxOverlayRefresh = Time.unscaledTime + 0.15f;
            ApplyAlwaysOnTop(canvas);
        }
    }

    static void EnsureOverlayShaders()
    {
        if (_shadersLookedUp) return;
        _shadersLookedUp = true;

        var uiMat = Resources.Load<Material>("Quest/QuestUIOverlayMat");
        _uiOverlayShader = uiMat != null ? uiMat.shader : Shader.Find("TallCrawl/QuestUIOverlay");

        var tmpMobMat = Resources.Load<Material>("Quest/QuestTMPOverlayMat");
        _tmpMobileOverlayShader = tmpMobMat != null ? tmpMobMat.shader : Shader.Find("TextMeshPro/Mobile/Distance Field Overlay");

        var tmpFullMat = Resources.Load<Material>("Quest/QuestTMPFullOverlayMat");
        _tmpFullOverlayShader = tmpFullMat != null ? tmpFullMat.shader : Shader.Find("TextMeshPro/Distance Field Overlay");
    }

    static int QueueFor(Component c, int fallbackSortOrder)
    {
        var cv = c.GetComponentInParent<Canvas>(true);
        int sort = cv != null ? cv.sortingOrder : fallbackSortOrder;
        return UiOverlayQueueBase + Mathf.Clamp(sort, 0, 200);
    }

    static void ApplyAlwaysOnTop(Canvas rootCanvas)
    {
        EnsureOverlayShaders();
        int fallbackSort = rootCanvas.sortingOrder;

        if (_uiOverlayShader != null)
        {
            var graphics = rootCanvas.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                var g = graphics[i];
                if (g == null || g is TMP_Text || g is TMP_SubMeshUI) continue;
                var mat = g.material;
                if (mat == null) continue;
                int queue = QueueFor(g, fallbackSort);
                if (_overlayMatQueues.TryGetValue(mat, out int curQ) && curQ == queue) continue;
                g.material = GetOverlayMaterial(mat, _uiOverlayShader, queue);
            }
        }

        if (_tmpMobileOverlayShader != null || _tmpFullOverlayShader != null)
        {
            var texts = rootCanvas.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                var t = texts[i];
                if (t == null) continue;
                var mat = t.fontSharedMaterial;
                if (mat == null) continue;
                int queue = QueueFor(t, fallbackSort);
                if (_overlayMatQueues.TryGetValue(mat, out int curQ) && curQ == queue) continue;
                var targetShader = ChooseTmpOverlayShader(mat.shader);
                if (targetShader != null)
                    t.fontSharedMaterial = GetOverlayMaterial(mat, targetShader, queue);
            }

            var subs = rootCanvas.GetComponentsInChildren<TMP_SubMeshUI>(true);
            for (int i = 0; i < subs.Length; i++)
            {
                var s = subs[i];
                if (s == null) continue;
                var mat = s.sharedMaterial;
                if (mat == null) continue;
                int queue = QueueFor(s, fallbackSort);
                if (_overlayMatQueues.TryGetValue(mat, out int curQ) && curQ == queue) continue;
                var targetShader = ChooseTmpOverlayShader(mat.shader);
                if (targetShader != null)
                    s.sharedMaterial = GetOverlayMaterial(mat, targetShader, queue);
            }
        }
    }

    static Shader ChooseTmpOverlayShader(Shader src)
    {
        if (src != null && !src.name.Contains("Mobile") && _tmpFullOverlayShader != null)
            return _tmpFullOverlayShader;
        return _tmpMobileOverlayShader != null ? _tmpMobileOverlayShader : _tmpFullOverlayShader;
    }

    static Material GetOverlayMaterial(Material src, Shader targetShader, int queue)
    {
        int key = src.GetInstanceID() ^ (targetShader.GetInstanceID() * 31) ^ (queue * 397);
        if (_overlayMatCache.TryGetValue(key, out var cached) && cached != null)
            return cached;

        var m = new Material(src) { name = src.name + " (QuestOverlay)" };
        m.shader = targetShader;
        m.shaderKeywords = src.shaderKeywords;
        if (m.HasProperty("unity_GUIZTestMode"))
            m.SetInt("unity_GUIZTestMode", (int)CompareFunction.Always);
        if (m.HasProperty("_ZTest"))
            m.SetInt("_ZTest", (int)CompareFunction.Always);
        m.renderQueue = queue;

        _overlayMatCache[key] = m;
        _overlayMatQueues[m] = queue;
        return m;
    }
}
#endif
