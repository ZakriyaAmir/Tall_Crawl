#if TALLCRAWL_META
using UnityEngine;

/// <summary>
/// Full-FOV head-locked VR camera vignette quad for Meta Quest only (TALLCRAWL_META).
/// Covers the player's entire headset view around both eyes:
/// - Freeze / slow-mo icy-blue border vignette when TCTimeDilation is active.
/// - 2x pulsing red hurt border vignette when the spider takes a hit.
/// - Green border vignette when picking up a health heart power-up.
/// </summary>
public sealed class QuestViewFade : MonoBehaviour
{
    const float HurtDuration = 0.90f; // 2 pulses of 0.45s each
    const float HealDuration = 0.70f;
    static readonly int FreezeId = Shader.PropertyToID("_FreezeAmount");
    static readonly int HurtId = Shader.PropertyToID("_HurtAmount");
    static readonly int HealId = Shader.PropertyToID("_HealAmount");

    GameObject _quad;
    MeshRenderer _mr;
    Material _mat;
    Camera _hooked;
    float _freezeAmount;
    float _hurtTimer;
    float _healTimer;

    void OnEnable()
    {
        playerInteract.OnEvent += OnGameEvent;
    }

    void OnDisable()
    {
        playerInteract.OnEvent -= OnGameEvent;
        if (_quad != null) Destroy(_quad);
        _quad = null;
        _mr = null;
        _hooked = null;
    }

    void OnGameEvent(string evt, Vector3 pos)
    {
        if (evt == "hit")
            _hurtTimer = HurtDuration;
        else if (evt == "heart")
            _healTimer = HealDuration;
    }

    void LateUpdate()
    {
        var cam = Camera.main;
        if (cam == null) return;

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
            var col = _quad.GetComponent<Collider>();
            if (col != null) Destroy(col);
            _quad.transform.SetParent(cam.transform, false);
            _quad.transform.localPosition = new Vector3(0f, 0f, 0.25f);
            _quad.transform.localRotation = Quaternion.identity;
            _quad.transform.localScale = new Vector3(2.4f, 2.4f, 1f);
            _mr = _quad.GetComponent<MeshRenderer>();
            _mr.sharedMaterial = _mat;
            _mr.sortingOrder = 32766;
            _mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _mr.receiveShadows = false;
            _hooked = cam;
        }

        float targetFreeze = (TCTimeDilation.Instance != null && TCTimeDilation.Instance.IsActive) ? 1f : 0f;
        _freezeAmount = Mathf.MoveTowards(_freezeAmount, targetFreeze, Time.unscaledDeltaTime * 5f);

        float hurtAmount = 0f;
        if (_hurtTimer > 0f)
        {
            _hurtTimer = Mathf.Max(0f, _hurtTimer - Time.unscaledDeltaTime);
            float phase = 1f - (_hurtTimer / HurtDuration); // 0 -> 1
            hurtAmount = Mathf.Abs(Mathf.Sin(phase * Mathf.PI * 2f)) * (1f - phase * 0.2f);
        }

        float healAmount = 0f;
        if (_healTimer > 0f)
        {
            _healTimer = Mathf.Max(0f, _healTimer - Time.unscaledDeltaTime);
            float phase = 1f - (_healTimer / HealDuration); // 0 -> 1
            healAmount = Mathf.Sin(phase * Mathf.PI);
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
