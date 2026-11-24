using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

/// <summary>湾岸の色と可視面までの距離を海上から撮影し、静的な水面反射用アセットを作る。</summary>
public static class ToyosuWaterReflection
{
    private const string Destination = "Assets/Toyosu/生成物/水面に映る湾岸.png";
    private const int Width = 8192;
    private const int Height = 2048;

    /// <summary>
    /// 海に設けた撮影点から対岸・園内・空を全方位で記録し、海の材質に割り当てる。
    /// 引数 root（Transform）はメートル単位の地理原点を持つ完成シーンの親。
    /// 返り値はない（void）。撮影または画像の保存に失敗した場合は例外を送出する。
    /// </summary>
    public static void Bake(Transform root)
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            throw new InvalidOperationException("湾岸を反射画像に撮影するため、描画機能を有効にしてエディターを起動してください。");
        var renderers = root.GetComponentsInChildren<Renderer>().Where(r => r.enabled).ToArray();
        var sea = renderers.Single(r => r.sharedMaterial && r.sharedMaterial.shader.name == "Toyosu/HarbourWater");
        Vector3 origin = root.TransformPoint(new Vector3(-32f, .27f, -11f));
        var obj = new GameObject("反射の一時撮影カメラ") { hideFlags = HideFlags.HideAndDontSave };
        var cam = obj.AddComponent<Camera>();
        cam.enabled = false;
        cam.transform.position = origin;
        cam.stereoTargetEye = StereoTargetEyeMask.None;
        cam.nearClipPlane = .04f;
        cam.farClipPlane = 14000f;
        cam.useOcclusionCulling = false;
        cam.allowHDR = false;
        cam.allowMSAA = false;
        cam.clearFlags = CameraClearFlags.Skybox;
        cam.renderingPath = RenderingPath.Forward;

        RenderTexture colors = null;
        RenderTexture ranges = null;
        sea.enabled = false;
        try
        {
            colors = Cube(2048, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            ranges = Cube(1024, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear);
            if (!cam.RenderToCubemap(colors))
                throw new InvalidOperationException("湾岸の全方位撮影に失敗しました。");
            CaptureRanges(cam, renderers, ranges);
            WritePanorama(colors, ranges);
        }
        finally
        {
            sea.enabled = true;
            if (colors) Object.DestroyImmediate(colors);
            if (ranges) Object.DestroyImmediate(ranges);
            Object.DestroyImmediate(obj);
        }
        var material = sea.sharedMaterial;
        material.SetTexture("_HarbourReflection", ImportPanorama());
        var city = renderers.SelectMany(renderer => renderer.sharedMaterials)
            .First(source => source && source.shader.name == "豊洲/湾岸の夜景");
        material.SetTexture("_ReflectionCoverage", city.GetTexture("_PhotoCoverage"));
        material.SetVector("_ReflectionOrigin", new Vector4(origin.x, origin.y, origin.z, 1));
        EditorUtility.SetDirty(material);
        Debug.Log("湾岸の全方位反射を保存しました。撮影位置 " + origin.ToString("F2") + "、画像 " + Width + "×" + Height);
    }

