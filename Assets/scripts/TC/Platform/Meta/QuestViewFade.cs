#if TALLCRAWL_META
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Full-FOV head-locked VR camera vignette quad for Meta Quest only (TALLCRAWL_META).
/// Covers both eyes around the entire headset viewport:
/// - Freeze / slow-mo icy-blue border vignette when TCTimeDilation is active.
/// - 2x pulsing red hurt border vignette when the spider takes damage or dies.
/// - Green heal border vignette when the spider gains health (picks up a heart).
/// </summary>
public sealed class QuestViewFade : MonoBehaviour
{
    const float HurtDuration = 1.00f; // 2 bold pulses of 0.50s each
    const float HealDuration = 0.85f;
    static readonly int FreezeId = Shader.PropertyToID("_FreezeAmount");
    static readonly int HurtId = Shader.PropertyToID("_HurtAmount");
    static readonly int HealId = Shader.PropertyToID("_HealAmount");

    GameObject _quad;
    MeshRenderer _mr;
    Material _mat;
    GameObject _dimQuad;
    MeshRenderer _dimMr;
    Material _dimMat;
    Camera _hooked;
    float _freezeAmount;
    float _hurtTimer;
    float _healTimer;
    float _dimAmount;
    int _lastLife = -1;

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
        if (_dimQuad != null) Destroy(_dimQuad);
        _dimQuad = null;
        _dimMr = null;
        _hooked = null;
    }

    void OnScene(Scene scene, LoadSceneMode mode)
    {
        _lastLife = -1;
        _hurtTimer = 0f;
        _healTimer = 0f;
        _freezeAmount = 0f;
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

        // Fallback life-delta watch so hurt & heal ALWAYS trigger even if a damage/heal path bypasses OnEvent.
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
            var resMat = Resources.Load<Material>("Quest/QuestViewFadeMat");
            if (resMat != null) _mat = new Material(resMat);
            else
            {
                var shader = Shader.Find("Hidden/TallCrawl/QuestViewFade");
                if (shader == null) return;
                _mat = new Material(shader);
            }
            _mat.renderQueue = 4800;
        }

        if (_quad == null || _hooked != cam)
        {
            if (_quad != null) Destroy(_quad);
            _quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _quad.name = "QuestViewVignetteQuad";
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

            if (_dimMat == null)
            {
                var resDim = Resources.Load<Material>("Quest/QuestViewDimMat");
                if (resDim != null) _dimMat = new Material(resDim);
                else
                {
                    var dimShader = Shader.Find("Hidden/TallCrawl/QuestViewDim");
                    if (dimShader != null) _dimMat = new Material(dimShader);
                }
                if (_dimMat != null)
                {
                    _dimMat.name = "QuestViewDimMat_Runtime";
                    _dimMat.renderQueue = 2999;
                    _dimMat.color = new Color(0.04f, 0.03f, 0.06f, 0f);
                }
            }
            if (_dimQuad != null) Destroy(_dimQuad);
            if (_dimMat != null)
            {
                // 360-degree inside-out sphere around the player's head (Cull Front, ZTest Always, renderQueue 2999).
                // Dims the ENTIRE VR surroundings in every direction while Pause/Revive/Game Over UI (3000+) shine on top!
                _dimQuad = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                _dimQuad.name = "QuestViewDimSphere";
                _dimQuad.layer = cam.gameObject.layer;
                var dcol = _dimQuad.GetComponent<Collider>();
                if (dcol != null) Destroy(dcol);
                _dimQuad.transform.SetParent(cam.transform, false);
                _dimQuad.transform.localPosition = Vector3.zero;
                _dimQuad.transform.localRotation = Quaternion.identity;
                _dimQuad.transform.localScale = Vector3.one * 2.0f;
                _dimMr = _dimQuad.GetComponent<MeshRenderer>();
                _dimMr.sharedMaterial = _dimMat;
                _dimMr.sortingOrder = -10;
                _dimMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _dimMr.receiveShadows = false;
            }
            _hooked = cam;
        }

        float targetDim = (TCGameUI.Instance != null && TCGameUI.Instance.IsModalOverlayOpen)
            ? (QuestViewRig.IsGrabbingGameplay ? 0.2f : 1f)
            : 0f;
        _dimAmount = Mathf.MoveTowards(_dimAmount, targetDim, Time.unscaledDeltaTime * 6f);
        if (_dimMr != null && _dimMat != null)
        {
            bool dimActive = _dimAmount > 0.005f;
            _dimMr.enabled = dimActive;
            if (dimActive) _dimMat.color = new Color(0.04f, 0.03f, 0.06f, 0.65f * _dimAmount);
        }

        float targetFreeze = (TCTimeDilation.Instance != null && TCTimeDilation.Instance.IsActive) ? 1f : 0f;
        _freezeAmount = Mathf.MoveTowards(_freezeAmount, targetFreeze, Time.unscaledDeltaTime * 5f);

        float hurtAmount = 0f;
        if (_hurtTimer > 0f)
        {
            _hurtTimer = Mathf.Max(0f, _hurtTimer - Time.unscaledDeltaTime);
            float phase = 1f - (_hurtTimer / HurtDuration); // 0 -> 1
            hurtAmount = Mathf.Pow(Mathf.Abs(Mathf.Sin(phase * Mathf.PI * 2f)), 0.7f);
        }

        float healAmount = 0f;
        if (_healTimer > 0f)
        {
            _healTimer = Mathf.Max(0f, _healTimer - Time.unscaledDeltaTime);
            float phase = 1f - (_healTimer / HealDuration); // 0 -> 1
            healAmount = Mathf.Pow(Mathf.Sin(phase * Mathf.PI), 0.7f);
        }

        bool anyActive = _freezeAmount > 0.005f || hurtAmount > 0.005f || healAmount > 0.005f;
        if (_mr != null) _mr.enabled = anyActive;
        if (anyActive)
        {
            _mat.SetFloat(FreezeId, _freezeAmount);
            _mat.SetFloat(HurtId, hurtAmount);
            _mat.SetFloat(HealId, healAmount);
        }
    }
}
#endif
