#if TALLCRAWL_META
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;

/// <summary>
/// Quest VR controller pointer for WorldSpace UI canvases:
/// - Tracks Left/Right Touch controllers via OVRInput (with UnityEngine.XR fallback)
/// - Renders visible controller markers, laser ray, and hit reticle on the UI plane
/// - Performs direct 3D plane-to-RectTransform hit testing (camera-independent, sortingOrder-aware)
/// - Supports hover, trigger click, ScrollRect drag, and thumbstick navigation + A button confirm
/// </summary>
public sealed class QuestUiPointer : MonoBehaviour
{
    LineRenderer _line;
    Transform _reticle;
    Transform _leftHandDot;
    Transform _rightHandDot;
    Material _rayMat;

    OVRInput.Controller _activeCtrl = OVRInput.Controller.RTouch;
    bool _prevTrigger;
    bool _prevStickNav;
    bool _prevConfirm;
    int _navIndex = -1;
    readonly List<Selectable> _nav = new List<Selectable>();

    static InputAction _posL, _rotL, _trigL, _stickL;
    static InputAction _posR, _rotR, _trigR, _stickR, _btnA;

    GameObject _hoveredGo;
    GameObject _pressedGo;
    ScrollRect _dragScroll;
    Slider _dragSlider;
    Vector2 _dragLastLocal;
    PointerEventData _pointer;
    TouchScreenKeyboard _activeKeyboard;
    TMPro.TMP_InputField _activeTmpInput;
    InputField _activeLegacyInput;

    struct HitCandidate
    {
        public GameObject go;
        public int sortingOrder;
        public int drawOrder;
        public float distance;
        public Vector3 worldPos;
        public Canvas canvas;
    }
    readonly List<HitCandidate> _candidates = new List<HitCandidate>(32);

    void Awake()
    {
        _rayMat = new Material(Shader.Find("Sprites/Default"));
        _rayMat.color = Color.white;
        _rayMat.renderQueue = 4500;

        var go = new GameObject("QuestPointer");
        go.transform.SetParent(transform, false);
        _line = go.AddComponent<LineRenderer>();
        _line.positionCount = 2;
        _line.startWidth = 0.007f;
        _line.endWidth = 0.003f;
        _line.sharedMaterial = _rayMat;
        _line.sortingOrder = 32767;
        _line.startColor = new Color(1f, 0.92f, 0.62f, 0.95f);
        _line.endColor = new Color(1f, 0.92f, 0.62f, 0.35f);
        _line.useWorldSpace = true;
        _line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        _reticle = CreateDot("QuestPointerReticle", 0.024f, new Color(1f, 0.85f, 0.25f, 1f));
        _leftHandDot = CreateDot("QuestHandL", 0.032f, new Color(0.75f, 0.88f, 1f, 0.85f));
        _rightHandDot = CreateDot("QuestHandR", 0.032f, new Color(1f, 0.85f, 0.55f, 0.95f));

        EnsureControllerActions();

        var module = FindObjectOfType<StandaloneInputModule>();
        if (module != null && !Application.isEditor) module.enabled = false;
    }

    static void EnsureControllerActions()
    {
        if (_posR != null) return;
        _posL = NewAct("XR_L_Pos", "<XRController>{LeftHand}/pointerPosition", "Vector3");
        _rotL = NewAct("XR_L_Rot", "<XRController>{LeftHand}/pointerRotation", "Quaternion");
        _trigL = NewAct("XR_L_Trig", "<XRController>{LeftHand}/triggerPressed", "Button");
        _stickL = NewAct("XR_L_Stick", "<XRController>{LeftHand}/thumbstick", "Vector2");
        _posR = NewAct("XR_R_Pos", "<XRController>{RightHand}/pointerPosition", "Vector3");
        _rotR = NewAct("XR_R_Rot", "<XRController>{RightHand}/pointerRotation", "Quaternion");
        _trigR = NewAct("XR_R_Trig", "<XRController>{RightHand}/triggerPressed", "Button");
        _stickR = NewAct("XR_R_Stick", "<XRController>{RightHand}/thumbstick", "Vector2");
        _btnA = NewAct("XR_R_A", "<XRController>{RightHand}/primaryButton", "Button");
    }

