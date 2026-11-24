using System;
using System.IO;
using System.Linq;
using UnityEngine;

/// <summary>両室の敷居と通路の連続性、実寸の階段手すり、坂道の上下を実際の物理形状で確かめます。</summary>
internal static class ToyosuPathTrial
{
    static readonly Vector3 Origin=new Vector3(7.5f,0,-37.5f);
    static readonly Vector3 Across=new Vector3(.773f,0,.635f);
    static readonly Vector3 Along=new Vector3(.635f,0,-.773f);

    /// <summary>
    /// 南翼に沿った実測座標を床の位置へ変換します。
    /// 引数は翼に沿う距離と陸向き距離（float、m）。返り値は平面上の位置（Vector3）です。
    /// </summary>
    static Vector3 Point(float along,float inland)=>Origin+Along*along+Across*inland;

    /// <summary>
    /// 指定した位置の歩行床をその上方から探します。
    /// 引数は支持面（MeshCollider）、測定位置（Vector3）。返り値は地面上の位置（Vector3）です。
    /// </summary>
    static Vector3 Ground(MeshCollider floor,Vector3 position)
    {
        var origin=new Vector3(position.x,14f,position.z);
        if(!floor.Raycast(new Ray(origin,Vector3.down),out var hit,18f))
            throw new InvalidDataException($"園路の床が途切れています。東{origin.x:F3}、北{origin.z:F3}。");
        return hit.point;
    }

    // ----------------------------------------

    /// <summary>
    /// 手すりの物理位置、坂の二つの入口、室内シートまでの連続性を身体幅のある歩行者で確かめます。
    /// 引数は全体の支持面（MeshCollider）。返り値はありません（void）。
    /// </summary>
    internal static void Verify(MeshCollider floor)
    {
        VerifyJoins();
        ToyosuTerrace.VerifyStairLights(floor);
        var rails=UnityEngine.Object.FindObjectsOfType<CapsuleCollider>().Where(c=>c.name=="坂道と階段の手すり接触").ToArray();
        if(rails.Length<75)throw new InvalidDataException("階段・坂に当たりのある手すり部材が不足しています。");
        foreach(float n in new[]{.60f,2.8f,4.60f,6.7f})
        {
            float baseHeight=2.035f;
            float middle=-.24f+11f*((7.62f+.24f-.85f)/20f);
            if(n<middle)baseHeight=Mathf.Lerp(2.135f,2.035f+11f*.169f,Mathf.InverseLerp(-.24f,middle,n));
            else if(n<middle+.85f)baseHeight=2.035f+11f*.169f;
            else baseHeight=Mathf.Lerp(2.035f+11f*.169f,5.415f,Mathf.InverseLerp(middle+.85f,7.62f,n));
            foreach(float side in new[]{4.735f,6.945f})
                foreach(float dy in new[]{.66f,.89f})
                {
                    var start=Point(side-.18f,n)+Vector3.up*(baseHeight+dy);
                    if(!rails.Any(c=>c.Raycast(new Ray(start,Along.normalized),out var hit,.24f) && hit.distance>.11f))
                        throw new InvalidDataException($"階段の握りがすり抜けます。東{start.x:F3} 北{start.z:F3} 握り高{baseHeight+dy:F3}。");
                }
        }
        // 通路の中央と幅に余裕がある二つの線を、往路・復路で通す。
        foreach(float offset in new[]{-.52f,.52f})
        {
            var path=new[]{Point(9.87f+offset,-.88f),Point(9.87f+offset,1.84f+offset),
                Point(20.05f+offset,1.84f+offset),Point(20.05f+offset,5.73f+offset),
                Point(9.87f+offset,5.73f+offset),Point(9.87f+offset,8.42f)};
            Walk(floor,path,"坂の上り"); Array.Reverse(path); Walk(floor,path,"坂の下り");
        }
        // ----------------------------------------
        for(int i=0;i<2;i++)
        {
            var room=ToyosuTentRoom.Get(i).Root;
            foreach(float width in new[]{-.84f,0,.84f})
            {
                var before=Ground(floor,room.TransformPoint(new Vector3(width,0,-6.45f)));
                for(int j=1;j<=80;j++)
                {
                    var next=Ground(floor,room.TransformPoint(new Vector3(width,0,-6.45f+j*.04f)));
                    if(Mathf.Abs(next.y-before.y)>.016f)
                        throw new InvalidDataException($"談話室{i+1}前の敷居に段差があります。東{next.x:F3} 北{next.z:F3}、高さ差{next.y-before.y:F3}m。");
                    before=next;
                }
                if(Mathf.Abs(before.y-room.position.y)>.012f)
                    throw new InvalidDataException($"談話室{i+1}のシートで舗装と実床の高さが一致しません。");
            }
            var threshold=new[]{room.TransformPoint(new Vector3(0,0,-7.0f)),room.TransformPoint(new Vector3(0,0,-3.1f))};
            Walk(floor,threshold,$"談話室{i+1}への入室");Array.Reverse(threshold);Walk(floor,threshold,$"談話室{i+1}からの退出");
        }
        Debug.Log($"階段の握り16地点、手すり部材{rails.Length}本、坂の実歩行4経路、両室敷居480断面と入退出4経路を確認しました。");
    }

