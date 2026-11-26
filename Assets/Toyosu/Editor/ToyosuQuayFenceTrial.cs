using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

/// <summary>海側の折れた柵について、実際の格子の開口・接触・上端の通過を物理で確かめます。</summary>
internal static class ToyosuQuayFenceTrial
{
    /// <summary>
    /// 三面の柵で脚、格子、上下の桟、手すり、足元と上空を検査し、折れ点とジャンプ経路も照合します。
    /// 引数はありません。返り値はvoidです。
    /// </summary>
    internal static void Verify()
    {
        string[] sides={"北側","折れの中央","南側"};
        var directions=new[]{new Vector3(-.77f,0,-.64f),new Vector3(-.09f,0,-.996f),new Vector3(.635f,0,-.773f)};
        var fences=new MeshCollider[3]; var feet=new List<Vector3>[3];
        int bays=0;
        for(int i=0;i<sides.Length;i++)
        {
            var obj=GameObject.Find("海側の実物柵・"+sides[i]);
            if(!obj) throw new InvalidDataException("海側の実物柵に衝突がありません。"+sides[i]);
            var c=obj.GetComponent<MeshCollider>(); fences[i]=c;
            if(!c || !c.enabled || c.isTrigger || c.convex || c.sharedMesh!=obj.GetComponent<MeshFilter>().sharedMesh)
                throw new InvalidDataException("護岸柵の描画と物理の三角形が一致しません。");
            var mesh=c.sharedMesh; var bounds=mesh.bounds;
            if(Mathf.Abs(bounds.min.y-2f)>.002f || Mathf.Abs(bounds.max.y-3.131f)>.003f)
                throw new InvalidDataException("護岸柵の脚または上端が実寸と違います。");
            feet[i]=Posts(mesh,directions[i],bounds.min.y);
            if(feet[i].Count<5) throw new InvalidDataException("歩ける護岸に揃うべき柵の支柱が不足しています。");
            var along=(feet[i][1]-feet[i][0]).normalized; var land=Vector3.Cross(along,Vector3.up);
            for(int j=0;j<feet[i].Count;j++)
            {
                var foot=feet[i][j];
                var end=j+1<feet[i].Count ? feet[i][j+1] : foot+(foot-feet[i][j-1]);
                var center=(foot+end)*.5f;
                var girder=Vector3.Lerp(foot,end,7f/15f);
                foreach(float h in new[]{.022f,.52f,1.06f}) ExpectRay(c,foot+Vector3.up*h,land,true);
                foreach(float h in new[]{.115f,.96f,1.10f}) ExpectRay(c,center+Vector3.up*h,land,true);
                ExpectRay(c,girder+Vector3.up*.55f,land,true);
                ExpectRay(c,center+Vector3.up*.54f,land,false);
                ExpectRay(c,center+Vector3.up*1.16f,land,false);
                if(!Crosses(c,center,land,0) || Crosses(c,center,land,1.15f))
                    throw new InvalidDataException("海側の柵の腰の高さの接触か、上端より上の通過に失敗しました。"+center);
                bays++;
            }
        }
        // ----------------------------------------
        for(int i=1;i<3;i++)
        {
            var previous=feet[i-1]; int n=previous.Count;
            var join=previous[n-1]+(previous[n-1]-previous[n-2]);
            var next=feet[i][0];
            if(Vector3.Distance(join,next)>.008f) throw new InvalidDataException("護岸の折れ点に柵の切れ目があります。"+join);
            var towards=Vector3.Cross((directions[i-1]+directions[i]).normalized,Vector3.up);
            if(!Crosses(fences[i],next,towards,0) || Crosses(fences[i],next,towards,1.15f))
                throw new InvalidDataException("折れ角で身体の幅と柵の高さが一致しません。"+next);
        }
        int mid=feet[1].Count/2;
        var standing=(feet[1][mid]+feet[1][mid+1])*.5f;
        var inland=Vector3.Cross((feet[1][mid+1]-feet[1][mid]).normalized,Vector3.up);
        Move(standing,inland);
        VerifyNorth();
        Debug.Log($"海側の実物柵は3面・{bays}区画。支柱と足台、格子と横桟の当たりとすき間、2か所の折れ点を検査しました。遊歩道から上端まで1.131m。");
    }

