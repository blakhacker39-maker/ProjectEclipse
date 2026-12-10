using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class EclipseIOSBuild
{
    public static void Export()
    {
        PlayerSettings.SetScriptingBackend(BuildTargetGroup.iOS, ScriptingImplementation.IL2CPP);
        PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.iOS, "com.eclipse.personal");
        PlayerSettings.iOS.targetDevice = iOSTargetDevice.iPhoneAndiPad;
        PlayerSettings.iOS.appleEnableAutomaticSigning = false;
        var scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        if (scenes.Length == 0) throw new System.Exception("No enabled scenes");
        // Recompress textures (ASTC) and audio (Vorbis) for a smaller installed app.
        EclipseIOSSize.Apply();
        // Keep Unity player data compressed on the device after the IPA is unpacked.
        var report = BuildPipeline.BuildPlayer(scenes, "build/iOS", BuildTarget.iOS, BuildOptions.CompressWithLz4HC);
        if (report.summary.result != BuildResult.Succeeded)
            throw new System.Exception("iOS export failed: " + report.summary.result);
    }
}