    /// <summary>
    /// 高さの検査だけでは分からない、折返し坂と広場・護岸の重複描画を実メッシュで検出します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    static void VerifyJoins()
    {
        var root=new GameObject("坂の上下の舗装の照合"){hideFlags=HideFlags.HideAndDontSave};
        try
        {
            var filters=UnityEngine.Object.FindObjectsOfType<MeshFilter>();
            var names=new[]{"翼端の一般階段・スロープ・縁石","上段の広場","遊歩道の舗装"};
            var surfaces=new MeshCollider[names.Length];
            for(int i=0;i<names.Length;i++)
            {
                var source=filters.Single(f=>f.name==names[i]);
                var part=new GameObject(names[i]);part.transform.SetParent(root.transform);
                part.transform.SetPositionAndRotation(source.transform.position,source.transform.rotation);
                part.transform.localScale=source.transform.lossyScale;
                surfaces[i]=part.AddComponent<MeshCollider>();surfaces[i].sharedMesh=source.sharedMesh;
            }
            Physics.SyncTransforms();
            for(float s=8.91f;s<21.3f;s+=.335f)
                for(float n=-.58f;n<8.36f;n+=.127f)
                {
                    var ray=new Ray(Point(s,n)+Vector3.up*9f,Vector3.down);
                    if(!surfaces[0].Raycast(ray,out var ramp,12f) || ramp.normal.y<.7f)continue;
                    for(int i=1;i<surfaces.Length;i++)
                    {
                        if(surfaces[i].Raycast(ray,out var adjacent,12f) && adjacent.normal.y>.70f &&
                            Mathf.Abs(ramp.point.y-adjacent.point.y)<.008f &&
                            WithinTriangle(surfaces[0],ramp,ray.origin) && WithinTriangle(surfaces[i],adjacent,ray.origin))
                            throw new InvalidDataException($"坂道と{names[i]}が二重に描かれます。東{ramp.point.x:F3} 北{ramp.point.z:F3} 標高{ramp.point.y:F3}。");
                    }
                }
        }
        finally {UnityEngine.Object.DestroyImmediate(root);}
    }

    /// <summary>
    /// 物理レイが共有辺を僅かに越えて両側に当たる場合に、描画の三角形の実際の内側だけを数えます。
    /// 引数は物理面（MeshCollider）、命中情報（RaycastHit）、測点（Vector3）。返り値は描画三角形の内部なら真（bool）です。
    /// </summary>
    static bool WithinTriangle(MeshCollider surface,RaycastHit hit,Vector3 point)
    {
        var mesh=surface.sharedMesh;var verts=mesh.vertices;var indices=mesh.triangles;
        var p=surface.transform.InverseTransformPoint(point);
        var a=verts[indices[3*hit.triangleIndex]];var b=verts[indices[3*hit.triangleIndex+1]];
        var c=verts[indices[3*hit.triangleIndex+2]];
        // 地面の上向き三角形を見下ろすと XZ 平面で時計回り。10µm以内の一本の共有辺は重複面積を持ちません。
        var corners=new[]{a,b,c};
        for(int i=0;i<3;i++)
        {
            var v=corners[i];var w=corners[(i+1)%3];
            double x=(double)w.x-v.x,z=(double)w.z-v.z;
            double distance=(z*((double)p.x-v.x)-x*((double)p.z-v.z))/Math.Sqrt(x*x+z*z);
            if(!(distance>.00001))return false;
        }
        return true;
    }

    /// <summary>
    /// 経路の途中で座標を変更せず、一人分の接触半径で各曲がり角を順に歩きます。
    /// 引数は歩行床（MeshCollider）、経路（Vector3[]）、表示名（string）。返り値はありません（void）。
    /// </summary>
    static void Walk(MeshCollider floor,Vector3[] path,string label)
    {
        var actor=new GameObject(label){hideFlags=HideFlags.HideAndDontSave};
        try
        {
            actor.transform.position=Ground(floor,path[0])+Vector3.up*.025f;
            var body=actor.AddComponent<CharacterController>();
            body.height=1.68f;body.radius=.23f;body.center=Vector3.up*.84f;body.skinWidth=.018f;
            body.minMoveDistance=0f;body.stepOffset=.23f;body.slopeLimit=48f;Physics.SyncTransforms();
            for(int i=1;i<path.Length;i++)
            {
                int steps=Mathf.CeilToInt(Vector3.ProjectOnPlane(path[i]-path[i-1],Vector3.up).magnitude/.04f)+44;
                for(int j=0;j<steps;j++)
                {
                    var delta=Vector3.ProjectOnPlane(path[i]-actor.transform.position,Vector3.up);
                    if(delta.magnitude<.055f)break;
                    body.Move(delta.normalized*Mathf.Min(.045f,delta.magnitude));body.Move(Vector3.down*.085f);
                    var p=actor.transform.position;float h=Ground(floor,p).y;
                    if(Mathf.Abs(h-p.y)>.18f)
                        throw new InvalidDataException($"{label}で足が路面から外れました。東{p.x:F3} 北{p.z:F3} 足{p.y:F3} 路面{h:F3}。");
                }
                if(Vector3.ProjectOnPlane(path[i]-actor.transform.position,Vector3.up).magnitude>.13f)
                    throw new InvalidDataException($"{label}の第{i}区間が塞がっています。足{actor.transform.position.ToString("F3")}、目的地{path[i].ToString("F3")}。");
            }
        }
        finally {UnityEngine.Object.DestroyImmediate(actor);}
    }
}
