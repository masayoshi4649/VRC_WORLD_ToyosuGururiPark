using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

internal static partial class ToyosuShoreStructures
{
    /// <summary>
    /// 法面を横断する階段に、二つの階段区間と水平踊り場を設けます。段面は地山まで閉じます。
    /// 引数は区画（Parts）、階段の中心・幅・前後端・標高（float[]）です。返り値はありません（void）。
    /// </summary>
    static void CrossFlight(Parts parts,float[] f)
    {
        float center=f[0],half=f[1]*.5f,front=f[2],back=f[3],low=f[4],high=f[5];
        float rise=(high-low)/20f;
        float tread=(back-front-.84f)/20f;
        float d=front,previous=low;
        Slab(parts.Stone,center-half,center+half,front-1.56f,front,front-1.56f,front,low,low);
        Slab(parts.Stone,center-half,center+half,back,back+.92f,back,back+.92f,high,high);
        for (int i=0;i<20;i++)
        {
            float height=low+(i+1)*rise,next=d+tread+(i==9 ? .84f : 0);
            RaisedStep(parts.Stone,parts.Concrete,center-half,center+half,d,next,previous,height);
            d=next;
            previous=height;
        }
        foreach (int side in new[]{-1,1})
        {
            float s=center+side*(half-.16f);
            float middle=front+tread*10;
            Handrail(parts,Point(s,front-.29f,low),Point(s,middle,low+rise*10));
            Handrail(parts,Point(s,middle,low+rise*10),Point(s,middle+.84f,low+rise*10));
            Handrail(parts,Point(s,middle+.84f,low+rise*10),Point(s,back+.26f,high));
            // 広い観覧階段の両脇は土手、細い昇降路には映像の刈込を並べます。
            if(f[1]<4f)
            {
                float outer=center+side*(half+.53f);
                Bush(parts,Point(outer,front+.64f,low+.19f),Point(outer,back-.47f,high-.15f),.36f,.54f);
            }
        }
    }

    /// <summary>
    /// 踏面、蹴込みと両小口を、同じ段鼻の座標で施工します。
    /// 引数は表と蹴込みの格納先（ToyosuMesh）、沿岸両端、前後端、下段・上段標高（float）。返り値はありません（void）。
    /// </summary>
    static void RaisedStep(ToyosuMesh top,ToyosuMesh face,float a,float b,float d,float e,float prev,float y)
    {
        Slab(top,a,b,d,e,d,e,y,y);
        face.Quad(Point(a,d,prev-.20f),Point(b,d,prev-.20f),Point(b,d,y),Point(a,d,y),-Inland);
        Wall(face,Point(a,d,y),Point(a,e,y),-Along);
        Wall(face,Point(b,d,y),Point(b,e,y),Along);
    }

