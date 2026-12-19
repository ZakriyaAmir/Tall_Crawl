#if TALLCRAWL_META
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;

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
    UnityEngine.XR.InputDevice _device;
    bool _haveDevice;

    static InputAction _stickAction;
    static InputAction _aAction;
    static InputAction _bAction;
    static InputAction _anyBtnAction;
    static InputAction _menuAction;

    static void EnsureActions()
    {
        if (_anyBtnAction != null) return;
        _stickAction = new InputAction("QS_Stick", InputActionType.Value, "<XRController>/thumbstick", expectedControlType: "Vector2");
        _stickAction.Enable();
        _aAction = new InputAction("QS_A", InputActionType.Button, "<XRController>/primaryButton");
        _aAction.Enable();
        _bAction = new InputAction("QS_B", InputActionType.Button, "<XRController>/secondaryButton");
        _bAction.Enable();

        _anyBtnAction = new InputAction("QS_Any", InputActionType.Button);
        _anyBtnAction.AddBinding("<XRController>/primaryButton");
        _anyBtnAction.AddBinding("<XRController>/secondaryButton");
        _anyBtnAction.AddBinding("<XRController>/triggerPressed");
        _anyBtnAction.AddBinding("<XRController>/gripPressed");
        _anyBtnAction.AddBinding("<XRController>/thumbstickClicked");
        _anyBtnAction.Enable();

        _menuAction = new InputAction("QS_Menu", InputActionType.Button, "<XRController>{LeftHand}/menuButton");
        _menuAction.Enable();
    }

    public static bool MenuButtonDownThisFrame()
    {
        EnsureActions();
        if (_menuAction != null && _menuAction.WasPressedThisFrame()) return true;
        if (OVRInput.GetDown(OVRInput.Button.Start)) return true;
        return false;
    }

    public static bool AnyButtonDownThisFrame()
    {
        EnsureActions();
        if (_anyBtnAction != null && _anyBtnAction.WasPressedThisFrame()) return true;
        if (OVRInput.GetDown(OVRInput.Button.Any)) return true;
        return false;
    }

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
        EnsureActions();
        bool hasDevice = AcquireDevice();
        float axis = TCSteerInput.MotionMode ? (hasDevice ? MotionAxis() : 0f) : StickAxis();
        bool a = _aAction != null && _aAction.IsPressed();
        bool b = _bAction != null && _bAction.IsPressed();
        if (!a && hasDevice) _device.TryGetFeatureValue(CommonUsages.primaryButton, out a);
        if (!b && hasDevice) _device.TryGetFeatureValue(CommonUsages.secondaryButton, out b);
        if (!a) a = OVRInput.Get(OVRInput.Button.One);
        if (!b) b = OVRInput.Get(OVRInput.Button.Two);
        if (player.Instance != null && player.Instance.IsInputBlocked)
        {
            _prevA = a;
            _prevB = b;
            TCSteerInput.Submit(hasDevice || _stickAction != null, hasDevice || _stickAction != null, 0f, false, false);
            return;
        }
        bool jump = a && !_prevA;
        bool slow = b && !_prevB;
        _prevA = a;
        _prevB = b;
        TCSteerInput.Submit(hasDevice || _stickAction != null, hasDevice || _stickAction != null, axis, jump, slow);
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
        Vector2 stick = _stickAction != null ? _stickAction.ReadValue<Vector2>() : Vector2.zero;
        if (stick.sqrMagnitude < 0.01f && _haveDevice && _device.isValid)
            _device.TryGetFeatureValue(CommonUsages.primary2DAxis, out stick);
        if (stick.sqrMagnitude < 0.01f)
            stick = OVRInput.Get(OVRInput.Axis2D.PrimaryThumbstick);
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
