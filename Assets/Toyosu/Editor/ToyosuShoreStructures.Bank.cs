using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

internal static partial class ToyosuShoreStructures
{
    /// <summary>
    /// 芝の法尻に沿う縁石を置き、坂と横断階段の接続辺は開けたままにします。
    /// 引数は区画列（Parts[]）、地表を構成する元の衝突面（MeshCollider[]）です。返り値はありません（void）。
    /// </summary>
    static void ToeKerbs(Parts[] sections,MeshCollider[] terrain)
    {
        // 平坦な桟橋下、直立した壁、上下をつなぐ踊り場には横断材を置きません。
        foreach (var span in new[]{new[]{148f,251f,9.8f},new[]{276f,784f,10.02f},new[]{825f,1229f,10.42f},
            new[]{1251f,1278f,26.26f},new[]{1331f,1536f,26.54f},new[]{1730f,1862f,48.10f}})
        {
            int count=Mathf.CeilToInt((span[1]-span[0])/1.85f);
            for(int i=0;i<count;i++)
            {
                float a=Mathf.Lerp(span[0],span[1],(float)i/count)+.009f;
                float b=Mathf.Lerp(span[0],span[1],(float)(i+1)/count)-.009f,mid=(a+b)*.5f;
                if(Ramps.Any(r=>Mathf.Abs(mid-r[0]+Mathf.Sign(r[2]-r[0])*1.8f)<4.6f) ||
                   Flights.Any(f=>Mathf.Abs(mid-f[0])<f[1]*.5f+1.1f))continue;
                Vector3 p=Point(a,BenchKerbDepth(a,span[2]),0),q=Point(b,BenchKerbDepth(b,span[2]),0);
                if(!FloorAt(terrain,p,out float h) || !FloorAt(terrain,q,out float j) ||
                    h>2.38f || j>2.38f || Mathf.Abs(h-j)>.25f)continue;
                var block=Section(sections,mid).Concrete;
                var off=Inland*.16f;
                p.y=h+.095f;
                q.y=j+.095f;
                block.Quad(p,q,q+off,p+off,Up);
                block.Quad(p-Up*.18f,q-Up*.18f,q,p,-Inland);
                block.Quad(p,p+off,p+off-Up*.18f,p-Up*.18f,-Along);
                block.Quad(q,q-Up*.18f,q+off-Up*.18f,q+off,Along);
            }
        }
    }

    /// <summary>
    /// 護岸の腰掛けに続く石舗装を前側からまたがずに通れるよう、所在を確認した列では縁石を座面の後ろに通します。
    /// 引数は沿岸距離と通常の縁石の奥行（float）。返り値は写真の芝際に合わせた陸向き距離（float）です。
    /// </summary>
    static float BenchKerbDepth(float station,float baseline)
    {
        float result=baseline;
        foreach(var site in ToyosuPromenadeFixtures.BenchSites)
        {
            if(site.Length!=2)continue;
            float weight=1f-Mathf.SmoothStep(0,1,Mathf.InverseLerp(3.15f,5.1f,Mathf.Abs(site[0]-station)));
            result=Mathf.Max(result,Mathf.Lerp(baseline,site[1]+.36f,weight));
        }
        return result;
    }

    /// <summary>
    /// 主要な歩行地形に限定して足元を計り、橋の屋根や園灯を除きます。
    /// 引数は地表（MeshCollider[]）、平面位置（Vector3）、取得する標高（out float）。返り値は測定できたか（bool）です。
    /// </summary>
    static bool FloorAt(MeshCollider[] floors,Vector3 position,out float height)
    {
        var ray=new Ray(new Vector3(position.x,12f,position.z),Vector3.down);
        height=float.NegativeInfinity;
        foreach(var mesh in floors)
            if(mesh.bounds.IntersectRay(ray) && mesh.Raycast(ray,out var hit,14f) && hit.normal.y>.05f)
                height=Mathf.Max(hit.point.y,height);
        return !float.IsNegativeInfinity(height);
    }

