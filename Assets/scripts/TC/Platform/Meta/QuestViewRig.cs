#if TALLCRAWL_META
using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;

/// <summary>
/// Puts the VR head where the phone camera sits: outside the trunk, looking back at the spider.
/// Head tracking is the camera's local pose via bound TrackedPoseDriver. The rig carries the gameplay orbit.
/// </summary>
[DefaultExecutionOrder(100)]
public sealed class QuestViewRig : MonoBehaviour
{
    // Scene Main Camera local pose on the player (gameplay.unity), scaled 1.5x further from the tree
    // so the tree spawns 1.5x away from the player while keeping the 26.6 deg upward gaze.
    static readonly Vector3 MobileLocalPos = new Vector3(0f, -2.46f, 4.875f);
    static readonly Quaternion MobileLocalRot = new Quaternion(0f, -0.9730986f, -0.23038925f, 0f);

    Transform _rig;
    Transform _lastBody;
    Camera _cam;
    bool _detached;
    bool _passthroughCleared;

    Vector3 _grabLocalOffset;
    OVRInput.Controller _grabCtrl = OVRInput.Controller.None;
    Vector3 _lastHandLocalPos;

    static InputAction _hmdPosAction;
    static InputAction _hmdRotAction;
    static InputAction _hmdStateAction;

    public Transform RigTransform => _rig;
    public static bool IsGrabbingGameplay { get; private set; }

    void LateUpdate()
    {
        var body = player.Instance != null ? player.Instance.p1 : null;
        var cam = Camera.main;
        if (body == null || cam == null) return;
        if (body != _lastBody)
        {
            _lastBody = body;
            // Keep _grabLocalOffset across the whole app session (resets on app quit/relaunch).
            _grabCtrl = OVRInput.Controller.None;
            IsGrabbingGameplay = false;
        }
        _cam = cam;
        EnsureRig(cam, body);
        EnsureHeadTracking(cam);
        UpdateWorldGrab(body);
        Vector3 worldPos = body.TransformPoint(MobileLocalPos + _grabLocalOffset);
        Quaternion worldRot = body.rotation * MobileLocalRot;
        _rig.SetPositionAndRotation(worldPos, worldRot);
        PrepareCamera(cam);
        QuestPassthrough.Apply(cam);
        _passthroughCleared = true;
    }

    static bool CanGrabGameplay()
    {
        var ui = TCGameUI.Instance;
        if (ui != null && !ui.Started) return true;
        if (ui != null && ui.IsPauseOpen) return true;
        if (gameManager.Instance != null && gameManager.Instance.IsPaused) return true;
        if (player.Instance != null && player.Instance.paused) return true;
        return false;
    }

