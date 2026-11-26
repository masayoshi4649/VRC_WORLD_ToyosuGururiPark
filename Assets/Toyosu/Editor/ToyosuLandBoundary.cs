using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>歩行域の外周と、上下の園路を隔てる擁壁・階段・芝法面の地山を生成します。</summary>
internal static class ToyosuLandBoundary
{
    internal const string ShaderName="豊洲/接近時の規制帯";
    internal const string BarrierName="陸側と園路の両端の境界";
    internal const string BandName="近接する境界の規制帯";
    internal const string EarthName="階段と芝法面を支える擁壁と地山";
    static readonly Vector3 Up=Vector3.up;

    /// <summary>
    /// 海側の辺を除き、陸側に沿う線と園路の南北の終端だけに物理壁と発光する格子を設けます。
    /// 引数は親（Transform）と時計回りの外周（Vector3[]）。返り値はありません（void）。
    /// </summary>
    internal static void Build(Transform parent,Vector3[] polygon)
    {
        var limits=new GameObject(BarrierName).transform;
        limits.SetParent(parent,false);
        var pattern=new ToyosuMesh();
        float travelled=0f;
        for(int i=0;i<polygon.Length;i++)
        {
            var a=polygon[i];var b=polygon[(i+1)%polygon.Length];
            // 笠石は実測護岸から陸側へ50cm。短い折れ点を含め、笠石に沿う全区間は空けます。
            const float coping=.50f;
            bool seaA=ToyosuWalkArea.QuayDistance(a)<coping, seaB=ToyosuWalkArea.QuayDistance(b)<coping;
            if(seaA && seaB) continue;
            if(seaA) a=LandEnd(a,b,coping);
            if(seaB) b=LandEnd(b,a,coping);
            var edge=b-a;float length=edge.magnitude;
            if(length<.001f)throw new InvalidOperationException("歩行境界の辺の長さがありません。");
            var go=new GameObject("境界 "+(i+1));
            go.transform.SetParent(limits,false);
            var start=seaA ? a : a-edge.normalized*.07f; var end=seaB ? b : b+edge.normalized*.07f;
            go.transform.SetPositionAndRotation((start+end)*.5f+Up*12f,Quaternion.LookRotation(edge));
            go.AddComponent<BoxCollider>().size=new Vector3(.12f,30f,Vector3.Distance(start,end));
            var face=Vector3.Cross(Up,edge/length);
            pattern.Quad(a-Up*3f,b-Up*3f,b+Up*27f,a+Up*27f,face,length,30f,travelled,-3f);
            travelled+=length;
        }
        var shader=Shader.Find(ShaderName);
        if(!shader)throw new InvalidOperationException("境界の規制帯を描くシェーダーがありません。");
        var mat=ToyosuWorld.Store(new Material(shader),"接近時に点る外周の規制帯");
        var band=pattern.Save(limits,BandName,mat).GetComponent<MeshRenderer>();
        band.receiveShadows=false;band.lightProbeUsage=LightProbeUsage.Off;band.reflectionProbeUsage=ReflectionProbeUsage.Off;
    }

    /// <summary>
    /// 横断境界の端が実測護岸の笠石と交わる位置を求め、海上に壁や光が張り出すのを防ぎます。
    /// 引数 sea・land（Vector3）は元の辺の両端、distance（float）は求める離岸距離です。返り値は陸側の交点（Vector3）です。
    /// </summary>
    static Vector3 LandEnd(Vector3 sea,Vector3 land,float distance)
    {
        for(int i=0;i<18;i++)
        {
            var mid=(sea+land)*.5f;
            if(ToyosuWalkArea.QuayDistance(mid)<distance) sea=mid; else land=mid;
        }
        return land;
    }

    // ----------------------------------------

    /// <summary>
    /// 二翼の一般階段・スロープと芝の近くにある面を選びます。
    /// 引数はワールド位置（Vector3）。返り値は地山に含むか（bool）です。
    /// </summary>
    static bool Wing(Vector3 point)
    {
        var south=point-new Vector3(7.5f,0f,-37.5f);
        var north=point-new Vector3(12.8f,0f,19.7f);
        float southRun=Vector3.Dot(south,ToyosuTentRoom.Along),southDepth=Vector3.Dot(south,ToyosuTentRoom.Inland);
        float northRun=north.x*.77f+north.z*.638f,northDepth=north.x*.638f-north.z*.77f;
        return (southRun>=-1.2f && southRun<84f && southDepth>=-2.1f && southDepth<=12f) ||
            (northRun>=-1.2f && northRun<84f && northDepth>=-2.1f && northDepth<=12f);
    }