    /// <summary>
    /// 北東の護岸に沿って、海際の柵で実際に身体が止まり、描画と同じ三角形に接触することを検査します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    static void VerifyNorth()
    {
        var root = GameObject.Find("北東護岸の実物柵");
        if (!root) throw new InvalidDataException("豊洲公園までの海際の柵が見つかりません。");
        var fences = new HashSet<MeshCollider>(root.GetComponentsInChildren<MeshCollider>());
        if (fences.Count == 0 || fences.Any(c => !c.enabled || c.isTrigger || c.convex
            || !c.TryGetComponent<MeshFilter>(out var mesh) || !mesh.sharedMesh || mesh.sharedMesh != c.sharedMesh))
            throw new InvalidDataException("北東護岸の柵の表示と当たりが一致しません。");

        var quay = ToyosuWalkArea.NorthQuay;
        int samples = 0;
        for (int i = 2; i < quay.Length; i++)
        {
            var edge = quay[i] - quay[i - 1];
            var land = Vector3.Cross(Vector3.up, edge.normalized);
            int count = Mathf.CeilToInt(edge.magnitude / 4f);
            for (int j = 0; j < count; j++)
            {
                var shore = Vector3.Lerp(quay[i - 1], quay[i], (j + .5f) / count);
                var path = shore + land * 1.20f;
                if (!Physics.Raycast(path + Vector3.up * 4.5f, Vector3.down, out var ground, 5f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    throw new InvalidDataException($"北東護岸の柵の内側に路面がありません。東{path.x:F2}、北{path.z:F2}m。");
                var low = ground.point + Vector3.up * .30f;
                var hits = Physics.CapsuleCastAll(low, low + Vector3.up * .70f, .18f, -land, 1.75f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
                if (!hits.Any(hit => hit.collider is MeshCollider part && fences.Contains(part)))
                    throw new InvalidDataException($"北東護岸の柵に身体が当たりません。東{shore.x:F2}、北{shore.z:F2}m。");
                samples++;
            }
        }
        Debug.Log($"北東護岸の柵の物理形状を{samples}地点で検査しました。");
    }

    /// <summary>
    /// 描画面のうち地面に触れている頂点を柱ごとに集め、各台座の足元中心を求めます。
    /// 引数 mesh（Mesh）は実物柵、direction（Vector3）は並び順、ground（float）は地面高。返り値は脚の位置（List&lt;Vector3&gt;）です。
    /// </summary>
    static List<Vector3> Posts(Mesh mesh,Vector3 direction,float ground)
    {
        var result=new List<Vector3>();
        var vertices=mesh.vertices.Where(p=>Mathf.Abs(p.y-ground)<.002f).OrderBy(p=>Vector3.Dot(p,direction)).ToArray();
        for(int index=0;index<vertices.Length;)
        {
            var bounds=new Bounds(vertices[index],Vector3.zero); float start=Vector3.Dot(vertices[index],direction);
            while(index<vertices.Length && Vector3.Dot(vertices[index],direction)-start<.35f) bounds.Encapsulate(vertices[index++]);
            result.Add(bounds.center);
        }
        return result;
    }

    /// <summary>
    /// 海と陸の両側から、細い桟・柱・実際に空いている区間を水平な視線で調べます。
    /// 引数 fence（MeshCollider）、point・land（Vector3）は位置・陸向き、blocked（bool）は接触の有無。返り値はvoidです。
    /// </summary>
    static void ExpectRay(MeshCollider fence,Vector3 point,Vector3 land,bool blocked)
    {
        foreach(float sign in new[]{-1f,1f})
        {
            var ray=new Ray(point+land*(sign*.32f),-land*sign);
            if(fence.Raycast(ray,out var hit,.64f)!=blocked) throw new InvalidDataException("護岸柵の実物と当たりが違います。"+point);
        }
    }

    /// <summary>
    /// 横移動する人の身体が対象の柵を横切る途中で当たるかを調べます。
    /// 引数 fence（MeshCollider）、point・land（Vector3）は足元・陸向き、lift（float）は足裏の高さ。返り値は接触の有無（bool）です。
    /// </summary>
    static bool Crosses(MeshCollider fence,Vector3 point,Vector3 land,float lift)
    {
        var start=point+land*.70f+Vector3.up*(lift+.18f);
        return Physics.CapsuleCastAll(start,start+Vector3.up*1.23f,.18f,-land,1.4f,~0,QueryTriggerInteraction.Ignore).Any(hit=>hit.collider==fence);
    }

    /// <summary>
    /// 地面から歩く移動と、柵より足裏が高くなる跳躍軌道を同じキャラクターコントローラーで試します。
    /// 引数 center・land（Vector3）は区画中央の足元・陸側方向。返り値はvoidです。
    /// </summary>
    static void Move(Vector3 center,Vector3 land)
    {
        var actor=new GameObject("護岸柵の歩行と跳び越し確認"){hideFlags=HideFlags.HideAndDontSave};
        try
        {
            var start=center+land*1.10f+Vector3.up*.015f;
            actor.transform.position=start;
            var body=actor.AddComponent<CharacterController>(); body.height=1.60f; body.radius=.18f; body.center=Vector3.up*.80f;
            body.stepOffset=.25f; body.skinWidth=.012f; body.minMoveDistance=0; Physics.SyncTransforms();
            for(int i=0;i<64;i++) {body.Move(-land*.035f); body.Move(Vector3.down*.035f);}
            float gap=Vector3.Dot(actor.transform.position-center,land);
            if(gap<.11f || gap>.42f) throw new InvalidDataException("散策中の身体が海側の実物柵で止まりません。距離 "+gap);
            body.enabled=false; actor.transform.position=start; body.enabled=true; Physics.SyncTransforms();
            const float dt=1f/90f;
            float velocity=5.8f, crossing=0;
            for(int i=0;i<78;i++)
            {
                body.Move((-land*2f+Vector3.up*velocity)*dt); velocity+=Physics.gravity.y*dt;
                if(Mathf.Abs(Vector3.Dot(actor.transform.position-center,land))<.018f) crossing=actor.transform.position.y-center.y;
            }
            float beyond=-Vector3.Dot(actor.transform.position-center,land);
            if(crossing<1.14f || beyond<.48f) throw new InvalidDataException("実物の上端より上に海側への通過を妨げる当たりがあります。");
            Debug.Log($"護岸柵までの歩行停止距離 {gap:F3}m、試験用跳躍で柵を越えた足裏高 {crossing:F3}m、海側への到達 {beyond:F3}m。");
        }
        finally {UnityEngine.Object.DestroyImmediate(actor);}
    }
}
