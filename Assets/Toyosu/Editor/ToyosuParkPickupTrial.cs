using System;
using System.Linq;
using UnityEngine;
using VRC.Udon;
using VRC.SDKBase;

/// <summary>ClientSimで実際のペングラフと手持ち花火のイベントを実行します。</summary>
internal static class ToyosuParkPickupTrial
{
    /// <summary>
    /// 三か所で筆跡の座標が増え、二本の花火が点火から消灯まで進むことを検査します。
    /// 引数はありません。返り値はありません（void）。失敗した場合は例外を送出します。
    /// </summary>
    internal static void Verify()
    {
        var grips=UnityEngine.Object.FindObjectsOfType<VRC_Pickup>();
        var pens=grips.Where(grip=>grip.InteractionText=="Ｖペンを持つ").ToArray();
        var sparklers=grips.Where(grip=>grip.InteractionText=="ススキ花火を持つ").ToArray();
        if(pens.Length!=9 || sparklers.Length!=2) throw new InvalidOperationException("四枚の掛け板の道具の本数が一致しません。");
        var penRack=GameObject.Find(ToyosuShowPanel.ToolsName).transform;
        var torchRack=GameObject.Find(ToyosuShowPanel.SparklerRailName).transform;
        if(penRack==torchRack || pens.Count(p=>p.transform.IsChildOf(penRack))!=3 || pens.Any(p=>p.transform.IsChildOf(torchRack)) ||
           sparklers.Any(p=>!p.transform.IsChildOf(torchRack)) || torchRack.GetComponentsInChildren<ToyosuInkBoard>(true).Length!=0)
            throw new InvalidOperationException("屋外のＶペン3本とススキ花火2本がそれぞれの専用板に揃っていません。");
        foreach(var rack in new[]{penRack,torchRack})
        {
            var fixture=rack.Find(rack==penRack ? "色ペンの掛け板" : "ススキ花火の掛け板");
            if(!fixture || fixture.localScale.x>1.76f || rack.Cast<Transform>().Count(t=>t.name=="支柱の締め金具と道具板をつなぐ裏金")!=4)
                throw new InvalidOperationException("屋外道具板の幅または四箇所の取付金具が違います。");
        }
        var ink=new UdonBehaviour[3,3];
        foreach(var grip in pens)
        {
            var graph=grip.GetComponent<UdonBehaviour>();
            var board=(UdonBehaviour)graph.GetProgramVariable("board");
            ink[(int)board.GetProgramVariable("area"),(int)graph.GetProgramVariable("slot")]=graph;
            var start=grip.transform.position;
            var tip=(Transform)graph.GetProgramVariable("penTip");
            var first=tip.position;
            graph.RunEvent("_onPickupUseDown");
            for(int n=1;n<=4;n++)
            {
                grip.transform.position=start+Vector3.right*(n*.09f);
                graph.RunEvent("_update");
            }
            graph.RunEvent("_onPickupUseUp");
            var points=Read(graph,0);
            if (points.Length<5 || Vector3.Distance(points[0],first)>.001f ||
                Vector3.Distance(points[points.Length-1],tip.position)>.001f)
                throw new InvalidOperationException("Ｖペンの始点・中間点・終点が一致しません。点数 "+points.Length);
            var notice=(UnityEngine.UI.Text)graph.GetProgramVariable("fullNotice");
            if (notice.text!="") throw new InvalidOperationException("通常利用時に筆数または満杯表示が出ています。");
            var pigment=grip.GetComponent<MeshRenderer>().sharedMaterial;
            var archive=Page(graph,0).GetComponent<MeshRenderer>().sharedMaterial;
            int channel=(int)graph.GetProgramVariable("slot");
            if (pigment.GetInt("_Channel")!=channel || archive.GetInt("_Channel")!=channel ||
                pigment.GetFloat("_Ribbon")!=0 || archive.GetFloat("_Ribbon")!=1)
                throw new InvalidOperationException("握りと線の三原色が一致しません。");
            grip.transform.position=start;
        }
        CheckErasing(ink);

        // ----------------------------------------
        foreach(var grip in sparklers)
        {
            var graph=grip.GetComponent<UdonBehaviour>();
            var ember=(Transform)graph.GetProgramVariable("ember");
            var sparks=(ParticleSystem)graph.GetProgramVariable("sparks");
            var cinders=(ParticleSystem)graph.GetProgramVariable("cinders");
            var core=(ParticleSystem)graph.GetProgramVariable("core");
            var state=(UdonBehaviour)graph.GetProgramVariable("state");
            graph.RunEvent("_onPickupUseDown");graph.RunEvent("_update");
            if(!ember.gameObject.activeSelf || !sparks.isPlaying || grip.UseText!="消火する")
                throw new InvalidOperationException("ススキ花火の初点火と次の操作表示が一致しません。");
            state.SetProgramVariable("clock",Networking.GetServerTimeInMilliseconds()-4000);
            graph.RunEvent("_update");
            if(sparks.particleCount==0 || cinders.particleCount==0 || !core || core.particleCount==0 ||
                core.shape.angle>=sparks.shape.angle || !sparks.trails.enabled || !cinders.trails.enabled)
                throw new InvalidOperationException("ススキ花火の金筋と垂れる尾が生成されません。");
            var spray=MeasureSpray(sparks);var outer=MeasureSpray(cinders);
            cinders.Clear(false);cinders.Emit(80);cinders.Simulate(.60f,false,false,false);
            var drops=new ParticleSystem.Particle[cinders.particleCount];cinders.GetParticles(drops);
            if(spray.x<.44f || outer.y<=.06f || !drops.Any(p=>p.velocity.y<-.45f))
                throw new InvalidOperationException("ススキの軸方向・横広がり・落下が見えません。金筋 "+spray+" 火の粉 "+outer);
            Debug.Log("ススキ花火の実粒子　主軸 "+spray.x.ToString("F3")+" m、広がり半径 "+outer.y.ToString("F3")+
                " m、落下速度 "+drops.Min(p=>p.velocity.y).ToString("F3")+" m/秒");
            graph.RunEvent("_onPickupUseDown");graph.RunEvent("_update");
            if(ember.gameObject.activeSelf || sparks.particleCount!=0 || cinders.particleCount!=0 || core.particleCount!=0 || grip.UseText!="点火する")
                throw new InvalidOperationException("燃焼中の使用操作でススキ花火の火と尾が消えません。");
            // 消火の一つ前に配信された点火情報が後から届く順番を再現します。
            state.SetProgramVariable("version",1);state.SetProgramVariable("burning",true);
            state.RunEvent("_onDeserialization");graph.RunEvent("_update");
            if(ember.gameObject.activeSelf)throw new InvalidOperationException("古い同期情報で消火済みの花火が再点火しました。");
            graph.RunEvent("_onPickupUseDown");graph.RunEvent("_update");
            if(!ember.gameObject.activeSelf || (int)state.GetProgramVariable("accepted")!=3)
                throw new InvalidOperationException("同じ使用操作でススキ花火を再点火できません。");
            state.SetProgramVariable("clock",Networking.GetServerTimeInMilliseconds()-18010);
            graph.RunEvent("_update");
            if(ember.gameObject.activeSelf || sparks.particleCount!=0 || cinders.particleCount!=0)
                throw new InvalidOperationException("ススキ花火が燃え切った後に火が残っています。");
        }
        Debug.Log("屋外の専用二板・各室のペン掛け、九本のＶペンと二本のススキ花火の途中消火・再点火・燃え切りを確認しました。");
    }

