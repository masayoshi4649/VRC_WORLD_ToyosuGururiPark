using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// <summary>走行動画13分26秒から14分19秒の海側の木卓列だけを、幕を外した角柱と折り畳み桟に合わせます。</summary>
internal static class ToyosuPicnicCanopies
{
    const string FrameName="海側の木卓に立つ白い折畳み天幕の骨組み";
    static readonly Vector3 Along=ToyosuTentRoom.Along;
    static readonly Vector3 Inland=ToyosuTentRoom.Inland;
    static readonly Vector3 Up=Vector3.up;

    /// <summary>
    /// 上段通路の海側の木卓列にあり、先端の談話室を外れた卓を選びます。
    /// 引数は卓の中心（Vector3）。返り値は映像で幕を外している列に属するか（bool）です。
    /// </summary>
    internal static bool InOpenRow(Vector3 center)
    {
        var delta=center-ToyosuTentRoom.Origin;
        float s=Vector3.Dot(delta,Along),d=Vector3.Dot(delta,Inland);
        return s>48.25f && s<125f && d>26f && d<32f;
    }

    /// <summary>
    /// 該当する十一卓の既存の布とアーチ材を外し、四脚、角の留め具、側面のパンタグラフと頂部の支えを組みます。
    /// 引数は公園の親（Transform）と対象卓の座板中心（List&lt;Vector3&gt;）。返り値はありません（void）。
    /// </summary>
    internal static void Build(Transform root,List<Vector3> centers)
    {
        if(centers.Count!=11)throw new InvalidDataException("現地の海側列に該当する十一卓を特定できません。");
        foreach(var name in new[]{"日よけの織布","手すり・灯柱・点状ブロック"})
        {
            var filter=root.GetComponentsInChildren<MeshFilter>().Single(m=>m.name==name);
            var source=filter.sharedMesh;
            var points=source.vertices;var indices=source.triangles;var kept=new List<int>(indices.Length);
            for(int i=0;i<indices.Length;i+=3)
            {
                var p=filter.transform.TransformPoint((points[indices[i]]+points[indices[i+1]]+points[indices[i+2]])/3f);
                if(centers.Any(center=>OnCanopy(p,center)))continue;
                kept.Add(indices[i]);kept.Add(indices[i+1]);kept.Add(indices[i+2]);
            }
            if(kept.Count==0 || kept.Count==indices.Length)throw new InvalidDataException(name+"の部分交換に失敗しました。");
            var changed=Object.Instantiate(source);
            changed.SetTriangles(kept,0);
            filter.sharedMesh=ToyosuWorld.Store(changed,"走行日の海側列を除いた"+name);
        }

        // ----------------------------------------
        var beams=new ToyosuMesh();
        foreach(var seat in centers)
        {
            var center=seat-Up*.44f;
            var corners=new[]{center-Along*1.62f-Inland*1.62f,center+Along*1.62f-Inland*1.62f,
                center+Along*1.62f+Inland*1.62f,center-Along*1.62f+Inland*1.62f};
            for(int i=0;i<4;i++)
            {
                var a=corners[i];var b=corners[(i+1)%4];
                var foot=a;
                if(Physics.Raycast(a+Up*.44f,-Up,out var ground,.95f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                    foot.y=ground.point.y;
                Beam(beams,foot,a+Up*2.20f,.020f,.020f);
                beams.Box(foot+Up*.009f,Along*.054f,Up*.009f,Inland*.053f);
                beams.Box(a+Up*1.87f,Along*.028f,Up*.038f,Inland*.028f);
                beams.Box(a+Up*2.18f,Along*.030f,Up*.033f,Inland*.030f);
                for(int bay=0;bay<3;bay++)
                {
                    var first=Vector3.Lerp(a,b,bay/3f);var last=Vector3.Lerp(a,b,(bay+1)/3f);
                    Beam(beams,first+Up*1.88f,last+Up*2.15f,.009f,.015f);
                    Beam(beams,first+Up*2.15f,last+Up*1.88f,.009f,.015f);
                }
                var shoulder=Vector3.Lerp(a,center,.62f)+Up*2.71f;
                Beam(beams,a+Up*2.18f,shoulder,.015f,.021f);
                Beam(beams,shoulder,center+Up*2.98f,.014f,.020f);
                Beam(beams,Vector3.Lerp(a,center,.28f)+Up*2.04f,shoulder,.009f,.015f);
            }
            beams.Box(center+Up*2.95f,Along*.041f,Up*.051f,Inland*.041f);
        }
        var material=new Material(ToyosuWorld.SurfaceMaterial("塗装鋼の柵"));
        material.SetColor("_Color",new Color(.90f,.91f,.89f));
        beams.Save(root,FrameName,ToyosuWorld.Store(material,"折畳み天幕の白い角材"),true);
    }

    /// <summary>
    /// 元の天幕一張の脚と屋根に該当する座標だけを選びます。
    /// 引数は面の中心と対象卓の座板中央（Vector3）。返り値は交換範囲内か（bool）です。
    /// </summary>
    static bool OnCanopy(Vector3 p,Vector3 center)
    {
        var delta=p-center;
        return p.y>center.y-.52f && p.y<center.y+2.44f &&
            Mathf.Abs(Vector3.Dot(delta,Along))<2.17f && Mathf.Abs(Vector3.Dot(delta,Inland))<2.16f;
    }

    /// <summary>
    /// 両端に合わせた中実の角材を、斜め材と垂直材に共通の寸法で張ります。
    /// 引数は部材（ToyosuMesh）、両端（Vector3）、断面の半幅と半厚（float）。返り値はありません（void）。
    /// </summary>
    static void Beam(ToyosuMesh parts,Vector3 a,Vector3 b,float width,float thick)
    {
        var shaft=b-a;
        var side=Vector3.Cross(shaft,Mathf.Abs(shaft.normalized.y)>.94f ? Inland : Up).normalized;
        var normal=Vector3.Cross(side,shaft).normalized;
        parts.Box((a+b)*.5f,side*width,normal*thick,shaft*.5f);
    }

    /// <summary>
    /// 各卓の真上と左右に布が残らず、奥の別の列には元の天幕の描画面があることを確認します。
    /// 引数は該当卓の座板中央（List&lt;Vector3&gt;）です。返り値はありません（void）。
    /// </summary>
    internal static void Verify(List<Vector3> centers)
    {
        var frame=GameObject.Find(FrameName);
        var cloth=Object.FindObjectsOfType<MeshFilter>().Single(m=>m.name=="日よけの織布");
        if(!frame || !frame.GetComponent<MeshCollider>() || !cloth.GetComponent<Renderer>().enabled)
            throw new InvalidDataException("海側の角柱または別区画の日よけがありません。");
        if(centers.Count!=11)throw new InvalidDataException("海側の折畳み骨組みの卓数が一致しません。");
        var collider=frame.GetComponent<MeshCollider>();
        foreach(var seat in centers)
        {
            if(!collider.Raycast(new Ray(seat+Up*3.1f,-Up),out var top,1f) ||
                Mathf.Abs(top.point.y-seat.y-2.56f)>.09f)
                throw new InvalidDataException("白い骨組みの頂部が木卓の中央にありません。");
            foreach(int side in new[]{-1,1})
            {
                var origin=seat+Along*(side*1.62f)+Inland*1.62f+Up*2.5f;
                if(!collider.Raycast(new Ray(origin,-Up),out var post,1.1f))
                    throw new InvalidDataException("天幕の角の脚と接合金具が途切れています。");
            }
        }
        var mesh=cloth.sharedMesh;var vertices=mesh.vertices;var indices=mesh.triangles;
        if(indices.Length==0)throw new InvalidDataException("別区画の日よけまで外れています。");
        for(int i=0;i<indices.Length;i+=3)
        {
            var p=cloth.transform.TransformPoint((vertices[indices[i]]+vertices[indices[i+1]]+vertices[indices[i+2]])/3f);
            if(InOpenRow(p))throw new InvalidDataException("海側の木卓上に布の破片が残っています。");
        }
    }
}
