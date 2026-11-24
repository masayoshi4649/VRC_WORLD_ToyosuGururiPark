using System;
using System.IO;
using System.Linq;
using UnityEngine;
using VRC.SDKBase;
using VRC.Udon;
using Object = UnityEngine.Object;

/// <summary>本番のペンで実際に描いた線を撮影し、保存後の色を画素単位で確かめます。</summary>
internal static class ToyosuInkAppearanceProof
{
    /// <summary>
    /// 広場の赤・緑・青のペンで試験用の直線を引き、同色の成分が255のまま他の二成分が変わることを検査します。
    /// 引数はありません。返り値はvoidです。公式シミュレーターを実行している間に呼び出します。
    /// </summary>
    internal static void Verify()
    {
        var pens=Object.FindObjectsOfType<VRC_Pickup>().Where(p=>p.InteractionText=="Ｖペンを持つ")
            .Select(p=>p.GetComponent<UdonBehaviour>())
            .Where(p=>(int)((UdonBehaviour)p.GetProgramVariable("board")).GetProgramVariable("area")==0)
            .OrderBy(p=>(int)p.GetProgramVariable("slot")).ToArray();
        if(pens.Length!=3) throw new InvalidDataException("撮影に使う広場の三色のペンが見つかりません。");
        const int width=1000,height=400;
        var center=Vector3.up*1200f;
        var previous=RenderTexture.active;
        var camera=new GameObject("インクの色の測定").AddComponent<Camera>();
        var target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        var shot=new Texture2D(width,height,TextureFormat.RGB24,false);
        try
        {
            camera.enabled=false; camera.clearFlags=CameraClearFlags.SolidColor; camera.backgroundColor=Color.black;
            camera.allowHDR=false; camera.farClipPlane=5; camera.fieldOfView=17;
            camera.transform.position=center+Vector3.back*3; camera.targetTexture=target; target.Create();
            for(int i=0;i<pens.Length;i++)
            {
                var pen=pens[i]; var original=pen.transform.position;
                var tip=(Transform)pen.GetProgramVariable("penTip");
                try
                {
                    pen.transform.position+=center+new Vector3(-1f,(1-i)*.2f,0)-tip.position;
                    pen.RunEvent("_onPickupUseDown"); pen.transform.position+=Vector3.right*2;
                    pen.RunEvent("_onPickupUseUp");
                    foreach(UdonBehaviour page in (Array)pen.GetProgramVariable("transmitters")) page.SendCustomEvent("Rebuild");
                }
                finally {pen.transform.position=original;}
            }

            // ----------------------------------------
            camera.Render(); RenderTexture.active=target;
            shot.ReadPixels(new Rect(0,0,width,height),0,0); shot.Apply();
            var pixels=shot.GetPixels32();
            for(int i=0;i<pens.Length;i++)
            {
                var point=camera.WorldToViewportPoint(center+Vector3.up*((1-i)*.2f));
                CheckRow(pixels,width,Mathf.FloorToInt(point.y*height),i);
            }
            Directory.CreateDirectory("Build");
            File.WriteAllBytes("Build/Ｖペンの三色の筆跡.png",shot.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture=null; RenderTexture.active=previous; target.Release();
            Object.DestroyImmediate(target); Object.DestroyImmediate(shot); Object.DestroyImmediate(camera.gameObject);
        }
    }

    /// <summary>
    /// 線の中央を横断しながら主成分の固定値と両方の副成分の振れ幅を測ります。
    /// 引数 pixels（Color32[]）は撮影結果、width・row・channel（int）は画像の幅、検査行、色番号です。返り値はvoidです。
    /// </summary>
    static void CheckRow(Color32[] pixels,int width,int row,int channel)
    {
        int[] minimum={255,255,255},maximum={0,0,0};
        for(int x=width/5;x<width*4/5;x++)
        {
            var color=pixels[row*width+x];
            for(int c=0;c<3;c++) {minimum[c]=Math.Min(minimum[c],color[c]); maximum[c]=Math.Max(maximum[c],color[c]);}
        }
        for(int c=0;c<3;c++)
            if(c==channel ? minimum[c]!=255 : maximum[c]-minimum[c]<60)
                throw new InvalidDataException("保存後の線の色が指定範囲にありません。ペン "+channel+"、成分 "+c+"、最小 "+minimum[c]+"、最大 "+maximum[c]);
        Debug.Log("保存後のＶペンの色 "+channel+" 最小 "+string.Join("・",minimum)+" 最大 "+string.Join("・",maximum));
    }
}
