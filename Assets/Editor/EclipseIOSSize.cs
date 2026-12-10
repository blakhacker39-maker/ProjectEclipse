using UnityEditor;
using UnityEngine;

/// <summary>
/// Build-time iOS size reduction: recompress textures to ASTC and audio to Vorbis.
/// Runs from EclipseIOSBuild.Export() before BuildPlayer, so it applies to CI builds.
/// Uses SaveAndReimport() so the recompressed data is actually present before BuildPlayer.
/// </summary>
public static class EclipseIOSSize
{
    public static void Apply()
    {
        ApplyTextures();
        ApplyAudio();
    }

    static void ApplyTextures()
    {
        var guids = AssetDatabase.FindAssets("t:Texture2D");
        int changed = 0, skipped = 0, total = guids.Length;

        for (int i = 0; i < guids.Length; i++)
        {
            var path = AssetDatabase.GUIDToAssetPath(guids[i]);
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) { skipped++; continue; }

            // Never touch normal maps: they need a dedicated compression path.
            if (ti.textureType == TextureImporterType.NormalMap) { skipped++; continue; }

            var ps = ti.GetPlatformTextureSettings("iPhone");
            if (ps.overridden && ps.format == TextureImporterFormat.ASTC_6x6) { skipped++; continue; }

            ps.overridden = true;
            ps.format = TextureImporterFormat.ASTC_6x6;
            ps.compressionQuality = 100;
            if (ps.maxTextureSize <= 0 || ps.maxTextureSize > 2048)
                ps.maxTextureSize = 2048;
            ti.SetPlatformTextureSettings(ps);

            // Not readable = no CPU-side pixel copies kept in the build.
            ti.isReadable = false;

            // Save the importer settings and synchronously re-import this texture
            // so BuildPlayer serializes the ASTC-compressed data.
            ti.SaveAndReimport();
            changed++;

            if ((i + 1) % 2000 == 0)
                Debug.Log($"[EclipseIOSSize] textures {i + 1}/{total}");
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"[EclipseIOSSize] textures changed={changed} skipped={skipped} total={total}");
    }

    static void ApplyAudio()
    {
        var guids = AssetDatabase.FindAssets("t:AudioClip");
        int changed = 0;

        foreach (var guid in guids)
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var ai = AssetImporter.GetAtPath(path) as AudioImporter;
            if (ai == null) continue;

            var s = ai.defaultSampleSettings;
            if (s.loadType == AudioClipLoadType.CompressedInMemory &&
                s.compressionFormat == AudioCompressionFormat.Vorbis)
                continue;

            s.loadType = AudioClipLoadType.CompressedInMemory;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            s.quality = 0.4f;
            ai.defaultSampleSettings = s;
            ai.SaveAndReimport();
            changed++;
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"[EclipseIOSSize] audio changed={changed}");
    }
}