    // ----------------------------------------
    /// <summary>
    /// 市場を資料写真と照合する間、橋下の水面から幾何模型を撮り、橋上の視点に対応した反射を渡す。
    /// 引数 camera（Camera）は照合の撮影機、origin（Vector3）は橋と市場の間の水面、draw（Action）は撮影処理。
    /// 返り値はない（void）。終了時に園内用の実写遠景と反射、カメラの設定を復元する。
    /// </summary>
    internal static void AtMarket(Camera camera, Vector3 origin, Action draw)
    {
        var renderers = Object.FindObjectsOfType<MeshRenderer>().Where(r => r.enabled).ToArray();
        var sea = renderers.Single(r => r.sharedMaterial && r.sharedMaterial.shader.name == "Toyosu/HarbourWater");
        var photos = renderers.Where(r => r.sharedMaterial && r.sharedMaterial.shader.name == "Toyosu/PhotographicHorizon").ToArray();
        var masks = renderers.SelectMany(r => r.sharedMaterials).Where(m => m && m.HasProperty("_PhotoCoverage")).Distinct()
            .ToDictionary(m => m, m => m.GetTexture("_PhotoCoverage"));
        var original = sea.sharedMaterial;
        var water = new Material(original);
        var merge = new Material(Shader.Find("Hidden/Toyosu/ReflectionPanorama"));
        var color = Cube(1024, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var distances = Cube(512, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear);
        var stage = RenderTexture.GetTemporary(4096, 1024, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var panorama = new Texture2D(stage.width, stage.height, TextureFormat.RGBA32, true, false);
        var previous = RenderTexture.active;
        var clear = camera.clearFlags;
        var background = camera.backgroundColor;
        bool write = GL.sRGBWrite;
        try
        {
            foreach (var photo in photos) photo.enabled = false;
            foreach (var mask in masks.Keys) mask.SetTexture("_PhotoCoverage", Texture2D.blackTexture);
            sea.enabled = false;
            camera.transform.SetPositionAndRotation(origin, Quaternion.identity);
            camera.clearFlags = CameraClearFlags.Skybox;
            if (!camera.RenderToCubemap(color)) throw new IOException("橋下から市場の夜景を撮影できませんでした。");
            CaptureRanges(camera, renderers, distances);
            // ----------------------------------------
            merge.SetTexture("_SceneCube", color);
            merge.SetTexture("_RangeCube", distances);
            GL.sRGBWrite = false;
            Graphics.Blit(null, stage, merge);
            RenderTexture.active = stage;
            panorama.ReadPixels(new Rect(0, 0, stage.width, stage.height), 0, 0, false);
            panorama.Apply(true, false);
            GL.sRGBWrite = write;
            water.SetTexture("_HarbourReflection", panorama);
            water.SetTexture("_ReflectionCoverage", Texture2D.blackTexture);
            water.SetTexture("_Shore", Texture2D.blackTexture);
            water.SetVector("_ReflectionOrigin", new Vector4(origin.x, origin.y, origin.z, 1));
            sea.sharedMaterial = water;
            sea.enabled = true;
            camera.clearFlags = clear;
            draw();
        }
        finally
        {
            foreach (var item in masks) item.Key.SetTexture("_PhotoCoverage", item.Value);
            foreach (var photo in photos) photo.enabled = true;
            sea.sharedMaterial = original;
            sea.enabled = true;
            camera.clearFlags = clear;
            camera.backgroundColor = background;
            GL.sRGBWrite = write;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(stage);
            Object.DestroyImmediate(color); Object.DestroyImmediate(distances); Object.DestroyImmediate(merge);
            Object.DestroyImmediate(panorama); Object.DestroyImmediate(water);
        }
    }

    // ----------------------------------------
    /// <summary>
    /// ６面の色または距離を書き込む描画先を用意する。
    /// 引数は一辺の画素数（int）、色形式（RenderTextureFormat）、色空間（RenderTextureReadWrite）。
    /// 返り値（RenderTexture）は６面を持つ描画先。
    /// </summary>
    private static RenderTexture Cube(int size, RenderTextureFormat format, RenderTextureReadWrite space)
    {
        var cube = new RenderTexture(size, size, 24, format, space)
        {
            dimension = TextureDimension.Cube,
            useMipMap = false,
            autoGenerateMips = false,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.HideAndDontSave
        };
        if (!cube.Create())
        {
            Object.DestroyImmediate(cube);
            throw new InvalidOperationException("全方位撮影の描画先を作成できません。");
        }
        return cube;
    }

    // ----------------------------------------
    /// <summary>
    /// 同じカメラで最前面までの動径距離を撮影し、撮影後に全材質と園灯の表示を復元する。
    /// 引数は撮影カメラ（Camera）、シーンの描画物（Renderer[]）、距離の記録先（RenderTexture）。
    /// 返り値はない（void）。
    /// </summary>
    private static void CaptureRanges(Camera cam, Renderer[] renderers, RenderTexture result)
    {
        var shader = Shader.Find("Hidden/Toyosu/ReflectionDistance");
        if (!shader) throw new InvalidOperationException("反射の距離を撮影するシェーダーが見つかりません。");
        var opaque = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        var replaced = new Dictionary<Renderer, Material[]>();
        var cutouts = new Dictionary<Material, Material>();
        var halos = new List<Renderer>();
        try
        {
            foreach (var renderer in renderers)
            {
                if (!renderer.enabled) continue;
                var original = renderer.sharedMaterials;
                if (original.Any(m => m && (m.shader.name == "豊洲/園灯の光芒" || m.shader.name == ToyosuLandBoundary.ShaderName)))
                {
                    halos.Add(renderer);
                    renderer.enabled = false;
                    continue;
                }
                replaced.Add(renderer, original);
                var temporary = new Material[original.Length];
                for (int i = 0; i < original.Length; i++)
                {
                    var source = original[i];
                    bool photo = source && source.shader.name == "Toyosu/PhotographicHorizon";
                    bool city = source && source.shader.name == "豊洲/湾岸の夜景";
                    bool foliage = source && source.shader.name == "豊洲/小枝の葉";
                    if (!photo && !city && !foliage)
                    {
                        temporary[i] = opaque;
                        continue;
                    }
                    if (!cutouts.TryGetValue(source, out var cutout))
                    {
                        cutout = new Material(opaque);
                        if (photo || foliage)
                        {
                            cutout.mainTexture = source.mainTexture;
                            cutout.SetFloat("_Cutoff", foliage ? source.GetFloat("_Cutoff") : .38f);
                        }
                        else
                        {
                            cutout.SetFloat("_City", 1);
                            cutout.SetTexture("_PhotoCoverage", source.GetTexture("_PhotoCoverage"));
                        }
                        cutouts.Add(source, cutout);
                    }
                    temporary[i] = cutout;
                }
                renderer.sharedMaterials = temporary;
            }

            // ----------------------------------------
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.white;
            if (!cam.RenderToCubemap(result)) throw new InvalidOperationException("湾岸までの距離の撮影に失敗しました。");
        }
        finally
        {
            foreach (var item in replaced) item.Key.sharedMaterials = item.Value;
            foreach (var halo in halos) halo.enabled = true;
            foreach (var cutout in cutouts.Values) Object.DestroyImmediate(cutout);
            Object.DestroyImmediate(opaque);
        }
    }

    // ----------------------------------------
    /// <summary>
    /// 見たままの色をＲＧＢ、球面までの対数距離をＡに組み合わせたＰＮＧを作る。
    /// 引数は街並みと距離を同じ位置から撮った６面画像（RenderTexture）。
    /// 返り値はない（void）。水平線と空のデータが欠けた場合は例外を送出する。
    /// </summary>
    private static void WritePanorama(RenderTexture colors, RenderTexture ranges)
    {
        var shader = Shader.Find("Hidden/Toyosu/ReflectionPanorama");
        if (!shader) throw new InvalidOperationException("反射の展開シェーダーが見つかりません。");
        var merge = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        var stage = RenderTexture.GetTemporary(Width, Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var pixels = new Texture2D(Width, Height, TextureFormat.RGBA32, false, true);
        var previous = RenderTexture.active;
        bool previousWrite = GL.sRGBWrite;
        try
        {
            merge.SetTexture("_SceneCube", colors);
            merge.SetTexture("_RangeCube", ranges);
            GL.sRGBWrite = false;
            Graphics.Blit(null, stage, merge);
            RenderTexture.active = stage;
            pixels.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            pixels.Apply(false, false);

            // 真上の空と高さ約１度の西側の市街を調べ、距離の消失や上下反転を検知する。
            int citySamples = 0;
            int skySamples = 0;
            for (int x = Width / 2; x < Width; x += 41)
            {
                Color shore = pixels.GetPixel(x, Height / 2 + 43);
                if (shore.a > .42f && shore.a < .96f && shore.maxColorComponent > .05f) citySamples++;
                if (pixels.GetPixel(x, Height - 30).a > .985f) skySamples++;
            }
            if (citySamples < 12 || skySamples < 85)
                throw new InvalidOperationException("湾岸の色・距離の検査に失敗しました。対岸 " + citySamples + "、空 " + skySamples);
            File.WriteAllBytes(Destination, ImageConversion.EncodeToPNG(pixels));
        }
        finally
        {
            GL.sRGBWrite = previousWrite;
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(stage);
            Object.DestroyImmediate(pixels);
            Object.DestroyImmediate(merge);
        }
    }

    // ----------------------------------------
    /// <summary>
    /// 周方向で繰り返せる高精細な色・距離画像を読み込み、ミップマップを付ける。
    /// 引数はない。返り値（Texture2D）は水面シェーダーから参照する保存済み画像。
    /// </summary>
    private static Texture2D ImportPanorama()
    {
        AssetDatabase.ImportAsset(Destination, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(Destination);
        bool update = importer.maxTextureSize != Width || importer.wrapModeV != TextureWrapMode.Clamp ||
                      importer.wrapModeU != TextureWrapMode.Repeat || importer.filterMode != FilterMode.Trilinear ||
                      importer.alphaIsTransparency || !importer.mipmapEnabled;
        if (update)
        {
            importer.maxTextureSize = Width;
            importer.wrapModeU = TextureWrapMode.Repeat;
            importer.wrapModeV = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Trilinear;
            importer.mipmapEnabled = true;
            importer.alphaIsTransparency = false;
            importer.sRGBTexture = true;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            var platform = importer.GetPlatformTextureSettings("Standalone");
            platform.overridden = true;
            platform.format = TextureImporterFormat.BC7;
            platform.maxTextureSize = Width;
            platform.compressionQuality = 80;
            importer.SetPlatformTextureSettings(platform);
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(Destination);
    }
}

