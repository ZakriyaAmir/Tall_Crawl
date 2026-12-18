#if TALLCRAWL_META
using UnityEngine;

/// <summary>
/// Hides the trunk and branches that sit well above or below the spider.
/// The phone camera's narrow view crops those chunks. The headset does not, so a
/// height fog shell (stereo-safe, world space) fades them out. The play band around
/// the spider stays clear.
/// </summary>
public sealed class QuestTreeFade : MonoBehaviour
{
    const float TopStart = 2.1f;
    const float TopEnd = 7.5f;
    const float BottomStart = 1.15f;
    const float BottomEnd = 6.5f;
    const float Radius = 7.5f;

    Transform _top;
    Transform _bottom;
    Material _topMat;
    Material _bottomMat;

    void LateUpdate()
    {
        var body = player.Instance != null ? player.Instance.p1 : null;
        if (body == null) return;
        Ensure();
        Vector3 origin = new Vector3(body.position.x, body.position.y, body.position.z);
        Place(_top, origin + Vector3.up * TopStart, TopEnd - TopStart);
        Place(_bottom, origin - Vector3.up * BottomEnd, BottomEnd - BottomStart);
    }

    void Ensure()
    {
        if (_top != null) return;
        var resMat = Resources.Load<Material>("Quest/QuestHeightFogMat");
        var shader = resMat ? resMat.shader : (Shader.Find("TallCrawl/QuestHeightFog") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("Sprites/Default"));
        if (shader == null) return;
        _topMat = MakeMat(resMat, shader, true);
        _bottomMat = MakeMat(resMat, shader, false);
        _top = Shell("QuestFadeTop", _topMat);
        _bottom = Shell("QuestFadeBottom", _bottomMat);
    }

    static Material MakeMat(Material resMat, Shader shader, bool fadeUp)
    {
        var mat = resMat ? new Material(resMat) : new Material(shader);
        mat.color = new Color(0.62f, 0.8f, 0.95f, 1f);
        if (mat.HasProperty("_FadeUp")) mat.SetFloat("_FadeUp", fadeUp ? 1f : 0f);
        return mat;
    }

    Transform Shell(string name, Material mat)
    {
        var go = new GameObject(name);
        var filter = go.AddComponent<MeshFilter>();
        filter.sharedMesh = Tube(28, 10);
        var renderer = go.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = mat;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        return go.transform;
    }

    static void Place(Transform shell, Vector3 basePos, float height)
    {
        shell.position = basePos;
        shell.rotation = Quaternion.identity;
        shell.localScale = new Vector3(Radius, Mathf.Max(0.2f, height), Radius);
    }

    static Mesh Tube(int sides, int rows)
    {
        var mesh = new Mesh { name = "QuestFadeTube" };
        int vCount = (rows + 1) * (sides + 1);
        var verts = new Vector3[vCount];
        var colors = new Color[vCount];
        int i = 0;
        for (int y = 0; y <= rows; y++)
        {
            float v = y / (float)rows;
            for (int x = 0; x <= sides; x++)
            {
                float u = x / (float)sides;
                float ang = u * Mathf.PI * 2f;
                verts[i] = new Vector3(Mathf.Cos(ang), v, Mathf.Sin(ang));
                float a = Mathf.SmoothStep(0f, 1f, v);
                colors[i] = new Color(1f, 1f, 1f, a);
                i++;
            }
        }
        var tris = new int[rows * sides * 12];
        int t = 0;
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < sides; x++)
            {
                int a = y * (sides + 1) + x;
                int b = a + sides + 1;
                tris[t++] = a; tris[t++] = a + 1; tris[t++] = b;
                tris[t++] = a + 1; tris[t++] = b + 1; tris[t++] = b;
                tris[t++] = a; tris[t++] = b; tris[t++] = a + 1;
                tris[t++] = a + 1; tris[t++] = b; tris[t++] = b + 1;
            }
        }
        mesh.vertices = verts;
        mesh.colors = colors;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
#endif
