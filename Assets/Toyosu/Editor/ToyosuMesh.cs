using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>同じ表面材の部材を一枚のメッシュにまとめ、メートル単位のUV座標を割り当てます。</summary>
internal sealed class ToyosuMesh
{
    readonly List<Vector3> vertices = new List<Vector3>();
    readonly List<Vector3> normals = new List<Vector3>();
    readonly List<Vector2> uv = new List<Vector2>();
    readonly List<int> indices = new List<int>();

    /// <summary>
    /// 指定した外向きに四角形を張ります。
    /// 引数は四隅と外向き（Vector3）、模様の幅と奥行き、起点（float、m）。
    /// 返り値はありません。
    /// </summary>
    internal void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 outward,
        float u = 0, float v = 0, float u0 = 0, float v0 = 0)
    {
        var cross = Vector3.Cross(b - a, c - a);
        if (cross.sqrMagnitude < 1e-12f) return;
        bool reverse = Vector3.Dot(cross, outward) < 0;
        var normal = reverse ? -cross.normalized : cross.normalized;
        int start = vertices.Count;
        vertices.AddRange(new[] { a,b,c,d });
        normals.AddRange(new[] { normal,normal,normal,normal });
        u = u == 0 ? Vector3.Distance(a,b) : u;
        v = v == 0 ? Vector3.Distance(a,d) : v;
        uv.AddRange(new[] { new Vector2(u0,v0),new Vector2(u0+u,v0),
            new Vector2(u0+u,v0+v),new Vector2(u0,v0+v) });
        foreach (int i in (reverse ? Reverse : Forward)) indices.Add(start+i);
    }

    static readonly int[] Forward = {0,1,2,0,2,3};
    static readonly int[] Reverse = {0,2,1,0,3,2};

    // ----------------------------------------

    /// <summary>
    /// 測量済みの索引付き地盤を、法線と共有頂点を保持したまま同一の歩行床へ追加します。
    /// 引数は測地原点を共有するメッシュ（Mesh）です。返り値はありません。
    /// </summary>
    internal void Append(Mesh source)
    {
        int start=vertices.Count;
        vertices.AddRange(source.vertices);normals.AddRange(source.normals);uv.AddRange(source.uv);
        foreach(int index in source.triangles)indices.Add(start+index);
    }

    /// <summary>
    /// 直方体の六面を部材に加えます。
    /// 引数は中心と直交する三方向の半幅（Vector3）。
    /// 返り値はありません。
    /// </summary>
    internal void Box(Vector3 p, Vector3 x, Vector3 y, Vector3 z)
    {
        Quad(p-x+y-z,p+x+y-z,p+x+y+z,p-x+y+z,y);
        Quad(p-x-y-z,p+x-y-z,p+x-y+z,p-x-y+z,-y);
        Quad(p-x-y-z,p+x-y-z,p+x+y-z,p-x+y-z,-z);
        Quad(p-x-y+z,p+x-y+z,p+x+y+z,p-x+y+z,z);
        Quad(p-x-y-z,p-x-y+z,p-x+y+z,p-x+y-z,-x);
        Quad(p+x-y-z,p+x-y+z,p+x+y+z,p+x+y-z,x);
    }

    // ----------------------------------------

    /// <summary>
    /// 短い円筒を生成します。
    /// 引数は端点（Vector3）、半径（float、m）、周方向の分割数（int）。
    /// 返り値はありません。
    /// </summary>
    internal void Tube(Vector3 a, Vector3 b, float radius, int sides = 10)
    {
        var axis = (b-a).normalized;
        var cross = Vector3.Cross(axis, Mathf.Abs(axis.y) > .9f ? Vector3.right : Vector3.up).normalized;
        var tangent = Vector3.Cross(axis, cross);
        for (int i=0; i<sides; i++)
        {
            float t = i*2*Mathf.PI/sides, end = (i+1)*2*Mathf.PI/sides;
            var r = radius*(Mathf.Cos(t)*cross + Mathf.Sin(t)*tangent);
            var s = radius*(Mathf.Cos(end)*cross + Mathf.Sin(end)*tangent);
            Quad(a+r,b+r,b+s,a+s,r+s);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 描画・衝突用のネイティブメッシュを保存し、シーンに配置します。
    /// 引数は親（Transform）、名前（string）、描画材（Material、空なら衝突専用）、衝突の有無（bool）。
    /// 返り値は生成物（GameObject）、空メッシュの場合は null。
    /// </summary>
    internal GameObject Save(Transform parent, string name, Material material, bool collide = false)
    {
        if (vertices.Count == 0) return null;
        var mesh = new Mesh { name=name, indexFormat=vertices.Count>65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetUVs(0,uv);
        mesh.SetTriangles(indices,0);
        mesh.RecalculateBounds();
        mesh = ToyosuWorld.Store(mesh,name);
        var go = new GameObject(name);
        go.transform.SetParent(parent,false);
        if (material != null)
        {
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            var renderer=go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial=material;
            renderer.shadowCastingMode=ShadowCastingMode.Off;
        }
        if (collide) go.AddComponent<MeshCollider>().sharedMesh=mesh;
        return go;
    }
}
