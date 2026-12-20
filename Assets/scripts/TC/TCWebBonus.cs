using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// Letter-word collectible + invincible web-swing bonus.
/// Words loop WEB → ITSY → BITSY → SPIDER. Letters of the current word spawn
/// sparsely along the trunk. Completing a word fires the cinematic climb for
/// that word's distance, then the next word's letters become available.
public class TCWebBonus : MonoBehaviour
{
    public static TCWebBonus Instance { get; private set; }

    public const float DistanceBonusMetres = 5000f;
    public const int SwingCount = 12;
    public const float SwingSeconds = 5.0f; // climb time only; wind-up and landing are extra
    public const float GraceSeconds = 1.8f;
    public const int MaxWordLength = 6;
    // Letter cadence lives in TCTrack (25% every 20s, missed letters retry in 8–12s).
    static readonly string[] Words = { "WEB", "ITSY", "BITSY", "SPIDER" };
    static readonly float[] WordBonuses = { 5000f, 10000f, 15000f, 20000f };

    int wordIndex;
    readonly bool[] collected = new bool[MaxWordLength];

    public string CurrentWord => Words[Mathf.Clamp(wordIndex, 0, Words.Length - 1)];
    public int WordIndex => wordIndex;
    public float CurrentBonusMetres => WordBonuses[Mathf.Clamp(wordIndex, 0, WordBonuses.Length - 1)];
    public int SlotCount => CurrentWord.Length;
    public bool HasW => HasLetter('W');
    public bool HasE => HasLetter('E');
    public bool HasB => HasLetter('B');
    public bool AllCollected
    {
        get
        {
            int n = SlotCount;
            if (n <= 0) return false;
            for (int i = 0; i < n; i++) if (!collected[i]) return false;
            return true;
        }
    }
    public bool IsSwinging { get; private set; }
    public bool IsLandingWalk { get; private set; }
    public bool OwnsMotion { get; private set; }
    /// Kept for HUD callers. The word chain loops, so letters keep spawning after SPIDER.
    public bool SpentThisRun { get; private set; }
    public bool IsInvincible => IsSwinging || graceLeft > 0f;
    public float ClimbSpeed { get; private set; } // world units / sec during the swing
    public bool ShowcaseHold { get; private set; }

    public static System.Action OnLettersChanged, OnSwingStart, OnSwingEnd;

    float graceLeft;
    float lastLetterMetres = -999f;
    float activeSwingBonus = DistanceBonusMetres;
    LineRenderer webLine, webGlow;
    Transform webAnchor;
    GameObject shootOrb;
    Material shootOrbMat;
    bool shootOrbLive;
    Coroutine swingCo;
    GameObject letterProto;
    AudioSource whoosh;
    ParticleSystem windTrail;
    float silkAge;
    Vector3 silkAnchor, silkTip;
    bool silkLive;
    readonly List<LineRenderer> fadingSilk = new List<LineRenderer>();
    readonly List<float> fadingAge = new List<float>();
    readonly List<float> fadingLife = new List<float>();
    readonly List<Material> fadingMat = new List<Material>();
    const float TrunkRadius = 0.603f;
    static readonly Vector3 NormalCamLocalPos = new Vector3(0f, -1.15f, 3.25f);
    static readonly Quaternion NormalCamLocalRot = Quaternion.Euler(206.64f, 0f, 180f);
    const float ChilliCamResetDur = 0.32f;

    public float camRotDamping = 4.8f;
    public float camFollowDamping = 6.5f;
    float camPull, camDutch, camFovAdd;
    Vector3 camLookDamped;
    Vector3 camLocalDamped;
    Quaternion camRotDamped;
    bool camLookReady;

    Vector3 camPosRest, camWorldOffsetRest;
    Quaternion camRotRest, camWorldRotRest, camRelRotRest, camLevelRelRot;
    float fovRest, camBaselineY, camYaw0, camCurrentYaw, camDampedYaw, camDampedRelY, camDampedRadius, camCenterBlend;
    bool camDampedReady;
    Camera swingCam;
    Animator camAnimRest;
    bool camAnimWasEnabled;
    Transform camParentRest;
    Vector3 camScaleRest;
    bool swingCamActive;
    Transform swingBody;
    Vector3 swingBodyRest;
    readonly List<(TrailRenderer tr, bool enabled, bool emitting)> pausedTrails = new List<(TrailRenderer, bool, bool)>();
    GameObject splatDecal;
    float silkTaut = 1f;

    TextMeshProUGUI swingMeterLabel, swingPopLabel;
    RectTransform swingHudRt, swingPopRt;
    CanvasGroup swingHudCg, swingPopCg;
    TrailRenderer bodyTrail;
    float ghostTimer;
    readonly List<GameObject> ghosts = new List<GameObject>();
    readonly List<float> ghostAge = new List<float>();
    const float GhostLife = 0.22f;
    int currentThwip;
    float metresAtSwingStart;
    Texture2D silkShimmerTex;

