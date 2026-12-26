#if TALLCRAWL_META
using UnityEngine;

/// <summary>
/// Opaque dome around the player and the trunk. The camera sits inside it, passthrough stays off,
/// and looking around never shows an empty edge or the real room.
/// </summary>
public sealed class QuestSkyDome : MonoBehaviour
{
    const float Radius = 40f;
    Transform _dome;
    bool _failed;

    void LateUpdate()
    {
        if (_failed) return;
        var cam = Camera.main;
        if (cam == null) return;
        if (QuestPassthrough.Enabled)
        {
            if (_dome != null && _dome.gameObject.activeSelf) _dome.gameObject.SetActive(false);
            return;
        }
        if (_dome == null)
        {
            _dome = Build();
            if (_dome == null) { _failed = true; return; }
        }
        if (!_dome.gameObject.activeSelf) _dome.gameObject.SetActive(true);
        _dome.position = cam.transform.position;
        _dome.rotation = Quaternion.identity;
    }

    static Transform Build()
    {
        var resMat = Resources.Load<Material>("Quest/QuestSkyDomeMat");
        Shader shader = resMat ? resMat.shader : (Shader.Find("TallCrawl/QuestSkyDome") ?? Shader.Find("Unlit/Color") ?? Shader.Find("Sprites/Default"));
        if (shader == null) return null;

        var go = new GameObject("QuestSkyDome");
        var meshFilter = go.AddComponent<MeshFilter>();
        meshFilter.sharedMesh = Sphere(28, 18);
        var renderer = go.AddComponent<MeshRenderer>();
        var mat = resMat ? new Material(resMat) : new Material(shader);
        mat.color = new Color(0.55f, 0.78f, 0.95f, 1f);
        renderer.sharedMaterial = mat;
        renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        go.transform.localScale = Vector3.one * Radius;
        return go.transform;
    }

    static Mesh Sphere(int lon, int lat)
    {
        var mesh = new Mesh { name = "QuestSkyDome" };
        int vCount = (lat + 1) * (lon + 1);
        var verts = new Vector3[vCount];
        var normals = new Vector3[vCount];
        int i = 0;
        for (int y = 0; y <= lat; y++)
        {
            float v = y / (float)lat;
            float phi = Mathf.PI * v;
            for (int x = 0; x <= lon; x++)
            {
                float u = x / (float)lon;
                float theta = Mathf.PI * 2f * u;
                var p = new Vector3(Mathf.Sin(phi) * Mathf.Cos(theta), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(theta));
                verts[i] = p;
                normals[i] = -p;
                i++;
            }
        }
        var tris = new int[lat * lon * 6];
        int t = 0;
        for (int y = 0; y < lat; y++)
        {
            for (int x = 0; x < lon; x++)
            {
                int a = y * (lon + 1) + x;
                int b = a + lon + 1;
                // Inward winding so the inside of the sphere is visible.
                tris[t++] = a; tris[t++] = b; tris[t++] = a + 1;
                tris[t++] = a + 1; tris[t++] = b; tris[t++] = b + 1;
            }
        }
        mesh.vertices = verts;
        mesh.normals = normals;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        return mesh;
    }
}
#endif
