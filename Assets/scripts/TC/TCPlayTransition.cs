using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Choreographed parallel-loading transitions between MainMenu and gameplay.
/// - On Meta Quest (TALLCRAWL_META): uses LoadSceneMode.Single after the slide-out/wait so
///   QuestViewRig, QuestUiPresenter, QuestUiPointer, the XR camera, and EventSystem always
///   initialize cleanly in the target scene with zero leftover camera/anchor/EventSystem conflicts.
/// - On mobile (!TALLCRAWL_META): uses LoadSceneMode.Additive so the rising 3D tree renders
///   directly in front of the MainMenu BG before the BG fades out.
/// </summary>
public class TCPlayTransition : MonoBehaviour
{
    public static bool IsActive { get; private set; }
    public static bool PendingIntro { get; private set; }

    static TCPlayTransition instance;

    const float MenuSlideDuration = 0.7f;
    const float MenuSlideDistance = 1650f;
    const float WaitAfterSlideDuration = 0.4f;
    const float TreeRiseDuration = 1.4f;
    const float TreeStartYOffset = -28f;
    const float TreeStartTwistDeg = 220f;
    const float BgFadeDuration = 0.45f;
    const float HudSlideDuration = 0.45f;
    const float HudStartYOffset = 280f;
    const float GameplayBgmFadeInDuration = 1.2f;

    AudioSource sfxSource;

    public static void BeginFromMenu(TCMenuUI menu, Canvas menuCanvas, RectTransform menuSafe)
    {
        if (IsActive) return;
        EnsureInstance();
        instance.StartCoroutine(instance.RunRoutine(menu, menuCanvas, menuSafe));
    }

    public static void ReturnToMenu()
    {
        if (IsActive) return;
        EnsureInstance();
        instance.StartCoroutine(instance.ReturnToMenuRoutine());
    }

    static void EnsureInstance()
    {
        if (instance) return;
        var go = new GameObject("TCPlayTransition");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<TCPlayTransition>();
        instance.sfxSource = go.AddComponent<AudioSource>();
        instance.sfxSource.playOnAwake = false;
        instance.sfxSource.spatialBlend = 0f;
    }