    /// <summary>
    /// 同一稜線を共有する隣の面をミリメートル単位で探します。
    /// 引数はワールド座標（Vector3）です。返り値は量子化した位置（Vector3Int）です。
    /// </summary>
    static Vector3Int Key(Vector3 p)=>Vector3Int.RoundToInt(p*1000f);

    /// <summary>
    /// 表土の下面と、一面しか接していない稜線から海面下まで続く本体を組みます。
    /// 引数は出力先（Transform）、実際の支持面（Mesh）。返り値はありません（void）。
    /// </summary>
    internal static void Fill(Transform parent,Mesh floor)
    {
        var ground=new ToyosuMesh();
        var edges=new Dictionary<(Vector3Int,Vector3Int),(Vector3 a,Vector3 b,int count)>();

        /// <summary>
        /// 同じ高さで接合していない段鼻・法肩・背面の稜線を集計します。
        /// 引数は有向辺の両端（Vector3）。返り値はありません（void）。
        /// </summary>
        void Edge(Vector3 a,Vector3 b)
        {
            var ka=Key(a);var kb=Key(b);
            if(ka==kb)return;
            bool first=ka.x<kb.x || (ka.x==kb.x && (ka.y<kb.y || (ka.y==kb.y && ka.z<=kb.z)));
            var key=first?(ka,kb):(kb,ka);
            if(edges.TryGetValue(key,out var e))edges[key]=(e.a,e.b,e.count+1);
            else edges.Add(key,(a,b,1));
        }

        /// <summary>
        /// 地山の底と開口を支える鉛直面を、その上の実際の描画・歩行面から起こします。
        /// 引数は頂点配列（Vector3[]）、索引配列（int[]）、歩行域の外だけか（bool）。返り値はありません（void）。
        /// </summary>
        void Collect(Vector3[] vertices,int[] indices,bool outside)
        {
            for(int i=0;i<indices.Length;i+=3)
            {
                var a=vertices[indices[i]];var b=vertices[indices[i+1]];var c=vertices[indices[i+2]];
                var center=(a+b+c)/3f;
                if(!Wing(center) || (outside && ToyosuTerrace.Clearance(center)>=0f))continue;
                if(Vector3.Cross(b-a,c-a).y<.000002f)continue;
                Edge(a,b);Edge(b,c);Edge(c,a);
                a.y=b.y=c.y=-.65f;
                ground.Quad(a,b,c,c,Up);
            }
        }

        /// <summary>
        /// 同じ高さに隣の面がない土台の四周を閉じ、化粧の石面の直裏に据えます。
        /// 引数はありません。返り値はありません（void）。
        /// </summary>
        void Close()
        {
            foreach(var e in edges.Values)
            {
                if(e.count!=1)continue;
                var outward=Vector3.Cross(e.b-e.a,Up).normalized;
                if(outward.sqrMagnitude<.5f)continue;
                var a=e.a-outward*.006f;var b=e.b-outward*.006f;
                var lowerA=new Vector3(a.x,-.65f,a.z);var lowerB=new Vector3(b.x,-.65f,b.z);
                ground.Quad(lowerA,lowerB,b,a,outward);
            }
            edges.Clear();
        }

        // ----------------------------------------
        Collect(floor.vertices,floor.triangles,false);
        Close();
        var masonry=ToyosuWorld.SurfaceMaterial("護岸の石");
        ground.Save(parent,EarthName,masonry,true);
        ground=new ToyosuMesh();
        foreach(var part in ToyosuGarden.WalkingSurfaces())
            if(part.name=="法面と広場の芝" || part.name=="翼端の一般階段・スロープ・縁石")
            {
                var mesh=part.sharedMesh;var vertices=mesh.vertices;var indices=mesh.triangles;var terrain=new List<int>();
                for(int i=0;i<indices.Length;i+=3)
                    if(ToyosuGarden.Supports(part.name,vertices[indices[i]],vertices[indices[i+1]],vertices[indices[i+2]]))
                    {terrain.Add(indices[i]);terrain.Add(indices[i+1]);terrain.Add(indices[i+2]);}
                Collect(vertices,terrain.ToArray(),true);
            }
        Close();
        ground.Save(parent,"南北の翼に続く地山",masonry);
    }
}