    void Awake()
    {
        Instance = this;
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    void Update()
    {
        if (graceLeft > 0f) graceLeft = Mathf.Max(0f, graceLeft - Time.deltaTime);
        if (IsSwinging) silkAge += Time.deltaTime;
        TickFadingSilk();
        TickGhosts();
    }

    void LateUpdate()
    {
        // Drive the cam and web line after all motion & spider LateUpdate so the silk
        // stays locked cleanly to the spider's silhouette with zero 1-frame lag.
        if (IsSwinging && swingCamActive)
            DriveSwingCam(0f);
        if (IsSwinging && silkLive)
        {
            var cute = ResolveCute(swingBody);
            silkTip = WebShootStart(cute, swingBody, silkAnchor);
            DrawSilk(silkTip, silkAnchor, silkTaut, silkAge);
        }
    }

    Transform ResolveSpider()
    {
        var p = player.Instance;
        if (p && p.p1) return p.GetComponentInChildren<playerInteract>() ? p.GetComponentInChildren<playerInteract>().transform : p.p1;
        var sp = FindObjectOfType<playerInteract>();
        return sp ? sp.transform : null;
    }

    public bool IsSlotCollected(int i)
    {
        return i >= 0 && i < SlotCount && collected[i];
    }

    public int SlotIndex(char c)
    {
        c = char.ToUpperInvariant(c);
        string word = CurrentWord;
        for (int i = 0; i < word.Length; i++)
            if (word[i] == c) return i;
        return -1;
    }

    public bool HasLetter(char c)
    {
        int i = SlotIndex(c);
        return i >= 0 && collected[i];
    }

    public bool CanSpawnLetter(float metres)
    {
        if (SpentThisRun || IsSwinging || AllCollected) return false;
        return true;
    }

    public char NextLetterToSpawn()
    {
        string word = CurrentWord;
        for (int i = 0; i < word.Length; i++)
            if (!collected[i]) return word[i];
        return word[word.Length - 1];
    }

    public void MarkLetterSpawned(float metres)
    {
        lastLetterMetres = metres;
    }

    public void CollectLetter(char c, Vector3 pos)
    {
        c = char.ToUpperInvariant(c);
        string word = CurrentWord;
        int letterIdx = -1;
        for (int i = 0; i < word.Length; i++)
        {
            if (word[i] == c && !collected[i]) { letterIdx = i; break; }
        }
        if (letterIdx < 0) return;
        collected[letterIdx] = true;

        // Distinct magical bell chime sound with rising musical pitch across the word
        float pitch = 1.05f + letterIdx * 0.18f;
        TCSfx.Play("chime", 0.95f, pitch);

        TCFx.Shake(0.08f);
        TCPickupFX.Burst(TCPickupKind.Letter, pos);
        TCGameUI.Instance?.FlyWebLetter(c, pos);
        OnLettersChanged?.Invoke();
        int count = 0;
        for (int i = 0; i < word.Length; i++) if (collected[i]) count++;
        TCServices.Log("web_letter_collected", ("letter", c.ToString()), ("count", count), ("word", word));
        if (AllCollected && !IsSwinging) BeginSwing();
    }

    public void ResetLetters()
    {
        lastLetterMetres = -999f;
        // After each boost, open the next word. SPIDER loops back to WEB.
        if (AllCollected)
            wordIndex = (wordIndex + 1) % Words.Length;
        ClearCollected();
        SpentThisRun = false;
        OnLettersChanged?.Invoke();
    }

    void ClearCollected()
    {
        for (int i = 0; i < collected.Length; i++) collected[i] = false;
    }

    public void BeginSwing()
    {
        if (IsSwinging) return;
        if (swingCo != null) StopCoroutine(swingCo);
        TCServices.Log("web_boost_start", "metres", player.Instance != null ? (long)player.Instance.currentScore : 0L);
        swingCo = StartCoroutine(SwingRoutine());
    }

    IEnumerator SwingRoutine()
    {
        IsSwinging = true;
        IsLandingWalk = false;
        SpentThisRun = false;
        activeSwingBonus = CurrentBonusMetres;
        currentThwip = 0;
        ShowcaseHold = false;
        OnSwingStart?.Invoke();
        var pl = player.Instance;
        var sp = ResolveSpider();
        var cute = ResolveCute(sp);
        var pi = sp ? sp.GetComponent<playerInteract>() : null;
        if (!pi && pl) pi = pl.GetComponentInChildren<playerInteract>();
        if (!pi) pi = FindFirstObjectByType<playerInteract>();

        var cam = Camera.main;
        bool wasInChilli = (pl && pl.boost) || (pi && pi.boostDuration > 0f);
        if (!wasInChilli && cam && Vector3.Distance(cam.transform.localPosition, NormalCamLocalPos) > 0.08f)
            wasInChilli = true;

        if (pl)
        {
            pl.ResetInputState();
            pl.boost = false;
        }
        pi?.EndBoost();
        TCTimeDilation.Instance?.Cancel();

        TCTrack.Instance?.ClearEnemiesAhead(30f);

        camAnimRest = cam ? cam.GetComponent<Animator>() : null;
        camAnimWasEnabled = camAnimRest && camAnimRest.enabled;
        if (camAnimRest)
        {
            camAnimRest.SetBool("boost", false);
            camAnimRest.enabled = false;
        }

        // If collected during Chilli mode, smoothly lerp camera position & tilt back to normal
        // before starting the WEB boost wind-up and swing.
        if (wasInChilli && cam)
        {
            OwnsMotion = false;
            ClimbSpeed = (pl && TCConfig.I != null) ? TCConfig.I.ClimbSpeedAtDistance(pl.currentScore) : (pl ? pl.calcSpeed : 10f);
            Vector3 startPos = cam.transform.localPosition;
            Quaternion startRot = cam.transform.localRotation;
            float elapsed = 0f;
            while (elapsed < ChilliCamResetDur)
            {
                elapsed += Time.deltaTime;
                float u = Smooth(Mathf.Clamp01(elapsed / ChilliCamResetDur));
                cam.transform.localPosition = Vector3.Lerp(startPos, NormalCamLocalPos, u);
                cam.transform.localRotation = Quaternion.Slerp(startRot, NormalCamLocalRot, u);
                yield return null;
            }
            cam.transform.localPosition = NormalCamLocalPos;
            cam.transform.localRotation = NormalCamLocalRot;
        }

        OwnsMotion = true;
        metresAtSwingStart = pl ? pl.currentScore : 0f;

        EnsureWeb();
        EnsureSwingHud();
        TCFx.Shake(0.18f);
        TCSfx.Play("celebrate", 0.85f);

        BindSwingBody(sp);
        PauseExistingTrails(sp);

        swingCam = cam;
        camParentRest = cam ? cam.transform.parent : null;
        camPosRest = cam ? cam.transform.localPosition : Vector3.zero;
        camRotRest = cam ? cam.transform.localRotation : Quaternion.identity;
        camScaleRest = cam ? cam.transform.localScale : Vector3.one;
        fovRest = cam ? cam.fieldOfView : 64f;

        float mpu = TCConfig.I != null ? Mathf.Max(0.01f, TCConfig.I.metresPerUnit) : 20f;
        float worldUnits = activeSwingBonus / mpu;
        Vector3 axis = pl && pl.p1 ? pl.p1.position : Vector3.zero;
        axis.y = 0f;
        float y0 = pl && pl.p1 ? pl.p1.position.y : (sp ? sp.position.y : 0f);
        float yEnd = y0 + worldUnits;
        float yaw = pl ? pl.CurrentYaw : (sp ? sp.eulerAngles.y : 0f);

        // Keep the camera parented to the player (p1), the same way gameplay follows the
        // climb. Unparenting and placing it with world-space "outward" math put it on the
        // FAR side of the trunk (local -Z), so the tree hid the spider. Stay on local +Z,
        // looking inward, and follow the visible spider in p1 space.
        if (cam)
        {
            camWorldRotRest = cam.transform.rotation;
            camYaw0 = yaw;
            camCurrentYaw = yaw;
            camDampedYaw = yaw;
            camCenterBlend = 0f;
            camDampedReady = true;
            camRelRotRest = Quaternion.Inverse(Quaternion.Euler(0f, yaw, 0f)) * camWorldRotRest;
            camBaselineY = y0;
            camWorldOffsetRest = cam.transform.position - new Vector3(axis.x, y0, axis.z);
            swingCamActive = true;
            camPull = 0f;
            camDutch = 0f;
            camFovAdd = 0f;
            camLocalDamped = camPosRest;
            camRotDamped = camRotRest;
            camLookDamped = VisualSpiderPos();
            camLookReady = true;
            ApplyPendulumRadius(0f, 0f, 0f);
            DriveSwingCam(0f);
        }

        BindBodyTrail(sp);
        if (bodyTrail) { bodyTrail.Clear(); bodyTrail.emitting = true; }
        var trail = EnsureWind(sp);
        if (trail) { trail.Clear(); trail.Play(true); }

        // Face-locked Spider-Man climb: stay on the starting side of the trunk and
        // sling LEFT, RIGHT, LEFT, RIGHT up to the 5000 m mark. Each web sticks to a
        // fixed anchor so the spider really swings, instead of rocketing straight up.
        const int Shots = SwingCount;
        float yPrev = y0;
        float yaw0 = yaw;
        Vector3 outward0 = new Vector3(Mathf.Sin(yaw0 * Mathf.Deg2Rad), 0f, Mathf.Cos(yaw0 * Mathf.Deg2Rad));
        Vector3 tangent0 = Vector3.Cross(Vector3.up, outward0).normalized;
        Quaternion uprightRestRot = Quaternion.LookRotation(Vector3.up, outward0);

        var weights = new float[Shots];
        float weightSum = 0f;
        for (int i = 0; i < Shots; i++)
        {
            float mid = (i + 0.5f) / Shots;
            float w = (i == Shots - 1)
                ? 2.15f
                : (0.66f + 0.50f * (1f - Mathf.Sin(mid * Mathf.PI)));
            weights[i] = w;
            weightSum += w;
        }
        var shotDur = new float[Shots];
        var fracAt = new float[Shots + 1];
        fracAt[0] = 0f;
        float accW = 0f;
        for (int i = 0; i < Shots; i++)
        {
            shotDur[i] = SwingSeconds * (weights[i] / weightSum);
            accW += weights[i];
            fracAt[i + 1] = accW / weightSum;
        }

        const float WindupDur = 0.68f;
        const float LandSettleDur = 0.72f;
        float jumpClimb = Mathf.Min(1.35f, worldUnits * 0.08f);
        float ySwingStart = y0 + jumpClimb;
        camPull = 0f;
        camDutch = 0f;
        camFovAdd = 0f;

        // ------------------------------------------------------------------
        // WIND-UP: crouch against the bark, then jump upward with a 360° barrel roll
        // before launching into the first web swing.
        // ------------------------------------------------------------------
        const int FirstSide = -1; // first web goes LEFT
        TCSfx.Play("jump", 0.9f, 1.15f);
        float windElapsed = 0f;
        Vector3 windOff = Vector3.zero;
        while (windElapsed < WindupDur)
        {
            float dt = Time.deltaTime;
            windElapsed += dt;
            float lu = Mathf.Clamp01(windElapsed / WindupDur);
            camPull = Smooth(lu) * 0.55f;
            camDutch = 0f;
            camFovAdd = 4.5f * Smooth(lu);
            camCenterBlend = camPull;

            float windY = y0;
            if (lu < 0.24f)
            {
                float c = Smooth(lu / 0.24f);
                windOff = new Vector3(0f, -0.06f * c, -0.04f * c);
                if (cute) cute.SetSwingWorldOrientation(uprightRestRot, -0.34f * c, 0.42f * c);
            }
            else
            {
                float r = Mathf.Clamp01((lu - 0.24f) / 0.76f);
                float sr = Smooth(r);
                // Jump upward along the trunk while arcing out into a barrel roll
                windY = Mathf.Lerp(y0, ySwingStart, sr);
                float jumpArc = Mathf.Sin(r * Mathf.PI);
                windOff = Vector3.Lerp(
                    new Vector3(0f, -0.06f, -0.04f),
                    new Vector3(-FirstSide * 0.52f, 0.16f, 0.62f),
                    sr);
                windOff.z += 0.65f * jumpArc;

                // 360° barrel roll around the upward climb axis, blending into the first web aim at the end
                float rollAngle = sr * 360f;
                Quaternion rollRot = Quaternion.AngleAxis(rollAngle, Vector3.up) * uprightRestRot;
                Vector3 aim = (outward0 * 0.25f + tangent0 * FirstSide * 0.85f + Vector3.up * 0.55f).normalized;
                Vector3 aimUp = Vector3.Slerp(outward0, Vector3.up * 0.2f + outward0, sr);
                Quaternion aimRot = SafeLook(aim, aimUp);
                float aimBlend = Smooth(Mathf.Clamp01((r - 0.72f) / 0.28f));
                Quaternion finalRot = Quaternion.Slerp(rollRot, aimRot, aimBlend);
                float stretch = Mathf.Lerp(0.18f, 0.06f, sr);
                float tuck = Mathf.Lerp(0.55f, -0.20f, aimBlend);
                if (cute) cute.SetSwingWorldOrientation(finalRot, stretch, tuck);
            }

            TickSwing(pl, windY, yaw0, windOff.x, windOff.y, windOff.z, ref yPrev);
            yield return null;
        }

        Vector3 prevOff = windOff;

        for (int shot = 0; shot < Shots; shot++)
        {
            bool last = shot == Shots - 1;
            currentThwip = shot + 1;
            int side = (shot % 2 == 0) ? FirstSide : -FirstSide;

            float yStart = Mathf.Lerp(ySwingStart, yEnd, ClimbEnvelope(fracAt[shot]));
            float yLand = Mathf.Lerp(ySwingStart, yEnd, ClimbEnvelope(fracAt[shot + 1]));

            // Land on the anchor's side, a little out from the bark. Final swing hovers in the air ready to touch down.
            Vector3 finalHoverOff = new Vector3(0f, 0.06f, 0.78f);
            Vector3 endOff = last
                ? finalHoverOff
                : new Vector3(side * 1.32f, 0.06f, 1.18f + 0.22f * Mathf.Sin((shot + 1) * 0.7f));

            // Fixed trunk anchor: up and to this swing's side, above the landing so the web stays taut above the spider.
            float climbThis = Mathf.Max(0.8f, yLand - yStart);
            float anchorYaw = yaw0 + side * 50f;
            float anchorY = yLand + 1.85f + climbThis * 0.12f;
            Vector3 anchorFixed = OnTrunk(axis, anchorYaw, anchorY, TrunkRadius + 0.04f);

            const float shootFrac = 0.17f;
            float releaseCut = last ? 0.52f : 0.84f;

            bool splatSpawned = false;
            bool whooshPlayed = false;
            bool released = false;
            float catchAge = 0f;
            Quaternion releaseRot = uprightRestRot;

            silkLive = true;
            silkAge = 0f;
            silkTaut = 0.2f;
            silkAnchor = anchorFixed;
            shootOrbLive = true;
            PlayThwip(shot);
            if (shot == 1 || shot == 5 || shot == 9) TCSfx.PlayVoice(false, 0.62f, 1.04f + shot * 0.02f);

            float t = 0f;
            float dur = Mathf.Max(0.08f, shotDur[shot]);
            Vector3 lastTravel = tangent0 * side + Vector3.up * 0.35f;

            while (t < dur)
            {
                float dt = Time.deltaTime;
                t += dt;
                float u = Mathf.Clamp01(t / dur);

                // Pendulum ease: gather at the attach, whip through the trough, ease into the apex.
                float releaseU = Mathf.Clamp01(u / Mathf.Max(0.01f, releaseCut));
                float pendU = 0.5f - 0.5f * Mathf.Cos(Mathf.PI * releaseU);
                if (u >= releaseCut)
                    pendU = 1f;

                float y = last ? Mathf.Lerp(yStart, yLand, Smooth(u)) : Mathf.Lerp(yStart, yLand, pendU);
                // Visible trough so each swing falls then rises into the next attach.
                float dipAmp = last ? 0.18f : Mathf.Lerp(0.42f, 0.22f, Mathf.Clamp01(dur / 0.55f));
                if (u < releaseCut)
                    y -= dipAmp * Mathf.Sin(Mathf.PI * pendU);

                Vector3 off = Vector3.Lerp(prevOff, endOff, pendU);
                // Outward bulge at mid-swing — the spider swings AWAY from the trunk and across, like a rope pendulum.
                float bulge = (u < releaseCut) ? Mathf.Sin(Mathf.PI * pendU) : 0f;
                off.z += (last ? 0.35f : 0.72f) * bulge;
                // Slight overshoot past the landing side at the apex, then settle.
                if (!last)
                    off.x += side * 0.16f * Mathf.Sin(Mathf.PI * pendU);

                if (last && u >= releaseCut)
                {
                    float landK = Smooth((u - releaseCut) / Mathf.Max(0.01f, 1f - releaseCut));
                    off = Vector3.Lerp(off, finalHoverOff, landK);
                    // Gentle outward arc as the spider poises in mid-air before touching down
                    off.z += 0.14f * Mathf.Sin(landK * Mathf.PI);
                    camPull = Mathf.Lerp(camPull, 0.25f, landK * 0.65f);
                    camDutch = Mathf.Lerp(camDutch, 0f, landK);
                    camFovAdd = Mathf.Lerp(camFovAdd, 2f, landK * 0.65f);
                    camCenterBlend = 1f - landK * 0.75f;
                }
                else
                {
                    float masterU = Mathf.Lerp(fracAt[shot], fracAt[shot + 1], pendU);
                    float midBoost = Mathf.Sin(Mathf.PI * Mathf.Clamp01(masterU));
                    camPull = Mathf.Lerp(0.55f, 1f, midBoost);
                    float targetDutch = side * -7.5f * bulge;
                    camDutch = Mathf.Lerp(camDutch, targetDutch, 1f - Mathf.Exp(-9f * Mathf.Max(1e-4f, dt)));
                    camFovAdd = 5f + 7f * midBoost;
                    camCenterBlend = camPull;
                }

                float yBefore = yPrev;
                TickSwing(pl, y, yaw0, off.x, off.y, off.z, ref yPrev);
                Vector3 spiderPos = VisualSpiderPos();
                lastTravel = tangent0 * side * (0.55f + 0.45f * bulge)
                    + Vector3.up * Mathf.Max(0.15f, y - yBefore)
                    + outward0 * bulge * 0.35f;

                if (!(TCCoinMagnet.Instance && TCCoinMagnet.Instance.IsActive))
                    TCTrack.Instance?.AttractCoins(spiderPos, 40f, 0f);

                if (u >= shootFrac && !splatSpawned)
                {
                    splatSpawned = true;
                    shootOrbLive = false;
                    catchAge = 0f;
                    silkAnchor = anchorFixed;
                    if (webAnchor) webAnchor.position = silkAnchor;
                    SpawnAnchorBurst(anchorFixed, axis);
                    TCFx.Shake(last ? 0.10f : 0.07f);
                }
                if (u >= shootFrac && !whooshPlayed)
                {
                    whooshPlayed = true;
                    PlayWhoosh(shot);
                }
                if (u >= releaseCut && !released)
                {
                    released = true;
                    releaseRot = cute ? cute.transform.rotation : uprightRestRot;
                    LingerCurrentSilk();
                    silkLive = false;
                    shootOrbLive = false;
                    SetSilkVisible(false);
                    if (last)
                    {
                        TCSfx.Play("celebrate", 1f);
                        TCSfx.PlayVoice(false, 0.7f, 1.12f);
                    }
                }

                if (cute)
                {
                    if (u < shootFrac)
                    {
                        float k = Smooth(u / shootFrac);
                        Vector3 aim = (anchorFixed - spiderPos);
                        if (aim.sqrMagnitude < 1e-5f) aim = Vector3.up + tangent0 * side;
                        Quaternion aimRot = SafeLook((aim.normalized + lastTravel.normalized * 0.35f).normalized, outward0 + Vector3.up * 0.15f);
                        Quaternion cur = Quaternion.Slerp(cute.transform.rotation, aimRot, k);
                        cute.SetSwingWorldOrientation(cur, 0.04f * k, Mathf.Lerp(0.15f, -0.25f, k));
                    }
                    else if (u < releaseCut)
                    {
                        catchAge += dt;
                        float arc = Mathf.Sin(Mathf.PI * pendU);
                        Quaternion hangRot = SwingBodyRot(spiderPos, anchorFixed, lastTravel, outward0, side * -22f * arc);
                        cute.SetSwingWorldOrientation(hangRot, 0.03f - 0.10f * arc, 0.70f);
                    }
                    else if (last)
                    {
                        float sf = Smooth((u - releaseCut) / Mathf.Max(0.01f, 1f - releaseCut));
                        Quaternion landUpright = uprightRestRot;
                        Quaternion landingRot = Quaternion.Slerp(releaseRot, landUpright, sf);
                        cute.SetSwingWorldOrientation(landingRot, Mathf.Lerp(0.04f, 0.08f, sf), Mathf.Lerp(0.55f, -0.15f, sf));
                    }
                    else
                    {
                        float fu = (u - releaseCut) / Mathf.Max(0.01f, 1f - releaseCut);
                        Vector3 coast = (tangent0 * -side * 0.2f + Vector3.up * 0.75f + outward0 * 0.12f).normalized;
                        Quaternion diveRot = SafeLook(coast, outward0);
                        cute.SetSwingWorldOrientation(Quaternion.Slerp(releaseRot, diveRot, Smooth(fu)), -0.05f * Mathf.Sin(fu * Mathf.PI), 0.45f);
                    }
                }

                if (silkLive && u < releaseCut)
                {
                    Vector3 webStart = WebShootStart(cute, sp, anchorFixed);
                    silkTip = webStart;
                    if (u < shootFrac)
                    {
                        float ext = Mathf.Lerp(0.12f, 1f, Smooth(u / shootFrac));
                        silkAnchor = Vector3.Lerp(silkTip, anchorFixed, ext);
                        if (webAnchor) webAnchor.position = silkAnchor;
                        DrawSilk(silkTip, silkAnchor, 0.18f + 0.45f * ext, silkAge);
                    }
                    else
                    {
                        shootOrbLive = false;
                        silkAnchor = anchorFixed;
                        if (webAnchor) webAnchor.position = silkAnchor;
                        float pluck = Mathf.Exp(-catchAge * 14f) * Mathf.Abs(Mathf.Sin(catchAge * 95f));
                        DrawSilk(silkTip, silkAnchor, 1f - pluck * 0.22f, silkAge);
                    }
                }

                // After-images only during the fast mid-climb swings, so the flurry reads.
                if (!last && dur < 0.42f && u > shootFrac && u < releaseCut)
                    TickGhostClock(cute ? cute.transform : sp);

                yield return null;
            }

            prevOff = endOff;
            yaw = yaw0;
            camCurrentYaw = yaw0;
            if (last)
            {
                camDampedYaw = yaw0;
                camBaselineY = yEnd;
            }
        }

        if (trail)
        {
            trail.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            Destroy(trail.gameObject);
            windTrail = null;
        }
        if (bodyTrail)
        {
            bodyTrail.emitting = false;
            bodyTrail.Clear();
            Destroy(bodyTrail.gameObject);
            bodyTrail = null;
        }

        ShowFiveThousandPop();
        TCSfx.Play("chime", 0.9f, 1.05f);
        TCSfx.Play("celebrate", 1f);

        // Two-phase landing transition while +5000m pop appears:
        // Phase A (0 -> 0.50): spider descends smoothly from mid-air hover onto the bark surface.
        // Touchdown (at 0.50): ClearSwingPose + TriggerLandBounce + landing burst.
        // Phase B (0.50 -> 1.0): springy cushion transitions directly into smooth walking stride while camera settles.
        ShowcaseHold = true;
        float normalSpeed = (pl && TCConfig.I != null) ? TCConfig.I.ClimbSpeedAtDistance(pl.currentScore) : 8f;
        float hold = 0f;
        float settleY = yEnd;
        bool hasTouchedDown = false;
        Vector3 hoverStartOff = prevOff;
        while (hold < LandSettleDur)
        {
            float dt = Time.deltaTime;
            hold += dt > 0f ? dt : Time.unscaledDeltaTime;
            float hk = Smooth(Mathf.Clamp01(hold / LandSettleDur));
            camDutch = 0f;
            camFovAdd = Mathf.Lerp(camFovAdd, 0f, hk);
            camCenterBlend = 0f;

            float curSpeed;
            if (hk < 0.50f)
            {
                float airU = Smooth(hk / 0.50f);
                Vector3 airOff = Vector3.Lerp(hoverStartOff, Vector3.zero, airU);
                airOff.y += 0.12f * Mathf.Sin(airU * Mathf.PI);
                ApplyPendulumRadius(airOff.x, airOff.y, airOff.z);
                if (cute) cute.SetSwingWorldOrientation(uprightRestRot, Mathf.Lerp(0.08f, -0.06f, airU), Mathf.Lerp(-0.15f, -0.32f, airU));
                camPull = Mathf.Lerp(0.25f, 0f, airU);
                curSpeed = normalSpeed * Mathf.Lerp(0.35f, 0.70f, airU);
            }
            else
            {
                if (!hasTouchedDown)
                {
                    hasTouchedDown = true;
                    IsLandingWalk = true;
                    ApplyPendulumRadius(0f, 0f, 0f);
                    if (cute) { cute.ClearSwingPose(); cute.TriggerLandBounce(); }
                    SpawnLandingBurst(sp ? sp.position : Vector3.zero);
                    TCFx.Shake(0.08f);
                }
                float walkU = Smooth((hk - 0.50f) / 0.50f);
                camPull = 0f;
                curSpeed = normalSpeed * Mathf.Lerp(0.70f, 1.0f, walkU);
            }

            settleY += curSpeed * dt;
            if (pl && pl.p1)
            {
                var pos = pl.p1.position;
                pos.y = settleY;
                pl.ApplySwingTransform(pos, yaw0);
            }
            ClimbSpeed = curSpeed;

            DriveSwingCam(0f);

            // Converge any remaining residual cleanly to exact rest pose by the end of settle
            if (cam && hk > 0.55f)
            {
                float snapK = Smooth((hk - 0.55f) / 0.45f);
                camLocalDamped = Vector3.Lerp(camLocalDamped, camPosRest, snapK);
                camRotDamped = Quaternion.Slerp(camRotDamped, camRotRest, snapK);
                cam.transform.localPosition = camLocalDamped;
                cam.transform.localRotation = camRotDamped;
                cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, fovRest, snapK);
            }
            yield return null;
        }
        IsLandingWalk = false;
        ShowcaseHold = false;
        LingerCurrentSilk();
        silkLive = false;
        shootOrbLive = false;
        SetSilkVisible(false);

        RestoreSwingBody();
        RestorePausedTrails();
        if (splatDecal) { Destroy(splatDecal); splatDecal = null; }
        if (shootOrb) shootOrb.SetActive(false);

        if (cam && swingCamActive)
        {
            // Still parented to the player; just restore the exact gameplay local pose.
            cam.transform.localPosition = camPosRest;
            cam.transform.localRotation = camRotRest;
            cam.transform.localScale = camScaleRest;
            cam.fieldOfView = fovRest;
            swingCamActive = false;
            if (camAnimRest)
            {
                camAnimRest.SetBool("boost", false);
                camAnimRest.Play("mainCamIdle", 0, 0f);
                camAnimRest.enabled = camAnimWasEnabled;
            }
        }

        HideSwingHud();

        ClimbSpeed = 0f;
        OwnsMotion = false;
        IsSwinging = false;

        // Keep branches as they are (no ClearHazardsAhead or ReserveClearRun)
        graceLeft = GraceSeconds;
        if (pl) pl.ResetInputState();

        if (!pi) pi = FindFirstObjectByType<playerInteract>();
        if (pi) pi.GrantGrace(GraceSeconds);

        ResetLetters();
        OnSwingEnd?.Invoke();
        swingCo = null;
    }

