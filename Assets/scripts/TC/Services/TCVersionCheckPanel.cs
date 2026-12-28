using System;
using System.Collections;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

/// <summary>
/// Checks the latest app version via Supabase RPC `get_app_version` on every game start.
/// If a newer version is available, shows an optional update modal with UPDATE NOW and CLOSE buttons.
/// Because there is no "don't show again" flag, outdated players see the panel on every launch.
/// </summary>
public static class TCVersionCheckPanel
{
    public const string AndroidStoreUrl = "https://play.google.com/store/apps/details?id=com.sillycon.tallcrawl&hl=en";
    public const string IosStoreUrl = "https://apps.apple.com/app/id0000000000";

    static bool _checkedThisLaunch;

    [Serializable]
    class VersionRequest { public string p_platform; }

    [Serializable]
    class VersionResponse
    {
        public string latest_version;
        public string store_url;
        public string release_notes;
    }

    public static string PlatformKey
    {
        get
        {
#if UNITY_IOS
            return "ios";
#else
            return "android";
#endif
        }
    }

    public static string DefaultStoreUrl
    {
        get
        {
#if UNITY_IOS
            return IosStoreUrl;
#else
            return AndroidStoreUrl;
#endif
        }
    }

    /// Call once when Main Menu finishes splash on app start.
    public static void CheckOnLaunch(MonoBehaviour host, Transform canvasRoot)
    {
#if TALLCRAWL_META
        return; // Version check prompt is mobile-only (Quest updates via Horizon Store).
#else
        if (_checkedThisLaunch) return;
        if (host == null || canvasRoot == null) return;
        _checkedThisLaunch = true;
        host.StartCoroutine(CheckRoutine(host, canvasRoot));
#endif
    }

    static IEnumerator CheckRoutine(MonoBehaviour host, Transform canvasRoot)
    {
        string url = SupabaseLeaderboard.ProjectUrl + "/rest/v1/rpc/get_app_version";
        string body = JsonUtility.ToJson(new VersionRequest { p_platform = PlatformKey });

        using (var req = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST))
        {
            req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
            req.downloadHandler = new DownloadHandlerBuffer();
            req.SetRequestHeader("Content-Type", "application/json");
            req.SetRequestHeader("apikey", SupabaseLeaderboard.PublishableKey);
            req.SetRequestHeader("Authorization", "Bearer " + SupabaseLeaderboard.PublishableKey);
            req.timeout = 10;

            yield return req.SendWebRequest();

            if (req.result != UnityWebRequest.Result.Success)
            {
                Debug.Log("[VersionCheck] Skipped (network/rpc unavailable): " + req.error);
                yield break;
            }

            string json = (req.downloadHandler.text ?? "").Trim();
            if (string.IsNullOrEmpty(json) || json == "null") yield break;

            // Supabase RPCs returning TABLE send a JSON array; take the first row.
            if (json.StartsWith("["))
            {
                int start = json.IndexOf('{');
                int end = json.LastIndexOf('}');
                if (start < 0 || end <= start) yield break;
                json = json.Substring(start, end - start + 1);
            }

            VersionResponse res = null;
            try { res = JsonUtility.FromJson<VersionResponse>(json); }
            catch (Exception e) { Debug.Log("[VersionCheck] Parse error: " + e.Message); }

            if (res == null || string.IsNullOrEmpty(res.latest_version)) yield break;

            string current = Application.version;
            if (CompareVersions(res.latest_version, current) <= 0) yield break;

            if (host == null || canvasRoot == null) yield break;
            string storeUrl = string.IsNullOrEmpty(res.store_url) ? DefaultStoreUrl : res.store_url;
            string notes = string.IsNullOrEmpty(res.release_notes)
                ? "A new version of Tall Crawl is ready with new and improved features!"
                : res.release_notes;

            Show(host, canvasRoot, current, res.latest_version, notes, storeUrl);
        }
    }

    public static void Show(MonoBehaviour host, Transform canvasRoot, string currentVersion, string latestVersion, string releaseNotes, string storeUrl)
    {
        if (host == null || canvasRoot == null) return;

        var existing = canvasRoot.Find("VersionUpdatePanel");
        if (existing) UnityEngine.Object.Destroy(existing.gameObject);

        var cg = TCUI.Panel("VersionUpdatePanel", canvasRoot, out var card, new Vector2(880, 860), "UPDATE AVAILABLE");
        TCUI.LiftOverlay(cg.transform, 130);

        // Version comparison pill
        var pill = TCUI.Img("VersionPill", card, TCUI.CreamLight);
        TCUI.Place(pill.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 185f), new Vector2(620f, 92f));
        var pillOutline = TCUI.Add<Outline>(pill.gameObject);
        pillOutline.effectColor = TCUI.Border;
        pillOutline.effectDistance = new Vector2(3f, -3f);

        var verLbl = TCUI.Label("VerLabel", pill.transform, $"v{currentVersion}   →   v{latestVersion}", 40, TCUI.Accent, TextAlignmentOptions.Center);
        verLbl.enableAutoSizing = true;
        verLbl.fontSizeMin = 26f;
        verLbl.fontSizeMax = 42f;
        TCUI.Place(verLbl.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(580f, 76f));

        // Feature / release notes
        var notesLbl = TCUI.Label("Notes", card, releaseNotes, 36, TCUI.Cocoa, TextAlignmentOptions.Center);
        notesLbl.textWrappingMode = TextWrappingModes.Normal;
        notesLbl.enableAutoSizing = true;
        notesLbl.fontSizeMin = 24f;
        notesLbl.fontSizeMax = 38f;
        TCUI.Place(notesLbl.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 15f), new Vector2(740f, 200f));

        var updateBtn = TCUI.Btn("UpdateBtn", card, "UPDATE NOW", TCUI.Mint, () =>
        {
            TCServices.Log("version_update_clicked", "latest", latestVersion);
            Application.OpenURL(storeUrl);
        }, 44);
        TCUI.Place((RectTransform)updateBtn.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, -170f), new Vector2(680f, 124f));

        var closeBtn = TCUI.Btn("CloseBtn", card, "CLOSE", TCUI.Grey, () =>
        {
            TCServices.Log("version_update_dismissed", "latest", latestVersion);
            TCUI.Hide(host, cg, () => { if (cg) UnityEngine.Object.Destroy(cg.gameObject); });
        }, 38);
        TCUI.Place((RectTransform)closeBtn.transform, new Vector2(0.5f, 0.5f), new Vector2(0f, -315f), new Vector2(400f, 96f));

        TCUI.Show(host, cg, true);
    }

    /// Returns > 0 if a > b, 0 if equal, < 0 if a < b.
    public static int CompareVersions(string a, string b)
    {
        if (string.IsNullOrEmpty(a)) return 0;
        if (string.IsNullOrEmpty(b)) return 1;

        var pa = a.Trim().TrimStart('v', 'V').Split('.');
        var pb = b.Trim().TrimStart('v', 'V').Split('.');
        int n = Mathf.Max(pa.Length, pb.Length);
        for (int i = 0; i < n; i++)
        {
            int va = i < pa.Length ? ParseLeadingInt(pa[i]) : 0;
            int vb = i < pb.Length ? ParseLeadingInt(pb[i]) : 0;
            if (va != vb) return va.CompareTo(vb);
        }
        return 0;
    }

    static int ParseLeadingInt(string part)
    {
        int val = 0;
        for (int i = 0; i < part.Length; i++)
        {
            char c = part[i];
            if (c < '0' || c > '9') break;
            val = val * 10 + (c - '0');
        }
        return val;
    }
}
