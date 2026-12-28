using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Interactive 5-star Rate Us modal panel.
/// - Appears on every 3rd Main Menu load (3, 6, 9, ...), whether launching the game or returning from gameplay.
/// - On 1-3 stars: shows "RATE" button (does NOT open store). Tapping saves the rating, logs it to Firebase,
///   and permanently stops prompting the player.
/// - On 4-5 stars: shows "RATE" button. Tapping saves & logs the rating, opens the store URL,
///   and hides the panel once the player returns to the game.
/// </summary>
public static class TCRateUsPanel
{
    public const string AndroidRateUrl = "https://play.google.com/store/apps/details?id=com.sillycon.tallcrawl&hl=en&reviewId=0";
    public const string IosRateUrl = "https://apps.apple.com/app/id0000000000?action=write-review";

    static readonly Color StarActiveColor = new Color(1f, 0.78f, 0.12f, 1f);
    static readonly Color StarInactiveColor = new Color(0.84f, 0.78f, 0.69f, 1f);
    static Sprite _starSprite;

    public static bool IsOpen { get; private set; }

    public static string StoreRateUrl
    {
        get
        {
#if UNITY_IOS
            return IosRateUrl;
#else
            return AndroidRateUrl;
#endif
        }
    }

    public static string StoreName
    {
        get
        {
#if UNITY_IOS
            return "APP STORE";
#else
            return "PLAY STORE";
#endif
        }
    }

    /// Call once each time the Main Menu scene loads (from app launch or returning from gameplay).
    /// Returns true if the Rate Us panel was opened.
    public static bool OnMenuLoaded(MonoBehaviour host, Transform canvasRoot)
    {
#if TALLCRAWL_META
        return false; // Play Store / App Store rating prompt is mobile-only.
#else
        if (host == null || canvasRoot == null) return false;
        if (TCSave.HasRatedApp) return false;

        int count = TCSave.RateMenuLoadCount + 1;
        TCSave.RateMenuLoadCount = count;

        int nextAt = TCSave.RateNextPromptAt;
        if (count < nextAt) return false;

        // Schedule next reminder for 3 Main Menu loads later (unless player rates).
        TCSave.RateNextPromptAt = count + 3;

        Show(host, canvasRoot);
        return true;
#endif
    }

    public static void Show(MonoBehaviour host, Transform canvasRoot)
    {
        if (host == null || canvasRoot == null) return;

        var existing = canvasRoot.Find("RateUsPanel");
        if (existing) Object.Destroy(existing.gameObject);

        var cg = TCUI.Panel("RateUsPanel", canvasRoot, out var card, new Vector2(880, 920), "ENJOYING THE CLIMB?");
        TCUI.LiftOverlay(cg.transform, 120);
        IsOpen = true;
        cg.gameObject.AddComponent<TCRateUsOpenFlag>();

        var subtitle = TCUI.Label("Subtitle", card, "Tap a star to rate Tall Crawl!", 40, TCUI.Brown, TextAlignmentOptions.Center);
        subtitle.enableAutoSizing = true;
        subtitle.fontSizeMin = 24f;
        subtitle.fontSizeMax = 40f;
        TCUI.Place(subtitle.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 225f), new Vector2(760f, 90f));