    static InputAction NewAct(string name, string binding, string controlType)
    {
        var a = new InputAction(name, InputActionType.Value, binding, expectedControlType: controlType);
        a.Enable();
        return a;
    }

    Transform CreateDot(string objName, float size, Color tint)
    {
        var d = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        d.name = objName;
        var col = d.GetComponent<Collider>();
        if (col) Destroy(col);
        d.transform.SetParent(transform, false);
        d.transform.localScale = Vector3.one * size;
        var mr = d.GetComponent<MeshRenderer>();
        if (mr)
        {
            var m = new Material(_rayMat);
            m.color = tint;
            mr.sharedMaterial = m;
            mr.sortingOrder = 32767;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }
        d.SetActive(false);
        return d.transform;
    }

    void Update()
    {
        SyncActiveKeyboard();
        var cam = Camera.main;
        Transform space = cam != null && cam.transform.parent != null ? cam.transform.parent : transform;

        bool menusActive = MenusOwnInput();
        if (!menusActive)
        {
            if (_line) _line.enabled = false;
            if (_reticle) _reticle.gameObject.SetActive(false);
            if (_leftHandDot) _leftHandDot.gameObject.SetActive(false);
            if (_rightHandDot) _rightHandDot.gameObject.SetActive(false);
            ClearHoverPress();
            return;
        }
        UpdateHandVisuals(space);

        // Switch active controller automatically when trigger is pressed on either hand
        if (IsTriggerDown(OVRInput.Controller.LTouch, XRNode.LeftHand))
            _activeCtrl = OVRInput.Controller.LTouch;
        else if (IsTriggerDown(OVRInput.Controller.RTouch, XRNode.RightHand))
            _activeCtrl = OVRInput.Controller.RTouch;

        if (!TryGetRay(_activeCtrl, space, out Vector3 origin, out Vector3 dir))
        {
            var alt = _activeCtrl == OVRInput.Controller.RTouch ? OVRInput.Controller.LTouch : OVRInput.Controller.RTouch;
            if (!TryGetRay(alt, space, out origin, out dir))
            {
                if (_line) _line.enabled = false;
                if (_reticle) _reticle.gameObject.SetActive(false);
                if (menusActive) HandleThumbstickAndButtonNav();
                return;
            }
            _activeCtrl = alt;
        }

        bool hasHit = RaycastWorldCanvases(origin, dir, out HitCandidate bestHit, out Vector3 planePoint, out bool hasPlane);
        if (!menusActive && !hasHit)
        {
            if (_line) _line.enabled = false;
            if (_reticle) _reticle.gameObject.SetActive(false);
            ClearHoverPress();
            return;
        }

        if (_line) _line.enabled = true;
        float beamLen = hasHit ? Mathf.Clamp(bestHit.distance - 0.015f, 0.05f, 8f) : (hasPlane ? Mathf.Clamp(Vector3.Distance(origin, planePoint) - 0.015f, 0.05f, 8f) : 2.5f);
        Vector3 end = origin + dir * beamLen;

        if (_line)
        {
            _line.SetPosition(0, origin);
            _line.SetPosition(1, end);
            Color cStart = hasHit ? new Color(0.45f, 1f, 0.55f, 0.98f) : new Color(1f, 0.92f, 0.62f, 0.9f);
            _line.startColor = cStart;
            _line.endColor = hasHit ? new Color(0.45f, 1f, 0.55f, 0.6f) : new Color(1f, 0.92f, 0.62f, 0.25f);
        }
        if (_reticle)
        {
            _reticle.gameObject.SetActive(hasPlane || hasHit);
            if (hasPlane || hasHit) _reticle.position = end - dir * 0.008f;
        }

        EnsurePointerData();
        if (cam != null)
        {
            Vector2 sp = cam.WorldToScreenPoint(end);
            _pointer.delta = sp - _pointer.position;
            _pointer.position = sp;
        }

        GameObject hitGo = hasHit ? bestHit.go : null;
        if (hitGo != _hoveredGo)
        {
            if (_hoveredGo) ExecuteEvents.Execute(_hoveredGo, _pointer, ExecuteEvents.pointerExitHandler);
            _hoveredGo = hitGo;
            if (_hoveredGo) ExecuteEvents.Execute(_hoveredGo, _pointer, ExecuteEvents.pointerEnterHandler);
        }

        bool trigger = IsTriggerHeld(_activeCtrl, _activeCtrl == OVRInput.Controller.LTouch ? XRNode.LeftHand : XRNode.RightHand)
                    || OVRInput.Get(OVRInput.Button.One);
        bool triggerDown = trigger && !_prevTrigger;
        bool triggerUp = !trigger && _prevTrigger;
        _prevTrigger = trigger;

        if (triggerDown && _hoveredGo != null)
        {
            _pressedGo = _hoveredGo;
            _dragSlider = _hoveredGo.GetComponentInParent<Slider>();
            if (_dragSlider != null && !_dragSlider.interactable) _dragSlider = null;
            if (_dragSlider != null)
            {
                _dragScroll = null;
                UpdateSliderFromRay(_dragSlider, origin, dir);
            }
            else
            {
                _dragScroll = _hoveredGo.GetComponentInParent<ScrollRect>();
                if (_dragScroll != null)
                {
                    var srt = _dragScroll.viewport != null ? _dragScroll.viewport : _dragScroll.transform as RectTransform;
                    if (srt != null)
                    {
                        var scrollPlane = new Plane(-srt.forward, srt.position);
                        var scrollRay = new Ray(origin, dir);
                        Vector3 hitPt = scrollPlane.Raycast(scrollRay, out float sEnter) && sEnter > 0f ? scrollRay.GetPoint(sEnter) : end;
                        Vector3 lp = srt.InverseTransformPoint(hitPt);
                        _dragLastLocal = new Vector2(lp.x, lp.y);
                    }
                }
            }
            ExecuteEvents.Execute(_pressedGo, _pointer, ExecuteEvents.pointerDownHandler);
        }

        if (triggerDown && _hoveredGo == null && menusActive)
        {
            TryTapMenuSpider(origin, dir);
        }

        if (trigger && _dragSlider != null)
        {
            UpdateSliderFromRay(_dragSlider, origin, dir);
        }
        else if (trigger && _dragScroll != null)
        {
            var srt = _dragScroll.viewport != null ? _dragScroll.viewport : _dragScroll.transform as RectTransform;
            if (srt != null && _dragScroll.content != null)
            {
                var scrollPlane = new Plane(-srt.forward, srt.position);
                var scrollRay = new Ray(origin, dir);
                if (scrollPlane.Raycast(scrollRay, out float sEnter) && sEnter > 0f)
                {
                    Vector3 lp = srt.InverseTransformPoint(scrollRay.GetPoint(sEnter));
                    Vector2 cur = new Vector2(lp.x, lp.y);
                    Vector2 delta = cur - _dragLastLocal;
                    _dragLastLocal = cur;
                    if (_dragScroll.vertical && Mathf.Abs(delta.y) > 0.25f)
                    {
                        float ch = Mathf.Max(1f, _dragScroll.content.rect.height - srt.rect.height);
                        _dragScroll.verticalNormalizedPosition = Mathf.Clamp01(_dragScroll.verticalNormalizedPosition - delta.y / ch);
                    }
                    if (_dragScroll.horizontal && Mathf.Abs(delta.x) > 0.25f)
                    {
                        float cw = Mathf.Max(1f, _dragScroll.content.rect.width - srt.rect.width);
                        _dragScroll.horizontalNormalizedPosition = Mathf.Clamp01(_dragScroll.horizontalNormalizedPosition - delta.x / cw);
                    }
                }
            }
        }

        if (triggerUp && _pressedGo != null)
        {
            ExecuteEvents.Execute(_pressedGo, _pointer, ExecuteEvents.pointerUpHandler);
            if (_hoveredGo == _pressedGo && _dragSlider == null)
                Click(_pressedGo);
            _pressedGo = null;
            _dragScroll = null;
            _dragSlider = null;
        }
        else if (triggerUp)
        {
            _dragScroll = null;
            _dragSlider = null;
        }

        if (menusActive) HandleThumbstickAndButtonNav();
    }

