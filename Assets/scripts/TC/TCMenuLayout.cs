using UnityEngine;

/// polish4: main-menu vertical layout that never overlaps, whatever the screen height or banner reserve.
/// The safe-area root already excludes the banner strip at the bottom, so this lays out inside it:
///   bottom stack (fixed gaps, bottom-anchored): SKINS/SHOP/DAILY row -> PLAY -> BEST pill -> Leaderboard button
///   free area above the stack up to the top bar: logo at the top, idle spider below it; both scale down
///   uniformly (never up) on short screens instead of colliding with the stack.
public class TCMenuLayout : MonoBehaviour
{
    const float GapPlayBest = 36f, GapBestLb = 34f, StackMargin = 28f, TopBar = 235f, PreviewVisible = 0.58f, MinScale = 0.55f;
    RectTransform root, logo, preview, best, lb, play;
    Vector3 logoBaseScale = Vector3.one;
    Vector2 logoBasePos;
    bool logoCaptured;
    float lastH = -1;
    bool lastBannerActive;

    void OnEnable() { lastH = -1; Apply(); }
    void LateUpdate() => Apply();

    static RectTransform Kid(Transform p, string n) => p.Find(n) as RectTransform;
    static void BottomAnchor(RectTransform r, float y) { r.anchorMin = r.anchorMax = new Vector2(0.5f, 0); r.pivot = new Vector2(0.5f, 0.5f); r.anchoredPosition = new Vector2(0, y); }

    void Apply()
    {
        if (!root) { root = (RectTransform)transform; }
        if (!play) { play = Kid(root, "Play"); logo = Kid(root, "Logo"); preview = Kid(root, "Preview"); best = Kid(root, "Best"); lb = Kid(root, "LeaderboardBtn"); }
        if (!play) return;
        if (logo && !logoCaptured)
        {
            logoBaseScale = logo.localScale;
            logoBasePos = logo.anchoredPosition;
            logoCaptured = true;
        }

        bool bannerActive = TCSafeArea.IsBannerActive;
        float H = root.rect.height;
        if (H < 100 || (Mathf.Approximately(H, lastH) && bannerActive == lastBannerActive)) return;
        lastH = H;
        lastBannerActive = bannerActive;

        float y = play.anchoredPosition.y + play.sizeDelta.y * 0.5f; // top edge of PLAY
        if (best) { y += GapPlayBest + best.sizeDelta.y * 0.5f; BottomAnchor(best, y); y += best.sizeDelta.y * 0.5f; }
        if (lb && lb.gameObject.activeSelf) { y += GapBestLb + lb.sizeDelta.y * 0.5f; BottomAnchor(lb, y); y += lb.sizeDelta.y * 0.5f; }
        float freeBottom = y + StackMargin, freeTop = H - TopBar;
        float free = Mathf.Max(0, freeTop - freeBottom);

        float logoH = logo ? logo.sizeDelta.y * logoBaseScale.y : 0;
        float prevSide = preview ? preview.sizeDelta.y : 0, prevEff = prevSide * PreviewVisible;
        float total = logoH + prevEff;
        float s = total > 0 ? Mathf.Clamp(free / total, MinScale, 1f) : 1f;

        if (logo && logoCaptured)
        {
            if (bannerActive)
            {
                // Make the shrunken banner-mode logo 1.4x bigger and lift it upward away from the preview spider.
                float targetScale = Mathf.Clamp(s, 0.62f, 0.86f) * 1.4f;
                logo.localScale = logoBaseScale * targetScale;
                float lift = Mathf.Max(48f, logo.sizeDelta.y * logoBaseScale.y * 0.18f);
                logo.anchoredPosition = logoBasePos + new Vector2(0f, lift);
            }
            else
            {
                logo.localScale = logoBaseScale;
                logo.anchoredPosition = logoBasePos;
            }
        }
        // Keep the main menu spider Preview's authored RectTransform (scale & position) untouched
        // so banner load/fail timing or LeaderboardBtn visibility never changes its size or position.
    }
}
