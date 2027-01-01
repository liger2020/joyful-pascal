using UnityEditor;

namespace JoyfulPascal.Miyuki.Core.Editor
{
    /// <summary>
    /// Ensures all ZZZ SpecMask / ILM textures (R=Metallic, G=Gloss, B=AO, A=Ramp Row ID) under
    /// Resources/Textures/SpecMasks/ are imported in Linear color space (sRGBTexture = false)
    /// preserving linear alpha (FromInput) for 4-channel Ramp Row ID masks while keeping RGB-only
    /// masks backward-compatible (A = 1.0).
    /// </summary>
    public sealed class MiyukiSpecMaskImportPostprocessor : AssetPostprocessor
    {
        private void OnPreprocessTexture()
        {
            if (string.IsNullOrEmpty(assetPath)) return;
            string normalized = assetPath.Replace('\\', '/');
            if (normalized.IndexOf("Resources/Textures/SpecMasks/", System.StringComparison.OrdinalIgnoreCase) < 0)
            {
                return;
            }

            if (assetImporter is TextureImporter importer)
            {
                importer.sRGBTexture = false;
                importer.alphaSource = TextureImporterAlphaSource.FromInput;
                importer.alphaIsTransparency = false;
                importer.mipmapEnabled = true;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
            }
        }
    }
}