    void UpdateWorldGrab(Transform body)
    {
        if (!CanGrabGameplay() || _rig == null)
        {
            _grabCtrl = OVRInput.Controller.None;
            IsGrabbingGameplay = false;
            return;
        }

        bool leftGrip = OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, OVRInput.Controller.LTouch) > 0.45f
                     || OVRInput.Get(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.LTouch);
        bool rightGrip = OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger, OVRInput.Controller.RTouch) > 0.45f
                      || OVRInput.Get(OVRInput.Button.PrimaryHandTrigger, OVRInput.Controller.RTouch);

        if (_grabCtrl == OVRInput.Controller.None)
        {
            if (rightGrip)
            {
                _grabCtrl = OVRInput.Controller.RTouch;
                _lastHandLocalPos = OVRInput.GetLocalControllerPosition(_grabCtrl);
            }
            else if (leftGrip)
            {
                _grabCtrl = OVRInput.Controller.LTouch;
                _lastHandLocalPos = OVRInput.GetLocalControllerPosition(_grabCtrl);
            }
            IsGrabbingGameplay = _grabCtrl != OVRInput.Controller.None;
            return;
        }

        bool stillHeld = (_grabCtrl == OVRInput.Controller.RTouch && rightGrip)
                      || (_grabCtrl == OVRInput.Controller.LTouch && leftGrip);
        if (!stillHeld)
        {
            _grabCtrl = OVRInput.Controller.None;
            IsGrabbingGameplay = false;
            return;
        }

        IsGrabbingGameplay = true;

        Vector3 curLocal = OVRInput.GetLocalControllerPosition(_grabCtrl);
        Vector3 rigDelta = curLocal - _lastHandLocalPos;
        rigDelta.x = 0f; // Lock left/right so tree and spider stay centered in front of the player.
        Vector3 worldDelta = _rig.TransformVector(rigDelta);
        _grabLocalOffset -= body.InverseTransformVector(worldDelta);
        _lastHandLocalPos = curLocal;

        // Stick up/down while gripping moves the tree farther/nearer.
        float lStickY = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.LTouch).y;
        float rStickY = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick, OVRInput.Controller.RTouch).y;
        float stickY = Mathf.Abs(rStickY) >= Mathf.Abs(lStickY) ? rStickY : lStickY;
        if (Mathf.Abs(stickY) > 0.12f)
            _grabLocalOffset -= body.InverseTransformVector(_rig.forward) * (stickY * 3.5f * Time.unscaledDeltaTime);

        // Enforce centered X and comfortable up/down & near/far bounds (tree never clips player or goes too far).
        _grabLocalOffset.x = 0f;
        _grabLocalOffset.y = Mathf.Clamp(_grabLocalOffset.y, -2.0f, 2.0f);
        float totalZ = Mathf.Clamp(MobileLocalPos.z + _grabLocalOffset.z, 2.6f, 10.0f);
        _grabLocalOffset.z = totalZ - MobileLocalPos.z;
    }

    public static void EnsureHeadTracking(Camera cam)
    {
        if (cam == null) return;
        // 4x MSAA + resolution scale 1.0 (no dynamic downscaling) for crisp Meta Quest visuals.
        if (QualitySettings.antiAliasing != 4) QualitySettings.antiAliasing = 4;
        if (!cam.allowMSAA) cam.allowMSAA = true;
        if (!Mathf.Approximately(XRSettings.eyeTextureResolutionScale, 1f))
            XRSettings.eyeTextureResolutionScale = 1f;
        if (!Mathf.Approximately(XRSettings.renderViewportScale, 1f))
            XRSettings.renderViewportScale = 1f;
        var existingOvr = FindFirstObjectByType<OVRManager>();
        if (!existingOvr)
        {
            var ovrGo = new GameObject("QuestOVRManager");
            var ovr = ovrGo.AddComponent<OVRManager>();
            ovr.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;
            ovr.enableDynamicResolution = false;
            ovr.isInsightPassthroughEnabled = QuestPassthrough.Enabled;
        }
        else
        {
            existingOvr.enableDynamicResolution = false;
        }

        var tpd = cam.GetComponent<TrackedPoseDriver>();
        if (tpd == null) tpd = cam.gameObject.AddComponent<TrackedPoseDriver>();

        tpd.trackingType = TrackedPoseDriver.TrackingType.RotationAndPosition;
        tpd.updateType = TrackedPoseDriver.UpdateType.UpdateAndBeforeRender;

        if (_hmdPosAction == null)
        {
            _hmdPosAction = new InputAction("XR_HMD_Pos", InputActionType.Value, "<XRHMD>/centerEyePosition", expectedControlType: "Vector3");
            _hmdPosAction.Enable();
        }
        if (_hmdRotAction == null)
        {
            _hmdRotAction = new InputAction("XR_HMD_Rot", InputActionType.Value, "<XRHMD>/centerEyeRotation", expectedControlType: "Quaternion");
            _hmdRotAction.Enable();
        }
        if (_hmdStateAction == null)
        {
            _hmdStateAction = new InputAction("XR_HMD_State", InputActionType.Value, "<XRHMD>/trackingState", expectedControlType: "Integer");
            _hmdStateAction.Enable();
        }

        if (tpd.positionInput.action == null)
            tpd.positionInput = new InputActionProperty(_hmdPosAction);
        if (tpd.rotationInput.action == null)
            tpd.rotationInput = new InputActionProperty(_hmdRotAction);
        if (tpd.trackingStateInput.action == null)
            tpd.trackingStateInput = new InputActionProperty(_hmdStateAction);
    }

    void EnsureRig(Camera cam, Transform body)
    {
        if (_detached && _rig != null) return;
        _rig = new GameObject("QuestViewRig").transform;
        var anim = cam.GetComponent<Animator>();
        if (anim) anim.enabled = false;
        cam.transform.SetParent(_rig, false);
        cam.transform.localPosition = Vector3.zero;
        cam.transform.localRotation = Quaternion.identity;
        _detached = true;
        if (cam.transform.parent == body) { }
    }

    static void PrepareCamera(Camera cam)
    {
        if (QuestPassthrough.Enabled)
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        }
        else
        {
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.backgroundColor = new Color(0.45f, 0.62f, 0.82f, 1f);
        }
        cam.nearClipPlane = 0.08f;
        cam.farClipPlane = 500f;
        cam.stereoTargetEye = StereoTargetEyeMask.Both;
        if (cam.depth < 0) cam.depth = 0;
    }

    static bool DisablePassthrough()
    {
        bool found = false;
        var asms = AppDomain.CurrentDomain.GetAssemblies();
        for (int i = 0; i < asms.Length; i++)
        {
            Type type = null;
            try { type = asms[i].GetType("OVRManager"); }
            catch (Exception) { continue; }
            if (type == null) continue;
            object inst = null;
            var prop = type.GetProperty("instance", BindingFlags.Public | BindingFlags.Static);
            if (prop != null) inst = prop.GetValue(null);
            if (inst == null) continue;
            found = true;
            SetBool(type, inst, "isInsightPassthroughEnabled", false);
            SetBool(type, inst, "isPassthroughEnabled", false);
            SetBool(type, inst, "enableMixedReality", false);
        }
        return found;
    }

    static void SetBool(Type type, object inst, string name, bool value)
    {
        var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        if (prop != null && prop.CanWrite && prop.PropertyType == typeof(bool))
        {
            prop.SetValue(inst, value);
            return;
        }
        var field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
        if (field != null && field.FieldType == typeof(bool)) field.SetValue(inst, value);
    }
}
#endif
