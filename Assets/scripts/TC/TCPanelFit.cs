using UnityEngine;

/// polish4: keeps a popup panel (root with a "Card" child) fully inside its safe-area rect on every aspect ratio.
/// Measures the card plus everything hanging off it (ribbon header, buttons placed outside the card) in unscaled
/// layout units and uniformly scales the panel root down (never up) so nothing clips under a notch, the status bar
/// or the banner ad. Child entrance animations (scale/rotation) are ignored, so the fit never jitters.
[DisallowMultipleComponent]
public class TCPanelFit : MonoBehaviour
{
    public float margin = 28f;
    public int overlayOrder = 80;
    RectTransform card; Vector2 lastAvail = -Vector2.one; Rect lastExt;

    void OnEnable() { lastAvail = -Vector2.one; Fit(); KeepOverlay(); }
    void LateUpdate() { Fit(); KeepOverlay(); }

    /// Nested WorldSpace canvases can drop overrideSorting, which lets menu buttons under the panel stay clickable.
    void KeepOverlay()
    {
        var c = GetComponent<Canvas>();
        if (!c) return;
        if (!c.overrideSorting) c.overrideSorting = true;
        if (c.sortingOrder != overlayOrder) c.sortingOrder = overlayOrder;
    }

    void Fit()
    {
        if (!card) { card = transform.Find("Card") as RectTransform; if (!card) return; }
        var rt = (RectTransform)transform;
        if (rt.pivot != new Vector2(0.5f, 0.5f)) rt.pivot = new Vector2(0.5f, 0.5f);
        Vector2 avail = rt.rect.size; if (avail.x < 1 || avail.y < 1) return;
        Rect ext = Extents();
        if (avail == lastAvail && ext == lastExt) return;
        lastAvail = avail; lastExt = ext;
        float hw = avail.x * 0.5f - margin, hh = avail.y * 0.5f - margin;
        float s = 1f;
        if (ext.xMax > 0) s = Mathf.Min(s, hw / ext.xMax);
        if (ext.xMin < 0) s = Mathf.Min(s, hw / -ext.xMin);
        if (ext.yMax > 0) s = Mathf.Min(s, hh / ext.yMax);
        if (ext.yMin < 0) s = Mathf.Min(s, hh / -ext.yMin);
        s = Mathf.Clamp(s, 0.5f, 1f);
        transform.localScale = new Vector3(s, s, 1);
    }

    /// Card + direct children bounds in the panel root's space (relative to its centre), ignoring animated scale.
    Rect Extents()
    {
        Vector2 c = Vector2.zero; // cards rest centred; ignore the entrance slide so the fit stays still
        var r = card.rect; float x0 = c.x + r.xMin, x1 = c.x + r.xMax, y0 = c.y + r.yMin, y1 = c.y + r.yMax;
        for (int i = 0; i < card.childCount; i++)
        {
            var k = card.GetChild(i) as RectTransform;
            if (!k || !k.gameObject.activeSelf || k.name.StartsWith("Deco") || k.name == "Shadow") continue;
            Vector2 p = c + (Vector2)k.localPosition; var kr = k.rect;
            x0 = Mathf.Min(x0, p.x + kr.xMin); x1 = Mathf.Max(x1, p.x + kr.xMax);
            y0 = Mathf.Min(y0, p.y + kr.yMin); y1 = Mathf.Max(y1, p.y + kr.yMax);
        }
        return Rect.MinMaxRect(x0, y0, x1, y1);
    }
}
