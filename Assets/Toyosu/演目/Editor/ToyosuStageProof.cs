using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;
using Debug = UnityEngine.Debug;

/// <summary>自作の横動画・縦動画から復号した画素を、実際の上映面と観客席のカメラで照合します。</summary>
public static class ToyosuStageProof
{
    private const string DirectoryName = "Logs/湾上の実映像";

    /// <summary>
    /// 動画の向き・黒・色・余白・停止を描画し、全座席からの下端の仰角を検査します。
    /// 引数はありません。返り値は void です。検査に失敗したときは InvalidOperationException を送出します。
    /// </summary>
    public static void Validate()
    {
        EditorSceneManager.OpenScene(ToyosuWorld.ScenePath);
        Directory.CreateDirectory(DirectoryName);
        var screen = Object.FindObjectsOfType<MeshRenderer>().Single(r => r.sharedMaterial && r.sharedMaterial.shader.name == "豊洲/湾上の映像");
        var original = screen.sharedMaterial;
        var surface = new Material(original);
        var camera = new GameObject("映像確認カメラ").AddComponent<Camera>();
        var rt = new RenderTexture(1200, 675, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Texture2D background = null;
        RenderTexture previous = RenderTexture.active;
        try
        {
            screen.sharedMaterial = surface;
            surface.SetFloat("_FlipY", 0);
            surface.SetFloat("_VideoIsGamma", 0);
            surface.SetFloat("_VideoAspect", 0);
            surface.SetFloat("_Mode", 0);
            rt.Create();
            camera.targetTexture = rt;
            camera.clearFlags = CameraClearFlags.Skybox;
            camera.nearClipPlane = .05f;
            camera.farClipPlane = 14000;
            camera.fieldOfView = 40;
            camera.transform.position = new Vector3(4.2f, 5.87f, -11);
            camera.transform.LookAt(ToyosuDroneStage.Center - Vector3.up * 93);
            background = Capture(camera, "停止時");
            foreach (bool portrait in new[] { false, true }) CheckVideo(portrait, screen, surface, camera, background);
            var seats = Object.FindObjectsOfType<Transform>().Where(t => t.name.StartsWith("海を望む座席 ", StringComparison.Ordinal)).ToArray();
            ToyosuTerrace.VerifyTerraceLayout(seats);
            Rect largest = ToyosuDroneStage.ContentRect(16f / 9);
            var deck=Object.FindObjectsOfType<ToyosuVideoController>().Single(d=>d.roomId==0);
            Vector3 middle=seats.Aggregate(Vector3.zero,(sum,seat)=>sum+seat.position)/seats.Length;
            var centerSeat=seats.OrderBy(seat=>Vector3.SqrMagnitude(seat.position-middle)).First();
            Vector3 eye=centerSeat.position+Vector3.up*1.58f;
            Vector3 focus=screen.transform.TransformPoint(largest.center.x,largest.center.y,0);
            var horizontal=Vector3.ProjectOnPlane(focus-eye,Vector3.up).normalized;
            var gaze=Quaternion.LookRotation(horizontal*Mathf.Cos(26*Mathf.Deg2Rad)+Vector3.up*Mathf.Sin(26*Mathf.Deg2Rad));
            var chart=new Texture2D(2,2,TextureFormat.RGB24,false);
            try
            {
                if(!chart.LoadImage(File.ReadAllBytes(Path.Combine(DirectoryName,"横動画・前半の元フレーム.png"))))
                    throw new IOException("復号した試験動画の画素を読み出せません。");
                surface.SetTexture("_MainTex",chart);
                foreach(bool large in new[]{false,true})
                {
                    var stage=screen.transform;
                    stage.localPosition=large ? deck.distantPosition : deck.standardPosition;
                    stage.localRotation=large ? deck.distantRotation : deck.standardRotation;
                    stage.localScale=Vector3.one*(large ? deck.distantScale : 1f);
                    surface.SetFloat("_Mode",1);
                    camera.clearFlags=CameraClearFlags.Skybox; camera.fieldOfView=60; camera.transform.SetPositionAndRotation(eye,gaze);
                    string label=large ? "遠方大画面" : "標準上映";
                    var image=Capture(camera,null);
                    try
                    {
                        var corners=new Vector3[4];int at=0;
                        foreach(float x in new[]{largest.xMin,largest.xMax})
                            foreach(float y in new[]{largest.yMin,largest.yMax})
                                corners[at++]=camera.WorldToViewportPoint(stage.TransformPoint(x,y,0));
                        float width=corners.Max(c=>c.x)-corners.Min(c=>c.x), height=corners.Max(c=>c.y)-corners.Min(c=>c.y);
                        if (large && (Mathf.Abs(width-.70f)>.055f || Mathf.Abs(height-.62f)>.055f))
                            throw new InvalidOperationException("中央席からの遠方大画面の占有率が指定範囲を外れます。横 "+width+" 縦 "+height);
                        foreach(var uv in new[]{new Vector2(.25f,.80f),new Vector2(.75f,.80f),new Vector2(.25f,.20f),new Vector2(.75f,.20f),new Vector2(.22f,.50f)})
                            Compare(ScreenColor(image,camera,stage,largest.min+Vector2.Scale(uv,largest.size)),
                                chart.GetPixelBilinear(uv.x,uv.y),label+" 元動画の色",.09f);
                        File.WriteAllBytes("Build/同じ座席からの"+label+".png",image.EncodeToPNG());
                        Debug.Log(label+" 中央席 "+centerSeat.name+" 16:9・垂直60度の占有率 横 "+width.ToString("P2")+" 縦 "+height.ToString("P2")+
                            "、画面下端から映像まで "+corners.Min(c=>c.y).ToString("P2")+"。");
                    }
                    finally { Object.DestroyImmediate(image); }
                    surface.SetFloat("_Mode",0);
                    float minimum=90;
                    foreach(var seat in seats) foreach(float x in new[]{largest.xMin,largest.xMax})
                    {
                        Vector3 ray=stage.TransformPoint(x,largest.yMin,0)-(seat.position+Vector3.up*2);
                        minimum=Mathf.Min(minimum,Mathf.Atan2(ray.y,new Vector2(ray.x,ray.z).magnitude)*Mathf.Rad2Deg);
                    }
                    float margin=CheckSkyline(seats,stage,camera,largest);
                    Debug.Log(label+" 全"+seats.Length+"席の最小下端仰角 "+minimum.ToString("F2")+" 度、橋・建物・実写の上端との最小間隔 "+margin.ToString("F2")+" 度。");
                }
            }
            finally
            {
                screen.transform.localPosition=deck.standardPosition;screen.transform.localRotation=deck.standardRotation;
                screen.transform.localScale=Vector3.one; Object.DestroyImmediate(chart);
            }
        }
        finally
        {
            screen.sharedMaterial = original;
            camera.targetTexture = null;
            RenderTexture.active = previous;
            if (background) Object.DestroyImmediate(background);
            Object.DestroyImmediate(surface);
            Object.DestroyImmediate(camera.gameObject);
            rt.Release();
            Object.DestroyImmediate(rt);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 各席で橋・建物・写真を描画し、映像と同じ方位にある全画素の仰角から最も近い輪郭を求めます。
    /// 引数は座席（Transform[]）、映像面（Transform）、撮影カメラ（Camera）、表示範囲（Rect）です。返り値は最小の角度差（float、度）です。
    /// </summary>
    private static float CheckSkyline(Transform[] seats, Transform stage, Camera camera, Rect rectangle)
    {
        var hidden = Object.FindObjectsOfType<Renderer>().Where(r => r.enabled && r.gameObject.activeInHierarchy &&
            !(r.sharedMaterial && (r.sharedMaterial.shader.name == "Toyosu/PhotographicHorizon" ||
              r.sharedMaterial.shader.name == "豊洲/湾岸の夜景" || r.sharedMaterial.shader.name == "豊洲/地物別の夜景"))).ToArray();
        var previous = camera.targetTexture;
        var rt = new RenderTexture(640,360,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        rt.Create();
        float margin = float.PositiveInfinity;
        try
        {
            foreach (var renderer in hidden) renderer.enabled = false;
            camera.targetTexture = rt;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.magenta;
            camera.fieldOfView = 60;
            foreach (var seat in seats)
            {
                camera.transform.position = seat.position + Vector3.up * 2;
                camera.transform.LookAt(stage.TransformPoint(rectangle.center.x, rectangle.yMin + 23f, 0));
                var silhouette = Capture(camera, null);
                try
                {
                    float distance = HorizonGap(silhouette, camera, stage, rectangle);
                    if (!(distance > 0f) || float.IsInfinity(distance))
                        throw new InvalidOperationException(seat.name + " の映像と橋・建物の実測間隔 " + distance + " 度。");
                    margin = Mathf.Min(margin, distance);
                }
                finally { Object.DestroyImmediate(silhouette); }
            }
        }
        finally
        {
            foreach (var renderer in hidden) renderer.enabled = true;
            camera.targetTexture = previous;
            RenderTexture.active = previous;
            rt.Release();
            Object.DestroyImmediate(rt);
        }
        return margin;
    }

    /// <summary>
    /// 橋・ビル・写真の最も高い画素と、同じ方位の映像下端の仰角差を測定します。
    /// 引数は輪郭画像（Texture2D）、撮影カメラ（Camera）、映像面（Transform）、局所の表示範囲（Rect）です。
    /// 返り値は一画素分の余裕を引いた角度差（float、度）です。
    /// </summary>
    private static float HorizonGap(Texture2D image, Camera camera, Transform stage, Rect rectangle)
    {
        Color32[] pixels = image.GetPixels32();
        int width = image.width, height = image.height;
        Vector3 eye = camera.transform.position;
        Vector3 relative=eye-stage.TransformPoint(0,rectangle.yMin,0);
        Vector3 facing=Vector3.ProjectOnPlane(stage.forward,Vector3.up).normalized, horizontal=stage.right;
        float planeDepth = -Vector3.Dot(relative, facing);
        float leftOffset = Vector3.Dot(relative, horizontal);
        float edgeHeight = stage.TransformPoint(0, rectangle.yMin, 0).y - eye.y;
        float tangent = Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * .5f);
        Vector3 stepX = camera.transform.right * (2 * tangent / height);
        Vector3 stepY = camera.transform.up * (2 * tangent / height);
        Vector3 lowerLeft = camera.transform.forward - stepX * ((width - 1) * .5f) - stepY * ((height - 1) * .5f);
        float minimum = float.PositiveInfinity;
        for (int y = 0; y < height; y++)
        {
            Vector3 row = lowerLeft + y * stepY;
            for (int x = 0; x < width; x++)
            {
                Color32 c = pixels[y * width + x];
                if (c.r >= 247 && c.g <= 8 && c.b >= 247) continue;
                Vector3 ray = row + x * stepX;
                float depth = planeDepth / Vector3.Dot(ray, facing);
                float localX = (leftOffset + depth * Vector3.Dot(ray, horizontal))/stage.lossyScale.x;
                if (depth <= 0 || localX < rectangle.xMin || localX > rectangle.xMax) continue;
                float range = Mathf.Sqrt(ray.x * ray.x + ray.z * ray.z);
                float lower = Mathf.Atan2(edgeHeight, range * depth);
                float objectTop = Mathf.Atan2(ray.y, range);
                minimum = Mathf.Min(minimum, (lower - objectTop) * Mathf.Rad2Deg);
            }
        }
        return minimum - camera.fieldOfView / height;
    }

    // ----------------------------------------

    /// <summary>
    /// 2秒の色・動き確認動画を符号化・復号し、前半と後半の画素を画像と突き合わせます。
    /// 引数は縦動画の指定（bool）、表示面（MeshRenderer）、材質（Material）、カメラ（Camera）、停止時の画像（Texture2D）。返り値はvoidです。
    /// </summary>
    private static void CheckVideo(bool portrait, MeshRenderer screen, Material surface, Camera camera, Texture2D background)
    {
        string label = portrait ? "縦動画" : "横動画";
        string path = Path.GetFullPath(Path.Combine(DirectoryName, label + ".mp4"));
        string resolution = portrait ? "360x640" : "640x360";
        string colors = "drawbox=0:0:iw/2:ih*.4:red:fill,drawbox=iw/2:0:iw/2:ih*.4:lime:fill,"
            + "drawbox=0:ih*.6:iw/2:ih*.4:blue:fill,drawbox=iw/2:ih*.6:iw/2:ih*.4:white:fill,"
            + "drawbox=iw*.53:ih*.43:iw*.35:ih*.13:yellow:fill:enable='gte(t,1)'";
        ProcessVideo("-f lavfi -i \"color=black:s=" + resolution + ":r=12:d=2\" -vf \"" + colors + "\" -an -c:v libx264 -pix_fmt yuv420p \"" + path + "\"");
        float aspect = portrait ? 9f / 16 : 16f / 9;
        float previousWidth = Mathf.Min(208f, 117f * aspect);
        float previousHeight = previousWidth / aspect;
        Rect rectangle = ToyosuDroneStage.ContentRect(aspect);
        AssertAnchor(screen.transform, rectangle, previousWidth, previousHeight);
        foreach (bool late in new[] { false, true })
        {
            string moment = label + (late ? "・後半" : "・前半");
            string decoded = Path.GetFullPath(Path.Combine(DirectoryName, moment + "の元フレーム.png"));
            ProcessVideo("-ss " + (late ? "1.5" : "0.3") + " -i \"" + path + "\" -frames:v 1 \"" + decoded + "\"");
            var frame = new Texture2D(2, 2, TextureFormat.RGB24, false, false);
            Texture2D result = null;
            try
            {
                if (!frame.LoadImage(File.ReadAllBytes(decoded))) throw new IOException(decoded);
                surface.SetTexture("_MainTex", frame);
                surface.SetFloat("_Mode", 1);
                result = Capture(camera, moment);
                foreach (Vector2 uv in new[] { new Vector2(.24f,.80f), new Vector2(.74f,.80f), new Vector2(.24f,.20f),
                            new Vector2(.74f,.20f), new Vector2(.22f,.50f), new Vector2(.7f,.5f) })
                {
                    Color expected = frame.GetPixelBilinear(uv.x, uv.y);
                    Color pixel = ScreenColor(result, camera, screen.transform, rectangle.min + Vector2.Scale(uv, rectangle.size));
                    Compare(pixel, expected, moment + " " + uv, .09f);
                }
                foreach (Vector2 corner in new[] { new Vector2(rectangle.xMin,rectangle.yMax), new Vector2(rectangle.xMax,rectangle.yMin) })
                {
                    float dir = corner.x == rectangle.xMin ? 1 : -1;
                    Vector2 inside = corner + new Vector2(2 * dir,-2 * dir);
                    Vector2 normalized = Rect.PointToNormalized(rectangle, inside);
                    Compare(ScreenColor(result, camera, screen.transform, inside), frame.GetPixelBilinear(normalized.x, normalized.y), moment + "の実画素端", .09f);
                    foreach (Vector2 spare in new[] { inside + Vector2.left * (5 * dir), inside + Vector2.up * (5 * dir) })
                        Compare(ScreenColor(result, camera, screen.transform, spare), ScreenColor(background, camera, screen.transform, spare), moment + "の映像外", .025f);
                }
                surface.SetFloat("_Mode", 0);
                Object.DestroyImmediate(result);
                result = Capture(camera, null);
                Compare(ScreenColor(result, camera, screen.transform, Vector2.zero),
                    ScreenColor(background, camera, screen.transform, Vector2.zero), moment + "の停止後", .025f);
            }
            finally
            {
                if (result) Object.DestroyImmediate(result);
                Object.DestroyImmediate(frame);
            }
        }
    }

    /// <summary>
    /// 旧版の中心・向き・縦横比から求めた左上と、拡大後の端をワールド座標で比較します。
    /// 引数は現在の表示面（Transform）、拡大後の矩形（Rect）、旧幅と旧高さ（float、メートル）です。返り値はvoidです。
    /// </summary>
    private static void AssertAnchor(Transform screen, Rect rectangle, float previousWidth, float previousHeight)
    {
        var previousCenter = new Vector3(-485,222,-292);
        var orientation = Quaternion.LookRotation(new Vector3(previousCenter.x,0,previousCenter.z), Vector3.up);
        Vector3 expected = previousCenter + orientation * new Vector3(-previousWidth * .5f, previousHeight * .5f, 0);
        Vector3 actual = screen.TransformPoint(rectangle.xMin, rectangle.yMax, 0);
        if (Vector3.Distance(actual, expected) > .0002f || Mathf.Abs(rectangle.width - previousWidth * 1.5f) > .0002f ||
            Mathf.Abs(rectangle.height - previousHeight * 1.5f) > .0002f)
            throw new InvalidOperationException("拡大前後の左上の座標、または縦横の倍率が異なります。");
    }

    /// <summary>
    /// 比較する連続動画を作成または復号します。引数はFFmpegの引数列（string）。返り値はvoidです。
    /// </summary>
    private static void ProcessVideo(string arguments)
    {
        var start = new ProcessStartInfo("ffmpeg", "-y -loglevel error " + arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
        };
        using (var process = Process.Start(start))
        {
            string errors = process.StandardError.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode != 0) throw new InvalidOperationException("動画の符号化・復号に失敗しました。" + errors);
        }
    }

    /// <summary>
    /// カメラの表示内容を取得します。引数はカメラ（Camera）、保存名（string、省略時は保存しない）。返り値は読み取った画像（Texture2D）です。
    /// </summary>
    private static Texture2D Capture(Camera camera, string name)
    {
        camera.Render();
        var target = camera.targetTexture;
        RenderTexture.active = target;
        var image = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0,0,target.width,target.height), 0, 0);
        image.Apply();
        if (!string.IsNullOrEmpty(name)) File.WriteAllBytes(Path.Combine(DirectoryName, name + ".png"), image.EncodeToPNG());
        return image;
    }

    /// <summary>
    /// 表示面上の一点を実描画画像に投影します。引数は画像（Texture2D）、カメラ（Camera）、表示面（Transform）、局所位置（Vector2）。
    /// 返り値は該当画素の色（Color）です。
    /// </summary>
    private static Color ScreenColor(Texture2D image, Camera camera, Transform stage, Vector2 local)
    {
        Vector3 uv = camera.WorldToViewportPoint(stage.TransformPoint(new Vector3(local.x, local.y, 0)));
        return image.GetPixelBilinear(uv.x, uv.y);
    }

    /// <summary>
    /// 三つの色成分が許容差内かを確認します。引数は実測値、期待値（Color）、検査名（string）、許容差（float）。返り値はvoidです。
    /// </summary>
    private static void Compare(Color actual, Color expected, string name, float threshold)
    {
        if (Mathf.Max(Mathf.Abs(actual.r - expected.r), Mathf.Abs(actual.g - expected.g), Mathf.Abs(actual.b - expected.b)) > threshold)
            throw new InvalidOperationException(name + "の画素差が大きすぎます。実際 " + actual + "、期待 " + expected);
    }
}
