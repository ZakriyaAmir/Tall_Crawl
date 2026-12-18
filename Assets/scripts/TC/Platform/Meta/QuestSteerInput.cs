#if TALLCRAWL_META
using UnityEngine;
using UnityEngine.XR;

/// <summary>
/// Quest controller steering. Stick uses the thumbstick. Motion uses controller yaw
/// against a neutral pose, with a deadzone and a slow recenter while the hand is still.
/// A jumps. B triggers slow-mo. Touch steering is suppressed while a controller is tracked.
/// </summary>
[DefaultExecutionOrder(-50)]
public sealed class QuestSteerInput : MonoBehaviour
{
    const float StickDeadzone = 0.18f;
    const float MotionDeadzoneDeg = 8f;
    const float MotionRangeDeg = 28f;
    const float MotionSmooth = 12f;
    const float RecenterSharpness = 1.4f;

    bool _calibrated;
    float _neutralYaw;
    float _smoothed;
    bool _prevA;
    bool _prevB;
    InputDevice _device;
    bool _haveDevice;

    void OnEnable()
    {
        TCSteerInput.ModeChanged += Recalibrate;
    }

    void OnDisable()
    {
        TCSteerInput.ModeChanged -= Recalibrate;
        TCSteerInput.Submit(false, false, 0f, false, false);
    }

    void Recalibrate()
    {
        _calibrated = false;
        _smoothed = 0f;
    }

    void Update()
    {
        if (!AcquireDevice())
        {
            TCSteerInput.Submit(false, false, 0f, false, false);
            return;
        }

        float axis = TCSteerInput.MotionMode ? MotionAxis() : StickAxis();
        bool a = false, b = false;
        _device.TryGetFeatureValue(CommonUsages.primaryButton, out a);
        _device.TryGetFeatureValue(CommonUsages.secondaryButton, out b);
        bool jump = a && !_prevA;
        bool slow = b && !_prevB;
        _prevA = a;
        _prevB = b;
        TCSteerInput.Submit(true, true, axis, jump, slow);
    }

    bool AcquireDevice()
    {
        if (_haveDevice && _device.isValid) return true;
        _haveDevice = false;
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if (right.isValid) { _device = right; _haveDevice = true; return true; }
        var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        if (left.isValid) { _device = left; _haveDevice = true; return true; }
        return false;
    }

    float StickAxis()
    {
        Vector2 stick;
        if (!_device.TryGetFeatureValue(CommonUsages.primary2DAxis, out stick)) return 0f;
        if (Mathf.Abs(stick.x) < StickDeadzone) return 0f;
        float sign = Mathf.Sign(stick.x);
        return Mathf.Clamp(sign * (Mathf.Abs(stick.x) - StickDeadzone) / (1f - StickDeadzone), -1f, 1f);
    }

    float MotionAxis()
    {
        Quaternion rot;
        if (!_device.TryGetFeatureValue(CommonUsages.deviceRotation, out rot)) return 0f;
        float yaw = Yaw(rot);
        if (!_calibrated)
        {
            _neutralYaw = yaw;
            _calibrated = true;
            _smoothed = 0f;
        }
        float offset = Mathf.DeltaAngle(_neutralYaw, yaw);
        float mag = Mathf.Abs(offset);
        float target = 0f;
        if (mag > MotionDeadzoneDeg)
        {
            float span = Mathf.Clamp01((mag - MotionDeadzoneDeg) / MotionRangeDeg);
            target = Mathf.Sign(offset) * span;
        }
        else
        {
            _neutralYaw = Mathf.LerpAngle(_neutralYaw, yaw, 1f - Mathf.Exp(-RecenterSharpness * Time.unscaledDeltaTime));
        }
        float t = 1f - Mathf.Exp(-MotionSmooth * Time.unscaledDeltaTime);
        _smoothed = Mathf.Lerp(_smoothed, target, t);
        return _smoothed;
    }

    static float Yaw(Quaternion rotation)
    {
        Vector3 forward = rotation * Vector3.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude < 1e-6f) return 0f;
        return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
    }
}
#endif
