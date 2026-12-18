using System;
using UnityEngine;

/// <summary>
/// Optional steer source. Touch and keyboard in <see cref="player"/> stay the default.
/// A store build (Quest) calls <see cref="Submit"/> each frame. When <see cref="SuppressTouch"/> is set,
/// drag input is skipped so a controller does not fight a finger on the same frame.
/// Positive <see cref="TurnAxis"/> matches Input Horizontal (same sign as the keyboard path).
/// </summary>
public static class TCSteerInput
{
    public const string ModePrefKey = "tc_quest_steer_mode";

    public static bool IsActive { get; private set; }
    public static bool SuppressTouch { get; private set; }
    public static float TurnAxis { get; private set; }

    static bool _jump;
    static bool _slow;
    static int _frame = -1;

    public static event Action ModeChanged;

    /// <summary>0 = thumbstick, 1 = controller motion. Read by the Quest input and the settings toggle.</summary>
    public static bool MotionMode
    {
        get { return PlayerPrefs.GetInt(ModePrefKey, 0) == 1; }
        set
        {
            int next = value ? 1 : 0;
            if (PlayerPrefs.GetInt(ModePrefKey, 0) == next) return;
            PlayerPrefs.SetInt(ModePrefKey, next);
            PlayerPrefs.Save();
            var changed = ModeChanged;
            if (changed != null) changed();
        }
    }

    public static void Submit(bool active, bool suppressTouch, float turnAxis, bool jumpDown, bool slowMoDown)
    {
        IsActive = active;
        SuppressTouch = active && suppressTouch;
        TurnAxis = active ? turnAxis : 0f;
        _frame = Time.frameCount;
        if (jumpDown) _jump = true;
        if (slowMoDown) _slow = true;
    }

    /// <summary>Clears a source that stopped updating so a removed controller cannot stick the last axis.</summary>
    public static void TickFrame()
    {
        if (_frame != Time.frameCount)
        {
            IsActive = false;
            SuppressTouch = false;
            TurnAxis = 0f;
        }
    }

    public static bool ConsumeJump()
    {
        bool v = _jump;
        _jump = false;
        return v;
    }

    public static bool ConsumeSlowMo()
    {
        bool v = _slow;
        _slow = false;
        return v;
    }
}
