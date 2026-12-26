#if UNITY_EDITOR && UNITY_ANDROID
using System.IO;
using UnityEditor.Android;
using UnityEngine;

/// <summary>
/// Guarantees 64-bit (arm64-v8a) only Android/Meta Quest builds by stripping 32-bit
/// armeabi-v7a (and x86/x86_64) native libs from both jniLibs and merged assets
/// (e.g. Meta SDK's assets/lib/armeabi-v7a/libxplat_*.so).
/// </summary>
public class QuestStrip32BitLibs : IPostGenerateGradleAndroidProject
{
    public int callbackOrder => 999;

    static readonly string[] StripAbis = { "armeabi-v7a", "x86", "x86_64" };

    public void OnPostGenerateGradleAndroidProject(string unityLibraryPath)
    {
        // 1. Delete any stray 32-bit/x86 libs under unityLibrary/src/main/assets/lib and jniLibs.
        string[] assetRoots = {
            Path.Combine(unityLibraryPath, "src", "main", "assets", "lib"),
            Path.Combine(unityLibraryPath, "src", "main", "jniLibs")
        };
        foreach (var root in assetRoots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var abi in StripAbis)
            {
                string dir = Path.Combine(root, abi);
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                    Debug.Log($"[QuestStrip32BitLibs] Removed {dir}");
                }
            }
        }

        // 2. Patch launcher/build.gradle so Gradle never packages 32-bit libs from AAR assets or jniLibs.
        string gradleRoot = Directory.GetParent(unityLibraryPath)?.FullName;
        if (string.IsNullOrEmpty(gradleRoot)) return;
        string launcherGradle = Path.Combine(gradleRoot, "launcher", "build.gradle");
        if (!File.Exists(launcherGradle)) return;

        string text = File.ReadAllText(launcherGradle);
        bool changed = false;

        // Add !armeabi-v7a:!x86:!x86_64 to ignoreAssetsPattern so AAPT2 drops assets/lib/armeabi-v7a/*.so
        const string oldPattern = "ignoreAssetsPattern = \"!.svn:!.git:!.ds_store:!*.scc:!CVS:!thumbs.db:!picasa.ini:!*~\"";
        const string newPattern = "ignoreAssetsPattern = \"!.svn:!.git:!.ds_store:!*.scc:!CVS:!thumbs.db:!picasa.ini:!*~:!armeabi-v7a:!x86:!x86_64\"";
        if (text.Contains(oldPattern))
        {
            text = text.Replace(oldPattern, newPattern);
            changed = true;
        }

        // Also exclude lib/armeabi-v7a/** etc. in packaging.jniLibs
        const string oldJni = "useLegacyPackaging true";
        const string newJni = "useLegacyPackaging true\n            excludes += ['lib/armeabi-v7a/**', 'lib/x86/**', 'lib/x86_64/**']";
        if (text.Contains(oldJni) && !text.Contains("lib/armeabi-v7a/**"))
        {
            text = text.Replace(oldJni, newJni);
            changed = true;
        }

        // Safety hook: also delete assets/lib/{armeabi-v7a,x86,x86_64} after merge*Assets runs in launcher
        if (!text.Contains("strip32BitAssetLibs"))
        {
            text += @"

// strip32BitAssetLibs: remove 32-bit/x86 native libs bundled inside AAR assets (e.g. Meta libxplat_*.so)
tasks.matching { it.name.startsWith('merge') && it.name.endsWith('Assets') }.configureEach {
    doLast {
        def outDir = it.outputDir.get().asFile
        ['armeabi-v7a', 'x86', 'x86_64'].each { abi ->
            def d = new File(outDir, ""lib/${abi}"")
            if (d.exists()) {
                delete d
                logger.lifecycle(""[QuestStrip32BitLibs] Stripped ${d}"")
            }
        }
    }
}
";
            changed = true;
        }

        if (changed)
        {
            File.WriteAllText(launcherGradle, text);
            Debug.Log("[QuestStrip32BitLibs] Patched launcher/build.gradle for 64-bit (arm64-v8a) only.");
        }
    }
}
#endif
