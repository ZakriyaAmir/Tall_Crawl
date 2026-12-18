/// <summary>
/// One file both branches compile. The Meta implementation is only compiled when TALLCRAWL_META is set
/// (the meta-quest branch). dev and Google Play keep the Google implementation.
/// </summary>
public static class PlatformServiceFactory
{
    public static IPlatformServices Create()
    {
#if TALLCRAWL_META
        return new MetaPlatformServices();
#else
        return new GooglePlatformServices();
#endif
    }
}
