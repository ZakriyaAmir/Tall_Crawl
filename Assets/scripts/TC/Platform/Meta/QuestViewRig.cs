#if TALLCRAWL_META
using System;
using System.Reflection;
using UnityEngine;

/// <summary>
/// Puts the VR head where the phone camera sits: outside the trunk, looking back at the spider.
/// Head tracking is the camera's local pose. The rig carries the gameplay orbit.
/// </summary>
[DefaultExecutionOrder(100)]
public sealed class QuestViewRig : MonoBehaviour
{
    // Scene Main Camera local pose on the player (gameplay.unity).
    static readonly Vector3 MobileLocalPos = new Vector3(0f, -1.15f, 3.25f);
    static readonly Quaternion MobileLocalRot = new Quaternion(0f, -0.9730986f, -0.23038925f, 0f);

    Transform _rig;
    Camera _cam;
    bool _detached;
    bool _passthroughCleared;

    void LateUpdate()
    {
        var body = player.Instance != null ? player.Instance.p1 : null;
        var cam = Camera.main;
        if (body == null || cam == null) return;
        _cam = cam;
        EnsureRig(cam, body);
        Vector3 worldPos = body.TransformPoint(MobileLocalPos);
        Quaternion worldRot = body.rotation * MobileLocalRot;
        _rig.SetPositionAndRotation(worldPos, worldRot);
        PrepareCamera(cam);
        if (!_passthroughCleared) _passthroughCleared = DisablePassthrough();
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
