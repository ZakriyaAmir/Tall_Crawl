#if TALLCRAWL_META
using System;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Manages the Meta Quest Passthrough setting: removes the skybox/BG dome and main menu BG,
/// and enables OVRPassthroughLayer (Underlay) so the player can see their real-world surroundings.
/// </summary>
public static class QuestPassthrough
{
    const string PrefKey = "tc_passthrough";
    public static event Action<bool> Changed;

    static OVRPassthroughLayer _layer;
    static OVRManager _lastOvr;
    static bool _lastAppliedState;
    static bool _appliedOnce;
    static Material _savedSkybox;
    static int _savedSkyboxScene = -1;
    static bool _hookedScene;

    public static bool Enabled
    {
        get { return PlayerPrefs.GetInt(PrefKey, 0) == 1; }
        set
        {
            if (Enabled == value) return;
            PlayerPrefs.SetInt(PrefKey, value ? 1 : 0);
            PlayerPrefs.Save();
            _appliedOnce = false;
            Apply(Camera.main);
            Changed?.Invoke(value);
        }
    }

    static void EnsureSceneHook()
    {
        if (_hookedScene) return;
        _hookedScene = true;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        _appliedOnce = false;
        _lastOvr = null;
        _savedSkybox = null;
        _savedSkyboxScene = -1;
        Apply(Camera.main);
    }

    public static void Apply(Camera cam)
    {
        EnsureSceneHook();
        bool on = Enabled;
        int sceneHandle = SceneManager.GetActiveScene().handle;

        // Hide/restore the Unity skybox so neither gameplay nor main menu shows a skybox in passthrough.
        if (on)
        {
            if (RenderSettings.skybox != null)
            {
                _savedSkybox = RenderSettings.skybox;
                _savedSkyboxScene = sceneHandle;
                RenderSettings.skybox = null;
            }
        }
        else if (_savedSkybox != null && _savedSkyboxScene == sceneHandle)
        {
            if (RenderSettings.skybox == null)
                RenderSettings.skybox = _savedSkybox;
        }

        if (cam != null)
        {
            if (on)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            }
            else
            {
                cam.clearFlags = CameraClearFlags.Skybox;
                cam.backgroundColor = new Color(0.45f, 0.62f, 0.82f, 1f);
            }
        }

        var ovr = OVRManager.instance ?? UnityEngine.Object.FindFirstObjectByType<OVRManager>();
        bool ovrMismatch = ovr != null && (ovr != _lastOvr || ovr.isInsightPassthroughEnabled != on);
        if (_appliedOnce && _lastAppliedState == on && !ovrMismatch && (!on || (_layer != null && _layer.enabled)))
            return;

        if (ovr != null)
        {
            ovr.isInsightPassthroughEnabled = on;
            _lastOvr = ovr;
        }

        // Only lock _appliedOnce when we have an OVRManager instance so a newly created
        // scene OVRManager always receives the passthrough flag.
        _lastAppliedState = on;
        _appliedOnce = ovr != null;

        if (on)
        {
            if (_layer == null)
            {
                var existing = UnityEngine.Object.FindFirstObjectByType<OVRPassthroughLayer>();
                if (existing != null)
                {
                    _layer = existing;
                }
                else
                {
                    var go = new GameObject("QuestPassthroughLayer");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    _layer = go.AddComponent<OVRPassthroughLayer>();
                }
            }
            _layer.hidden = false;
            _layer.textureOpacity = 1f;
            _layer.enabled = true;
            if (!_layer.gameObject.activeSelf) _layer.gameObject.SetActive(true);
        }
        else if (_layer != null)
        {
            _layer.enabled = false;
        }
    }
}
#endif
