#if TALLCRAWL_META
using UnityEngine;

/// <summary>Quest-only objects. Nothing here is referenced by shared gameplay scripts.</summary>
public static class QuestRuntime
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Boot()
    {
        QuestControlSettings.Register();
        var go = new GameObject("QuestRuntime");
        Object.DontDestroyOnLoad(go);
        go.AddComponent<QuestViewRig>();
        go.AddComponent<QuestSkyDome>();
        go.AddComponent<QuestTreeFade>();
        go.AddComponent<QuestViewFade>();
        go.AddComponent<QuestUiPresenter>();
        go.AddComponent<QuestSteerInput>();
        go.AddComponent<QuestUiPointer>();
        go.AddComponent<QuestHaptics>();
    }
}
#endif
