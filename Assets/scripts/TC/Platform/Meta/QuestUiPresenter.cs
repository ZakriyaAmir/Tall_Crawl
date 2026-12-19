#if TALLCRAWL_META
using UnityEngine;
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

    Transform _anchor;
    Transform _menuOrigin;
    bool _menuAnchorLocked;
    float _menuLockTimer;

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
        if (!isGameplay) EnsureMenuCameraTracking(cam);

        EnsureAnchor(cam, isGameplay);
        var canvases = FindObjectsOfType<Canvas>(true);
        for (int i = 0; i < canvases.Length; i++)
            Present(canvases[i], cam);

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
            cam.clearFlags = CameraClearFlags.Skybox;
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

    void Present(Canvas canvas, Camera cam)
    {
        if (canvas == null || !canvas.isRootCanvas || canvas.name == "QuestPointer") return;
        bool hud = canvas.name == "TC_GameUI";
        bool menu = canvas.name == "TC_MenuUI" || canvas.name.StartsWith("TC_");
        if (!hud && !menu) return;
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
    }
}
#endif
