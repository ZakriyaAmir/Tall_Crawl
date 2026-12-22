using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Full-FOV camera vignette for hurt (2x pulsing red border) and heal (green border).
/// Works across mobile and VR cameras with zero scene edits required.
/// </summary>
public sealed class TCViewVignette : MonoBehaviour
{
    const float HurtDuration = 1.00f; // 2 pulses of 0.50s each
    const float HealDuration = 0.85f;
    static readonly int HurtId = Shader.PropertyToID("_HurtAmount");
    static readonly int HealId = Shader.PropertyToID("_HealAmount");

    GameObject _quad;
    MeshRenderer _mr;
    Material _mat;
    Camera _hooked;
    float _hurtTimer;
    float _healTimer;
    int _lastLife = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Boot()
    {
        var go = new GameObject("TCViewVignette");
        DontDestroyOnLoad(go);
        go.AddComponent<TCViewVignette>();
    }

    void OnEnable()
    {
        playerInteract.OnEvent += OnGameEvent;
        SceneManager.sceneLoaded += OnScene;
    }

    void OnDisable()
    {
        playerInteract.OnEvent -= OnGameEvent;
        SceneManager.sceneLoaded -= OnScene;
        if (_quad != null) Destroy(_quad);
        _quad = null;
        _mr = null;
        _hooked = null;
    }

    void OnScene(Scene scene, LoadSceneMode mode)
    {
        _lastLife = -1;
        _hurtTimer = 0f;
        _healTimer = 0f;
    }

    void OnGameEvent(string evt, Vector3 pos)
    {
        if (evt == "hit" || evt == "death")
            _hurtTimer = HurtDuration;
        else if (evt == "heart")
            _healTimer = HealDuration;
    }

    void LateUpdate()
    {
        var cam = Camera.main;
        if (cam == null) return;

        var pi = playerInteract.Instance;
        if (pi != null)
        {
            if (_lastLife >= 0)
            {
                if (pi.life < _lastLife) _hurtTimer = HurtDuration;
                else if (pi.life > _lastLife) _healTimer = HealDuration;
            }
            _lastLife = pi.life;
        }
        else
        {
            _lastLife = -1;
        }

        if (_mat == null)
        {
            var resMat = Resources.Load<Material>("TCViewVignetteMat");
            if (resMat != null) _mat = new Material(resMat);
            else
            {
                var shader = Shader.Find("Hidden/TallCrawl/ViewVignette");
                if (shader == null) return;
                _mat = new Material(shader);
            }
            _mat.renderQueue = 4800;
        }

        if (_quad == null || _hooked != cam)
        {
            if (_quad != null) Destroy(_quad);
            _quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _quad.name = "TCViewVignetteQuad";
            _quad.layer = cam.gameObject.layer;
            var col = _quad.GetComponent<Collider>();
            if (col != null) Destroy(col);
            _quad.transform.SetParent(cam.transform, false);
            float z = Mathf.Max(0.35f, cam.nearClipPlane + 0.25f);
            _quad.transform.localPosition = new Vector3(0f, 0f, z);
            _quad.transform.localRotation = Quaternion.identity;
            _quad.transform.localScale = new Vector3(z * 8f, z * 8f, 1f);
            _mr = _quad.GetComponent<MeshRenderer>();
            _mr.sharedMaterial = _mat;
            _mr.sortingOrder = 32766;
            _mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _mr.receiveShadows = false;
            _hooked = cam;
        }

        float hurtAmount = 0f;
        if (_hurtTimer > 0f)
        {
            _hurtTimer = Mathf.Max(0f, _hurtTimer - Time.unscaledDeltaTime);
            float phase = 1f - (_hurtTimer / HurtDuration);
            hurtAmount = Mathf.Pow(Mathf.Abs(Mathf.Sin(phase * Mathf.PI * 2f)), 0.7f);
        }

        float healAmount = 0f;
        if (_healTimer > 0f)
        {
            _healTimer = Mathf.Max(0f, _healTimer - Time.unscaledDeltaTime);
            float phase = 1f - (_healTimer / HealDuration);
            healAmount = Mathf.Pow(Mathf.Sin(phase * Mathf.PI), 0.7f);
        }

        bool anyActive = hurtAmount > 0.005f || healAmount > 0.005f;
        if (_mr != null) _mr.enabled = anyActive;
        if (anyActive)
        {
            _mat.SetFloat(HurtId, hurtAmount);
            _mat.SetFloat(HealId, healAmount);
        }
    }
}
