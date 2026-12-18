using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
#if TALLCRAWL_META
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
#endif

/// <summary>
/// Automatically excludes Firebase's MessagingUnityPlayerActivity.java from Android Gradle builds
/// when TALLCRAWL_META is active, and re-enables it for Google Play builds.
/// </summary>
[InitializeOnLoad]
public sealed class TCMetaBuildPluginFilter : IPreprocessBuildWithReport
{
    const string MessagingJavaPath = "Assets/Plugins/Android/MessagingUnityPlayerActivity.java";

    public int callbackOrder => 0;

    static TCMetaBuildPluginFilter()
    {
        SyncAndroidPlugins();
    }

    public void OnPreprocessBuild(BuildReport report)
    {
        if (report.summary.platform == BuildTarget.Android)
        {
            SyncAndroidPlugins();
#if TALLCRAWL_META
            EnsureXRSettingsForAndroid();
#endif
        }
    }

#if TALLCRAWL_META
    static void EnsureXRSettingsForAndroid()
    {
        if (PlayerSettings.stereoRenderingPath != StereoRenderingPath.MultiPass)
            PlayerSettings.stereoRenderingPath = StereoRenderingPath.MultiPass;

        var oxr = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
        if (oxr != null && oxr.renderMode != OpenXRSettings.RenderMode.MultiPass)
        {
            oxr.renderMode = OpenXRSettings.RenderMode.MultiPass;
            EditorUtility.SetDirty(oxr);
            AssetDatabase.SaveAssets();
        }

        var general = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Android);
        if (general != null && general.Manager != null) return;

        var perTarget = EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget existing)
            ? existing
            : null;
        if (perTarget == null)
        {
            if (!AssetDatabase.IsValidFolder("Assets/XR")) AssetDatabase.CreateFolder("Assets", "XR");
            perTarget = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            AssetDatabase.CreateAsset(perTarget, "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, perTarget, true);
        }
        if (!perTarget.HasSettingsForBuildTarget(BuildTargetGroup.Android))
        {
            perTarget.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
            EditorUtility.SetDirty(perTarget);
            AssetDatabase.SaveAssets();
        }
    }
#endif

    static void SyncAndroidPlugins()
    {
        var importer = AssetImporter.GetAtPath(MessagingJavaPath) as PluginImporter;
        if (importer == null) return;

#if TALLCRAWL_META
        const bool enableFirebaseJava = false;
#else
        const bool enableFirebaseJava = true;
#endif

        if (importer.GetCompatibleWithPlatform(BuildTarget.Android) != enableFirebaseJava)
        {
            importer.SetCompatibleWithPlatform(BuildTarget.Android, enableFirebaseJava);
            importer.SaveAndReimport();
        }
    }
}