    // ----------------------------------------

    /// <summary>
    /// 個別・一括消去、消去要求と筆先の競合、旧パケット、途中参加の再描画、上限と描画の再開を確かめます。
    /// 引数 ink（UdonBehaviour[,]）は区域・色順に並べた九本です。返り値はvoidです。
    /// </summary>
    static void CheckErasing(UdonBehaviour[,] ink)
    {
        var pen=ink[0,0];
        var page=Page(pen,0); var points=Read(pen,0);
        var packet=new System.Collections.Generic.Dictionary<string,object>();
        foreach(var key in new[]{"generation","revision","lengths","sequences","stamps","packed"})
        {
            var value=page.GetProgramVariable(key);
            packet[key]=value is Array array ? array.Clone() : value;
        }
        page.SendCustomEvent("Rebuild"); var mesh=page.GetComponent<MeshFilter>().sharedMesh;
        mesh.Clear(); page.RunEvent("_onDeserialization"); page.SendCustomEvent("Rebuild");
        if (mesh.vertexCount!=points.Length*2 || mesh.triangles.Length!=(points.Length-1)*6 ||
            mesh.uv[0]!=new Vector2(0,-1) || mesh.uv[1]!=new Vector2(0,1) ||
            Mathf.Abs(mesh.uv[mesh.vertexCount-1].x-Vector3.Distance(points[0],points[points.Length-1]))>.001f)
            throw new InvalidOperationException("途中参加の座標、リボン幅、実距離のグラデーションを復元できません。");

        // 持ち主が描き続けている間に別の掛け具で消し、その後に古い筆跡が到着する順を再現する。
        pen.RunEvent("_onPickupUseDown");
        Erase(pen,0);
        pen.transform.position+=Vector3.right*.1f; pen.RunEvent("_update"); pen.RunEvent("_onPickupUseUp");
        foreach(var field in packet) page.SetProgramVariable(field.Key,field.Value);
        page.RunEvent("_onDeserialization");
        if (Read(pen,0).Length!=0 || Read(pen,1).Length!=0) throw new InvalidOperationException("消去前の線が復活しました。");
        for (int area=0;area<3;area++)
            for (int color=0;color<3;color++)
                if ((area!=0 || color!=0) && Read(ink[area,color],0).Length<2)
                    throw new InvalidOperationException("単色消去が別の色または場所に及びました。");
        Draw(pen);
        if (Read(pen,0).Length<2) throw new InvalidOperationException("消去後に同じペンで描けません。");
        Erase(ink[1,0],-1);
        for (int area=0;area<3;area++)
            for (int color=0;color<3;color++)
                if ((Read(ink[area,color],0).Length>1)!=(area!=1))
                    throw new InvalidOperationException("一括消去の区域が一致しません。");

        // ----------------------------------------
        var full=ink[2,2]; var saved=Read(full,0);
        var pages=(Array)full.GetProgramVariable("transmitters"); int capacity=pages.Length*32;
        for (int i=1;i<capacity;i++) Draw(full);
        Draw(full);
        if (Read(full,39).Length<2 || Read(full,capacity-1).Length<2 || !Read(full,0).SequenceEqual(saved) ||
            !((UnityEngine.UI.Text)full.GetProgramVariable("fullNotice")).text.Contains("満杯"))
            throw new InvalidOperationException("満杯時に最初の筆・32筆以降の筆・最後の筆を保持できません。");
        var end=Page(full,capacity-1); end.SendCustomEvent("Rebuild");
        if (end.GetComponent<MeshFilter>().sharedMesh.vertexCount<128)
            throw new InvalidOperationException("同じページの32筆を一枚のメッシュに描けません。");
        Erase(full,2); Draw(full);
        if (Read(full,0).Length<2 || Read(full,capacity-1).Length!=0 ||
            ((UnityEngine.UI.Text)full.GetProgramVariable("fullNotice")).text!="")
            throw new InvalidOperationException("満杯を手動消去した後に描画を再開できません。");
        Debug.Log("三原色の本体とインク・実距離のグラデーション・個別と区域消去・点列復元・"+capacity+"筆の保持と手動再開が合格しました。");
        CheckDensePage(Page(full,capacity-1));
    }