    static void TryTapMenuSpider(Vector3 origin, Vector3 dir)
    {
        if (player.Instance != null) return;
        if (Physics.Raycast(origin, dir, out RaycastHit hit, 10f))
        {
            var sp = hit.collider.GetComponentInParent<TCCuteSpider>();
            if (sp != null)
            {
                sp.PlayRandomTouch();
                return;
            }
        }
        // Fallback if the menu preview spider has no collider attached
        var spiders = FindObjectsOfType<TCCuteSpider>();
        for (int i = 0; i < spiders.Length; i++)
        {
            var sp = spiders[i];
            if (sp == null || !sp.gameObject.activeInHierarchy) continue;
            Vector3 toSp = sp.transform.position - origin;
            float along = Vector3.Dot(toSp, dir);
            if (along < 0.1f || along > 8f) continue;
            float distSq = (toSp - dir * along).sqrMagnitude;
            if (distSq <= 0.35f * 0.35f)
            {
                sp.PlayRandomTouch();
                return;
            }
        }
    }

    static void UpdateSliderFromRay(Slider slider, Vector3 origin, Vector3 dir)
    {
        if (slider == null) return;
        var rt = (slider.fillRect != null && slider.fillRect.parent is RectTransform fillArea)
            ? fillArea
            : slider.transform as RectTransform;
        if (rt == null) return;

        var plane = new Plane(rt.forward, rt.position);
        var ray = new Ray(origin, dir);
        if (!plane.Raycast(ray, out float enter) || enter <= 0f) return;

        Vector3 local = rt.InverseTransformPoint(ray.GetPoint(enter));
        Rect rect = rt.rect;
        float t = 0f;
        switch (slider.direction)
        {
            case Slider.Direction.LeftToRight:
                t = Mathf.InverseLerp(rect.xMin, rect.xMax, local.x);
                break;
            case Slider.Direction.RightToLeft:
                t = Mathf.InverseLerp(rect.xMax, rect.xMin, local.x);
                break;
            case Slider.Direction.BottomToTop:
                t = Mathf.InverseLerp(rect.yMin, rect.yMax, local.y);
                break;
            case Slider.Direction.TopToBottom:
                t = Mathf.InverseLerp(rect.yMax, rect.yMin, local.y);
                break;
        }
        slider.normalizedValue = Mathf.Clamp01(t);
    }

