using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using VRC.SDK3.Components;
using VRC.Udon;

/// <summary>サイタブリアの木テラスにある丸卓と可動椅子の座板から、向かい合う個別の着席位置を構築します。</summary>
internal static class ToyosuCafeSeats
{
    internal const string Prefix = "サイタブリアのテラス椅子 ";
    private const string Furniture = "沿岸の足場・サイタブリアの白い丸卓と独立椅子";
    private const string Deck = "沿岸の足場・サイタブリアのテラスと階段";

    /// <summary>
    /// 写真と測量を合わせた家具模型の水平面から、9枚の丸天板の中心と18脚の座面中心を取り出します。
    /// 引数は家具（MeshFilter）、出力する丸卓中心・座面（List&lt;Vector3&gt;）。返り値はありません（void）。
    /// </summary>
    private static void Surfaces(MeshFilter furniture,List<Vector3> tables,List<Vector3> chairs)
    {
        var mesh=furniture.sharedMesh;
        var v=mesh.vertices;
        var index=mesh.triangles;
        var halves=new List<Vector3>();
        for (int i=0;i<index.Length;i+=3)
        {
            var a=v[index[i]];
            var b=v[index[i+1]];
            var c=v[index[i+2]];
            var normal=Vector3.Cross(b-a,c-a);
            if (Mathf.Abs(normal.x)+Mathf.Abs(normal.z)>.001f || normal.y<=0) continue;
            if (Mathf.Abs(a.y-7.31f)<.007f && Mathf.Abs(normal.y-.09245f)<.002f)
            {
                var center=furniture.transform.TransformPoint(a);
                if (!tables.Any(p=>Vector3.Distance(p,center)<.015f)) tables.Add(center);
            }
            if (Mathf.Abs(a.y-7.0425f)<.008f && Mathf.Abs(normal.y-.144f)<.002f)
                halves.Add(furniture.transform.TransformPoint((a+b+c)/3f));
        }
        if (tables.Count!=9 || halves.Count!=36)
            throw new InvalidDataException($"サイタブリアの実際の丸卓は{tables.Count}卓、座板上面は{halves.Count}枚の三角形です。");
        for (int i=0;i<halves.Count;i+=2) chairs.Add((halves[i]+halves[i+1])*.5f);
    }

    // ----------------------------------------

    /// <summary>
    /// テラスの縁、ほかの椅子、卓を避けて安全に立てる最寄りの離席位置を計算します。
    /// 引数は座面・向き（Vector3）、テラス床（Collider）、家具ごとの座・卓位置（List&lt;Vector3&gt;）。
    /// 返り値は床から少し浮かせた離席基準点（Vector3）です。
    /// </summary>
    private static Vector3 Exit(Vector3 seat,Vector3 facing,Collider deck,List<Vector3> chairs,List<Vector3> tables)
    {
        var side=Vector3.Cross(Vector3.up,facing);
        foreach (var offset in new[] { -facing*.68f, -facing*.52f+side*.43f, -facing*.52f-side*.43f,
            side*.65f, -side*.65f, -facing*.73f+side*.55f, -facing*.73f-side*.55f })
        {
            var point=seat+offset;
            if (chairs.Any(c=>Vector3.ProjectOnPlane(c-point,Vector3.up).sqrMagnitude<.48f*.48f) ||
                tables.Any(c=>Vector3.ProjectOnPlane(c-point,Vector3.up).sqrMagnitude<.72f*.72f)) continue;
            if (!deck.Raycast(new Ray(point+Vector3.up*.24f,Vector3.down),out var center,1.4f)) continue;
            bool inside=true;
            foreach (var edge in new[] { side, -side, facing, -facing })
                if (!deck.Raycast(new Ray(point+edge*.27f+Vector3.up*.24f,Vector3.down),out var near,1.4f)
                    || Mathf.Abs(near.point.y-center.point.y)>.055f) inside=false;
            if (inside) return center.point+Vector3.up*.042f;
        }
        throw new InvalidDataException("ほかの椅子とデッキの縁の間に離席できません。"+seat);
    }

    /// <summary>
    /// 実際の座面に公園共通の体格補正付きステーションを取り付け、卓を向かせます。
    /// 引数はシーンの生成先（Transform）と沿岸の模型（GameObject）。返り値はありません（void）。
    /// </summary>
    internal static void Build(Transform parent,GameObject model)
    {
        var furniture=model.GetComponentsInChildren<MeshFilter>().Single(part=>part.name==Furniture);
        var deck=model.GetComponentsInChildren<MeshCollider>().Single(part=>part.name==Deck);
        var tables=new List<Vector3>();
        var chairs=new List<Vector3>();
        Surfaces(furniture,tables,chairs);
        Physics.SyncTransforms();
        var group=new GameObject("サイタブリアのテラスの着席操作").transform;
        group.SetParent(parent,false);
        for (int i=0;i<chairs.Count;i++)
        {
            var chair=chairs[i];
            var table=tables.OrderBy(t=>Vector3.ProjectOnPlane(t-chair,Vector3.up).sqrMagnitude).First();
            var forward=Vector3.ProjectOnPlane(table-chair,Vector3.up).normalized;
            var exit=Exit(chair,forward,deck,chairs,tables);
            string label=Prefix+(i+1).ToString("00");
            ToyosuTerrace.Seat(group,label,chair,forward,chair.y-exit.y+.042f,true,true);
            var station=group.GetChild(group.childCount-1).GetComponent<VRCStation>();
            station.stationExitPlayerLocation.position=exit;
            station.GetComponent<UdonBehaviour>().interactText="椅子に座る";
            var trigger=station.GetComponent<BoxCollider>();
            trigger.size=new Vector3(.43f,.37f,.34f);
        }
    }

    /// <summary>
    /// 保存済みの全18席について座面と卓の幾何、向き、個別の選択表示、離席先とデッキの余白を照合します。
    /// 引数はテラスのステーション本体（Transform[]）。返り値はありません（void）。
    /// </summary>
    internal static void Verify(Transform[] stations)
    {
        if (stations.Length!=18) throw new InvalidDataException($"サイタブリアの着席位置が{stations.Length}席です。");
        var furniture=GameObject.Find(Furniture).GetComponent<MeshFilter>();
        var deck=GameObject.Find(Deck).GetComponent<MeshCollider>();
        var tables=new List<Vector3>();
        var chairs=new List<Vector3>();
        Surfaces(furniture,tables,chairs);
        Physics.SyncTransforms();
        foreach (var seat in stations)
        {
            var chair=chairs.OrderBy(p=>Vector3.SqrMagnitude(p-seat.position)).First();
            var table=tables.OrderBy(p=>Vector3.ProjectOnPlane(p-chair,Vector3.up).sqrMagnitude).First();
            var direction=Vector3.ProjectOnPlane(table-chair,Vector3.up);
            var exit=Exit(chair,direction.normalized,deck,chairs,tables);
            if (Vector3.Distance(chair,seat.position)>.012f || Mathf.Abs(direction.magnitude-.66f)>.014f ||
                Vector3.Angle(direction,seat.forward)>.18f || seat.GetComponent<UdonBehaviour>().interactText!="椅子に座る" ||
                Vector3.Distance(seat.GetComponent<VRCStation>().stationExitPlayerLocation.position,exit)>.015f)
                throw new InvalidDataException(seat.name+" の座面・卓への向き・テラス上の離席位置を確認できません。");
        }
    }
}
