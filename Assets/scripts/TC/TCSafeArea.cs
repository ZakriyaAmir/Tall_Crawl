using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class TCSafeArea : MonoBehaviour
{
    public float bottomReserve; Rect last; float lastReserve = -1;
    public static bool BannerVisible = true;
    /// True while the last banner request failed (no fill / not approved yet): no strip is reserved, so the UI is not pushed up for an ad that is not there.
    public static bool BannerFailed;
    /// Real AdMob banner height in screen pixels (set by AdmobManager when the banner loads).
    public static float BannerHeightPx;
    void Update()
    {
        var sa = Screen.safeArea;
        var rt = (RectTransform)transform; var canvas = GetComponentInParent<Canvas>();
        float scale = canvas ? canvas.scaleFactor : 1;
        // Reserve at least the design value, or the real adaptive banner height (+ small gap) if taller,
        // so bottom UI never sits under the banner on any screen size.
        float reserve = BannerVisible && !BannerFailed && !TCSave.NoAds ? Mathf.Max(bottomReserve, BannerHeightPx / Mathf.Max(0.01f, scale) + 12f) : 0;
        if (sa == last && reserve == lastReserve) return; last = sa; lastReserve = reserve;
        Vector2 min = sa.position, max = sa.position + sa.size;
        min.x /= Screen.width; max.x /= Screen.width; min.y /= Screen.height; max.y /= Screen.height;
        rt.anchorMin = min; rt.anchorMax = max; rt.offsetMin = new Vector2(0, reserve); rt.offsetMax = Vector2.zero;
    }
}

/// UI sounds (click etc.) + music toggle helper.
public static class TCAudio
{
    static AudioSource src;
    static AudioSource Src { get {
        if (!src)
        {
            var g = new GameObject("TCAudio");
            if (Application.isPlaying) UnityEngine.Object.DontDestroyOnLoad(g);
            src = g.AddComponent<AudioSource>(); src.playOnAwake = false;
        }
        return src;
    } }
    static int _lastClickFrame = -1;
    static AudioClip _fallbackClick;
    public static void Click()
    {
        if (_lastClickFrame == Time.frameCount) return;
        _lastClickFrame = Time.frameCount;
        var clip = TCAssets.I ? TCAssets.I.click : null;
        if (!clip)
        {
            if (!_fallbackClick) _fallbackClick = Resources.Load<AudioClip>("Sfx/boop") ?? Resources.Load<AudioClip>("Sfx/menu_flip");
            clip = _fallbackClick;
        }
        if (clip) Src.PlayOneShot(clip, 0.85f);
    }
    public static void Play(AudioClip c, float v = 1) { if (c) Src.PlayOneShot(c, v); }

    /// Pitched one-shot. Uses a small source pool so overlapping clips can have different pitches
    /// (a single AudioSource.pitch would retune every playing shot). AudioListener.volume still
    /// honours TCSave.Sound.
    static readonly AudioSource[] pitched = new AudioSource[4];
    static int pitchedAt;
    public static void Play(AudioClip c, float v, float pitch)
    {
        if (!c) return;
        if (Mathf.Abs(pitch - 1f) < 0.01f) { Play(c, v); return; }
        if (pitched[0] == null)
        {
            var host = Src.gameObject;
            for (int i = 0; i < pitched.Length; i++)
            {
                pitched[i] = host.AddComponent<AudioSource>();
                pitched[i].playOnAwake = false;
            }
        }
        var s = pitched[pitchedAt++ % pitched.Length];
        s.pitch = Mathf.Clamp(pitch, 0.55f, 1.8f);
        s.PlayOneShot(c, v);
    }
}
