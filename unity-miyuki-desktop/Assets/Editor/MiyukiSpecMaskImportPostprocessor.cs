using UnityEditor;

namespace JoyfulPascal.Desktop.Editor
{
    /// <summary>
    /// Ensures all ZZZ SpecMask textures (R=Metallic, G=Gloss, B=AO) under Resources/Textures/SpecMasks/
    /// are imported in Linear color space (sRGBTexture = false) so gamma 2.2 never distorts mask channels.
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
                importer.alphaSource = TextureImporterAlphaSource.None;
                importer.mipmapEnabled = true;
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
            }
        }
    }
}