    static float ClimbEnvelope(float u)
    {
        // Blend linear travel with a smoothstep so the first and last swings climb less
        // (readable arcs) and the middle swings cover most of the 5000 m.
        u = Mathf.Clamp01(u);
        return Mathf.Lerp(u, Smooth(u), 0.75f);
    }

    static Quaternion SafeLook(Vector3 fwd, Vector3 up)
    {
        if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.up;
        fwd.Normalize();
        if (up.sqrMagnitude < 1e-6f) up = Vector3.forward;
        up.Normalize();
        if (Mathf.Abs(Vector3.Dot(fwd, up)) > 0.97f)
        {
            up = Vector3.Cross(fwd, Vector3.right);
            if (up.sqrMagnitude < 1e-6f) up = Vector3.Cross(fwd, Vector3.forward);
            up.Normalize();
        }
        return Quaternion.LookRotation(fwd, up);
    }

    static Quaternion SwingBodyRot(Vector3 spiderPos, Vector3 anchor, Vector3 travel, Vector3 outward, float bankDeg)
    {
        Vector3 toAnchor = anchor - spiderPos;
        if (toAnchor.sqrMagnitude < 1e-6f) toAnchor = Vector3.up;
        toAnchor.Normalize();
        Vector3 fwd = travel.sqrMagnitude > 1e-6f ? travel.normalized : Vector3.up;
        Vector3 up = (toAnchor * 0.65f + outward * 0.55f).normalized;
        if (Mathf.Abs(bankDeg) > 0.01f)
            up = (Quaternion.AngleAxis(bankDeg, fwd) * up).normalized;
        return SafeLook(fwd, up);
    }

