using UnityEditor;
using UnityEngine;

internal sealed class ToyosuPhotoImport : AssetPostprocessor
{
    /// <summary>
    /// 現地写真から作成した画像に用途別の読み込み設定を適用する。
    /// 引数はない。Unity が assetPath（string）に読み込み対象を設定する。
    /// 返り値はない（void）。
    /// </summary>
    private void OnPreprocessTexture()
    {
        const string directory = "Assets/Toyosu/Textures/";
        if (!assetPath.StartsWith(directory, System.StringComparison.Ordinal)) return;
        var importer = (TextureImporter)assetImporter;
        string file = System.IO.Path.GetFileName(assetPath);

        if (file.StartsWith("対岸の夜景", System.StringComparison.Ordinal))
        {
            importer.maxTextureSize = 4096;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.alphaIsTransparency = true;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            return;
        }

        // ----------------------------------------
        if (file == "湾岸の反射色.png")
        {
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.mipmapEnabled = false;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            return;
        }

        // ----------------------------------------
        if (file == "湾の細波.png")
        {
            importer.sRGBTexture = false;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.filterMode = FilterMode.Trilinear;
            importer.anisoLevel = 8;
            importer.mipmapEnabled = true;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            return;
        }

        // ----------------------------------------
        if (file == "護岸の舗装.png" || file == "護岸の舗装の法線.png")
        {
            importer.anisoLevel = 8;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            if (file == "護岸の舗装の法線.png")
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.sRGBTexture = false;
                importer.convertToNormalmap = false;
            }
        }
    }
}