        // Soft tray behind the 5 stars
        var starBg = TCUI.Img("StarTray", card, TCUI.CreamLight);
        TCUI.Place(starBg.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 65f), new Vector2(760f, 175f));
        var trayOutline = TCUI.Add<Outline>(starBg.gameObject);
        trayOutline.effectColor = new Color(0.76f, 0.64f, 0.48f, 0.8f);
        trayOutline.effectDistance = new Vector2(3f, -3f);

        var mood = TCUI.Label("Mood", card, "Your feedback helps us grow!", 34, TCUI.Cocoa, TextAlignmentOptions.Center);
        mood.enableAutoSizing = true;
        mood.fontSizeMin = 22f;
        mood.fontSizeMax = 36f;
        TCUI.Place(mood.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -75f), new Vector2(760f, 76f));

        // Action button (hidden until a star is picked)
        Button actionBtn = null;
        Button laterBtn = null;
        TextMeshProUGUI actionText = null;
        int selectedStars = 0;

        var starSprite = GetStarSprite();
        var starImages = new Image[5];
        var starTransforms = new RectTransform[5];

        void SelectStars(int rating)
        {
            selectedStars = rating;
            TCAudio.Click();
            for (int i = 0; i < 5; i++)
            {
                bool lit = i < rating;
                starImages[i].color = lit ? StarActiveColor : StarInactiveColor;
                if (lit && host != null)
                    host.StartCoroutine(TCUI.Punch(starTransforms[i], 0.28f, 0.22f + i * 0.03f));
            }

            if (actionBtn)
            {
                bool wasHidden = !actionBtn.gameObject.activeSelf;
                actionBtn.gameObject.SetActive(true);
                actionBtn.interactable = true;
                if (wasHidden && host != null)
                    host.StartCoroutine(TCUI.Punch((RectTransform)actionBtn.transform, 0.14f, 0.22f));
            }

            if (rating >= 4)
            {
                mood.text = rating == 5 ? "AWESOME! Thank you for 5 stars!" : "Yay! Thanks for loving Tall Crawl!";
                if (actionBtn) TCTheme.SetFace(actionBtn, TCUI.Mint);
                if (actionText) actionText.text = "RATE";
            }
            else
            {
                mood.text = "Thanks! Tap RATE to share your rating.";
                if (actionBtn) TCTheme.SetFace(actionBtn, TCUI.Sky);
                if (actionText) actionText.text = "RATE";
            }
        }

        const float spacing = 138f;
        for (int i = 0; i < 5; i++)
        {
            int rating = i + 1;
            var go = TCUI.Rect("Star" + rating, starBg.transform);
            TCUI.Place(go, new Vector2(0.5f, 0.5f), new Vector2((i - 2) * spacing, 0f), new Vector2(124f, 124f));

            var img = go.gameObject.AddComponent<Image>();
            img.sprite = starSprite;
            img.color = StarInactiveColor;
            img.preserveAspect = true;
            img.raycastTarget = true;

            var btn = go.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => SelectStars(rating));

            starImages[i] = img;
            starTransforms[i] = go;
        }

        actionBtn = TCUI.Btn("RateBtn", card, "RATE", TCUI.Mint, () =>
        {
            if (selectedStars <= 0) return;

            TCSave.AppRating = selectedStars;
            TCSave.HasRatedApp = true;

            if (selectedStars >= 4)
            {
                TCServices.Log("app_rating", ("stars", (object)selectedStars), ("sent_to_store", (object)1));
                TCServices.Log("rate_us_store_opened", "stars", selectedStars);

                if (actionBtn) actionBtn.interactable = false;
                if (laterBtn) laterBtn.interactable = false;

                var watcher = cg.gameObject.GetComponent<TCRateUsReturnWatcher>() ?? cg.gameObject.AddComponent<TCRateUsReturnWatcher>();
                watcher.Arm(host, cg);

                Application.OpenURL(StoreRateUrl);
            }
            else
            {
                TCServices.Log("app_rating", ("stars", (object)selectedStars), ("sent_to_store", (object)0));
                TCUI.Hide(host, cg, () => { if (cg) Object.Destroy(cg.gameObject); });
                if (TCMenuUI.Instance != null) TCMenuUI.Instance.ShowToast("Thanks for rating Tall Crawl!");
            }
        }, 42);
        actionBtn.gameObject.SetActive(false);
        actionText = actionBtn.GetComponentInChildren<TextMeshProUGUI>();
        TCUI.Place((RectTransform)actionBtn.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, -205f), new Vector2(680f, 122f));

        laterBtn = TCUI.Btn("LaterBtn", card, "LATER", TCUI.Grey, () =>
        {
            TCServices.Log("rate_us_later", "menu_loads", TCSave.RateMenuLoadCount);
            TCUI.Hide(host, cg, () => { if (cg) Object.Destroy(cg.gameObject); });
        }, 38);
        TCUI.Place((RectTransform)laterBtn.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, -345f), new Vector2(400f, 96f));

        TCUI.Show(host, cg, true);
    }

    static Sprite GetStarSprite()
    {
        if (_starSprite != null) return _starSprite;
        const int size = 128;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var pixels = new Color32[size * size];

        Vector2 center = new Vector2(size * 0.5f, size * 0.48f);
        float outerR = size * 0.45f;
        float innerR = size * 0.20f;

        Vector2[] pts = new Vector2[10];
        for (int i = 0; i < 10; i++)
        {
            float angle = Mathf.PI * 0.5f + i * Mathf.PI * 0.2f;
            float r = (i % 2 == 0) ? outerR : innerR;
            pts[i] = center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * r;
        }

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                int inside = 0;
                for (int sy = 0; sy < 2; sy++)
                {
                    for (int sx = 0; sx < 2; sx++)
                    {
                        Vector2 sp = p + new Vector2(sx * 0.5f - 0.25f, sy * 0.5f - 0.25f);
                        if (PointInPolygon(sp, pts)) inside++;
                    }
                }
                byte a = (byte)(inside * 63.75f);
                pixels[y * size + x] = new Color32(255, 255, 255, a);
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        _starSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        return _starSprite;
    }

    static bool PointInPolygon(Vector2 p, Vector2[] poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
        {
            bool intersect = ((poly[i].y > p.y) != (poly[j].y > p.y))
                && (p.x < (poly[j].x - poly[i].x) * (p.y - poly[i].y) / ((poly[j].y - poly[i].y) + 1e-6f) + poly[i].x);
            if (intersect) inside = !inside;
        }
        return inside;
    }

    /// Ensures IsOpen resets cleanly even if the panel is destroyed by a scene reload.
    sealed class TCRateUsOpenFlag : MonoBehaviour
    {
        void OnDestroy() => IsOpen = false;
    }

    /// <summary>
    /// Hides and destroys the Rate Us panel after the player leaves for the store and returns to the game.
    /// </summary>
    sealed class TCRateUsReturnWatcher : MonoBehaviour
    {
        MonoBehaviour _host;
        CanvasGroup _cg;
        bool _armed;
        bool _leftApp;
        bool _dismissed;

        public void Arm(MonoBehaviour host, CanvasGroup cg)
        {
            _host = host;
            _cg = cg;
            _armed = true;
            _leftApp = false;
            _dismissed = false;
#if UNITY_EDITOR
            StartCoroutine(EditorDismiss());
#endif
        }

#if UNITY_EDITOR
        IEnumerator EditorDismiss()
        {
            yield return new WaitForSecondsRealtime(0.4f);
            Dismiss();
        }
#endif

        void OnApplicationPause(bool paused)
        {
            if (!_armed || _dismissed) return;
            if (paused) _leftApp = true;
            else if (_leftApp) Dismiss();
        }

        void OnApplicationFocus(bool hasFocus)
        {
            if (!_armed || _dismissed) return;
            if (!hasFocus) _leftApp = true;
            else if (_leftApp) Dismiss();
        }

        void Dismiss()
        {
            if (_dismissed) return;
            _dismissed = true;
            if (_cg == null) return;
            if (_host != null)
                TCUI.Hide(_host, _cg, () => { if (_cg) Object.Destroy(_cg.gameObject); });
            else
                Object.Destroy(_cg.gameObject);
        }
    }
}