    /// <summary>
    /// 舗装と接する剪定生垣を実写材で張り、短い冠の丸みを少しずつ変えます。
    /// 引数は区画（Parts）、根元の両端（Vector3）、片幅と高さ（float）です。返り値はありません（void）。
    /// </summary>
    static void Bush(Parts parts,Vector3 a,Vector3 b,float radius,float height)
    {
        var normal=Vector3.Cross(Up,Vector3.ProjectOnPlane(b-a,Up)).normalized;
        int count=Mathf.Max(2,Mathf.CeilToInt((b-a).magnitude/.42f));
        var axis=Vector3.ProjectOnPlane(b-a,Up).normalized;
        Vector3[] previous=null;
        for(int i=0;i<=count;i++)
        {
            float t=(float)i/count;
            var p=Vector3.Lerp(a,b,t);
            float wobble=.036f*Mathf.Sin(i*1.77f)+.023f*Mathf.Cos(p.x*1.86f);
            var r=normal*(radius+wobble);
            float h=height+wobble;
            var ring=new[]{p-r*.81f-Up*.11f,p-r+Up*(h*.63f),p-r*.78f+Up*(h*.91f),
                p+normal*wobble+Up*(h+.028f),p+r*.78f+Up*(h*.91f),p+r+Up*(h*.66f),p+r*.81f-Up*.11f};
            if(previous!=null)
                for(int j=0;j<6;j++)
                    parts.Hedge.Quad(previous[j],ring[j],ring[j+1],previous[j+1],
                        j<2 ? Up*.35f-normal : j>3 ? Up*.35f+normal : Up, .42f,.35f,(i-1)*.42f,j*.35f);
            if(i==0 || i==count)
            {
                var outwards=axis*(i==0 ? -1 : 1);
                parts.Hedge.Quad(ring[0],ring[1],ring[5],ring[6],outwards);
                parts.Hedge.Quad(ring[1],ring[2],ring[4],ring[5],outwards);
                parts.Hedge.Quad(ring[2],ring[3],ring[4],ring[4],outwards);
            }
            // 外縁で細い葉先の影が途切れ、平らに切りそろえた面にもわずかな凹凸が残ります。
            for(int leaf=0;leaf<4;leaf++)
            {
                float sign=leaf%2==0 ? -1 : 1;
                float phase=Mathf.Repeat(i*.683f+leaf*.417f+p.x*.17f,1);
                var center=p+axis*(phase-.5f)*.32f+normal*sign*radius*(.76f+.20f*phase)+Up*h*(.91f-.23f*phase);
                var vein=normal*sign*.041f+axis*(phase-.5f)*.073f+Up*(.024f+.025f*phase);
                var width=Vector3.Cross(vein,Up).normalized*.023f;
                parts.Hedge.Quad(center-vein,center+width,center+vein,center-width,Up+normal*sign);
            }
            previous=ring;
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 豊洲大橋の北の植込みで、映像20分57秒に見える斜めの天端と水平目地を持つコンクリートの衝立を作ります。
    /// 引数は豊洲大橋側の部材（Parts）です。返り値はありません（void）。
    /// </summary>
    static void BridgeApproach(Parts parts)
    {
        float at=BridgeScreen[0],half=BridgeScreen[1]*.5f,sea=BridgeScreen[2],land=BridgeScreen[3];
        float low=BridgeScreen[4],high=BridgeScreen[5];
        float tip=low+.22f,knee=land-.80f;
        Vector3[] outline={Point(at,sea,low-.10f),Point(at,land,low-.10f),
            Point(at,land,high),Point(at,knee,high),Point(at,sea,tip)};
        for(int side=-1;side<=1;side+=2)
        {
            var offset=Along*(side*half);
            parts.Concrete.Quad(outline[0]+offset,outline[1]+offset,outline[2]+offset,outline[3]+offset,Along*side);
            parts.Concrete.Quad(outline[0]+offset,outline[3]+offset,outline[4]+offset,outline[4]+offset,Along*side);
            for(float y=low+.39f;y<high-.09f;y+=.62f)
            {
                float from=Mathf.Lerp(sea,knee,Mathf.InverseLerp(tip,high,y))+.016f;
                parts.Joint.Box(Point(at+side*(half+.002f),(from+land)*.5f,y),
                    Along*.003f,Up*.008f,Inland*((land-from)*.5f));
            }
        }
        for(int i=1;i<outline.Length;i++)
        {
            var a=outline[i];var b=outline[(i+1)%outline.Length];
            parts.Concrete.Quad(a-Along*half,a+Along*half,b+Along*half,b-Along*half,
                Vector3.Cross(b-a,Along));
        }
        // 衝立の脇は低い植込みとその縁石で終わり、奥の高い園路へは橋北の長坂から上がります。
        foreach(var span in new[]{new Vector2(819.1f,at-half-.10f),new Vector2(at+half+.10f,837.5f)})
        {
            float a=span.x,b=span.y;
            Slab(parts.Concrete,a,b,sea+.13f,sea+.34f,sea+.13f,sea+.34f,low+.16f,low+.16f);
            Wall(parts.Concrete,Point(a,sea+.13f,low+.16f),Point(b,sea+.13f,low+.16f),-Inland);
            Slab(parts.Earth,a,b,sea+.34f,land,sea+.34f,land,low+.11f,low+.11f);
            // 斜めの目線から地山が透けないよう、橋寄り・坂寄りの小口まで笠石を回します。
            foreach(int end in new[]{-1,1})
            {
                float s=end<0 ? a : b,t=s-end*.16f;
                Slab(parts.Concrete,Mathf.Min(s,t),Mathf.Max(s,t),sea+.13f,land,sea+.13f,land,low+.16f,low+.16f);
                Wall(parts.Concrete,Point(s,sea+.13f,low+.16f),Point(s,land,low+.16f),Along*end);
            }
            Bush(parts,Point(a+.30f,sea+1.08f,low+.10f),Point(b-.30f,sea+1.08f,low+.10f),.59f,.80f);
        }

        // ----------------------------------------
        const float highS=818.5f;
        float back=14.14f;
        Wall(parts.Concrete,Point(highS,back,high),Point(915.60f,back,high),-Inland);
        Slab(parts.Concrete,highS,915.60f,back,14.58f,back,14.58f,high,high);
        for(float a=highS;a<914.85f;a+=2.45f)
            parts.Joint.Box(Point(a,back-.003f,3.67f),Along*.007f,Up*1.63f,Inland*.003f);
        for(int i=0;i<20;i++)
        {
            float a=844.1f+i*3.56f,b=a+3.56f;
            float d=Mathf.Lerp(9.02f,9.83f,i/20f),e=Mathf.Lerp(9.02f,9.83f,(i+1)/20f);
            float h=2.07f+.47f*Mathf.Clamp01((a-844.1f)/8f),k=2.07f+.47f*Mathf.Clamp01((b-844.1f)/8f);
            Slab(parts.Concrete,a,b,d,d+.17f,e,e+.17f,h,k);
            Wall(parts.Concrete,Point(a,d,h),Point(b,e,k),-Inland);
            Slab(parts.Earth,a,b,d+.17f,d+.92f,e+.17f,e+.92f,h-.045f,k-.045f);
            if(i>0)Bush(parts,Point(a+.11f,d+.53f,h-.08f),Point(b-.09f,e+.53f,k-.08f),.34f,.37f);
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 橋の桁下に四段の海向き木段、小階段、背面壁と両端の納まりを組みます。
    /// 引数は区画（Parts）、断面（float[]）、着席位置の親（Transform）、橋番号（int）。返り値はありません（void）。
    /// </summary>
    static void Seating(Parts parts,float[] k,Transform seats,int index)
    {
        float begin=k[0],end=k[1],front=k[2],baseH=k[3],high=k[4],mid=(begin+end)*.5f;
        float top=baseH+Rows*SeatRise,rear=front+Rows*SeatPitch;
        bool aisle=index==1;
        // 地山を一段下げた範囲では、第一蹴上げの手前まで水平な踏み出しを続けます。
        Slab(parts.Stone,begin,end,front-1.6f,front,front-1.6f,front,baseH,baseH);
        if(aisle)Slab(parts.Stone,mid-Aisle,mid+Aisle,front+7.3f,front+8.23f,
            front+7.3f,front+8.23f,high,high);
        int sections=aisle ? 2 : 1;
        for(int section=0;section<sections;section++)
        {
            float a=section==0 ? begin : mid+Aisle;
            float b=aisle && section==0 ? mid-Aisle : end;
            for(int row=0;row<Rows;row++)
            {
                float d=front+row*SeatPitch,y=baseH+(row+1)*SeatRise;
                if(aisle)RaisedStep(parts.Deck,parts.Riser,a,b,d,d+SeatPitch,y-SeatRise,y);
                else SupportedSeat(parts,a,b,d,y);
                // 板の反りが見える段鼻の細い面。継ぎ目は段ごとに半ピッチずらします。
                Slab(parts.Riser,a,b,d,d+.026f,d,d+.026f,y+.003f,y+.003f);
                for(float s=a+1.65f+(row%2)*.83f;s<b-.04f;s+=2.8f)
                    Slab(parts.Joint,s,s+.013f,d+.03f,d+SeatPitch,d+.03f,d+SeatPitch,y+.0035f,y+.0035f);
                for(int j=0;j<6/sections;j++)
                {
                    int slot=section*3+j;
                    var point=SeatPosition(k,index,row,slot);
                    ToyosuTerrace.Seat(seats,ChairName(index,row,slot/3,slot%3),point,-Inland,SeatRise);
                }
            }
            // 木の天端から上の遊歩道まで、両側の壁で地山を閉じます。
            Wall(parts.Concrete,Point(a,rear,high),Point(b,rear,high),-Inland,top-.02f);
            Slab(parts.Stone,a,b,rear,front+7.3f,rear,front+7.3f,high,high);
            Wall(parts.Concrete,Point(a,rear,high),Point(a,front+7.3f,high),-Along);
            Wall(parts.Concrete,Point(b,rear,high),Point(b,front+7.3f,high),Along);
            Handrail(parts,Point(a+.12f,rear+.16f,high),Point(b-.12f,rear+.16f,high));
        }
        if(!aisle)return;
        // 晴海大橋で昇降する場所は蹴上げを細かく分け、身体が一歩で次の足場に乗る高さにします。
        const int steps=20;
        for(int i=0;i<steps;i++)
        {
            float a=(float)i/steps,b=(float)(i+1)/steps;
            RaisedStep(parts.Stone,parts.Concrete,mid-Aisle,mid+Aisle,
                front+a*7.3f,front+b*7.3f,Mathf.Lerp(baseH,high,a),Mathf.Lerp(baseH,high,b));
        }
        for(int side=-1;side<=1;side+=2)
        {
            var a=Point(mid+side*(Aisle-.095f),front-.25f,baseH);
            var b=Point(mid+side*(Aisle-.095f),front+7.5f,high);
            Handrail(parts,a,b);
        }
    }

    /// <summary>
    /// 豊洲大橋で20分54秒に見える、手前に張り出す腰掛板とその下の短いコンクリート脚を組みます。
    /// 引数は区画（Parts）、沿岸の始点・終点、段鼻の奥行、座面標高（float）です。返り値はありません（void）。
    /// </summary>
    static void SupportedSeat(Parts parts,float a,float b,float d,float y)
    {
        const float recess=.40f,thickness=.085f;
        float floor=y-SeatRise,under=y-thickness;
        Slab(parts.Deck,a,b,d,d+SeatPitch,d,d+SeatPitch,y,y);
        parts.Riser.Quad(Point(a,d,y),Point(b,d,y),Point(b,d,under),Point(a,d,under),-Inland);
        parts.Riser.Quad(Point(a,d,under),Point(b,d,under),Point(b,d+recess,under),Point(a,d+recess,under),-Up);
        Wall(parts.Riser,Point(a,d+recess,under),Point(b,d+recess,under),-Inland,floor-.02f);
        Slab(parts.Stone,a,b,d,d+recess,d,d+recess,floor,floor);
        foreach(float s in new[]{a,b})
        {
            Vector3 outward=s==a ? -Along : Along;
            Wall(parts.Riser,Point(s,d,y),Point(s,d+recess,y),outward,under);
            Wall(parts.Riser,Point(s,d+recess,y),Point(s,d+SeatPitch,y),outward);
        }
        int bays=Mathf.CeilToInt((b-a)/2.5f);
        for(int i=0;i<bays;i++)
        {
            float s=Mathf.Lerp(a,b,(i+.5f)/bays);
            parts.Concrete.Box(Point(s,d+.236f,(floor+under)*.5f),Along*.115f,Up*((under-floor)*.5f),Inland*.14f);
        }
    }

    /// <summary>
    /// 橋・段・区間・席（int、いずれもゼロ始まり）から家具の識別名を作ります。
    /// 返り値は一意の名前（string）です。
    /// </summary>
    static string ChairName(int bridge,int row,int side,int seat) =>
        SeatPrefix+(bridge==0 ? "豊洲大橋 " : "晴海大橋 ")+(row+1)+"段 "+(side*3+seat+1)+"番";

    /// <summary>
    /// 橋下の木段に対して操作判定と腰の原点を配置する位置を求めます。
    /// 引数は断面（float[]）、橋・段・席（int）です。返り値は座る位置（Vector3）です。
    /// </summary>
    static Vector3 SeatPosition(float[] k,int bridge,int row,int slot)
    {
        float mid=(k[0]+k[1])*.5f;
        float a=slot<3 ? k[0] : mid+Aisle,b=slot<3 ? mid-Aisle : k[1];
        float s=bridge==0 ? Mathf.Lerp(k[0],k[1],(slot+.5f)/6f) : Mathf.Lerp(a,b,(slot%3+.5f)/3f);
        return Point(s,k[2]+row*SeatPitch+.16f,k[3]+(row+1)*SeatRise);
    }

    /// <summary>
    /// 橋下の全席が指定した段と向きで一度ずつ配置されていることを照合します。
    /// 引数は実シーンにある橋下の着席位置（Transform[]）です。返り値はありません（void）。
    /// </summary>
    internal static void VerifySeats(Transform[] seats)
    {
        if(seats.Length!=Stands.Length*Rows*6) throw new InvalidDataException("両橋の段席数が一致しません。");
        var actual=seats.ToDictionary(s=>s.name);
        for(int i=0;i<Stands.Length;i++) for(int row=0;row<Rows;row++) for(int side=0;side<2;side++) for(int j=0;j<3;j++)
        {
            string label=ChairName(i,row,side,j);
            if(!actual.TryGetValue(label,out var s) || (s.position-SeatPosition(Stands[i],i,row,side*3+j)).magnitude>.015f
                || Vector3.Angle(s.forward,-Inland)>.2f) throw new InvalidDataException(label+"の座面または向きが一致しません。");
        }
    }

    // ----------------------------------------

    /// <summary>
    /// 桟橋車路の下に遊歩道の貫通空間を残し、化粧天井、水平ルーバーと左右の壁灯を設置します。
    /// 引数は市場寄りの区画（Parts）です。返り値はありません（void）。
    /// </summary>
    static void Tunnel(Parts parts)
    {
        const float a=253.75f,b=273.46f,outside=-.71f,inside=11.85f,soffit=4.845f;
        // 天端の衝突には既存の測量桁を使い、化粧面は桁底に沿って下向きに仕上げます。
        parts.White.Quad(Point(a,outside,soffit),Point(b,outside,soffit),Point(b,inside,soffit),
            Point(a,inside,soffit),-Up);
        for(float s=a+1.48f;s<b;s+=1.48f)
            parts.Joint.Quad(Point(s,outside,soffit-.003f),Point(s+.013f,outside,soffit-.003f),
                Point(s+.013f,inside,soffit-.003f),Point(s,inside,soffit-.003f),-Up);
        foreach(int side in new[]{-1,1})
        {
            float d=side<0 ? outside : inside,h=soffit-2.01f;
            var center=Point((a+b)*.5f,d+side*.13f,2.01f+h*.5f);
            parts.White.Box(center,Along*((b-a)*.5f),Up*(h*.5f),Inland*.13f);
            parts.Concrete.Box(Point((a+b)*.5f,d-side*.04f,2.12f),Along*((b-a)*.5f),
                Up*.13f,Inland*.085f);
            parts.Joint.Box(Point((a+b)*.5f,d-side*.074f,soffit-.092f),Along*((b-a)*.5f),
                Up*.069f,Inland*.091f);
            int panels=9;
            for(int i=0;i<panels;i++)
            {
                float s=Mathf.Lerp(a,b,(i+.5f)/panels);
                var foot=Point(s,d-side*.075f,soffit-.20f);
                parts.Joint.Box(foot,Along*.77f,Up*.055f,Inland*.065f);
                parts.Lamp.Box(foot-Inland*(side*.055f)-Up*.020f,Along*.71f,Up*.020f,Inland*.036f);
                if(i>0)
                    parts.Joint.Box(Point(s-(b-a)/panels*.5f,d-side*.003f,3.43f),Along*.007f,Up*1.26f,Inland*.005f);
            }
        }
        // 上の車路の左右に目隠し、歩行通路の正面には下端を支える横桁を設けます。
        foreach(float s in new[]{a,b})
        {
            float face=s==a ? -1f : 1f;
            var middle=Point(s,6.25f,5.09f);
            parts.Concrete.Box(middle,Along*.13f,Up*.235f,Inland*7.04f);
            for(float d=-1.9f;d<18f;d+=1.65f)
                parts.Rail.Box(Point(s,d,5.86f),Along*.055f,Up*.60f,Inland*.042f);
            for(int j=0;j<7;j++)
                parts.White.Box(Point(s+face*.062f,8.12f,5.42f+j*.139f),Along*.049f,Up*.032f,Inland*10.21f);
            parts.Concrete.Box(Point(s,8.12f,6.45f),Along*.074f,Up*.090f,Inland*10.21f);
        }
    }
}
