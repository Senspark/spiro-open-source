#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Forces the correct import settings on the OceanWaveTransition textures, so the effect looks the
/// same in Unity as in the reference HTML/web build.
///
/// Why this is needed: the project renders in <b>Linear</b> color space. The noise/foam/droplet/
/// profile textures are DATA masks (the shader reads their raw <c>.r</c> value), so they must be
/// imported as <b>non-sRGB</b> — otherwise Unity de-gammas them on sample and crushes the midtones
/// (foam ~8× darker, droplets effectively black). The tileable ones must also use <b>Repeat</b>
/// wrap, because the shader samples them with scrolling UVs that run outside 0–1; Clamp smears the
/// edge pixel into flat streaks instead of tiling.
///
/// Only <c>WaterRamp</c> is a real color gradient, so it stays sRGB.
///
/// Runs automatically on (re)import of any texture under <c>OceanWaveTransition/Textures/</c>.
/// After adding/changing this file, right-click that Textures folder → <b>Reimport</b> once.
/// </summary>
public class OceanWaveTextureImporter : AssetPostprocessor
{
    private const string TexturesDir = "/OceanWaveTransition/Textures/";

    private void OnPreprocessTexture()
    {
        var path = assetPath.Replace('\\', '/');
        if (!path.Contains(TexturesDir)) return;

        var ti = (TextureImporter)assetImporter;
        var name = Path.GetFileNameWithoutExtension(path);

        ti.textureType = TextureImporterType.Default;
        ti.alphaIsTransparency = false;
        ti.filterMode = FilterMode.Bilinear;

        switch (name)
        {
            case "WaterRamp":
                // Real color gradient → keep sRGB. 256×4 strip indexed by depth → Clamp, no mips.
                ti.sRGBTexture = true;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.mipmapEnabled = false;
                break;

            case "WaveProfile":
                // Data curve (curl shape) indexed 0–1 → linear data, Clamp, no mips.
                ti.sRGBTexture = false;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.mipmapEnabled = false;
                break;

            default:
                // WaveNoise / FoamLace / Droplets: tileable data masks → linear + Repeat + mips.
                ti.sRGBTexture = false;
                ti.wrapMode = TextureWrapMode.Repeat;
                ti.mipmapEnabled = true;
                break;
        }
    }
}
#endif