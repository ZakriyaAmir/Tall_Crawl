#if TALLCRAWL_META
using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;

/// <summary>
/// Puts the VR head where the phone camera sits: outside the trunk, looking back at the spider.
/// Head tracking is the camera's local pose via bound TrackedPoseDriver. The rig carries the gameplay orbit.
/// </summary>
[DefaultExecutionOrder(100)]
public sealed class QuestViewRig : MonoBehaviour
{
    // Scene Main Camera local pose on the player (gameplay.unity), shifted down 0.49m (~15% of 3.25m)
    // so the spider appears 15% higher and aligns with the tilted 26.6 deg rig gaze.
    static readonly Vector3 MobileLocalPos = new Vector3(0f, -1.64f, 3.25f);
    static readonly Quaternion MobileLocalRot = new Quaternion(0f, -0.9730986f, -0.23038925f, 0f);

    Transform _rig;
    Camera _cam;
    bool _detached;
    bool _passthroughCleared;

    static InputAction _hmdPosAction;
    static InputAction _hmdRotAction;
    static InputAction _hmdStateAction;

    public Transform RigTransform => _rig;

    void LateUpdate()
    {
        var body = player.Instance != null ? player.Instance.p1 : null;
        var cam = Camera.main;
        if (body == null || cam == null) return;
        _cam = cam;
        EnsureRig(cam, body);
        EnsureHeadTracking(cam);
        Vector3 worldPos = body.TransformPoint(MobileLocalPos);
        Quaternion worldRot = body.rotation * MobileLocalRot;
        _rig.SetPositionAndRotation(worldPos, worldRot);
        PrepareCamera(cam);
        if (!_passthroughCleared) _passthroughCleared = DisablePassthrough();
    }

    public static void EnsureHeadTracking(Camera cam)
    {
        if (cam == null) return;
        if (!FindFirstObjectByType<OVRManager>())
        {
            var ovrGo = new GameObject("QuestOVRManager");
            var ovr = ovrGo.AddComponent<OVRManager>();
            ovr.trackingOriginType = OVRManager.TrackingOrigin.FloorLevel;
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
        cam.clearFlags = CameraClearFlags.Skybox;
        cam.backgroundColor = new Color(0.45f, 0.62f, 0.82f, 1f);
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