    void BindSwingBody(Transform sp)
    {
        swingBody = sp;
        swingBodyRest = swingBody ? swingBody.localPosition : Vector3.zero;
    }

    void ApplyPendulumRadius(float extraX, float extraY, float extraZ)
    {
        if (!swingBody) return;
        var lp = swingBodyRest;
        lp.x += extraX;
        lp.y += extraY;
        lp.z += extraZ;
        swingBody.localPosition = lp;
    }

    void RestoreSwingBody()
    {
        if (swingBody) swingBody.localPosition = swingBodyRest;
    }

    void PauseExistingTrails(Transform sp)
    {
        pausedTrails.Clear();
        var roots = new List<Transform>();
        if (sp) roots.Add(sp);
        var pl = player.Instance;
        if (pl)
        {
            if (pl.p1) roots.Add(pl.p1);
            roots.Add(pl.transform);
        }
        var cute = ResolveCute(sp);
        if (cute) roots.Add(cute.transform);
        var seen = new HashSet<TrailRenderer>();
        foreach (var root in roots)
        {
            if (!root) continue;
            foreach (var tr in root.GetComponentsInChildren<TrailRenderer>(true))
            {
                if (!tr || !seen.Add(tr) || tr == bodyTrail) continue;
                pausedTrails.Add((tr, tr.enabled, tr.emitting));
                tr.Clear();
                tr.emitting = false;
                tr.enabled = false;
            }
        }
    }

    void RestorePausedTrails()
    {
        for (int i = 0; i < pausedTrails.Count; i++)
        {
            var entry = pausedTrails[i];
            if (!entry.tr) continue;
            entry.tr.Clear();
            entry.tr.enabled = entry.enabled;
            entry.tr.emitting = entry.emitting;
        }
        pausedTrails.Clear();
    }

    void SetSilkVisible(bool on)
    {
        if (webLine) webLine.enabled = on;
        if (webGlow) webGlow.enabled = on;
        if (shootOrb) shootOrb.SetActive(on && shootOrbLive);
    }

    void TickSwing(player pl, float y, float yaw, float extraX, float extraY, float extraZ, ref float yPrev)
    {
        if (pl && pl.p1)
        {
            var pos = pl.p1.position; pos.y = y;
            pl.ApplySwingTransform(pos, yaw);
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            ClimbSpeed = (y - yPrev) / dt;
            yPrev = y;
        }
        ApplyPendulumRadius(extraX, extraY, extraZ);
        DriveSwingCam(0f);
    }

    Vector3 VisualSpiderPos()
    {
        var cute = ResolveCute(swingBody);
        if (cute) return cute.VisualCenter();
        if (swingBody) return swingBody.position;
        var sp = ResolveSpider();
        return sp ? sp.position : Vector3.zero;
    }

