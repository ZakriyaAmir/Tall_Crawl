#if TALLCRAWL_META
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR;

/// <summary>
/// Controller ray clicks world-space buttons with the index trigger.
/// When gameplay input is blocked, the thumbstick moves between buttons and A presses the focused one.
/// </summary>
public sealed class QuestUiPointer : MonoBehaviour
{
    readonly List<RaycastResult> _hits = new List<RaycastResult>();
    LineRenderer _line;
    bool _prevTrigger;
    bool _prevClick;
    bool _prevConfirm;
    int _navIndex = -1;
    readonly List<Selectable> _nav = new List<Selectable>();

    void Awake()
    {
        var go = new GameObject("QuestPointer");
        go.transform.SetParent(transform, false);
        _line = go.AddComponent<LineRenderer>();
        _line.positionCount = 2;
        _line.startWidth = 0.006f;
        _line.endWidth = 0.002f;
        _line.material = new Material(Shader.Find("Sprites/Default"));
        _line.startColor = new Color(1f, 0.95f, 0.7f, 0.9f);
        _line.endColor = new Color(1f, 0.95f, 0.7f, 0.15f);
        _line.useWorldSpace = true;
        var module = FindObjectOfType<StandaloneInputModule>();
        if (module != null && !Application.isEditor) module.enabled = false;
    }

    void Update()
    {
        var device = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if (!device.isValid) device = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        Vector3 origin = transform.position;
        Vector3 dir = transform.forward;
        var cam = Camera.main;
        Transform space = cam != null && cam.transform.parent != null ? cam.transform.parent : transform;
        if (device.isValid)
        {
            Vector3 localPos;
            Quaternion localRot;
            bool gotPos = device.TryGetFeatureValue(CommonUsages.devicePosition, out localPos);
            bool gotRot = device.TryGetFeatureValue(CommonUsages.deviceRotation, out localRot);
            if (gotPos) origin = space.TransformPoint(localPos);
            if (gotRot) dir = space.rotation * localRot * Vector3.forward;
        }
        var eventSystem = EventSystem.current;
        GameObject hit = null;
        float hitDist = 4f;
        if (eventSystem != null)
        {
            _hits.Clear();
            RaycastCanvases(origin, dir, _hits);
            if (_hits.Count > 0)
            {
                hit = _hits[0].gameObject;
                hitDist = _hits[0].distance > 0.05f ? _hits[0].distance : 2f;
            }
        }
        Vector3 end = origin + dir.normalized * (hit != null ? Mathf.Clamp(hitDist, 0.2f, 4f) : 2.2f);
        _line.SetPosition(0, origin);
        _line.SetPosition(1, end);

        bool trigger = false;
        if (device.isValid) device.TryGetFeatureValue(CommonUsages.triggerButton, out trigger);
        if (trigger && !_prevTrigger && hit != null) Click(hit);
        _prevTrigger = trigger;

        if (MenusOwnInput())
        {
            Vector2 stick;
            if (device.isValid && device.TryGetFeatureValue(CommonUsages.primary2DAxis, out stick))
            {
                if (stick.y > 0.6f && !_prevClick) Nudge(-1);
                else if (stick.y < -0.6f && !_prevClick) Nudge(1);
                _prevClick = Mathf.Abs(stick.y) > 0.6f;
            }
            bool confirm = false;
            if (device.isValid) device.TryGetFeatureValue(CommonUsages.primaryButton, out confirm);
            if (confirm && !_prevConfirm && _navIndex >= 0 && _navIndex < _nav.Count)
            {
                var btn = _nav[_navIndex] as Button;
                if (btn != null && btn.IsActive() && btn.interactable) btn.onClick.Invoke();
            }
            _prevConfirm = confirm;
        }
        else _prevConfirm = false;
    }

    void RaycastCanvases(Vector3 origin, Vector3 dir, List<RaycastResult> results)
    {
        var raycasters = FindObjectsOfType<GraphicRaycaster>();
        var pointer = new PointerEventData(EventSystem.current);
        for (int i = 0; i < raycasters.Length; i++)
        {
            var raycaster = raycasters[i];
            if (raycaster == null || !raycaster.isActiveAndEnabled) continue;
            var canvas = raycaster.GetComponent<Canvas>();
            if (canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay) continue;
            Camera cam = canvas.worldCamera != null ? canvas.worldCamera : Camera.main;
            if (cam == null) continue;
            // Project the controller ray onto the canvas plane and raycast the UI there.
            var plane = new Plane(-canvas.transform.forward, canvas.transform.position);
            float enter;
            Ray ray = new Ray(origin, dir);
            if (!plane.Raycast(ray, out enter) || enter < 0.05f || enter > 6f) continue;
            Vector3 world = ray.GetPoint(enter);
            Vector2 screen = cam.WorldToScreenPoint(world);
            pointer.position = screen;
            var batch = new List<RaycastResult>();
            raycaster.Raycast(pointer, batch);
            for (int h = 0; h < batch.Count; h++)
            {
                var copy = batch[h];
                copy.distance = enter;
                results.Add(copy);
            }
        }
        results.Sort((a, b) => a.distance.CompareTo(b.distance));
    }

    static void Click(GameObject hit)
    {
        var button = hit.GetComponentInParent<Button>();
        if (button != null && button.IsActive() && button.interactable)
        {
            button.onClick.Invoke();
            return;
        }
        var toggle = hit.GetComponentInParent<Toggle>();
        if (toggle != null && toggle.IsActive() && toggle.interactable) toggle.isOn = !toggle.isOn;
    }

    static bool MenusOwnInput()
    {
        if (player.Instance == null) return true;
        return player.Instance.IsInputBlocked;
    }

    void Nudge(int step)
    {
        CollectNav();
        if (_nav.Count == 0) return;
        _navIndex = (_navIndex + step + _nav.Count) % _nav.Count;
        var eventSystem = EventSystem.current;
        if (eventSystem != null) eventSystem.SetSelectedGameObject(_nav[_navIndex].gameObject);
    }

    void CollectNav()
    {
        _nav.Clear();
        var selectables = FindObjectsOfType<Selectable>();
        for (int i = 0; i < selectables.Length; i++)
        {
            var item = selectables[i];
            if (item == null || !item.IsActive() || !item.interactable) continue;
            if (item.GetComponentInParent<Canvas>() == null) continue;
            _nav.Add(item);
        }
        _nav.Sort((a, b) => b.transform.position.y.CompareTo(a.transform.position.y));
    }
}
#endif