    IEnumerator RunRoutine(TCMenuUI menu, Canvas menuCanvas, RectTransform menuSafe)
    {
        IsActive = true;
        PendingIntro = true;
        Time.timeScale = 1f;

        try
        {
            string menuSceneName = SceneManager.GetActiveScene().name;

#if TALLCRAWL_META
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("gameplay", LoadSceneMode.Single);
#else
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("gameplay", LoadSceneMode.Additive);
#endif
            if (loadOp == null)
            {
                PendingIntro = false;
                IsActive = false;
                SceneManager.LoadScene("gameplay");
                yield break;
            }
            loadOp.allowSceneActivation = false;

            TCServices.Banner(false);

            // Grab MainMenu BGM AudioSource to fade out smoothly
            AudioSource menuBgm = null;
            float menuBgmStartVol = 0f;
            var bgmGo = GameObject.Find("bgm");
            if (bgmGo)
            {
                menuBgm = bgmGo.GetComponent<AudioSource>();
                if (menuBgm && menuBgm.isPlaying)
                    menuBgmStartVol = menuBgm.volume;
            }

            // Stop menu idle coroutines (Bob/Breathe/Pulse/Glow) and layout so nothing snaps elements back
            if (menu) menu.StopAllCoroutines();
            if (menuSafe)
            {
                var ml = menuSafe.GetComponent<TCMenuLayout>();
                if (ml) ml.enabled = false;
            }

            // Disable raycasts on menu canvas so buttons cannot be double-tapped
            CanvasGroup menuRootCg = null;
            if (menuCanvas)
            {
                menuRootCg = menuCanvas.GetComponent<CanvasGroup>();
                if (!menuRootCg) menuRootCg = menuCanvas.gameObject.AddComponent<CanvasGroup>();
                menuRootCg.interactable = false;
                menuRootCg.blocksRaycasts = false;
            }

            // Ensure BG stays completely opaque during slide & wait
            CanvasGroup bgCg = null;
            if (menuCanvas)
            {
                var bgTr = menuCanvas.transform.Find("BG");
                if (bgTr)
                {
                    bgCg = bgTr.GetComponent<CanvasGroup>();
                    if (!bgCg) bgCg = bgTr.gameObject.AddComponent<CanvasGroup>();
                    bgCg.alpha = 1f;
                }
            }

            // Collect Safe child elements to slide downward
            var slideTargets = new List<(RectTransform rt, Vector2 startPos)>();
            if (menuSafe)
            {
                foreach (Transform child in menuSafe)
                {
                    if (!child || !child.gameObject.activeSelf) continue;
                    var rt = child as RectTransform;
                    if (rt) slideTargets.Add((rt, rt.anchoredPosition));
                }
            }

            // 1. Slide main menu elements downward over 0.7s (BG stays opaque) + fade out menu BGM
            float totalMenuFade = MenuSlideDuration + WaitAfterSlideDuration;
            float elapsed = 0f;
            while (elapsed < MenuSlideDuration)
            {
                elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                float t = Mathf.Clamp01(elapsed / MenuSlideDuration);
                float easeSlide = t * t * t;

                for (int i = 0; i < slideTargets.Count; i++)
                {
                    var item = slideTargets[i];
                    if (item.rt)
                        item.rt.anchoredPosition = item.startPos + Vector2.down * (MenuSlideDistance * easeSlide);
                }
                if (menuBgm && menuBgmStartVol > 0f)
                    menuBgm.volume = Mathf.Lerp(menuBgmStartVol, 0f, Mathf.Clamp01(elapsed / totalMenuFade));
                yield return null;
            }

            if (menuSafe) menuSafe.gameObject.SetActive(false);
#if TALLCRAWL_META
            // Hide the menu canvas completely before scene activation and let 2 clean frames render
            // so the XR compositor never reprojects a stale MainMenu UI frame during the camera changeover.
            if (menuRootCg) menuRootCg.alpha = 0f;
            if (menuCanvas) menuCanvas.enabled = false;
#endif

            // 2. Wait 0.4s (keeping BG opaque on mobile) and finish fading out menu BGM while load completes
            float waitElapsed = 0f;
            while (waitElapsed < WaitAfterSlideDuration || loadOp.progress < 0.9f)
            {
                waitElapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                if (menuBgm && menuBgmStartVol > 0f)
                {
                    float fadeT = Mathf.Clamp01((MenuSlideDuration + waitElapsed) / totalMenuFade);
                    menuBgm.volume = Mathf.Lerp(menuBgmStartVol, 0f, fadeT);
                }
                yield return null;
            }
            if (menuBgm)
            {
                menuBgm.volume = 0f;
                menuBgm.Stop();
            }

            Scene menuScene = SceneManager.GetSceneByName(menuSceneName);
#if TALLCRAWL_META
            // Flush one clean frame with no menu UI before tearing down the MainMenu camera.
            yield return null;
            if (menuScene.IsValid())
            {
                foreach (var root in menuScene.GetRootGameObjects())
                {
                    foreach (var c in root.GetComponentsInChildren<Canvas>(true))
                        c.enabled = false;
                }
            }
#else
            // Silence MainMenu cameras, AudioListeners, and Lights before additive activation
            if (menuScene.IsValid())
            {
                foreach (var root in menuScene.GetRootGameObjects())
                {
                    foreach (var cam in root.GetComponentsInChildren<Camera>(true))
                    {
                        var al = cam.GetComponent<AudioListener>();
                        if (al) al.enabled = false;
                        cam.enabled = false;
                    }
                    foreach (var l in root.GetComponentsInChildren<Light>(true))
                        l.enabled = false;
                }
            }
#endif

            // 3. Activate gameplay scene
            loadOp.allowSceneActivation = true;
            while (!loadOp.isDone)
                yield return null;

            Scene gameplayScene = SceneManager.GetSceneByName("gameplay");
            if (gameplayScene.IsValid())
                SceneManager.SetActiveScene(gameplayScene);

            // Wait one frame for gameManager, TCTrack, TCGameUI, and QuestViewRig/QuestUiPresenter to initialize
            yield return null;

            if (gameManager.Instance) gameManager.Instance.ReapplyLighting();

            var gameUI = TCGameUI.Instance;
            if (gameUI) gameUI.SetIntroMode(true);

            // Begin fading in gameplay BGM smoothly
            AudioSource gameplayBgm = null;
            float gameplayBgmTargetVol = 0.5f;
            var gm = gameManager.Instance;
            if (gm)
            {
                gameplayBgm = gm.GetComponent<AudioSource>();
                if (gameplayBgm)
                {
                    gameplayBgmTargetVol = gameplayBgm.volume > 0.01f ? gameplayBgm.volume : 0.5f;
                    gameplayBgm.volume = 0f;
                    gameplayBgm.mute = !TCSave.Music;
                    if (TCSave.Music && !gameplayBgm.isPlaying) gameplayBgm.Play();
                }
            }
            Coroutine bgmFadeCo = gameplayBgm ? StartCoroutine(FadeAudioSource(gameplayBgm, 0f, gameplayBgmTargetVol, GameplayBgmFadeInDuration)) : null;

#if !TALLCRAWL_META
            // Locate gameplay camera and move MainMenu BG canvas behind the 3D tree
            Camera gameplayCam = Camera.main;
            if (!gameplayCam && gameplayScene.IsValid())
            {
                foreach (var root in gameplayScene.GetRootGameObjects())
                {
                    gameplayCam = root.GetComponentInChildren<Camera>(true);
                    if (gameplayCam) break;
                }
            }
            if (menuCanvas && gameplayCam)
            {
                menuCanvas.renderMode = RenderMode.ScreenSpaceCamera;
                menuCanvas.worldCamera = gameplayCam;
                menuCanvas.planeDistance = Mathf.Clamp(gameplayCam.farClipPlane * 0.7f, 20f, 80f);
                menuCanvas.sortingOrder = -100;
                if (bgCg) bgCg.alpha = 1f;
                if (menuRootCg) menuRootCg.alpha = 1f;
            }
#endif

            // Prepare HUD ("Safe/QuestHudGroup" on Quest, "Safe/Top" on mobile) above the screen to slide down later
            RectTransform hudTop = null;
            Vector2 hudBasePos = Vector2.zero;
            if (gameUI)
            {
                var gameCanvas = gameUI.GetComponentInParent<Canvas>();
                if (!gameCanvas)
                {
                    var gcGo = GameObject.Find("TC_GameUI");
                    if (gcGo) gameCanvas = gcGo.GetComponent<Canvas>();
                }
                if (gameCanvas)
                {
                    var topTr = gameCanvas.transform.Find("Safe/QuestHudGroup") ?? gameCanvas.transform.Find("Safe/Top");
                    if (topTr)
                    {
                        hudTop = topTr as RectTransform;
                        if (hudTop)
                        {
                            hudBasePos = hudTop.anchoredPosition;
                            hudTop.anchoredPosition = hudBasePos + Vector2.up * HudStartYOffset;
                        }
                    }
                }
            }

            // Gather track roots (trunk & hazards; keep bonusParent/coins independent so they aren't swept into the spider)
            var track = TCTrack.Instance;
            var treeRoots = new List<(Transform tr, Vector3 basePos, Quaternion baseRot)>();
            if (track)
            {
                AddUniqueRoot(treeRoots, track.stemParent);
                AddUniqueRoot(treeRoots, track.hazardParent);
            }

            // Keep spider GameObject & Animator ACTIVE; freeze spiderIntro at frame 0 & hide renderers/colliders
            var spiderComp = FindObjectOfType<playerInteract>();
            Transform spiderTr = spiderComp ? spiderComp.transform : null;
            Vector3 spiderBaseLocalPos = spiderTr ? spiderTr.localPosition : Vector3.zero;
            Quaternion spiderBaseLocalRot = spiderTr ? spiderTr.localRotation : Quaternion.identity;
            var plComp = FindObjectOfType<player>();
            Animator spiderAnim = (plComp && plComp.anim) ? plComp.anim : (spiderTr ? spiderTr.GetComponentInChildren<Animator>() : null);
            float spiderAnimBaseSpeed = spiderAnim ? spiderAnim.speed : 1f;
            if (spiderAnim)
            {
                spiderAnim.Play("spiderIntro", 0, 0f);
                spiderAnim.Update(0f);
                spiderAnim.speed = 0f;
            }
            var spiderRenderers = new List<(Renderer r, bool wasEnabled)>();
            var spiderColliders = new List<(Collider c, bool wasEnabled)>();
            if (spiderTr)
            {
                foreach (var r in spiderTr.GetComponentsInChildren<Renderer>(true))
                {
                    spiderRenderers.Add((r, r.enabled));
                    r.enabled = false;
                }
                foreach (var c in spiderTr.GetComponentsInChildren<Collider>(true))
                {
                    spiderColliders.Add((c, c.enabled));
                    c.enabled = false;
                }
            }

            // Set initial offset & twist for tree roots
            for (int i = 0; i < treeRoots.Count; i++)
            {
                var item = treeRoots[i];
                if (!item.tr) continue;
                item.tr.localPosition = item.basePos + Vector3.up * TreeStartYOffset;
                item.tr.localRotation = item.baseRot * Quaternion.Euler(0f, TreeStartTwistDeg, 0f);
            }

            PlayWoodSnapSound();

            // 4. Tree rises from bottom twisting into place (1.4s)
            elapsed = 0f;
            while (elapsed < TreeRiseDuration)
            {
                elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                float t = Mathf.Clamp01(elapsed / TreeRiseDuration);
                float ease = 1f - Mathf.Pow(1f - t, 3f);
                float yOff = Mathf.Lerp(TreeStartYOffset, 0f, ease);
                float twist = Mathf.Lerp(TreeStartTwistDeg, 0f, ease);

                for (int i = 0; i < treeRoots.Count; i++)
                {
                    var item = treeRoots[i];
                    if (!item.tr) continue;
                    item.tr.localPosition = item.basePos + Vector3.up * yOff;
                    item.tr.localRotation = item.baseRot * Quaternion.Euler(0f, twist, 0f);
                }
                yield return null;
            }

            for (int i = 0; i < treeRoots.Count; i++)
            {
                var item = treeRoots[i];
                if (!item.tr) continue;
                item.tr.localPosition = item.basePos;
                item.tr.localRotation = item.baseRot;
            }

#if !TALLCRAWL_META
            // 5. Fade out MainMenu BG to reveal gameplay skybox
            if (bgCg)
            {
                elapsed = 0f;
                while (elapsed < BgFadeDuration)
                {
                    elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                    float t = Mathf.Clamp01(elapsed / BgFadeDuration);
                    bgCg.alpha = 1f - t;
                    yield return null;
                }
                bgCg.alpha = 0f;
            }

            if (menuScene.IsValid() && menuScene.isLoaded && menuSceneName != "gameplay")
            {
                var unloadOp = SceneManager.UnloadSceneAsync(menuScene);
                while (unloadOp != null && !unloadOp.isDone)
                    yield return null;
            }
            if (gameManager.Instance) gameManager.Instance.ReapplyLighting();
#endif

            // 6. Slide HUD down into place
            if (hudTop)
            {
                elapsed = 0f;
                while (elapsed < HudSlideDuration)
                {
                    elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                    float t = Mathf.Clamp01(elapsed / HudSlideDuration);
                    float ease = 1f - Mathf.Pow(1f - t, 3f);
                    hudTop.anchoredPosition = hudBasePos + Vector2.up * (HudStartYOffset * (1f - ease));
                    yield return null;
                }
                hudTop.anchoredPosition = hudBasePos;
            }

            // 7. Play the native spiderIntro walk-up animation from frame 0
            if (spiderTr)
            {
                if (spiderAnim)
                {
                    spiderAnim.speed = spiderAnimBaseSpeed > 0.01f ? spiderAnimBaseSpeed : 1f;
                    spiderAnim.Play("spiderIntro", 0, 0f);
                    spiderAnim.Update(0f);
                }
                for (int i = 0; i < spiderRenderers.Count; i++)
                {
                    if (spiderRenderers[i].r) spiderRenderers[i].r.enabled = spiderRenderers[i].wasEnabled;
                }

                if (spiderAnim)
                {
                    float walkElapsed = 0f;
                    while (walkElapsed < 2.2f)
                    {
                        walkElapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                        var st = spiderAnim.GetCurrentAnimatorStateInfo(0);
                        if (!st.IsName("spiderIntro") && !spiderAnim.IsInTransition(0))
                            break;
                        yield return null;
                    }
                    var endSt = spiderAnim.GetCurrentAnimatorStateInfo(0);
                    if (endSt.IsName("spiderIntro") || spiderAnim.IsInTransition(0))
                    {
                        spiderAnim.Play("spiderIdle", 0, 0f);
                        spiderAnim.Update(0f);
                    }
                }
                spiderTr.localPosition = spiderBaseLocalPos;
                spiderTr.localRotation = spiderBaseLocalRot;
                var cute = spiderTr.GetComponentInChildren<TCCuteSpider>();
                if (cute) cute.SnapBoneRest();
                for (int i = 0; i < spiderColliders.Count; i++)
                {
                    if (spiderColliders[i].c) spiderColliders[i].c.enabled = spiderColliders[i].wasEnabled;
                }
            }

            if (bgmFadeCo != null) yield return bgmFadeCo;
        }
        finally
        {
            // Always release intro lock so gameplay can never become stuck/unplayable
            PendingIntro = false;
            if (TCGameUI.Instance) TCGameUI.Instance.SetIntroMode(false);
            IsActive = false;
        }
    }