    void DriveSwingCam(float dutch, float blend = 1f, Vector3 fromPos = default, Quaternion fromRot = default)
    {
        var cam = swingCam ? swingCam : Camera.main;
        if (!cam || !swingCamActive) return;

        // Gameplay camera lives on p1 at local (0, -1.15, 3.25), looking inward
        // (toward local -Z) and slightly up at the spider on the trunk (z ≈ 0.49).
        // Follow in that same local space so the spider stays in front of the lens.
        float dt = Time.deltaTime;
        Vector3 spiderWorld = VisualSpiderPos();
        Transform parent = cam.transform.parent;
        Vector3 spiderLocal = parent
            ? parent.InverseTransformPoint(spiderWorld)
            : spiderWorld;

        float pull = Mathf.Clamp01(camPull);
        float useDutch = dutch + camDutch;

        Vector3 targetLocal;
        Quaternion targetRot;
        float targetFov;
        if (ShowcaseHold || pull <= 0.001f)
        {
            targetLocal = camPosRest;
            targetRot = camRotRest;
            targetFov = fovRest;
        }
        else
        {
            // Track the spider's left/right so the pendulum stays centred-ish,
            // sit a little lower so more of the rising web is in frame, and pull
            // back along local +Z (the camera-facing / outside side of the trunk).
            float extraBack = Mathf.Lerp(0.20f, 1.85f, pull);
            const float MinClearance = 2.45f;
            float targetZ = Mathf.Max(camPosRest.z + extraBack, spiderLocal.z + MinClearance);
            targetLocal = new Vector3(
                Mathf.Lerp(camPosRest.x, spiderLocal.x, 0.80f),
                camPosRest.y - 0.28f * pull + (spiderLocal.y - swingBodyRest.y) * 0.45f,
                targetZ);

            // Smooth, sleek pan toward the spider + Dutch roll tilt during left/right swings
            Vector3 restDir = camRotRest * Vector3.forward;
            Vector3 restUp = camRotRest * Vector3.up;
            Vector3 toSpider = spiderLocal - camLocalDamped;
            Vector3 lookDir = toSpider.sqrMagnitude > 1e-4f
                ? Vector3.Slerp(restDir, toSpider.normalized, 0.28f * pull).normalized
                : restDir;
            Vector3 tiltedUp = Quaternion.AngleAxis(useDutch, lookDir) * restUp;
            targetRot = Quaternion.LookRotation(lookDir, tiltedUp);
            targetFov = fovRest + camFovAdd * pull;
        }

        if (!camLookReady)
        {
            camLocalDamped = cam.transform.localPosition;
            camRotDamped = cam.transform.localRotation;
            camLookReady = true;
        }

        // Stronger return on landing so we ease smoothly to the rest pose
        // without a snap when the animator is re-enabled.
        float damp = ShowcaseHold ? 8.5f : Mathf.Lerp(10f, Mathf.Max(0.1f, camFollowDamping), pull);
        float rotDamp = ShowcaseHold ? 8.5f : Mathf.Max(2f, camRotDamping);
        float step = ShowcaseHold ? Mathf.Max(dt, Time.unscaledDeltaTime) : dt;
        float k = 1f - Mathf.Exp(-damp * Mathf.Max(1e-4f, step));
        float rotK = 1f - Mathf.Exp(-rotDamp * Mathf.Max(1e-4f, step));
        camLocalDamped = Vector3.Lerp(camLocalDamped, targetLocal, k);
        camRotDamped = Quaternion.Slerp(camRotDamped, targetRot, rotK);
        cam.transform.localPosition = camLocalDamped;
        cam.transform.localRotation = camRotDamped;
        cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, targetFov, k);
    }


    static Vector3 OnTrunk(Vector3 axis, float yawDeg, float y, float radius)
    {
        float a = yawDeg * Mathf.Deg2Rad;
        return new Vector3(axis.x + Mathf.Sin(a) * radius, y, axis.z + Mathf.Cos(a) * radius);
    }

    void PlayThwip(int shot)
    {
        float pitch = 0.90f + (shot % 4) * 0.07f;
        TCSfx.Play("thwip", 1f, pitch);
    }

    void PlayWhoosh(int shot)
    {
        float pitch = 0.88f + (shot % 3) * 0.08f;
        TCSfx.Play("whoosh", 0.8f, pitch);
        if (whoosh && TCAssets.I && TCAssets.I.whoosh) whoosh.PlayOneShot(TCAssets.I.whoosh, 0.7f);
    }

    Vector3 lingerTip, lingerAnchor;

    void LingerCurrentSilk()
    {
        if (!webLine || !webLine.enabled) return;
        int n = webLine.positionCount;
        if (n < 2) return;
        var pts = new Vector3[n];
        webLine.GetPositions(pts);
        if ((pts[n - 1] - pts[0]).sqrMagnitude < 0.005f) return;

        var go = new GameObject("TCSilkLinger");
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.positionCount = n;
        lr.SetPositions(pts);
        lr.startWidth = webLine.startWidth * 0.88f;
        lr.endWidth = webLine.endWidth * 0.88f;
        lr.useWorldSpace = true;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.numCapVertices = 3;
        lr.numCornerVertices = 2;
        var mat = MakeSilkMat(new Color(0.92f, 0.97f, 1f, 0.65f), true, true);
        if (silkShimmerTex) mat.mainTexture = silkShimmerTex;
        lr.sharedMaterial = mat;
        lr.startColor = new Color(0.94f, 0.98f, 1f, 0.70f);
        lr.endColor = new Color(0.75f, 0.92f, 1f, 0.35f);

        fadingSilk.Add(lr);
        fadingAge.Add(0f);
        fadingLife.Add(0.48f);
        fadingMat.Add(mat);
    }

    void ClearFadingSilk()
    {
        for (int i = 0; i < fadingSilk.Count; i++)
            if (fadingSilk[i]) Destroy(fadingSilk[i].gameObject);
        fadingSilk.Clear();
        fadingAge.Clear();
        fadingLife.Clear();
        fadingMat.Clear();
    }

    void TickFadingSilk()
    {
        for (int i = fadingSilk.Count - 1; i >= 0; i--)
        {
            fadingAge[i] += Time.deltaTime;
            float u = Mathf.Clamp01(fadingAge[i] / Mathf.Max(0.01f, fadingLife[i]));
            float a = 1f - u;
            a *= a;
            var lr = fadingSilk[i];
            if (lr)
            {
                if (fadingMat[i])
                    SetMatColor(fadingMat[i], new Color(0.94f, 0.97f, 1f, 0.55f * a));
                lr.startColor = new Color(0.94f, 0.97f, 1f, 0.55f * a);
                lr.endColor = new Color(0.85f, 0.94f, 1f, 0.30f * a);
            }
            if (fadingAge[i] >= fadingLife[i])
            {
                if (fadingSilk[i]) Destroy(fadingSilk[i].gameObject);
                fadingSilk.RemoveAt(i);
                fadingAge.RemoveAt(i);
                fadingLife.RemoveAt(i);
                fadingMat.RemoveAt(i);
            }
        }
    }

    static float Smooth(float x)
    {
        x = Mathf.Clamp01(x);
        return x * x * (3f - 2f * x);
    }

    TCCuteSpider ResolveCute(Transform sp)
    {
        if (sp)
        {
            var c = sp.GetComponentInParent<TCCuteSpider>() ?? sp.GetComponentInChildren<TCCuteSpider>();
            if (c) return c;
        }
        var pl = player.Instance;
        if (pl) return pl.GetComponentInChildren<TCCuteSpider>();
        return FindObjectOfType<TCCuteSpider>();
    }

    static Vector3 FrontWebOrigin(TCCuteSpider cute, Transform sp)
    {
        if (cute) return cute.WebOrigin();
        if (sp) return sp.position + Vector3.up * 0.10f;
        return Vector3.zero;
    }

    static Vector3 WebShootStart(TCCuteSpider cute, Transform sp, Vector3 anchorTarget)
    {
        if (!cute) return FrontWebOrigin(null, sp);
        Vector3 center = cute.VisualCenter();
        Vector3 toAnchor = anchorTarget - center;
        float dist = toAnchor.magnitude;
        Vector3 dir = dist > 1e-4f ? toAnchor / dist : Vector3.up;

        // Spinneret sits on the abdomen; when upside down it points straight toward the anchor.
        // If the spider is still flipping (e.g. launch frame on shot 0), bias toward the anchor-facing
        // edge of the spider so the web shoots visibly OUT of the spider rather than through its body.
        Vector3 tip = cute.SpinneretTip();
        Vector3 spinFromCenter = tip - center;
        float facing = spinFromCenter.sqrMagnitude > 1e-6f
            ? Mathf.Clamp01(Vector3.Dot(spinFromCenter.normalized, dir) * 0.5f + 0.5f)
            : 1f;
        Vector3 rimFallback = center + dir * 0.11f;
        return Vector3.Lerp(rimFallback, tip + dir * 0.025f, facing);
    }

    void DrawSilk(Vector3 tip, Vector3 anchor, float taut, float age)
    {
        EnsureWeb();
        Vector3 dir = anchor - tip;
        float len = dir.magnitude;
        if (len < 0.04f)
        {
            SetSilkVisible(false);
            return;
        }
        lingerTip = tip;
        lingerAnchor = anchor;
        silkTaut = taut;

        // Slight catenary sag, plus a whip-wave while the line is shooting out.
        // Under load it snaps almost taut but keeps a readable curve.
        var cam = swingCam ? swingCam : Camera.main;
        Vector3 camFwd = cam ? cam.transform.forward : Vector3.forward;
        Vector3 side = Vector3.Cross(dir / len, camFwd);
        if (side.sqrMagnitude < 1e-4f) side = Vector3.right;
        side.Normalize();
        float taut01 = Mathf.Clamp01(taut);
        float whipAmp = (1f - taut01) * Mathf.Min(0.45f, len * 0.08f);
        float sagAmp = (0.028f + (1f - taut01) * 0.14f) * Mathf.Min(1.15f, len * 0.32f);

        float thick = 0.82f + 0.18f * taut01;
        webLine.startWidth = 0.092f * thick;
        webLine.endWidth = 0.022f * thick; // thins toward the anchor
        webGlow.startWidth = 0.22f * thick;
        webGlow.endWidth = 0.050f * thick;

        const int Segs = 28;
        if (webLine.positionCount != Segs) webLine.positionCount = Segs;
        if (webGlow.positionCount != Segs) webGlow.positionCount = Segs;
        for (int i = 0; i < Segs; i++)
        {
            float s = i / (float)(Segs - 1);
            Vector3 p = Vector3.Lerp(tip, anchor, s);
            float bell = Mathf.Sin(Mathf.PI * s);
            p += Vector3.down * (sagAmp * bell);
            if (whipAmp > 1e-4f)
                p += side * (bell * Mathf.Sin(s * Mathf.PI * 2.5f - age * 46f) * whipAmp);
            webLine.SetPosition(i, p);
            webGlow.SetPosition(i, p);
        }
        if (webLine.material && silkShimmerTex)
        {
            webLine.material.mainTextureScale = new Vector2(1.35f, 1f);
            webLine.material.mainTextureOffset = new Vector2(-age * 2.6f, 0f);
        }

        if (shootOrb)
        {
            shootOrb.SetActive(shootOrbLive);
            if (shootOrbLive)
            {
                shootOrb.transform.position = anchor;
                float pulse = 0.11f + 0.03f * Mathf.Sin(age * 45f);
                shootOrb.transform.localScale = Vector3.one * pulse;
            }
        }

        webLine.enabled = true;
        webGlow.enabled = true;
        TickSplat(anchor);
    }

    ParticleSystem EnsureWind(Transform sp)
    {
        if (windTrail) return windTrail;
        if (!sp) return null;
        var go = new GameObject("SwingWind");
        go.transform.SetParent(sp, false);
        go.transform.localPosition = new Vector3(0f, -0.05f, 0f);
        windTrail = go.AddComponent<ParticleSystem>();
        windTrail.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = windTrail.main;
        main.playOnAwake = false;
        main.loop = true;
        main.duration = 1f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.38f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(2.4f, 4.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.12f);
        main.startColor = new Color(0.88f, 0.96f, 1f, 0.85f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var em = windTrail.emission;
        em.rateOverTime = 55f;
        var sh = windTrail.shape;
        sh.shapeType = ParticleSystemShapeType.Sphere;
        sh.radius = 0.12f;
        var col = windTrail.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.65f, 0.88f, 1f), 1f) },
            new[] { new GradientAlphaKey(0.85f, 0f), new GradientAlphaKey(0f, 1f) });
        col.color = g;
        var sol = windTrail.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.15f));
        var rend = go.GetComponent<ParticleSystemRenderer>();
        if (rend)
        {
            rend.renderMode = ParticleSystemRenderMode.Stretch;
            rend.velocityScale = 0.06f;
            rend.lengthScale = 2.6f;
            rend.sharedMaterial = TCFxLib.Mat("Spark");
        }
        windTrail.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        return windTrail;
    }

    void BindBodyTrail(Transform sp)
    {
        if (bodyTrail || !sp) return;
        var host = sp;
        var cute = ResolveCute(sp);
        if (cute) host = cute.transform;
        var go = new GameObject("TCSwingRibbon");
        go.transform.SetParent(host, false);
        go.transform.localPosition = Vector3.zero;
        bodyTrail = go.AddComponent<TrailRenderer>();
        bodyTrail.time = 0.34f;
        bodyTrail.minVertexDistance = 0.04f;
        bodyTrail.startWidth = 0.18f;
        bodyTrail.endWidth = 0.01f;
        bodyTrail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        bodyTrail.receiveShadows = false;
        var tmat = MakeSilkMat(new Color(0.65f, 0.92f, 1f, 0.65f), true, true);
        if (silkShimmerTex) tmat.mainTexture = silkShimmerTex;
        bodyTrail.material = tmat;
        bodyTrail.startColor = new Color(0.85f, 0.97f, 1f, 0.72f);
        bodyTrail.endColor = new Color(0.45f, 0.82f, 1f, 0f);
        bodyTrail.emitting = false;
        bodyTrail.Clear();
    }

    void TickGhostClock(Transform src)
    {
        if (!src) return;
        ghostTimer += Time.deltaTime;
        if (ghostTimer < 0.05f) return;
        ghostTimer = 0f;
        SpawnGhost(src);
    }

    void SpawnGhost(Transform src)
    {
        if (!src) return;
        var go = new GameObject("SwingGhost");
        go.transform.position = src.position;
        go.transform.rotation = src.rotation;
        var ghostMat = MakeSilkMat(new Color(0.65f, 0.9f, 1f, 0.35f), true, true);
        foreach (var mf in src.GetComponentsInChildren<MeshFilter>())
        {
            if (!mf || !mf.sharedMesh) continue;
            var child = new GameObject("g");
            child.transform.SetParent(go.transform, false);
            child.transform.position = mf.transform.position;
            child.transform.rotation = mf.transform.rotation;
            child.transform.localScale = mf.transform.lossyScale;
            var cmf = child.AddComponent<MeshFilter>();
            cmf.sharedMesh = mf.sharedMesh;
            var mr = child.AddComponent<MeshRenderer>();
            mr.sharedMaterial = ghostMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }
        ghosts.Add(go);
        ghostAge.Add(0f);
        if (ghosts.Count > 8)
        {
            if (ghosts[0]) Destroy(ghosts[0]);
            ghosts.RemoveAt(0);
            ghostAge.RemoveAt(0);
        }
    }

    void TickGhosts()
    {
        for (int i = ghosts.Count - 1; i >= 0; i--)
        {
            ghostAge[i] += Time.deltaTime;
            float a = 1f - Mathf.Clamp01(ghostAge[i] / GhostLife);
            if (ghosts[i])
            {
                float s = 1f - 0.15f * (1f - a);
                ghosts[i].transform.localScale = Vector3.one * s;
                foreach (var r in ghosts[i].GetComponentsInChildren<MeshRenderer>())
                    if (r && r.sharedMaterial) r.sharedMaterial.color = new Color(0.65f, 0.9f, 1f, 0.35f * a * a);
            }
            if (ghostAge[i] >= GhostLife)
            {
                if (ghosts[i]) Destroy(ghosts[i]);
                ghosts.RemoveAt(i);
                ghostAge.RemoveAt(i);
            }
        }
    }

    void SpawnAnchorBurst(Vector3 pos, Vector3 axis)
    {
        // Small radial web decal + a few soft particles. No LineRenderer bars.
        Vector3 normal = pos - new Vector3(axis.x, pos.y, axis.z);
        if (normal.sqrMagnitude < 1e-6f) normal = Vector3.forward;
        normal.Normalize();
        if (splatDecal) Destroy(splatDecal);
        splatDecal = GameObject.CreatePrimitive(PrimitiveType.Quad);
        var col = splatDecal.GetComponent<Collider>();
        if (col) Destroy(col);
        splatDecal.name = "WebSplat";
        splatDecal.transform.position = pos + normal * 0.02f;
        splatDecal.transform.rotation = Quaternion.LookRotation(normal);
        splatDecal.transform.localScale = Vector3.one * 0.78f;
        var mr = splatDecal.GetComponent<MeshRenderer>();
        if (mr)
        {
            var mat = MakeSilkMat(new Color(0.95f, 0.97f, 1f, 0.85f), false, true);
            mat.mainTexture = MakeWebDecalTex();
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", mat.mainTexture);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", mat.mainTexture);
            mat.renderQueue = 2450;
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }
        StartCoroutine(FadeSplat(splatDecal, 0.72f));
        SpawnAnchorGuyStrands(pos, axis);
        BurstParticles(pos, normal, false);
    }

    void SpawnAnchorGuyStrands(Vector3 pos, Vector3 axis)
    {
        Vector3 radial = new Vector3(pos.x - axis.x, 0f, pos.z - axis.z);
        float yawDeg = radial.sqrMagnitude > 1e-5f
            ? Mathf.Atan2(radial.x, radial.z) * Mathf.Rad2Deg
            : 0f;
        var offsets = new[]
        {
            new Vector2(-24f,  0.34f),
            new Vector2( 24f,  0.34f),
            new Vector2(-18f, -0.24f),
            new Vector2( 18f, -0.24f),
        };
        for (int i = 0; i < offsets.Length; i++)
        {
            var go = new GameObject("TCAnchorGuy");
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.positionCount = 2;
            lr.SetPosition(0, pos);
            lr.SetPosition(1, OnTrunk(axis, yawDeg + offsets[i].x, pos.y + offsets[i].y, TrunkRadius + 0.03f));
            lr.startWidth = 0.030f;
            lr.endWidth = 0.010f;
            lr.useWorldSpace = true;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            var mat = MakeSilkMat(new Color(0.97f, 0.98f, 0.96f, 0.75f), false, true);
            if (silkShimmerTex) mat.mainTexture = silkShimmerTex;
            lr.sharedMaterial = mat;
            lr.startColor = new Color(0.98f, 0.99f, 0.96f, 0.80f);
            lr.endColor = new Color(0.90f, 0.95f, 1f, 0.25f);
            fadingSilk.Add(lr);
            fadingAge.Add(0f);
            fadingLife.Add(0.55f);
            fadingMat.Add(mat);
        }
    }

    void TickSplat(Vector3 pos)
    {
        if (!splatDecal) return;
        var pl = player.Instance;
        Vector3 axis = pl && pl.p1 ? pl.p1.position : pos;
        Vector3 normal = pos - new Vector3(axis.x, pos.y, axis.z);
        if (normal.sqrMagnitude < 1e-6f) normal = Vector3.forward;
        normal.Normalize();
        splatDecal.transform.position = pos + normal * 0.03f;
        splatDecal.transform.rotation = Quaternion.LookRotation(normal);
    }

    IEnumerator FadeSplat(GameObject go, float life)
    {
        if (!go) yield break;
        var mr = go.GetComponent<MeshRenderer>();
        var mat = mr ? mr.material : null;
        float t = 0f;
        while (t < life && go)
        {
            t += Time.deltaTime;
            float a = 1f - Smooth(t / life);
            if (mat)
                SetMatColor(mat, new Color(0.95f, 0.97f, 1f, 0.85f * a));
            yield return null;
        }
        if (go) Destroy(go);
        if (splatDecal == go) splatDecal = null;
    }

    static Texture2D MakeWebDecalTex()
    {
        const int N = 64;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        var px = new Color[N * N];
        float cx = (N - 1) * 0.5f, cy = (N - 1) * 0.5f;
        for (int y = 0; y < N; y++)
        for (int x = 0; x < N; x++)
        {
            float dx = x - cx, dy = y - cy;
            float r = Mathf.Sqrt(dx * dx + dy * dy) / (N * 0.5f);
            float ang = Mathf.Atan2(dy, dx);
            float a = 0f;
            // a few radial threads
            for (int i = 0; i < 8; i++)
            {
                float t = i * Mathf.PI / 4f;
                float ad = Mathf.Abs(Mathf.Sin(ang - t));
                a = Mathf.Max(a, Mathf.Clamp01(1f - ad * 28f) * Mathf.Clamp01(1.05f - r) * 0.85f);
            }
            // two rings
            a = Mathf.Max(a, Mathf.Clamp01(1f - Mathf.Abs(r - 0.38f) * 22f) * 0.7f);
            a = Mathf.Max(a, Mathf.Clamp01(1f - Mathf.Abs(r - 0.68f) * 22f) * 0.55f);
            a *= Mathf.Clamp01(1.05f - r);
            px[y * N + x] = new Color(0.95f, 0.97f, 1f, a);
        }
        tex.SetPixels(px);
        tex.Apply(false, false);
        return tex;
    }

    void SpawnLandingBurst(Vector3 pos)
    {
        BurstParticles(pos + Vector3.up * 0.2f, Vector3.up, true);
    }

    void BurstParticles(Vector3 pos, Vector3 normal, bool celebrate)
    {
        var go = new GameObject(celebrate ? "SwingCelebrate" : "AnchorBurst");
        go.transform.position = pos;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.playOnAwake = false;
        main.loop = false;
        main.duration = 0.4f;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.7f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(celebrate ? 1.6f : 0.8f, celebrate ? 4.2f : 2.2f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.02f, celebrate ? 0.06f : 0.035f);
        main.startColor = celebrate ? new Color(1f, 0.85f, 0.25f, 1f) : new Color(0.92f, 0.97f, 1f, 0.8f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.gravityModifier = celebrate ? 0.35f : 0.8f;
        var em = ps.emission;
        em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)(celebrate ? 48 : 10)) });
        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Cone;
        sh.angle = celebrate ? 50f : 35f;
        sh.radius = 0.05f;
        sh.rotation = Quaternion.LookRotation(normal).eulerAngles;
        var col = ps.colorOverLifetime;
        col.enabled = true;
        var g = new Gradient();
        if (celebrate)
        {
            g.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.95f, 0.4f), 0f), new GradientColorKey(new Color(1f, 0.55f, 0.15f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
        }
        else
        {
            g.SetKeys(
                new[] { new GradientColorKey(new Color(0.85f, 1f, 0.55f), 0f), new GradientColorKey(new Color(1f, 0.95f, 0.6f), 1f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0f, 1f) });
        }
        col.color = g;
        var rend = go.GetComponent<ParticleSystemRenderer>();
        if (rend)
        {
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            var pmat = MakeSilkMat(Color.white, true, true);
            pmat.mainTexture = SoftParticleTex();
            if (pmat.HasProperty("_BaseMap")) pmat.SetTexture("_BaseMap", SoftParticleTex());
            rend.material = pmat;
        }
        ps.Play(true);
        Object.Destroy(go, 2.2f);
    }

    static Texture2D _softTex;
    static Texture2D SoftParticleTex()
    {
        if (_softTex) return _softTex;
        const int N = 32;
        _softTex = new Texture2D(N, N, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color[N * N];
        float c = (N - 1) * 0.5f;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(c, c)) / (c * 0.92f);
                float a = Mathf.Clamp01(1f - d);
                a = a * a;
                px[y * N + x] = new Color(1f, 1f, 1f, a);
            }
        _softTex.SetPixels(px);
        _softTex.Apply(false, false);
        return _softTex;
    }

    Canvas MakeOverlay(string name, int sort)
    {
        var canvasGo = new GameObject(name);
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sort;
        var scaler = canvasGo.AddComponent<UnityEngine.UI.CanvasScaler>();
        scaler.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1080, 1920);
        scaler.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<UnityEngine.UI.GraphicRaycaster>().enabled = false;
        return canvas;
    }

    void EnsureSwingHud()
    {
        if (swingHudRt) swingHudRt.gameObject.SetActive(false);
        if (swingPopRt) return;
        var overlay = MakeOverlay("TCWebSwingCanvas", 90);
        var parent = overlay.transform;

        var pop = TCUI.Img("WebSwingPop", parent, new Color(1f, 1f, 1f, 0f));
        swingPopRt = pop.rectTransform;
        TCUI.Place(swingPopRt, new Vector2(0.5f, 0.58f), Vector2.zero, new Vector2(820, 200));
        swingPopCg = swingPopRt.gameObject.AddComponent<CanvasGroup>();
        swingPopCg.alpha = 0f;
        swingPopCg.blocksRaycasts = false;
        swingPopLabel = TCUI.Label("Text", swingPopRt, BonusPopText(), 96, TCUI.Cream); // polish3 palette
        TCUI.Stretch(swingPopLabel.rectTransform, 10, 10, 10, 10);
        TCUI.Outline(swingPopLabel, 0.4f);
        swingPopLabel.enableAutoSizing = true;
        swingPopLabel.fontSizeMax = 110;
        swingPopLabel.fontSizeMin = 48;
    }

    void HideSwingHud()
    {
        if (swingHudCg) swingHudCg.alpha = 0f;
    }

    string BonusPopText()
    {
        return "+" + Mathf.RoundToInt(activeSwingBonus) + "m";
    }

    void ShowFiveThousandPop()
    {
        if (!swingPopCg || !swingPopRt) return;
        if (swingPopLabel) swingPopLabel.text = BonusPopText();
        StartCoroutine(PopFiveThousand());
    }

    IEnumerator PopFiveThousand()
    {
        swingPopCg.alpha = 1f;
        swingPopRt.localScale = Vector3.one * 0.4f;
        float t = 0f;
        while (t < 1.15f)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / 1.15f);
            float punch = k < 0.18f ? Smooth(k / 0.18f) * 1.2f : Mathf.Lerp(1.2f, 1f, Smooth(Mathf.Clamp01((k - 0.18f) / 0.18f)));
            swingPopRt.localScale = Vector3.one * punch;
            if (k > 0.72f) swingPopCg.alpha = 1f - Smooth((k - 0.72f) / 0.28f);
            yield return null;
        }
        swingPopCg.alpha = 0f;
    }

    void EnsureWeb()
    {
        if (webLine) return;
        silkShimmerTex = MakeShimmerTex();
        var go = new GameObject("TCWebStrand");
        go.transform.SetParent(transform, false);
        webLine = go.AddComponent<LineRenderer>();
        webLine.positionCount = 24;
        webLine.startWidth = 0.088f;
        webLine.endWidth = 0.058f;
        webLine.useWorldSpace = true;
        webLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        webLine.receiveShadows = false;
        webLine.numCapVertices = 4;
        webLine.numCornerVertices = 2;
        webLine.textureMode = LineTextureMode.Tile;
        webLine.material = MakeSilkMat(Color.white, false, true);
        if (webLine.material && silkShimmerTex)
        {
            webLine.material.mainTexture = silkShimmerTex;
            webLine.material.mainTextureScale = new Vector2(1.35f, 1f);
        }
        webLine.startColor = new Color(1f, 0.99f, 0.96f, 1f);
        webLine.endColor = new Color(0.95f, 0.98f, 1f, 0.98f);
        webLine.enabled = false;

        var glowGo = new GameObject("TCWebGlow");
        glowGo.transform.SetParent(transform, false);
        webGlow = glowGo.AddComponent<LineRenderer>();
        webGlow.positionCount = 24;
        webGlow.startWidth = 0.16f;
        webGlow.endWidth = 0.10f;
        webGlow.useWorldSpace = true;
        webGlow.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        webGlow.receiveShadows = false;
        webGlow.numCapVertices = 4;
        webGlow.textureMode = LineTextureMode.Tile;
        webGlow.material = MakeSilkMat(new Color(0.75f, 0.93f, 1f, 0.42f), false, true);
        if (webGlow.material && silkShimmerTex)
        {
            webGlow.material.mainTexture = silkShimmerTex;
            webGlow.material.mainTextureScale = new Vector2(1.35f, 1f);
        }
        webGlow.startColor = new Color(0.84f, 0.96f, 1f, 0.42f);
        webGlow.endColor = new Color(0.65f, 0.90f, 1f, 0.20f);
        webGlow.enabled = false;

        var orbGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        var orbCol = orbGo.GetComponent<Collider>();
        if (orbCol) Destroy(orbCol);
        orbGo.name = "TCWebShootOrb";
        orbGo.transform.SetParent(transform, false);
        orbGo.transform.localScale = Vector3.one * 0.11f;
        var orbMr = orbGo.GetComponent<MeshRenderer>();
        if (orbMr)
        {
            shootOrbMat = MakeSilkMat(new Color(1f, 0.99f, 0.95f, 0.95f), false, true);
            orbMr.sharedMaterial = shootOrbMat;
            orbMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            orbMr.receiveShadows = false;
        }
        orbGo.SetActive(false);
        shootOrb = orbGo;

        var anchor = new GameObject("TCWebAnchor");
        webAnchor = anchor.transform;
        webAnchor.SetParent(transform, false);
        whoosh = gameObject.GetComponent<AudioSource>();
        if (!whoosh) whoosh = gameObject.AddComponent<AudioSource>();
        whoosh.playOnAwake = false;
    }

    /// Procedural twisted double-helix spider-silk braid with subtle dark edge contrast & dew nodes.
    static Texture2D MakeShimmerTex()
    {
        const int W = 256, H = 32;
        var tex = new Texture2D(W, H, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear
        };
        var px = new Color[W * H];
        for (int y = 0; y < H; y++)
        {
            float v = y / (float)(H - 1); // 0..1 across strand thickness
            float rimDist = Mathf.Abs(v - 0.5f) * 2f; // 0 center .. 1 edge
            for (int x = 0; x < W; x++)
            {
                float u = x / (float)W;
                float s1 = 0.5f + 0.22f * Mathf.Sin(u * Mathf.PI * 8f);
                float s2 = 0.5f - 0.22f * Mathf.Sin(u * Mathf.PI * 8f);
                float d1 = Mathf.Abs(v - s1) * 5.2f;
                float d2 = Mathf.Abs(v - s2) * 5.2f;
                float braid = Mathf.Max(Mathf.Clamp01(1f - d1), Mathf.Clamp01(1f - d2));

                // Periodic glistening sticky silk nodes along the thread
                float nodePhase = Mathf.Repeat(u * 4f, 1f) - 0.5f;
                float node = Mathf.Clamp01(1f - Mathf.Sqrt(nodePhase * nodePhase * 18f + (v - 0.5f) * (v - 0.5f) * 14f));

                float core = Mathf.Max(braid, Mathf.Clamp01(1f - rimDist * 1.05f) * 0.86f);
                core = Mathf.Max(core, node);

                // Subtle dark comic-ink border along the outer rim so white silk pops against bright skies
                float ink = Mathf.Clamp01(1f - Mathf.Abs(rimDist - 0.80f) * 5.0f) * (1f - core * 0.75f);
                Color silkCol = Color.Lerp(new Color(0.88f, 0.94f, 1f, 1f), Color.white, Mathf.Max(braid, node));
                Color finalCol = Color.Lerp(silkCol, new Color(0.14f, 0.17f, 0.24f, 1f), ink * 0.55f);
                finalCol.a = Mathf.Clamp01(Mathf.Max(core, ink * 0.80f));
                px[y * W + x] = finalCol;
            }
        }
        tex.SetPixels(px);
        tex.Apply(false, false);
        return tex;
    }

    static void SetMatColor(Material m, Color c)
    {
        if (!m) return;
        if (m.HasProperty("_TintColor")) m.SetColor("_TintColor", c);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
    }

    static Material MakeSilkMat(Color color, bool additive, bool transparent)
    {
        Shader sh = Shader.Find("TallCrawl/FX Particle");
        if (!sh)
        {
            var baked = TCFxLib.Mat(additive ? "Glow" : "GlowSoft");
            if (baked) sh = baked.shader;
        }
        if (!sh && additive)
            sh = Shader.Find("Mobile/Particles/Additive")
              ?? Shader.Find("Legacy Shaders/Particles/Additive");
        if (!sh)
            sh = Shader.Find("Mobile/Particles/Alpha Blended")
              ?? Shader.Find("Sprites/Default")
              ?? Shader.Find("Universal Render Pipeline/Unlit")
              ?? Shader.Find("Unlit/Color");
        var m = new Material(sh) { name = additive ? "TCSilkGlow" : "TCSilk" };
        SetMatColor(m, color);
        if (m.HasProperty("_Additive")) m.SetFloat("_Additive", additive ? 1f : 0f);
        if (m.HasProperty("_Boost")) m.SetFloat("_Boost", additive ? 1.45f : 1.25f);
        if (m.HasProperty("_DepthPull")) m.SetFloat("_DepthPull", 0.28f);
        if (transparent || additive)
        {
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);
            if (m.HasProperty("_SrcBlend"))
                m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend"))
                m.SetInt("_DstBlend", additive
                    ? (int)UnityEngine.Rendering.BlendMode.One
                    : (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetInt("_ZWrite", 0);
            m.renderQueue = additive ? 3100 : 3000;
        }
        return m;
    }


    /// Procedural word-letter pickup. Matches power-up visual size (~0.28) and FX
    /// (halo, rays, ripple ring, twinkles, bob/sway) with a white glow theme.
    /// The glyph is a compact 3D-looking letter — no flat gold card.
    public static GameObject CreateLetterPrefab(Transform parent, char letter)
    {
        letter = char.ToUpperInvariant(letter);
        var root = new GameObject("WebLetter_" + letter);
        if (parent) root.transform.SetParent(parent, false);
        root.tag = "Untagged";

        var item = new GameObject("LetterItem");
        item.transform.SetParent(root.transform, false);
        // Sit on the trunk surface (root is at the axis, yawed to the lane).
        item.transform.localPosition = new Vector3(0f, 0f, 0.72f);
        var col = item.AddComponent<SphereCollider>();
        col.isTrigger = true;
        col.radius = 0.22f;
        var letterComp = item.AddComponent<TCWebLetter>();
        letterComp.letter = letter;

        var face = new GameObject("Face");
        face.transform.SetParent(item.transform, false);
        var visual = new GameObject("Visual");
        visual.transform.SetParent(face.transform, false);

        var faceMat = LetterMaterial(letter);
        var shadeMat = LetterShadeMaterial(letter);
        const float glyphSize = 0.28f;
        for (int i = 6; i >= 1; i--)
            LetterQuad(visual.transform, "Extrude" + i, shadeMat, glyphSize, new Vector3(0f, 0f, 0.011f * i));
        LetterQuad(visual.transform, "Glyph", faceMat, glyphSize, Vector3.zero);

        var bill = item.AddComponent<TCWebLetterBillboard>();
        bill.face = face.transform;
        bill.visual = visual.transform;

        TCPickupFX.Build(root, TCPickupKind.Letter, item.transform, visual.transform, item.transform.localPosition, glyphSize);
        ApplyLetterVisual(root, letter);
        return root;
    }

    static MeshRenderer LetterQuad(Transform parent, string name, Material mat, float size, Vector3 localPos)
    {
        var q = GameObject.CreatePrimitive(PrimitiveType.Quad);
        var c = q.GetComponent<Collider>();
        if (c) Object.DestroyImmediate(c);
        q.name = name;
        q.transform.SetParent(parent, false);
        q.transform.localPosition = localPos;
        q.transform.localScale = Vector3.one * size;
        var mr = q.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        return mr;
    }

    public static Color LetterColor(char letter)
    {
        // Shared white theme for every letter — identity is the glyph, not a tinted card.
        return new Color(0.96f, 0.97f, 1f, 1f);
    }

    public static void ApplyLetterVisual(GameObject root, char letter)
    {
        if (!root) return;
        letter = char.ToUpperInvariant(letter);
        var glyph = LetterMaterial(letter);
        var shade = LetterShadeMaterial(letter);
        foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (!r) continue;
            if (r.name == "Glyph") r.sharedMaterial = glyph;
            else if (r.name.StartsWith("Extrude")) r.sharedMaterial = shade;
        }
        var letterComp = root.GetComponentInChildren<TCWebLetter>(true);
        if (letterComp) letterComp.letter = letter;
        var fx = root.GetComponent<TCPickupFX>();
        if (fx)
        {
            fx.kind = TCPickupKind.Letter;
            TCPickupFX.Palette(TCPickupKind.Letter, out var c1, out var c2);
            fx.color = c1; fx.color2 = c2;
        }
        var bill = root.GetComponentInChildren<TCWebLetterBillboard>(true);
        if (bill) bill.PlayPop();
    }

    static readonly Dictionary<char, Material> letterMats = new Dictionary<char, Material>();
    static readonly Dictionary<char, Material> shadeMats = new Dictionary<char, Material>();
    public static Material LetterMaterial(char letter)
    {
        letter = char.ToUpperInvariant(letter);
        if (letterMats.TryGetValue(letter, out var m) && m) return m;
        var tex = LetterTexture(letter);
        m = MakeLetterUnlit("WEB_" + letter, tex, Color.white, true);
        m.renderQueue = 3002;
        letterMats[letter] = m;
        return m;
    }

    public static Material LetterShadeMaterial(char letter)
    {
        letter = char.ToUpperInvariant(letter);
        if (shadeMats.TryGetValue(letter, out var m) && m) return m;
        var tex = LetterTexture(letter);
        m = MakeLetterUnlit("WEBShade_" + letter, tex, new Color(0.42f, 0.46f, 0.55f, 1f), true);
        m.renderQueue = 3001;
        shadeMats[letter] = m;
        return m;
    }

    static Material MakeLetterUnlit(string name, Texture tex, Color color, bool transparent)
    {
        var sh = Shader.Find("Universal Render Pipeline/Unlit")
              ?? Shader.Find("Unlit/Transparent")
              ?? Shader.Find("Unlit/Texture")
              ?? Shader.Find("Sprites/Default");
        var m = new Material(sh) { name = name, color = color };
        if (tex)
        {
            m.mainTexture = tex;
            if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", tex);
            if (m.HasProperty("_MainTex")) m.SetTexture("_MainTex", tex);
        }
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Color")) m.SetColor("_Color", color);
        if (transparent)
        {
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", 0f);
            if (m.HasProperty("_SrcBlend")) m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (m.HasProperty("_ZWrite")) m.SetInt("_ZWrite", 0);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_ALPHABLEND_ON");
            m.renderQueue = 3000;
        }
        return m;
    }

    static readonly Dictionary<char, Texture2D> letterTex = new Dictionary<char, Texture2D>();
    static Texture2D LetterTexture(char letter)
    {
        letter = char.ToUpperInvariant(letter);
        if (letterTex.TryGetValue(letter, out var cached) && cached) return cached;
        const int N = 256;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        tex.SetPixels(new Color[N * N]); // transparent, no card
        // Dark outline, offset shade for a beveled 3D read, cream face, top-left highlight.
        StampLetter(tex, letter, new Color(0.10f, 0.12f, 0.18f, 1f), 8.4f, 0f, 0f);
        StampLetter(tex, letter, new Color(0.36f, 0.40f, 0.50f, 1f), 6.6f, 3.2f, -3.2f);
        StampLetter(tex, letter, new Color(0.95f, 0.96f, 1f, 1f), 6.1f, 0f, 0f);
        StampLetter(tex, letter, new Color(1f, 1f, 1f, 1f), 3.4f, -1.8f, 1.8f);
        tex.Apply(false, false);
        letterTex[letter] = tex;
        return tex;
    }

    static void StampLetter(Texture2D tex, char letter, Color ink, float radius, float ox, float oy)
    {
        int N = tex.width;
        void Ink(int x, int y, float a = 1)
        {
            if ((uint)x >= (uint)N || (uint)y >= (uint)N) return;
            var c = tex.GetPixel(x, y);
            c = Color.Lerp(c, ink, a * 0.95f);
            c.a = Mathf.Max(c.a, a * ink.a);
            tex.SetPixel(x, y, c);
        }
        void Capsule(float x0, float y0, float x1, float y1, float r)
        {
            x0 += ox; x1 += ox; y0 += oy; y1 += oy;
            Vector2 a = new Vector2(x0, y0), b = new Vector2(x1, y1);
            int minx = Mathf.FloorToInt(Mathf.Min(x0, x1) - r - 1), maxx = Mathf.CeilToInt(Mathf.Max(x0, x1) + r + 1);
            int miny = Mathf.FloorToInt(Mathf.Min(y0, y1) - r - 1), maxy = Mathf.CeilToInt(Mathf.Max(y0, y1) + r + 1);
            Vector2 ba = b - a; float den = Vector2.Dot(ba, ba);
            for (int y = miny; y <= maxy; y++)
                for (int x = minx; x <= maxx; x++)
                {
                    Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                    float t = den > 1e-4f ? Mathf.Clamp01(Vector2.Dot(p - a, ba) / den) : 0f;
                    float d = (p - (a + ba * t)).magnitude;
                    float al = Mathf.Clamp01(r - d + 0.5f);
                    if (al > 0) Ink(x, y, al);
                }
        }
        float s = N / 128f;
        float C(float v) => v * s;
        float r = radius * s;
        if (letter == 'W')
        {
            Capsule(C(36), C(96), C(46), C(36), r);
            Capsule(C(46), C(36), C(64), C(70), r);
            Capsule(C(64), C(70), C(82), C(36), r);
            Capsule(C(82), C(36), C(92), C(96), r);
        }
        else if (letter == 'E')
        {
            Capsule(C(40), C(34), C(40), C(96), r);
            Capsule(C(40), C(96), C(92), C(96), r);
            Capsule(C(40), C(65), C(82), C(65), r);
            Capsule(C(40), C(34), C(92), C(34), r);
        }
        else if (letter == 'B')
        {
            Capsule(C(40), C(34), C(40), C(96), r);
            Capsule(C(40), C(96), C(78), C(96), r);
            Capsule(C(40), C(65), C(76), C(65), r);
            Capsule(C(40), C(34), C(78), C(34), r);
            Capsule(C(78), C(96), C(88), C(80), r);
            Capsule(C(88), C(80), C(78), C(65), r);
            Capsule(C(76), C(65), C(90), C(50), r);
            Capsule(C(90), C(50), C(78), C(34), r);
        }
        else if (letter == 'I')
        {
            Capsule(C(40), C(96), C(88), C(96), r);
            Capsule(C(64), C(34), C(64), C(96), r);
            Capsule(C(40), C(34), C(88), C(34), r);
        }
        else if (letter == 'T')
        {
            Capsule(C(36), C(96), C(92), C(96), r);
            Capsule(C(64), C(34), C(64), C(96), r);
        }
        else if (letter == 'S')
        {
            Capsule(C(86), C(88), C(50), C(96), r);
            Capsule(C(50), C(96), C(40), C(80), r);
            Capsule(C(40), C(80), C(86), C(64), r);
            Capsule(C(86), C(64), C(90), C(48), r);
            Capsule(C(90), C(48), C(50), C(34), r);
            Capsule(C(50), C(34), C(40), C(44), r);
        }
        else if (letter == 'Y')
        {
            Capsule(C(38), C(96), C(64), C(62), r);
            Capsule(C(90), C(96), C(64), C(62), r);
            Capsule(C(64), C(62), C(64), C(34), r);
        }
        else if (letter == 'P')
        {
            Capsule(C(40), C(34), C(40), C(96), r);
            Capsule(C(40), C(96), C(78), C(96), r);
            Capsule(C(78), C(96), C(90), C(80), r);
            Capsule(C(90), C(80), C(78), C(64), r);
            Capsule(C(40), C(64), C(78), C(64), r);
        }
        else if (letter == 'D')
        {
            Capsule(C(40), C(34), C(40), C(96), r);
            Capsule(C(40), C(96), C(72), C(96), r);
            Capsule(C(72), C(96), C(92), C(65), r);
            Capsule(C(92), C(65), C(72), C(34), r);
            Capsule(C(72), C(34), C(40), C(34), r);
        }
        else if (letter == 'R')
        {
            Capsule(C(40), C(34), C(40), C(96), r);
            Capsule(C(40), C(96), C(78), C(96), r);
            Capsule(C(78), C(96), C(90), C(80), r);
            Capsule(C(90), C(80), C(78), C(64), r);
            Capsule(C(40), C(64), C(78), C(64), r);
            Capsule(C(70), C(64), C(92), C(34), r);
        }
    }

}

/// Trigger volume on a word-letter pickup.
public class TCWebLetter : MonoBehaviour
{
    public char letter = 'W';
    bool taken;
    void OnEnable() { taken = false; }
    public void Collect(Vector3 pos)
    {
        if (taken) return;
        taken = true;
        TCWebBonus.Instance?.CollectLetter(letter, pos);
        var pooled = GetComponentInParent<TCPooled>();
        if (pooled) pooled.Release();
        else
        {
            var root = transform.parent ? transform.parent.gameObject : gameObject;
            root.SetActive(false);
        }
    }
}

/// Faces the letter glyph toward the camera. Bob, sway and FX live on TCPickupFX.
public class TCWebLetterBillboard : MonoBehaviour
{
    public Transform face;
    public Transform visual;

    public void PlayPop() { }

    void LateUpdate()
    {
        var t = face ? face : (visual ? visual : null);
        if (!t) return;
        var cam = Camera.main;
        if (!cam) return;
        Vector3 toCam = t.position - cam.transform.position;
        if (toCam.sqrMagnitude < 1e-8f) return;
        t.rotation = Quaternion.LookRotation(toCam, Vector3.up);
    }
}
