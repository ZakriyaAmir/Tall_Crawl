#if TALLCRAWL_META
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Soft top and bottom fade in each eye, matching the phone camera's cropped vertical view.
/// Drawn in screen space so both stereo eyes get the same crop.
/// </summary>
public sealed class QuestViewFade : MonoBehaviour
{
    CommandBuffer _buffer;
    Material _mat;
    Camera _hooked;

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
        }
        if (_hooked == cam) return;
        if (_hooked != null && _buffer != null) _hooked.RemoveCommandBuffer(CameraEvent.AfterEverything, _buffer);
        _buffer = new CommandBuffer { name = "QuestViewFade" };
        _buffer.DrawProcedural(Matrix4x4.identity, _mat, 0, MeshTopology.Triangles, 3, 1);
        cam.AddCommandBuffer(CameraEvent.AfterEverything, _buffer);
        _hooked = cam;
    }

    void OnDisable()
    {
        if (_hooked != null && _buffer != null)
            _hooked.RemoveCommandBuffer(CameraEvent.AfterEverything, _buffer);
        _hooked = null;
    }
}
#endif
