#if TALLCRAWL_META
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Moves overlay canvases onto the VR rig. Menus are a readable panel. The gameplay HUD is a
/// larger transparent layer so the score and currencies sit at the edges and the trunk shows through.
/// </summary>
public sealed class QuestUiPresenter : MonoBehaviour
{
    const float MenuDistance = 1.9f;
    const float MenuWidth = 1.12f;
    const float HudDistance = 2.45f;
    const float HudWidth = 1.7f;

    Transform _anchor;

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
    }

    void LateUpdate()
    {
        var cam = Camera.main;
        if (cam == null) return;
        EnsureAnchor(cam);
        var canvases = FindObjectsOfType<Canvas>(true);
        for (int i = 0; i < canvases.Length; i++)
            Present(canvases[i], cam);
        PositionAnchor(cam);
    }

    void EnsureAnchor(Camera cam)
    {
        if (_anchor != null) return;
        var go = new GameObject("QuestUiAnchor");
        _anchor = go.transform;
        PositionAnchor(cam);
    }

    void PositionAnchor(Camera cam)
    {
        if (_anchor == null || cam == null) return;
        // Yaw-only follow, slightly below eye level, so the panel stays comfortable while the head looks at the trunk.
        Vector3 flat = cam.transform.forward;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
        flat.Normalize();
        _anchor.SetPositionAndRotation(cam.transform.position + Vector3.down * 0.08f, Quaternion.LookRotation(flat, Vector3.up));
    }

    void Present(Canvas canvas, Camera cam)
    {
        if (canvas == null || canvas.name == "QuestPointer") return;
        bool hud = canvas.name == "TC_GameUI";
        bool menu = canvas.name == "TC_MenuUI" || canvas.name.StartsWith("TC_");
        if (!hud && !menu) return;
        var rt = canvas.transform as RectTransform;
        if (rt == null) return;
        var scaler = canvas.GetComponent<CanvasScaler>();
        Vector2 size = scaler != null ? scaler.referenceResolution : new Vector2(1080f, 1920f);
        if (size.x < 10f) size = new Vector2(1080f, 1920f);
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = cam;
        rt.sizeDelta = size;
        float width = hud ? HudWidth : MenuWidth;
        float distance = hud ? HudDistance : MenuDistance;
        float scale = width / size.x;
        rt.localScale = Vector3.one * scale;
        rt.SetParent(_anchor, false);
        rt.localRotation = Quaternion.identity;
        rt.localPosition = new Vector3(0f, hud ? 0.05f : -0.12f, distance);
        var raycaster = canvas.GetComponent<GraphicRaycaster>();
        if (raycaster != null) raycaster.blockingObjects = GraphicRaycaster.BlockingObjects.None;
    }
}
#endif