    void SetVisualsActive(bool active)
    {
        if (_line && _line.enabled != active) _line.enabled = active;
        if (_reticle && _reticle.gameObject.activeSelf != active) _reticle.gameObject.SetActive(active);
        if (_leftHandDot && _leftHandDot.gameObject.activeSelf != active) _leftHandDot.gameObject.SetActive(active);
        if (_rightHandDot && _rightHandDot.gameObject.activeSelf != active) _rightHandDot.gameObject.SetActive(active);
    }

    void ClearHoverPress()
    {
        if (_hoveredGo && _pointer != null) ExecuteEvents.Execute(_hoveredGo, _pointer, ExecuteEvents.pointerExitHandler);
        _hoveredGo = null;
        _pressedGo = null;
        _dragScroll = null;
        _prevTrigger = false;
    }

    void EnsurePointerData()
    {
        if (_pointer == null && EventSystem.current != null)
            _pointer = new PointerEventData(EventSystem.current);
    }

    void UpdateHandVisuals(Transform space)
    {
        if (_leftHandDot)
        {
            bool okL = TryGetRay(OVRInput.Controller.LTouch, space, out Vector3 pL, out _);
            _leftHandDot.gameObject.SetActive(okL);
            if (okL) _leftHandDot.position = pL;
        }
        if (_rightHandDot)
        {
            bool okR = TryGetRay(OVRInput.Controller.RTouch, space, out Vector3 pR, out _);
            _rightHandDot.gameObject.SetActive(okR);
            if (okR) _rightHandDot.position = pR;
        }
    }

