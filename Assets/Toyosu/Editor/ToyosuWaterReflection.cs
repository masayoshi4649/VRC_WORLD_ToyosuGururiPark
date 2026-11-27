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
    private const string MiddleDestination = "Assets/Toyosu/生成物/市場前の水面に映る湾岸.png";
    private const string NorthDestination = "Assets/Toyosu/生成物/豊洲公園の水面に映る湾岸.png";
    private const string DockDestination = "Assets/Toyosu/生成物/豊洲公園の水面に映るクレーン灯.png";
    private const int Width = 8192;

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
        cam.stereoTargetEye = StereoTargetEyeMask.None;
        cam.nearClipPlane = .04f;
        cam.farClipPlane = 14000f;
        cam.useOcclusionCulling = false;
        cam.allowHDR = false;
        cam.allowMSAA = false;
        cam.clearFlags = CameraClearFlags.Skybox;
        cam.renderingPath = RenderingPath.Forward;

        var photos = renderers.Where(r => r.sharedMaterial && r.sharedMaterial.shader.name == "Toyosu/PhotographicHorizon").ToArray();
        var middle = root.TransformPoint(NorthCapturePoint(675f));
        var north = root.TransformPoint(NorthCapturePoint(1660f));
        var dock = DockBounds(renderers, north, 4096);
        sea.enabled = false;
        try
        {
            CaptureFile(cam, renderers, origin, Destination, Width);
            // 先端用の実写円筒は北東二地点の色と深度のどちらにも写しません。
            foreach (var photo in photos) photo.enabled = false;
            CaptureFile(cam, renderers, middle, MiddleDestination, 4096);
            CaptureFile(cam, renderers, north, NorthDestination, 4096, dock);
        }
        finally
        {
            foreach (var photo in photos) photo.enabled = true;
            sea.enabled = true;
            Object.DestroyImmediate(obj);
        }
        var material = sea.sharedMaterial;
        material.SetTexture("_HarbourReflection", ImportPanorama(Destination, Width));
        material.SetTexture("_MiddleReflection", ImportPanorama(MiddleDestination, 4096));
        material.SetTexture("_NorthReflection", ImportPanorama(NorthDestination, 4096));
        material.SetTexture("_NorthDockLight", AssetDatabase.LoadAssetAtPath<Texture2D>(DockDestination));
        material.SetVector("_NorthDockRect", new Vector4(dock.x / 4096f, dock.y / 1024f,
            4096f / dock.width, 1024f / dock.height));
        var city = renderers.SelectMany(renderer => renderer.sharedMaterials)
            .First(source => source && source.shader.name == "豊洲/湾岸の夜景");
        material.SetTexture("_ReflectionCoverage", city.GetTexture("_PhotoCoverage"));
        material.SetVector("_ReflectionOrigin", new Vector4(origin.x, origin.y, origin.z, 1));
        material.SetVector("_MiddleOrigin", new Vector4(middle.x, middle.y, middle.z, 1));
        material.SetVector("_NorthOrigin", new Vector4(north.x, north.y, north.z, 1));
        EditorUtility.SetDirty(material);
        Debug.Log($"先端・市場前・豊洲公園の全方位反射を保存しました。撮影位置 {origin:F2}、{middle:F2}、{north:F2}。");
    }

    // ----------------------------------------
    /// <summary>
    /// クレーンの点灯部材の外接箱を反射画像へ投影し、周囲に余白のある切り抜き範囲を決めます。
    /// 引数はシーンの描画物（Renderer[]型）、撮影位置（Vector3型）、全方位画像の幅（int型）。
    /// 返り値（RectInt型）は全方位画像の左下を基準とした灯具の画素範囲です。
    /// </summary>
    private static RectInt DockBounds(Renderer[] renderers, Vector3 origin, int width)
    {
        var lights = renderers.Where(r => r.sharedMaterial &&
            r.sharedMaterial.shader.name == "豊洲/ドックの鋼材と市場の屋根" &&
            Mathf.Approximately(r.sharedMaterial.GetFloat("_Mode"), 1f)).ToArray();
        if (lights.Length == 0) throw new InvalidDataException("反射を撮影するクレーン灯がありません。");
        Vector2 min = Vector2.one;
        Vector2 max = Vector2.zero;
        foreach (var light in lights)
        {
            Bounds box = light.bounds;
            for (int corner = 0; corner < 8; corner++)
            {
                Vector3 point = new Vector3((corner & 1) == 0 ? box.min.x : box.max.x,
                    (corner & 2) == 0 ? box.min.y : box.max.y, (corner & 4) == 0 ? box.min.z : box.max.z);
                Vector3 direction = (point - origin).normalized;
                float u = Mathf.Repeat(Mathf.Atan2(direction.x, direction.z) / (2f * Mathf.PI), 1f);
                float v = .5f + .5f * Mathf.Sign(direction.y) * Mathf.Log(1f + 4f * Mathf.Abs(direction.y), 5f);
                min = Vector2.Min(min, new Vector2(u, v));
                max = Vector2.Max(max, new Vector2(u, v));
            }
        }
        Vector2 size = new Vector2(width, width / 4);
        int w = Mathf.NextPowerOfTwo(Mathf.CeilToInt((max.x - min.x) * size.x) + 16);
        int h = Mathf.NextPowerOfTwo(Mathf.CeilToInt((max.y - min.y) * size.y) + 16);
        Vector2 center = Vector2.Scale((min + max) * .5f, size);
        return new RectInt(Mathf.Clamp(Mathf.RoundToInt(center.x - w * .5f), 0, width - w),
            Mathf.Clamp(Mathf.RoundToInt(center.y - h * .5f), 0, width / 4 - h), w, h);
    }

    // ----------------------------------------
    /// <summary>
    /// 護岸の折れ線をたどり、桁や柵の外の水面から撮影する位置を求めます。
    /// 引数 distance（float）は先端から護岸に沿う距離です。返り値（Vector3）は地理原点からの撮影位置です。
    /// </summary>
    private static Vector3 NorthCapturePoint(float distance)
    {
        var coast = ToyosuWalkArea.NorthQuay;
        for (int i = 1; i < coast.Length; i++)
        {
            var edge = coast[i] - coast[i - 1];
            float length = edge.magnitude;
            if (distance <= length)
                return coast[i - 1] + edge.normalized * distance
                    - Vector3.Cross(Vector3.up, edge.normalized) * 45f + Vector3.up * .27f;
            distance -= length;
        }
        throw new InvalidDataException("北東の反射撮影位置が護岸を越えています。");
    }

    /// <summary>
    /// 一つの水面位置から同じ向きで色と深度の六面を撮り、色と距離を一つの全方位画像に書き出します。
    /// 引数 camera（Camera）は撮影機、renderers（Renderer[]）は描画物、origin（Vector3）は海上の位置、
    /// path（string）は画像の保存先、width（int）は画像の幅、dock（RectInt）はクレーン灯の範囲です。返り値はありません。
    /// </summary>
    private static void CaptureFile(Camera camera, Renderer[] renderers, Vector3 origin, string path, int width,
        RectInt dock = default)
    {
        RenderTexture colors = null, ranges = null;
        float previousLight = Shader.GetGlobalFloat("_ToyosuDockBake");
        try
        {
            colors = Cube(width / 4, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            ranges = Cube(width / 8, RenderTextureFormat.RHalf, RenderTextureReadWrite.Linear);
            camera.transform.SetPositionAndRotation(origin, Quaternion.identity);
            camera.clearFlags = CameraClearFlags.Skybox;
            if (dock.width > 0) Shader.SetGlobalFloat("_ToyosuDockBake", 1f);
            if (!camera.RenderToCubemap(colors)) throw new IOException("湾岸の全方位撮影に失敗しました。" + path);
            CaptureRanges(camera, renderers, ranges);
            Color[] unlit = WritePanorama(colors, ranges, path, width, dock, false);
            if (dock.width > 0)
            {
                Shader.SetGlobalFloat("_ToyosuDockBake", 2f);
                camera.clearFlags = CameraClearFlags.Skybox;
                if (!camera.RenderToCubemap(colors)) throw new IOException("クレーンを白色点灯して撮影できませんでした。");
                Color[] illuminated = WritePanorama(colors, ranges, path, width, dock, true);
                WriteDockLight(unlit, illuminated, dock);
            }
        }
        finally
        {
            if (dock.width > 0) Shader.SetGlobalFloat("_ToyosuDockBake", previousLight);
            if (colors) Object.DestroyImmediate(colors);
            if (ranges) Object.DestroyImmediate(ranges);
        }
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
            water.SetVector("_MiddleOrigin", Vector4.zero);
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
                            cutout.SetTexture("_ParkGround", source.GetTexture("_ParkGround"));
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
    /// 引数は色と距離の６面画像（RenderTexture）、保存先（string）、幅（int）、灯具範囲（RectInt）、切り抜きのみの指定（bool）。
    /// 返り値（Color[]型）は灯具範囲の表示色。指定がない場合はnull。水平線と空が欠けた場合は例外を送出します。
    /// </summary>
    private static Color[] WritePanorama(RenderTexture colors, RenderTexture ranges, string path, int width,
        RectInt dock, bool patchOnly)
    {
        var shader = Shader.Find("Hidden/Toyosu/ReflectionPanorama");
        if (!shader) throw new InvalidOperationException("反射の展開シェーダーが見つかりません。");
        var merge = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        int height = width / 4;
        var stage = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var pixels = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
        var previous = RenderTexture.active;
        bool previousWrite = GL.sRGBWrite;
        try
        {
            merge.SetTexture("_SceneCube", colors);
            merge.SetTexture("_RangeCube", ranges);
            GL.sRGBWrite = false;
            Graphics.Blit(null, stage, merge);
            RenderTexture.active = stage;
            pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
            pixels.Apply(false, false);
            if (patchOnly) return pixels.GetPixels(dock.x, dock.y, dock.width, dock.height);

            // 真上の空と高さ約１度の西側の市街を調べ、距離の消失や上下反転を検知する。
            int citySamples = 0;
            int skySamples = 0;
            for (int sample = 0; sample < 100; sample++)
            {
                int x = width / 2 + sample * width / 200;
                Color shore = pixels.GetPixel(x, height / 2 + height * 43 / 2048);
                if (shore.a > .42f && shore.a < .96f && shore.maxColorComponent > .05f) citySamples++;
                if (pixels.GetPixel(x, height - height * 30 / 2048).a > .985f) skySamples++;
            }
            if (citySamples < 12 || skySamples < 85)
                throw new InvalidOperationException($"湾岸の色・距離の検査に失敗しました。{path} 対岸 {citySamples}、空 {skySamples}");
            File.WriteAllBytes(path, ImageConversion.EncodeToPNG(pixels));
            return dock.width > 0 ? pixels.GetPixels(dock.x, dock.y, dock.width, dock.height) : null;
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
    /// 白色点灯と消灯の実撮影差から、ガラス・建物・樹に隠れる部分を除いたクレーンの光量を保存します。
    /// 引数は消灯・点灯した同一範囲の表示色（Color[]型）および切り抜き範囲（RectInt型）。
    /// 返り値はありません（void）。水面には線形で読み取る単チャンネル画像を使用します。
    /// </summary>
    private static void WriteDockLight(Color[] unlit, Color[] illuminated, RectInt dock)
    {
        var weights = new Color32[unlit.Length];
        int count = 0;
        int craneDepth = 0;
        int border = 0;
        bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
        for (int i = 0; i < weights.Length; i++)
        {
            Color off = linear ? unlit[i].linear : unlit[i];
            Color on = linear ? illuminated[i].linear : illuminated[i];
            Color gain = on - off;
            byte light = (byte)Mathf.RoundToInt(255f * Mathf.Clamp01((gain.r + gain.g + gain.b) / 3f));
            weights[i] = new Color32(light, light, light, 255);
            if (light <= 10) continue;
            count++;
            float distance = Mathf.Pow(2f, 14f * unlit[i].a) - 1f;
            if (distance > 330f && distance < 415f) craneDepth++;
            int x = i % dock.width, y = i / dock.width;
            if (x < 2 || y < 2 || x >= dock.width - 2 || y >= dock.height - 2) border++;
        }
        if (craneDepth < 24 || border != 0 || count > weights.Length / 2)
            throw new InvalidDataException($"豊洲公園のクレーン灯と撮影時の深度が一致しません。光量あり {count}、" +
                $"造船所の距離 {craneDepth}、余白へのはみ出し {border}。");
        var pixels = new Texture2D(dock.width, dock.height, TextureFormat.RGBA32, false, true);
        try
        {
            pixels.SetPixels32(weights);
            pixels.Apply(false, false);
            File.WriteAllBytes(DockDestination, ImageConversion.EncodeToPNG(pixels));
        }
        finally
        {
            Object.DestroyImmediate(pixels);
        }
        AssetDatabase.ImportAsset(DockDestination, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(DockDestination);
        importer.sRGBTexture = false;
        importer.mipmapEnabled = true;
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.filterMode = FilterMode.Trilinear;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        var platform = importer.GetPlatformTextureSettings("Standalone");
        platform.overridden = true;
        platform.format = TextureImporterFormat.R8;
        importer.SetPlatformTextureSettings(platform);
        importer.SaveAndReimport();
        Debug.Log($"豊洲公園の水面に映るクレーン灯を保存しました。全方位画像の {dock}、有効な光量 {count} 画素、造船所の深度 {craneDepth} 画素。");
    }

    // ----------------------------------------
    /// <summary>
    /// 周方向で繰り返せる高精細な色・距離画像を読み込み、ミップマップを付ける。
    /// 引数 path（string）は保存先、width（int）は画像幅。返り値（Texture2D）は水面シェーダーから参照する保存済み画像。
    /// </summary>
    private static Texture2D ImportPanorama(string path, int width)
    {
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        bool update = importer.maxTextureSize != width || importer.wrapModeV != TextureWrapMode.Clamp ||
                      importer.wrapModeU != TextureWrapMode.Repeat || importer.filterMode != FilterMode.Trilinear ||
                      importer.alphaIsTransparency || !importer.mipmapEnabled;
        if (update)
        {
            importer.maxTextureSize = width;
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
            platform.maxTextureSize = width;
            platform.compressionQuality = 80;
            importer.SetPlatformTextureSettings(platform);
            importer.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
}

