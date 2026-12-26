#if TALLCRAWL_META
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;

/// <summary>
/// Quest controller steering. Stick uses the thumbstick. Motion uses controller yaw
/// against straight-ahead player facing (no start-pose calibration), with a deadzone.
/// A or the front trigger jumps. B or the grip triggers slow-mo.
/// Touch steering is suppressed while a controller is tracked.
/// </summary>
[DefaultExecutionOrder(-50)]
public sealed class QuestSteerInput : MonoBehaviour
{
    const float StickDeadzone = 0.18f;
    const float MotionDeadzoneDeg = 8f;
    const float MotionRangeDeg = 28f;
    const float MotionSmooth = 12f;
    float _smoothed;
    bool _prevA;
    bool _prevB;
    bool _prevTrigger;
    bool _prevGrip;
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
        // Never treat grip triggers (used to grab/move the tree) as a "start game" press.
        if (GripHeld()) return false;
        if (_anyBtnAction != null && _anyBtnAction.WasPressedThisFrame()) return true;
        if (OVRInput.GetDown(OVRInput.Button.One)
            || OVRInput.GetDown(OVRInput.Button.Two)
            || OVRInput.GetDown(OVRInput.Button.Three)
            || OVRInput.GetDown(OVRInput.Button.Four)
            || OVRInput.GetDown(OVRInput.Button.PrimaryIndexTrigger)
            || OVRInput.GetDown(OVRInput.Button.SecondaryIndexTrigger)
            || OVRInput.GetDown(OVRInput.Button.PrimaryThumbstick)
            || OVRInput.GetDown(OVRInput.Button.SecondaryThumbstick))
            return true;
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
        bool trigger = TriggerHeld();
        bool grip = GripHeld();
        bool notStarted = TCGameUI.Instance != null && !TCGameUI.Instance.Started;
        if (notStarted || (player.Instance != null && player.Instance.IsInputBlocked))
        {
            _prevA = a;
            _prevB = b;
            _prevTrigger = trigger;
            _prevGrip = grip;
            TCSteerInput.Submit(hasDevice || _stickAction != null, hasDevice || _stickAction != null, 0f, false, false);
            return;
        }
        bool jump = (a && !_prevA) || (trigger && !_prevTrigger);
        bool slow = (b && !_prevB) || (grip && !_prevGrip);
        _prevA = a;
        _prevB = b;
        _prevTrigger = trigger;
        _prevGrip = grip;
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

    static bool TriggerHeld()
    {
        if (OVRInput.Get(OVRInput.Button.PrimaryIndexTrigger) || OVRInput.Get(OVRInput.Button.SecondaryIndexTrigger))
            return true;
        if (OVRInput.Get(OVRInput.Axis1D.PrimaryIndexTrigger) > 0.55f || OVRInput.Get(OVRInput.Axis1D.SecondaryIndexTrigger) > 0.55f)
            return true;
        return DeviceHeld(XRNode.LeftHand, CommonUsages.triggerButton) || DeviceHeld(XRNode.RightHand, CommonUsages.triggerButton);
    }

    static bool GripHeld()
    {
        if (OVRInput.Get(OVRInput.Button.PrimaryHandTrigger) || OVRInput.Get(OVRInput.Button.SecondaryHandTrigger))
            return true;
        if (OVRInput.Get(OVRInput.Axis1D.PrimaryHandTrigger) > 0.55f || OVRInput.Get(OVRInput.Axis1D.SecondaryHandTrigger) > 0.55f)
            return true;
        return DeviceHeld(XRNode.LeftHand, CommonUsages.gripButton) || DeviceHeld(XRNode.RightHand, CommonUsages.gripButton);
    }

    static bool DeviceHeld(XRNode node, InputFeatureUsage<bool> usage)
    {
        var dev = InputDevices.GetDeviceAtXRNode(node);
        bool pressed;
        return dev.isValid && dev.TryGetFeatureValue(usage, out pressed) && pressed;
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
        // Rest pose is straight ahead of the player with no controller twist.
        // Do not adopt the controller angle from game start as neutral.
        float offset = Mathf.DeltaAngle(PlayerForwardYaw(), Yaw(rot));
        float mag = Mathf.Abs(offset);
        float target = 0f;
        if (mag > MotionDeadzoneDeg)
        {
            float span = Mathf.Clamp01((mag - MotionDeadzoneDeg) / MotionRangeDeg);
            target = Mathf.Sign(offset) * span;
        }
        float t = 1f - Mathf.Exp(-MotionSmooth * Time.unscaledDeltaTime);
        _smoothed = Mathf.Lerp(_smoothed, target, t);
        return _smoothed;
    }

    static float PlayerForwardYaw()
    {
        var head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
        Quaternion rot;
        if (head.isValid && head.TryGetFeatureValue(CommonUsages.deviceRotation, out rot))
            return Yaw(rot);
        var cam = Camera.main;
        if (cam != null) return Yaw(cam.transform.rotation);
        return 0f;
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