    /// <summary>
    /// 一ページに最大数の座標を受け、全ての三角形と終点を再現できることを確認します。
    /// 引数 page（UdonBehaviour）は検査後に空へ戻す未使用ページです。返り値はvoidです。
    /// </summary>
    static void CheckDensePage(UdonBehaviour page)
    {
        var points=new Vector3[32*512];
        for (int i=0;i<points.Length;i++) points[i]=new Vector3(i%512*.01f,.2f,i/512*.05f);
        page.SetProgramVariable("revision",1);
        page.SetProgramVariable("lengths",Enumerable.Repeat(512,32).ToArray());
        page.SetProgramVariable("packed",points);
        page.RunEvent("_onDeserialization"); page.SendCustomEvent("Rebuild");
        var mesh=page.GetComponent<MeshFilter>().sharedMesh;
        if (!mesh || mesh.vertexCount!=32768 || mesh.triangles.Length!=32*511*6 ||
            Mathf.Abs(mesh.uv[32767].x-5.11f)>.002f)
            throw new InvalidOperationException("上限の16,384点を一ページから再現できません。");
        page.RunEvent("_onPreSerialization");
        if (!((Vector3[])page.GetProgramVariable("packed")).SequenceEqual(points))
            throw new InvalidOperationException("最大ページの送受信で筆跡の座標が変わりました。");
        Debug.Log("最大の同期ページで32筆×512点を保存・再受信し、"+mesh.vertexCount+"頂点と"+mesh.triangles.Length/3+"三角形を確認しました。");
        page.SetProgramVariable("revision",2); page.SetProgramVariable("lengths",new int[32]);
        page.SetProgramVariable("packed",new Vector3[0]); page.RunEvent("_onDeserialization"); page.SendCustomEvent("Rebuild");
    }