    IEnumerator ReturnToMenuRoutine()
    {
        IsActive = true;
        Time.timeScale = 1f;

        try
        {
            Scene gameplayScene = SceneManager.GetActiveScene();
            string gameplaySceneName = gameplayScene.name;

#if TALLCRAWL_META
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("MainMenu", LoadSceneMode.Single);
#else
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("MainMenu", LoadSceneMode.Additive);
#endif
            if (loadOp == null)
            {
                IsActive = false;
                SceneManager.LoadScene("MainMenu");
                yield break;
            }
            loadOp.allowSceneActivation = false;

            // Grab gameplay BGM to fade out smoothly
            AudioSource gameplayBgm = null;
            float gameplayBgmStartVol = 0f;
            var gm = gameManager.Instance;
            if (gm)
            {
                gameplayBgm = gm.GetComponent<AudioSource>();
                if (gameplayBgm && gameplayBgm.isPlaying)
                    gameplayBgmStartVol = gameplayBgm.volume;
            }

            // Pause gameplay spider & stop its walking animation during the transition
            var pl = FindObjectOfType<player>();
            if (pl)
            {
                pl.paused = true;
                pl.ResetInputState();
                if (pl.anim)
                {
                    pl.anim.SetBool("started", false);
                    pl.anim.speed = 0f;
                }
            }
            else
            {
                var pi = FindObjectOfType<playerInteract>();
                var anim = pi ? pi.GetComponentInChildren<Animator>() : null;
                if (anim)
                {
                    anim.SetBool("started", false);
                    anim.speed = 0f;
                }
            }

            // Disable raycasts on TC_GameUI and collect HUD + panel Cards to swipe down (keep dim overlay BG stationary)
            var gameCanvasGo = GameObject.Find("TC_GameUI");
            Canvas gameCanvas = gameCanvasGo ? gameCanvasGo.GetComponent<Canvas>() : null;
            CanvasGroup gameRootCg = null;
            var swipeTargets = new List<(RectTransform rt, Vector2 startPos)>();
            var dimImages = new List<(UnityEngine.UI.Image img, Color startColor)>();
            if (gameCanvas)
            {
                gameRootCg = gameCanvas.GetComponent<CanvasGroup>();
                if (!gameRootCg) gameRootCg = gameCanvas.gameObject.AddComponent<CanvasGroup>();
                gameRootCg.interactable = false;
                gameRootCg.blocksRaycasts = false;

                var safeTr = gameCanvas.transform.Find("Safe");
                if (safeTr)
                {
                    foreach (Transform child in safeTr)
                    {
                        if (!child || !child.gameObject.activeSelf) continue;
                        var rt = child as RectTransform;
                        if (rt) swipeTargets.Add((rt, rt.anchoredPosition));
                    }
                }
                foreach (Transform child in gameCanvas.transform)
                {
                    if (!child || !child.gameObject.activeSelf || child.name == "Safe") continue;
                    var cardTr = child.Find("Card") as RectTransform;
                    if (cardTr)
                    {
                        swipeTargets.Add((cardTr, cardTr.anchoredPosition));
                        var dimImg = child.GetComponent<UnityEngine.UI.Image>();
                        if (dimImg) dimImages.Add((dimImg, dimImg.color));
                    }
                    else
                    {
                        var rt = child as RectTransform;
                        if (rt) swipeTargets.Add((rt, rt.anchoredPosition));
                    }
                }
            }

            // 2. Swipe down HUD & all gameplay UI over 0.7s while fading out gameplay BGM and dim overlays
            const float SwipeDownDuration = 0.7f;
            const float SwipeDownDistance = 2800f;
            const float WaitAfterSwipeDuration = 0.4f;
            float totalGameplayFade = SwipeDownDuration + WaitAfterSwipeDuration;
            float elapsed = 0f;
            while (elapsed < SwipeDownDuration)
            {
                elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                float t = Mathf.Clamp01(elapsed / SwipeDownDuration);
                float ease = t * t * t;

                for (int i = 0; i < swipeTargets.Count; i++)
                {
                    var item = swipeTargets[i];
                    if (item.rt)
                        item.rt.anchoredPosition = item.startPos + Vector2.down * (SwipeDownDistance * ease);
                }
                for (int i = 0; i < dimImages.Count; i++)
                {
                    var d = dimImages[i];
                    if (d.img)
                        d.img.color = new Color(d.startColor.r, d.startColor.g, d.startColor.b, d.startColor.a * (1f - t));
                }
                if (gameplayBgm && gameplayBgmStartVol > 0f)
                    gameplayBgm.volume = Mathf.Lerp(gameplayBgmStartVol, 0f, Mathf.Clamp01(elapsed / totalGameplayFade));
                yield return null;
            }

            for (int i = 0; i < swipeTargets.Count; i++)
            {
                var item = swipeTargets[i];
                if (item.rt)
                    item.rt.anchoredPosition = item.startPos + Vector2.down * SwipeDownDistance;
            }
            for (int i = 0; i < dimImages.Count; i++)
            {
                var d = dimImages[i];
                if (d.img)
                    d.img.color = new Color(d.startColor.r, d.startColor.g, d.startColor.b, 0f);
            }
            if (gameRootCg) gameRootCg.alpha = 0f;

            // 3. Wait 0.4s and finish fading out gameplay BGM while ensuring parallel load reaches 0.9
            float waitElapsed = 0f;
            while (waitElapsed < WaitAfterSwipeDuration || loadOp.progress < 0.9f)
            {
                waitElapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                if (gameplayBgm && gameplayBgmStartVol > 0f)
                {
                    float fadeT = Mathf.Clamp01((SwipeDownDuration + waitElapsed) / totalGameplayFade);
                    gameplayBgm.volume = Mathf.Lerp(gameplayBgmStartVol, 0f, fadeT);
                }
                yield return null;
            }
            if (gameplayBgm)
            {
                gameplayBgm.volume = 0f;
                gameplayBgm.Stop();
            }

#if !TALLCRAWL_META
            // Disable gameplay AudioListeners before additive MainMenu activates
            if (gameplayScene.IsValid())
            {
                foreach (var root in gameplayScene.GetRootGameObjects())
                {
                    foreach (var al in root.GetComponentsInChildren<AudioListener>(true))
                        al.enabled = false;
                }
            }
#endif

            // 4. Activate MainMenu
            loadOp.allowSceneActivation = true;
            while (!loadOp.isDone)
            {
                Scene ms = SceneManager.GetSceneByName("MainMenu");
                if (ms.IsValid() && ms.isLoaded)
                    SceneManager.SetActiveScene(ms);
                yield return null;
            }

            Scene menuScene = SceneManager.GetSceneByName("MainMenu");
            if (menuScene.IsValid())
                SceneManager.SetActiveScene(menuScene);

            yield return null;

            var menuCanvasGo = GameObject.Find("TC_MenuUI");
            Canvas menuCanvas = menuCanvasGo ? menuCanvasGo.GetComponent<Canvas>() : null;
            CanvasGroup menuCg = null;
            int origMenuSort = 10;
            if (menuCanvas)
            {
                origMenuSort = menuCanvas.sortingOrder;
                menuCanvas.sortingOrder = 100;
                menuCg = menuCanvas.GetComponent<CanvasGroup>();
                if (!menuCg) menuCg = menuCanvas.gameObject.AddComponent<CanvasGroup>();
                menuCg.alpha = 0f;
                menuCg.interactable = false;
                menuCg.blocksRaycasts = false;
            }

            // Fade in MainMenu BGM smoothly
            AudioSource menuBgm = null;
            float menuBgmTargetVol = 1f;
            var bgmGo = GameObject.Find("bgm");
            if (bgmGo)
            {
                menuBgm = bgmGo.GetComponent<AudioSource>();
                if (menuBgm)
                {
                    menuBgmTargetVol = menuBgm.volume > 0.01f ? menuBgm.volume : 1f;
                    menuBgm.volume = 0f;
                }
            }

            // 5. Fade in MainMenu scene elements (0.50s)
            const float MenuFadeInDuration = 0.50f;
            elapsed = 0f;
            while (elapsed < MenuFadeInDuration)
            {
                elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                float t = Mathf.Clamp01(elapsed / MenuFadeInDuration);
                float ease = 1f - Mathf.Pow(1f - t, 2f);
                if (menuCg) menuCg.alpha = ease;
                if (menuBgm && TCSave.Music) menuBgm.volume = Mathf.Lerp(0f, menuBgmTargetVol, ease);
                yield return null;
            }

            if (menuCg)
            {
                menuCg.alpha = 1f;
                menuCg.interactable = true;
                menuCg.blocksRaycasts = true;
            }
            if (menuCanvas) menuCanvas.sortingOrder = origMenuSort;
            if (menuBgm && TCSave.Music) menuBgm.volume = menuBgmTargetVol;

#if !TALLCRAWL_META
            // 6. MainMenu has completely taken over — unload gameplay scene and free memory
            if (gameplayScene.IsValid() && gameplayScene.isLoaded && gameplaySceneName != "MainMenu")
            {
                var unloadOp = SceneManager.UnloadSceneAsync(gameplayScene);
                while (unloadOp != null && !unloadOp.isDone)
                    yield return null;
            }
            Resources.UnloadUnusedAssets();
#endif
        }
        finally
        {
            IsActive = false;
        }
    }

    IEnumerator FadeAudioSource(AudioSource src, float from, float to, float duration)
    {
        if (!src) yield break;
        float elapsed = 0f;
        src.volume = from;
        while (src && elapsed < duration)
        {
            elapsed += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            src.volume = Mathf.Lerp(from, to, Mathf.Clamp01(elapsed / duration));
            yield return null;
        }
        if (src) src.volume = to;
    }

    void PlayWoodSnapSound()
    {
        if (!TCSave.Sound || !sfxSource) return;
        var clip = TCSfx.Get("tree_rise");
        if (clip) sfxSource.PlayOneShot(clip, 0.9f);
    }

    static void AddUniqueRoot(List<(Transform tr, Vector3 basePos, Quaternion baseRot)> list, Transform tr)
    {
        if (!tr) return;
        for (int i = 0; i < list.Count; i++)
            if (list[i].tr == tr) return;
        list.Add((tr, tr.localPosition, tr.localRotation));
    }
}
