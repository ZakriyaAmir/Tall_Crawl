using UnityEngine;

/// <summary>Installs store services before the first scene so menu code can use them from Start.</summary>
public static class PlatformBootstrap
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Boot()
    {
        if (PlatformServices.Current != null) return;
        PlatformServices.Install(PlatformServiceFactory.Create());
    }
}
