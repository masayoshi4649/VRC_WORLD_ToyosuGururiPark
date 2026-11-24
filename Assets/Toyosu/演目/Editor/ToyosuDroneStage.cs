using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

/// <summary>豊洲ぐるり公園とレインボーブリッジの間に、枠のない動画の表示面を配置します。</summary>
public static class ToyosuDroneStage
{
    private const string Folder = "Assets/Toyosu/演目/";
    private static readonly Vector2 OriginalSize = new Vector2(208, 117);
    private const float Magnification = 1.5f;
    public static readonly Vector3 Center = new Vector3(-485, 222, -292);

    private static readonly Quaternion StandardRotation=Quaternion.LookRotation(new Vector3(Center.x,0,Center.z));
    private const float DistantScale=1800f/312f;

    /// <summary>
    /// 近景の映像中心と同じ方位に、水平距離1,100m、中心高度844mの遠方画面を置きます。
    /// 引数はありません。返り値（Pose）は元の動画と縦横比を共有する遠方表示面の位置と回転です。
    /// </summary>
    private static Pose DistantPose()
    {
        var rect=ContentRect(16f/9);
        var offset=new Vector3(rect.center.x,rect.center.y,0);
        var direction=Vector3.ProjectOnPlane(Center+StandardRotation*offset,Vector3.up).normalized;
        var rotation=Quaternion.LookRotation(direction*Mathf.Cos(17f*Mathf.Deg2Rad)+Vector3.up*Mathf.Sin(17f*Mathf.Deg2Rad));
        return new Pose(direction*1100f+Vector3.up*844f-rotation*(offset*DistantScale),rotation);
    }

    /// <summary>
    /// 屋外プレイヤーへ標準と遠方の両方の実寸姿勢を登録します。引数 control（ToyosuVideoController）は屋外装置です。返り値はvoidです。
    /// </summary>
    public static void Configure(ToyosuVideoController control)
    {
        var far=DistantPose();
        control.standardPosition=Center; control.standardRotation=StandardRotation;
        control.distantPosition=far.position; control.distantRotation=far.rotation; control.distantScale=DistantScale;
    }

    /// <summary>
    /// 各動画が旧表示面に収まった際の左上を固定し、拡大後の表示範囲を求めます。
    /// 引数 aspect（float）は動画の横幅を高さで割った値です。返り値は表示面の局所座標での矩形（Rect、メートル）です。
    /// </summary>
    public static Rect ContentRect(float aspect)
    {
        float width = Mathf.Min(OriginalSize.x, OriginalSize.y * aspect);
        float height = width / aspect;
        return new Rect(-width * .5f, height * (.5f - Magnification), width * Magnification, height * Magnification);
    }

    // ----------------------------------------

    /// <summary>
    /// 動画再生装置が制御する表示面を生成し、両眼から同じ方位・高さに見えるよう配置します。
    /// 引数 root（Transform）は公園の地理原点です。返り値は動画入力と水面反射を共用する MeshRenderer です。
    /// </summary>
    public static MeshRenderer Build(Transform root)
    {
        Shader shader = AssetDatabase.LoadAssetAtPath<Shader>(Folder + "湾上の映像.shader");
        if (!shader) throw new InvalidOperationException("湾上の映像シェーダーを読み込めません。");
        var material = new Material(shader);
        material.SetVector("_DisplaySize", new Vector4(OriginalSize.x, OriginalSize.y, 0, 0));
        material.SetFloat("_Magnification", Magnification);
        material = Store(material, "橋の手前の映像.mat");
        var mesh = new Mesh
        {
            vertices = new[]
            {
                new Vector3(-.5f,-.5f,0), new Vector3(.5f,-.5f,0),
                new Vector3(.5f,.5f,0), new Vector3(-.5f,.5f,0)
            },
            uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up },
            triangles = new[] { 0, 1, 2, 0, 2, 3 }
        };
        // 映像はシェーダーで実寸にし、水面の下に同じ高さの虚像を作ります。
        Rect largest = ContentRect(OriginalSize.x / OriginalSize.y);
        var bounds = new Bounds(new Vector3(largest.center.x, largest.center.y, 0), largest.size);
        // 実像と海面反射を両モードのローカル空間で囲み、視錐台カリングによる消失を防ぎます。
        var far=DistantPose();
        foreach (var matrix in new[]{Matrix4x4.TRS(Center,StandardRotation,Vector3.one),
                                    Matrix4x4.TRS(far.position,far.rotation,Vector3.one*DistantScale)})
        {
            var inverse=matrix.inverse;
            foreach (float horizontal in new[]{-.55f,.55f})
            foreach (float vertical in new[]{-.61f,.61f})
            {
                var local=new Vector3(largest.center.x+horizontal*largest.width,largest.center.y+vertical*largest.height,0);
                var reflected=matrix.MultiplyPoint3x4(local); reflected.y=-reflected.y;
                bounds.Encapsulate(local); bounds.Encapsulate(inverse.MultiplyPoint3x4(reflected));
            }
        }
        bounds.Expand(8f);
        mesh.bounds = bounds;
        mesh = Store(mesh, "空と波の映像面.asset");

        var stage = new GameObject("公園とレインボーブリッジの間の映像", typeof(MeshFilter), typeof(MeshRenderer));
        stage.transform.SetParent(root, false);
        stage.transform.localPosition = Center;
        stage.transform.localRotation = StandardRotation;
        stage.GetComponent<MeshFilter>().sharedMesh = mesh;
        var screen = stage.GetComponent<MeshRenderer>();
        screen.sharedMaterial = material;
        screen.shadowCastingMode = ShadowCastingMode.Off;
        screen.receiveShadows = false;
        screen.lightProbeUsage = LightProbeUsage.Off;
        screen.reflectionProbeUsage = ReflectionProbeUsage.Off;
        screen.allowOcclusionWhenDynamic = false;
        return screen;
    }

    // ----------------------------------------

    /// <summary>
    /// シーンを作り直した際に既存の材質・メッシュへの参照を保ち、演目フォルダーに保存します。
    /// 引数 source（T）は新しい内容、file（string）は拡張子付きの名前です。返り値は保存済みのアセット（T）です。
    /// </summary>
    private static T Store<T>(T source, string file) where T : Object
    {
        string path = Folder + file;
        source.name = System.IO.Path.GetFileNameWithoutExtension(file);
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (!asset)
        {
            AssetDatabase.CreateAsset(source, path);
            return source;
        }
        EditorUtility.CopySerialized(source, asset);
        EditorUtility.SetDirty(asset);
        Object.DestroyImmediate(source);
        return asset;
    }
}
