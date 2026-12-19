#if TALLCRAWL_META
using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR;
using CommonUsages = UnityEngine.XR.CommonUsages;

/// <summary>
/// Strong, unmistakable tactile haptic rhythms for Meta Quest Touch controllers.
/// Drives UnityEngine.InputSystem (XRControllerWithRumble), OpenXR InputDevices, and OVRInput
/// so haptics fire reliably across all Quest OpenXR configurations. Respects TCSave.Vibration.
/// </summary>
public sealed class QuestHaptics : MonoBehaviour
{
    public static QuestHaptics Instance;
    const float Intensity = 2f;
    Coroutine _active;
    bool _wasSlowMo;

    void Awake()
    {
        Instance = this;
    }

    void OnEnable()
    {
        playerInteract.OnEvent += OnGameEvent;
    }

    void OnDisable()
    {
        playerInteract.OnEvent -= OnGameEvent;
        StopVibration();
        if (Instance == this) Instance = null;
    }

    /// Short controller tick for events that previously only reached the phone vibrator.
    public static void PlayLightPulse()
    {
        if (Instance == null || !TCSave.Vibration) return;
        if (Instance._active != null) return;
        Instance.Play(Instance.LightPattern());
    }

    /// Stronger controller pulse for Haptic() callers such as hits and high-score celebrations.
    public static void PlayStrongPulse()
    {
        if (Instance == null || !TCSave.Vibration) return;
        if (Instance._active != null) return;
        Instance.Play(Instance.StrongPattern());
    }

    void Update()
    {
        bool slowNow = TCTimeDilation.Instance != null && TCTimeDilation.Instance.IsActive;
        if (_wasSlowMo && !slowNow && player.Instance != null && !player.Instance.GameOver)
        {
            Play(SlowMoEndPattern());
        }
        _wasSlowMo = slowNow;
    }

    void OnGameEvent(string evt, Vector3 pos)
    {
        if (!TCSave.Vibration) return;
        switch (evt)
        {
            case "chilli_kill":
            case "smash":
                Play(ChilliSmashPattern());
                break;
            case "hit":
                Play(DamagePattern());
                break;
            case "magnet":
                Play(MagnetPickupPattern());
                break;
            case "magnet_break":
                Play(MagnetBreakPattern());
                break;
            case "death":
                Play(DeathPattern());
                break;
        }
    }

    void Play(IEnumerator pattern)
    {
        if (!TCSave.Vibration) return;
        if (_active != null) StopCoroutine(_active);
        _active = StartCoroutine(RunPattern(pattern));
    }

    IEnumerator RunPattern(IEnumerator pattern)
    {
        yield return pattern;
        StopVibration();
        _active = null;
    }

    IEnumerator LightPattern()
    {
        yield return Pulse(0.90f, 0.70f, 0.08f);
    }

    IEnumerator StrongPattern()
    {
        yield return Pulse(0.85f, 1.00f, 0.16f);
    }

    // Amplitudes are doubled in Pulse (clamped to the OpenXR 1.0 max) and durations are doubled
    // so the Touch controllers stay rumbling long enough to feel.
    IEnumerator ChilliSmashPattern()
    {
        yield return Pulse(0.95f, 1.00f, 0.14f);
        yield return Wait(0.05f);
        yield return Pulse(0.75f, 1.00f, 0.11f);
    }

    IEnumerator DamagePattern()
    {
        yield return Pulse(0.45f, 1.00f, 0.24f);
        yield return Wait(0.08f);
        yield return Pulse(0.35f, 1.00f, 0.24f);
    }

    IEnumerator MagnetPickupPattern()
    {
        yield return Pulse(0.65f, 1.00f, 0.14f);
        yield return Pulse(0.95f, 1.00f, 0.16f);
    }

    IEnumerator MagnetBreakPattern()
    {
        yield return Pulse(1.00f, 1.00f, 0.18f);
    }

    IEnumerator SlowMoEndPattern()
    {
        yield return Pulse(0.70f, 1.00f, 0.12f);
        yield return Wait(0.08f);
        yield return Pulse(0.45f, 0.75f, 0.14f);
    }

    IEnumerator DeathPattern()
    {
        yield return Pulse(0.35f, 1.00f, 0.30f);
        yield return Wait(0.08f);
        yield return Pulse(0.25f, 1.00f, 0.28f);
        yield return Wait(0.09f);
        yield return Pulse(0.18f, 0.90f, 0.32f);
    }

    static IEnumerator Wait(float seconds)
    {
        StopVibration();
        yield return new WaitForSecondsRealtime(seconds);
    }

    static IEnumerator Pulse(float frequency, float amplitude, float duration)
    {
        amplitude = Mathf.Clamp01(amplitude * Intensity);
        duration *= Intensity;
        float end = Time.realtimeSinceStartup + duration;
        while (Time.realtimeSinceStartup < end)
        {
            float remaining = Mathf.Max(0.02f, end - Time.realtimeSinceStartup);
            SetVibration(frequency, amplitude, remaining);
            yield return null;
        }
        StopVibration();
    }

    static void SetVibration(float frequency, float amplitude, float duration)
    {
        // 1. OVRInput
        OVRInput.SetControllerVibration(frequency, amplitude, OVRInput.Controller.LTouch);
        OVRInput.SetControllerVibration(frequency, amplitude, OVRInput.Controller.RTouch);

        // 2. UnityEngine.XR OpenXR InputDevices
        var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        if (left.isValid) left.SendHapticImpulse(0, amplitude, duration);
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if (right.isValid) right.SendHapticImpulse(0, amplitude, duration);

        // 3. New Input System XRControllerWithRumble (activeInputHandler = 1)
        var devices = InputSystem.devices;
        for (int i = 0; i < devices.Count; i++)
        {
            if (devices[i] is XRControllerWithRumble rumble)
                rumble.SendImpulse(amplitude, duration);
        }
    }

    static void StopVibration()
    {
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.LTouch);
        OVRInput.SetControllerVibration(0f, 0f, OVRInput.Controller.RTouch);
        var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        if (left.isValid) left.StopHaptics();
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if (right.isValid) right.StopHaptics();
    }
}
#endif