    static bool TryGetRay(OVRInput.Controller ctrl, Transform space, out Vector3 origin, out Vector3 dir)
    {
        bool isLeft = ctrl == OVRInput.Controller.LTouch;
        var posAct = isLeft ? _posL : _posR;
        var rotAct = isLeft ? _rotL : _rotR;
        if (posAct != null && rotAct != null)
        {
            Vector3 lp = posAct.ReadValue<Vector3>();
            Quaternion lr = rotAct.ReadValue<Quaternion>();
            if (lp.sqrMagnitude > 1e-6f || (lr != default && lr != Quaternion.identity))
            {
                origin = space.TransformPoint(lp);
                dir = (space.rotation * lr * Vector3.forward).normalized;
                return true;
            }
        }

        XRNode node = isLeft ? XRNode.LeftHand : XRNode.RightHand;
        if (OVRInput.IsControllerConnected(ctrl) || OVRInput.GetControllerPositionTracked(ctrl))
        {
            Vector3 lp = OVRInput.GetLocalControllerPosition(ctrl);
            Quaternion lr = OVRInput.GetLocalControllerRotation(ctrl);
            if (lp.sqrMagnitude > 1e-6f || lr != Quaternion.identity)
            {
                origin = space.TransformPoint(lp);
                dir = (space.rotation * lr * Vector3.forward).normalized;
                return true;
            }
        }
        var dev = InputDevices.GetDeviceAtXRNode(node);
        if (dev.isValid
            && dev.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 pos)
            && dev.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rot))
        {
            origin = space.TransformPoint(pos);
            dir = (space.rotation * rot * Vector3.forward).normalized;
            return true;
        }
        origin = Vector3.zero;
        dir = Vector3.forward;
        return false;
    }

    static bool IsTriggerDown(OVRInput.Controller ctrl, XRNode node)
    {
        var trigAct = ctrl == OVRInput.Controller.LTouch ? _trigL : _trigR;
        if (trigAct != null && trigAct.WasPressedThisFrame()) return true;
        if (OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger, ctrl)) return true;
        var dev = InputDevices.GetDeviceAtXRNode(node);
        return dev.isValid && dev.TryGetFeatureValue(CommonUsages.triggerButton, out bool pressed) && pressed;
    }

    static bool IsTriggerHeld(OVRInput.Controller ctrl, XRNode node)
    {
        var trigAct = ctrl == OVRInput.Controller.LTouch ? _trigL : _trigR;
        if (trigAct != null && trigAct.IsPressed()) return true;
        if (OVRInput.Get(OVRInput.Button.PrimaryIndexTrigger, ctrl)) return true;
        if (OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger, ctrl) > 0.5f) return true;
        var dev = InputDevices.GetDeviceAtXRNode(node);
        return dev.isValid && dev.TryGetFeatureValue(CommonUsages.triggerButton, out bool pressed) && pressed;
    }

    bool RaycastWorldCanvases(Vector3 origin, Vector3 dir, out HitCandidate best, out Vector3 nearestPlanePoint, out bool hasAnyPlane)
    {
        best = default;
        nearestPlanePoint = Vector3.zero;
        hasAnyPlane = false;
        float nearestPlaneDist = float.MaxValue;

        _candidates.Clear();
        var canvases = FindObjectsOfType<Canvas>();
        var ray = new Ray(origin, dir);

        for (int c = 0; c < canvases.Length; c++)
        {
            var canvas = canvases[c];
            if (canvas == null || !canvas.isRootCanvas || !canvas.gameObject.activeInHierarchy) continue;
            if (canvas.renderMode != RenderMode.WorldSpace) continue;

            var plane = new Plane(-canvas.transform.forward, canvas.transform.position);
            if (!plane.Raycast(ray, out float enter) || enter < 0.05f || enter > 10f) continue;

            Vector3 hitWorld = ray.GetPoint(enter);
            var rootRt = canvas.transform as RectTransform;
            if (rootRt != null)
            {
                Vector3 rootLocal = rootRt.InverseTransformPoint(hitWorld);
                if (rootRt.rect.Contains(new Vector2(rootLocal.x, rootLocal.y)) && enter < nearestPlaneDist)
                {
                    nearestPlaneDist = enter;
                    nearestPlanePoint = hitWorld;
                    hasAnyPlane = true;
                }
            }

            // Test all active Selectables on this WorldSpace canvas directly in local RectTransform space
            var selectables = canvas.GetComponentsInChildren<Selectable>(false);
            for (int i = 0; i < selectables.Length; i++)
            {
                var sel = selectables[i];
                if (sel == null || !sel.IsActive() || !sel.interactable) continue;
                if (!IsCanvasGroupInteractive(sel.transform)) continue;
                if (TCUI.BlockedByModal(sel.transform)) continue;

                var rt = sel.transform as RectTransform;
                if (rt == null) continue;
                Vector3 lp = rt.InverseTransformPoint(hitWorld);
                if (!rt.rect.Contains(new Vector2(lp.x, lp.y))) continue;
                if (!IsInsideMasks(rt, hitWorld)) continue;

                var ownCanvas = sel.GetComponentInParent<Canvas>();
                int order = EffectiveOrder(ownCanvas, canvas);
                _candidates.Add(new HitCandidate
                {
                    go = sel.gameObject,
                    sortingOrder = order,
                    drawOrder = sel.transform.GetSiblingIndex(),
                    distance = enter,
                    worldPos = hitWorld,
                    canvas = canvas
                });
            }

            // Also include non-Selectable spider preview tap surfaces (TCPreviewTap)
            var taps = canvas.GetComponentsInChildren<TCPreviewTap>(false);
            for (int i = 0; i < taps.Length; i++)
            {
                var tap = taps[i];
                if (tap == null || !tap.isActiveAndEnabled) continue;
                if (!IsCanvasGroupInteractive(tap.transform)) continue;
                if (TCUI.BlockedByModal(tap.transform)) continue;

                var rt = tap.transform as RectTransform;
                if (rt == null) continue;
                Vector3 lp = rt.InverseTransformPoint(hitWorld);
                if (!rt.rect.Contains(new Vector2(lp.x, lp.y))) continue;
                if (!IsInsideMasks(rt, hitWorld)) continue;

                var ownCanvas = tap.GetComponentInParent<Canvas>();
                int order = EffectiveOrder(ownCanvas, canvas);
                _candidates.Add(new HitCandidate
                {
                    go = tap.gameObject,
                    sortingOrder = order,
                    drawOrder = tap.transform.GetSiblingIndex(),
                    distance = enter,
                    worldPos = hitWorld,
                    canvas = canvas
                });
            }

            // Allow dragging anywhere inside a ScrollRect viewport (not just over child Selectables)
            var scrolls = canvas.GetComponentsInChildren<ScrollRect>(false);
            for (int i = 0; i < scrolls.Length; i++)
            {
                var sr = scrolls[i];
                if (sr == null || !sr.isActiveAndEnabled) continue;
                if (!IsCanvasGroupInteractive(sr.transform)) continue;
                if (TCUI.BlockedByModal(sr.transform)) continue;

                var rt = sr.viewport != null ? sr.viewport : sr.transform as RectTransform;
                if (rt == null) continue;
                Vector3 lp = rt.InverseTransformPoint(hitWorld);
                if (!rt.rect.Contains(new Vector2(lp.x, lp.y))) continue;
                if (!IsInsideMasks(rt, hitWorld)) continue;

                var ownCanvas = sr.GetComponentInParent<Canvas>();
                int order = EffectiveOrder(ownCanvas, canvas);
                _candidates.Add(new HitCandidate
                {
                    go = sr.gameObject,
                    sortingOrder = order,
                    drawOrder = sr.transform.GetSiblingIndex(),
                    distance = enter,
                    worldPos = hitWorld,
                    canvas = canvas
                });
            }
        }

        if (_candidates.Count == 0) return false;

        _candidates.Sort((a, b) =>
        {
            int ord = b.sortingOrder.CompareTo(a.sortingOrder);
            if (ord != 0) return ord;
            int depth = GetHierarchyDepth(b.go.transform).CompareTo(GetHierarchyDepth(a.go.transform));
            if (depth != 0) return depth;
            int sib = b.drawOrder.CompareTo(a.drawOrder);
            if (sib != 0) return sib;
            return a.distance.CompareTo(b.distance);
        });

        best = _candidates[0];
        // Ensure a higher-sortingOrder opaque Graphic (e.g. open modal backdrop/card) isn't occluding this Selectable
        var graphics = best.canvas.GetComponentsInChildren<Graphic>(false);
        for (int g = 0; g < graphics.Length; g++)
        {
            var gr = graphics[g];
            if (gr == null || !gr.raycastTarget || !gr.isActiveAndEnabled) continue;
            if (!IsCanvasGroupInteractive(gr.transform)) continue;
            var gCanvas = gr.GetComponentInParent<Canvas>();
            int gOrder = EffectiveOrder(gCanvas, best.canvas);
            if (gOrder <= best.sortingOrder) continue;
            var grt = gr.rectTransform;
            Vector3 lp = grt.InverseTransformPoint(best.worldPos);
            if (grt.rect.Contains(new Vector2(lp.x, lp.y)) && IsInsideMasks(grt, best.worldPos))
                return false;
        }
        return true;
    }

    static int EffectiveOrder(Canvas own, Canvas root)
    {
        if (own != null && own.overrideSorting) return own.sortingOrder;
        return root != null ? root.sortingOrder : 0;
    }

    static int GetHierarchyDepth(Transform t)
    {
        int d = 0;
        while (t != null) { d++; t = t.parent; }
        return d;
    }

    static bool IsCanvasGroupInteractive(Transform t)
    {
        while (t != null)
        {
            var cg = t.GetComponent<CanvasGroup>();
            if (cg != null)
            {
                if (!cg.blocksRaycasts || !cg.interactable || cg.alpha < 0.05f) return false;
                if (cg.ignoreParentGroups) break;
            }
            t = t.parent;
        }
        return true;
    }

    static bool IsInsideMasks(RectTransform target, Vector3 worldPos)
    {
        Transform p = target.parent;
        while (p != null)
        {
            if (p.GetComponent<RectMask2D>() != null || p.GetComponent<Mask>() != null)
            {
                var mrt = p as RectTransform;
                if (mrt != null)
                {
                    Vector3 lp = mrt.InverseTransformPoint(worldPos);
                    if (!mrt.rect.Contains(new Vector2(lp.x, lp.y))) return false;
                }
            }
            p = p.parent;
        }
        return true;
    }

    void HandleThumbstickAndButtonNav()
    {
        var stickAct = _activeCtrl == OVRInput.Controller.LTouch ? _stickL : _stickR;
        Vector2 stick = stickAct != null ? stickAct.ReadValue<Vector2>() : Vector2.zero;
        if (stick.sqrMagnitude < 0.01f)
            stick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, _activeCtrl);
        if (stick.sqrMagnitude < 0.01f)
        {
            var dev = InputDevices.GetDeviceAtXRNode(_activeCtrl == OVRInput.Controller.LTouch ? XRNode.LeftHand : XRNode.RightHand);
            if (dev.isValid) dev.TryGetFeatureValue(CommonUsages.primary2DAxis, out stick);
        }

        if (stick.y > 0.6f && !_prevStickNav) Nudge(-1);
        else if (stick.y < -0.6f && !_prevStickNav) Nudge(1);
        _prevStickNav = Mathf.Abs(stick.y) > 0.6f;

        bool confirm = (_btnA != null && _btnA.WasPressedThisFrame()) || OVRInput.GetDown(OVRInput.Button.One);
        if (!confirm)
        {
            var dev = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            bool btn = false;
            if (dev.isValid && dev.TryGetFeatureValue(CommonUsages.primaryButton, out btn))
                confirm = btn && !_prevConfirm;
            _prevConfirm = btn;
        }
        else _prevConfirm = false;

        if (confirm && _navIndex >= 0 && _navIndex < _nav.Count)
        {
            var b = _nav[_navIndex] as Button;
            if (b != null && b.IsActive() && b.interactable)
            {
                TCAudio.Click();
                b.onClick.Invoke();
            }
        }
    }

    void Click(GameObject hit)
    {
        if (hit == null) return;
        var button = hit.GetComponentInParent<Button>();
        if (button != null && button.IsActive() && button.interactable)
        {
            TCAudio.Click();
            button.onClick.Invoke();
            return;
        }
        var toggle = hit.GetComponentInParent<Toggle>();
        if (toggle != null && toggle.IsActive() && toggle.interactable)
        {
            toggle.isOn = !toggle.isOn;
            return;
        }
        if (_pointer != null)
            ExecuteEvents.ExecuteHierarchy(hit, _pointer, ExecuteEvents.pointerClickHandler);

        var tmpInput = hit.GetComponentInParent<TMPro.TMP_InputField>();
        if (tmpInput != null && tmpInput.IsActive() && tmpInput.interactable)
        {
            tmpInput.Select();
            tmpInput.ActivateInputField();
            _activeTmpInput = tmpInput;
            _activeLegacyInput = null;
            TouchScreenKeyboard.hideInput = false;
            _activeKeyboard = TouchScreenKeyboard.Open(tmpInput.text ?? "", TouchScreenKeyboardType.Default, false, tmpInput.multiLine, false, false, "", tmpInput.characterLimit);
            return;
        }
        var legacyInput = hit.GetComponentInParent<InputField>();
        if (legacyInput != null && legacyInput.IsActive() && legacyInput.interactable)
        {
            legacyInput.Select();
            legacyInput.ActivateInputField();
            _activeLegacyInput = legacyInput;
            _activeTmpInput = null;
            TouchScreenKeyboard.hideInput = false;
            _activeKeyboard = TouchScreenKeyboard.Open(legacyInput.text ?? "", TouchScreenKeyboardType.Default, false, legacyInput.multiLine, false, false, "", legacyInput.characterLimit);
        }
    }

    void SyncActiveKeyboard()
    {
        if (_activeKeyboard == null) return;
        if (_activeTmpInput != null && _activeTmpInput.text != _activeKeyboard.text)
        {
            _activeTmpInput.text = _activeKeyboard.text;
            _activeTmpInput.ForceLabelUpdate();
        }
        else if (_activeLegacyInput != null && _activeLegacyInput.text != _activeKeyboard.text)
        {
            _activeLegacyInput.text = _activeKeyboard.text;
        }

        if (_activeKeyboard.status != TouchScreenKeyboard.Status.Visible)
        {
            if (_activeTmpInput != null) _activeTmpInput.DeactivateInputField();
            if (_activeLegacyInput != null) _activeLegacyInput.DeactivateInputField();
            _activeKeyboard = null;
            _activeTmpInput = null;
            _activeLegacyInput = null;
        }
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
            if (!IsCanvasGroupInteractive(item.transform)) continue;
            if (TCUI.BlockedByModal(item.transform)) continue;
            if (item.GetComponentInParent<Canvas>() == null) continue;
            _nav.Add(item);
        }
        _nav.Sort((a, b) => b.transform.position.y.CompareTo(a.transform.position.y));
    }
}
#endif