    /// <summary>
    /// 開いた地表端の向きと反対側の地盤高を調べ、継目や天端から背景が透ける開口を閉じます。
    /// 引数は公園の親（Transform）と区画列（Parts[]）です。返り値はありません（void）。
    /// </summary>
    static void EmbankmentEdges(Transform root,Parts[] sections)
    {
        var floors=root.GetComponentsInChildren<MeshCollider>().Where(c=>c.name.StartsWith("北東護岸の地表・",
            StringComparison.Ordinal) || c.name=="富士見橋手前までの実測地盤" || c.name=="赤枠内の歩行面" ||
            c.name=="先端の両翼と護岸を結ぶ歩行面").ToArray();
        var measured=root.GetComponentsInChildren<MeshFilter>().Where(c=>c.name.StartsWith("北東護岸の地表・",
            StringComparison.Ordinal) || c.name==ToyosuShoreImporter.Ground || c.name=="法面と広場の芝").ToArray();
        var edges=new Dictionary<(Vector3Int,Vector3Int),(Vector3 a,Vector3 b,int n)>();
        foreach(var surface in measured)
        {
            var mesh=surface.sharedMesh;
            var v=mesh.vertices;
            var tri=mesh.triangles;
            for(int i=0;i<v.Length;i++)v[i]=surface.transform.TransformPoint(v[i]);
            for(int i=0;i<tri.Length;i+=3)
            {
                var a=v[tri[i]];var b=v[tri[i+1]];var c=v[tri[i+2]];
                if(Vector3.Cross(b-a,c-a).y<=.000004f)continue;
                Edge(a,b);Edge(b,c);Edge(c,a);
            }
        }

        // ----------------------------------------
        foreach(var edge in edges.Values)
        {
            if(edge.n!=1)continue;
            Vector3 a=edge.a,b=edge.b,mid=(a+b)*.5f;
            if(mid.y<1.3f || mid.y>7.2f || ToyosuWalkArea.QuayDistance(mid)<.38f)continue;
            var outer=Vector3.Cross(b-a,Up).normalized;
            if(outer.sqrMagnitude<.8f)continue;
            bool near=FloorAt(floors,mid+outer*.09f,out float below);
            if(near && mid.y-below<.095f)continue;
            float bed=near ? Mathf.Max(.82f,below-.11f) : .82f;
            if(bed>=Mathf.Min(a.y,b.y)-.055f)continue;
            var section=Section(sections,Vector3.Dot(mid-ToyosuWalkArea.NorthQuay[0],Along));
            Wall(section.Earth,a-outer*.008f,b-outer*.008f,outer,bed);
        }
        AddEarthBase(sections);
        ToeKerbs(sections,floors);
        var plantings=JObject.Parse(File.ReadAllText("Survey/護岸の低木.json"))["低木"].ToObject<float[][]>();
        foreach(var plant in plantings)
        {
            Vector3 a=Point(plant[0],plant[1],0),b=Point(plant[2],plant[3],0);
            if(!FloorAt(floors,a,out a.y) || !FloorAt(floors,b,out b.y))continue;
            Bush(Section(sections,plant[0]),a,b,plant[4],plant[5]);
        }

        /// <summary>
        /// 頂点のミリ差を吸収し、同じ位置・標高で二枚の地面が接する辺を除外します。
        /// 引数は辺の両端（Vector3）です。返り値はありません（void）。
        /// </summary>
        void Edge(Vector3 a,Vector3 b)
        {
            Vector3Int ka=Vector3Int.RoundToInt(a*450),kb=Vector3Int.RoundToInt(b*450);
            if(ka==kb)return;
            bool forward=ka.x<kb.x || (ka.x==kb.x && (ka.z<kb.z || (ka.z==kb.z && ka.y<kb.y)));
            var key=forward ? (ka,kb) : (kb,ka);
            if(edges.TryGetValue(key,out var e))edges[key]=(e.a,e.b,e.n+1);
            else edges.Add(key,(a,b,1));
        }
    }

    /// <summary>
    /// 地表片の下に、護岸の内側だけを覆う連続した下地を張ります。凹んだ外周は横断線で分割します。
    /// 引数は区画列（Parts[]）です。返り値はありません（void）。
    /// </summary>
    static void AddEarthBase(Parts[] sections)
    {
        var ring=ToyosuWalkArea.Boundary;
        var levels=ring.Select(p=>p.z).Distinct().OrderBy(z=>z).ToArray();
        for(int j=1;j<levels.Length;j++)
        {
            float lo=levels[j-1],hi=levels[j],mid=(lo+hi)*.5f;
            if(hi-lo<.0003f)continue;
            var cut=new List<(float lower,float upper)>();
            for(int i=0;i<ring.Length;i++)
            {
                var a=ring[i];var b=ring[(i+1)%ring.Length];
                if((a.z>mid)==(b.z>mid))continue;
                float m=(b.x-a.x)/(b.z-a.z);
                cut.Add((a.x+(lo-a.z)*m,a.x+(hi-a.z)*m));
            }
            cut.Sort((a,b)=>(a.lower+a.upper).CompareTo(b.lower+b.upper));
            for(int i=0;i+1<cut.Count;i+=2)
            {
                var p=new Vector3(cut[i].lower,.82f,lo);
                var q=new Vector3(cut[i+1].lower,.82f,lo);
                var r=new Vector3(cut[i+1].upper,.82f,hi);
                var s=new Vector3(cut[i].upper,.82f,hi);
                var earth=Section(sections,Vector3.Dot((p+q+r+s)*.25f-ToyosuWalkArea.NorthQuay[0],Along)).Earth;
                // 扇の端の幅がゼロの場合にも、面積のある半分を始めの三頂点にします。
                if((p-q).sqrMagnitude<.0001f)earth.Quad(r,s,p,p,Up);
                else earth.Quad(p,q,r,s,Up);
            }
        }
    }
}