    /// <summary>
    /// 筆の通し番号から保存先を取得します。引数 pen（UdonBehaviour）はペン、ordinal（int）は通し番号です。返り値（UdonBehaviour）は同期ページです。
    /// </summary>
    static UdonBehaviour Page(UdonBehaviour pen,int ordinal)
    {
        var pages=(Array)pen.GetProgramVariable("transmitters");
        return (UdonBehaviour)pages.GetValue(ordinal%pages.Length);
    }

    /// <summary>
    /// 配信された本番形式で一筆の点列を読みます。引数 pen（UdonBehaviour）はペン、ordinal（int）は通し番号です。返り値（Vector3[]）は点列です。
    /// </summary>
    static Vector3[] Read(UdonBehaviour pen,int ordinal)
    {
        var page=Page(pen,ordinal); page.RunEvent("_onPreSerialization");
        var lengths=(int[])page.GetProgramVariable("lengths"); int item=ordinal/((Array)pen.GetProgramVariable("transmitters")).Length;
        var points=(Vector3[])page.GetProgramVariable("packed"); var result=new Vector3[lengths[item]];
        if (result.Length>0) Array.Copy(points,lengths.Take(item).Sum(),result,0,result.Length);
        return result;
    }

    /// <summary>
    /// 80個を射出し、0.16秒後の円錐方向と半径方向の最大距離を読み取ります。
    /// 引数 system（ParticleSystem）は本番の噴流です。返り値（Vector2）は最大の軸距離と半径です。
    /// </summary>
    static Vector2 MeasureSpray(ParticleSystem system)
    {
        system.Clear(false); system.Emit(80); system.Simulate(.16f,false,false,false);
        var particles=new ParticleSystem.Particle[system.particleCount];
        int count=system.GetParticles(particles);
        var axis=system.transform.forward;
        var max=Vector2.zero;
        for (int i=0;i<count;i++)
        {
            var p=particles[i].position;
            if (system.main.simulationSpace==ParticleSystemSimulationSpace.Local) p=system.transform.TransformPoint(p);
            var delta=p-system.transform.position; float axial=Vector3.Dot(delta,axis);
            max.x=Mathf.Max(max.x,axial); max.y=Mathf.Max(max.y,(delta-axis*axial).magnitude);
        }
        return max;
    }

    /// <summary>
    /// 本番の握りの押下・移動・解放で一筆を書きます。引数 pen（UdonBehaviour）はペンです。返り値はvoidです。
    /// </summary>
    static void Draw(UdonBehaviour pen)
    {
        var start=pen.transform.position;
        pen.RunEvent("_onPickupUseDown"); pen.transform.position+=Vector3.forward*.07f;
        pen.RunEvent("_update"); pen.RunEvent("_onPickupUseUp"); pen.transform.position=start;
    }

    /// <summary>
    /// その板にある本番の消去ボタンを操作します。引数 pen（UdonBehaviour）は所属の識別、slot（int）は色番号・全色は−1です。返り値はvoidです。
    /// </summary>
    static void Erase(UdonBehaviour pen,int slot)
    {
        var board=(UdonBehaviour)pen.GetProgramVariable("board");
        var button=board.transform.parent.GetComponentsInChildren<UdonBehaviour>(true).Single(u=>
            u.name.EndsWith("のボタン") && u.GetProgramVariable("board")==board && u.GetProgramVariable("slot") is int value && value==slot);
        button.RunEvent("_interact");
    }
}
