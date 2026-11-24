using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>測量日の日よけ三基の場所に設ける、二つの独立した談話用テントです。</summary>
public static class ToyosuTentRoom
{
    internal static readonly Vector3 Along = new Vector3(.635f,0f,-.7725f).normalized;
    internal static readonly Vector3 Inland = new Vector3(-Along.z,0f,Along.x);
    internal static readonly Vector3 Origin = new Vector3(-13.21f,0f,-28.49f);
    internal const float FloorHeight = 5.58f;
    const float Width = 12f;
    const float Depth = 8f;
    const string Prefix = "護岸沿いの談話テント ";
    static readonly float[] Distances = {22.5f,35.5f};

    /// <summary>室内の判定と、設備を取り付ける位置・向きです。</summary>
    public sealed class Anchors
    {
        public Transform Root, Mirror, Controls, Bell, Video, Furniture, PlayerPanel, InputPanel;
        public BoxCollider Interior;
        public MeshRenderer Screen;
        public Material Fabric;

        /// <summary>
        /// 内側のモードに追従する外幕・鋼管・巻き幕・縫い縁・軒灯・床の材質を集めます。
        /// 引数はありません。返り値（Material[]）はこの室だけで使う材質です。
        /// </summary>
        internal Material[] Surfaces()
        {
            return new[]{Fabric,Root.Find("談話テントの鋼材").GetComponent<Renderer>().sharedMaterial,
                Root.Find("巻き上げた正面幕").GetComponent<Renderer>().sharedMaterial,Root.Find("談話テントの縫い縁").GetComponent<Renderer>().sharedMaterial,
                Root.Find("室内に吊るす軒灯").GetComponent<Renderer>().sharedMaterial,Root.Find("談話室の床シート").GetComponent<Renderer>().sharedMaterial};
        }
    }

    /// <summary>
    /// 保存済みのシーンにも使える室番号から床・室内判定・設備の取付点を取得します。
    /// 引数は室番号（int、0または1）です。返り値は各取付点（Anchors）です。
    /// </summary>
    public static Anchors Get(int index)
    {
        if(index<0 || index>=Distances.Length) throw new ArgumentOutOfRangeException(nameof(index));
        var go=GameObject.Find(Prefix+(index+1)) ?? throw new InvalidDataException("談話テントの室が見つかりません。");
        var root=go.transform;
        return new Anchors {Root=root,Interior=root.Find("室内判定").GetComponent<BoxCollider>(),
            Mirror=root.Find("鏡"),Controls=root.Find("室内の操作盤"),Bell=root.Find("チャイム"),Video=root.Find("映像"),
            Furniture=root.Find("ペン台"),PlayerPanel=root.Find("動画の操作盤"),InputPanel=root.Find("動画のURL入力"),
            Screen=root.Find("映像/室内の上映面").GetComponent<MeshRenderer>(),
            Fabric=root.Find("談話テントの縫製幕").GetComponent<MeshRenderer>().sharedMaterial};
    }

    // ----------------------------------------

    /// <summary>
    /// 海側の三つの日よけの測量位置から新しい各室の床の中心を求めます。
    /// 引数は室番号（int）です。返り値は床面中心のワールド座標（Vector3）です。
    /// </summary>
    internal static Vector3 Center(int index)
    {
        return Origin+Along*Distances[index]+Inland*32.2f+Vector3.up*FloorHeight;
    }

    /// <summary>
    /// シート外周の四隅を反時計回りに求め、通行用の床にも同一の面を使用します。
    /// 引数は室番号（int）です。返り値は床の四隅（Vector3[]）です。
    /// </summary>
    internal static Vector3[] FloorCorners(int index)
    {
        var p=Center(index);var x=Along*(Width/2+.10f);var z=Inland*(Depth/2+.10f);
        return new[]{p-x-z,p+x-z,p+x+z,p-x+z};
    }

    /// <summary>
    /// 柱と区別して室内を検知し、開いた正面から入退出できる両室を組み立てます。
    /// 引数は親（Transform）です。返り値はありません。
    /// </summary>
    internal static void Build(Transform parent)
    {
        for(int index=0;index<Distances.Length;index++)
        {
            var room=new GameObject(Prefix+(index+1)).transform;
            room.SetParent(parent,false);
            room.SetPositionAndRotation(Center(index),Quaternion.LookRotation(Inland));
            var inside=Anchor(room,"室内判定",new Vector3(0,1.48f,0),Vector3.forward).gameObject.AddComponent<BoxCollider>();
            inside.size=new Vector3(Width-.12f,3.18f,Depth-.12f);inside.isTrigger=true;

            Anchor(room,"チャイム",new Vector3(2.24f,2.10f,-3.9f),Vector3.forward);
            float side=index==0 ? 1f : -1f;
            Vector3 outward=Vector3.right*side;
            Anchor(room,"鏡",new Vector3(side*5.958f,1.59f,0),-outward);
            Anchor(room,"室内の操作盤",new Vector3(side*5.91f,1.52f,3.08f),-outward);
            Anchor(room,"動画の操作盤",new Vector3(side*5.91f,1.32f,.22f+side*1.34f),outward);
            Anchor(room,"動画のURL入力",new Vector3(side*5.91f,1.32f,.22f),outward);
            Anchor(room,"ペン台",new Vector3(side*5.91f,1.33f,-2.55f),outward);
            var screen=index==0 ? Anchor(room,"映像",new Vector3(5.905f,2.465f,-.33f),-outward) :
                Anchor(room,"映像",new Vector3(-.25f,1.72f,3.91f),Vector3.back);
            if(index==0) screen.localScale=new Vector3(.565f,.565f,1f);
            var canvas=new ToyosuMesh();
            canvas.Quad(new Vector3(2.03f,-1.142f,0),new Vector3(-2.03f,-1.142f,0),
                new Vector3(-2.03f,1.142f,0),new Vector3(2.03f,1.142f,0),Vector3.forward,1,1);
            canvas.Save(screen,"室内の上映面",Cloth("上映面の黒",new Color(.04f,.038f,.033f),null));

            // ----------------------------------------
            Structure(room,index);
        }
    }

    /// <summary>
    /// 組み立てに使う材質を、夜の公園で見える反射率と布地の実寸で保存します。
    /// 引数は材質名（string）、地色（Color）、園内画像名（string、未使用時null）です。返り値は材質（Material）です。
    /// </summary>
    static Material Cloth(string name,Color tint,string texture,int kind=0,int culling=0)
    {
        var material=new Material(Shader.Find("Toyosu/TentCloth")) {color=tint};
        material.SetFloat("_Kind",kind);material.SetFloat("_Cull",culling);
        if(texture!=null) material.mainTexture=AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Toyosu/Garden/"+texture);
        return ToyosuWorld.Store(material,name);
    }

    /// <summary>
    /// 透過設定がもう一室へ漏れないよう、各室専用の外皮・骨組み・入口床の材質を保存します。
    /// 引数 index（int）は室、name（string）は名称、color（Color）は色、texture（string）は織布、kind・role（int）は材質と室内役割。返り値は材質（Material）です。
    /// </summary>
    static Material RoomCloth(int index,string name,Color color,string texture,int kind,int role)
    {
        var material=Cloth("テント"+(index+1)+"の"+name,color,texture,kind);
        material.SetFloat("_EquipmentWall",index+1); material.SetFloat("_ViewRole",role); material.SetFloat("_OpenInside",0);
        EditorUtility.SetDirty(material); return material;
    }

    /// <summary>
    /// 柱・梁・折れ屋根・縫い合わせた側幕・入口脇の幕・全面敷きの床シートを張ります。
    /// 引数は室の親（Transform）、室番号（int）です。返り値はありません。
    /// </summary>
    static void Structure(Transform room,int index)
    {
        var metal=new ToyosuMesh();var roof=new ToyosuMesh();var curtain=new ToyosuMesh();var floor=new ToyosuMesh();
        var binding=new ToyosuMesh();var lamps=new ToyosuMesh();
        float x=Width/2,z=Depth/2;const float eave=3.16f;const float crown=4.35f;
        var up=Vector3.up;
        for(int side=-1;side<=1;side+=2)
        {
            for(int post=0;post<=2;post++)
            {
                var foot=new Vector3(side*x,0,Mathf.Lerp(-z,z,post/2f));
                metal.Tube(foot,foot+up*eave,.048f);
                metal.Box(foot+up*.016f,Vector3.right*.10f,up*.016f,Vector3.forward*.10f);
                metal.Tube(foot+up*eave,foot+up*crown-Vector3.right*(side*x),.049f);
            }
            var a=new Vector3(side*x,.035f,-z);var b=new Vector3(side*x,.035f,z);
            Wall(curtain,a,b,eave-.035f,Vector3.right*side);
            Solid(room,"側幕の当たり",new Vector3(side*x,eave/2,0),new Vector3(.08f,eave,Depth));
            metal.Tube(a+up*eave,b+up*eave,.045f);
            var outer=new Vector3(side*(x+.2f),eave,-z-.2f);
            var outerEnd=outer+Vector3.forward*(Depth+.4f);
            var peak=new Vector3(0,crown,-z-.2f);var peakEnd=peak+Vector3.forward*(Depth+.4f);
            for(int panel=0;panel<6;panel++)
            {
                float f=panel/6f,g=(panel+1f)/6f;
                var low=Vector3.Lerp(outer,peak,f)-up*(.085f*Mathf.Sin(Mathf.PI*f));
                var high=Vector3.Lerp(outer,peak,g)-up*(.085f*Mathf.Sin(Mathf.PI*g));
                var across=Vector3.forward*(Depth+.4f);
                roof.Quad(low,low+across,high+across,high,up,Depth+.4f,(x+.2f)/6f,0,(x+.2f)*f);
            }
            binding.Tube(outer,outerEnd,.031f);
            for(int seam=1;seam<5;seam++)
            {
                var offset=Vector3.forward*(seam*(Depth+.4f)/5);
                binding.Tube(outer+offset,peak+offset,.013f,6);
            }
            var edge=new Vector3(side*x,.035f,-z);var opening=new Vector3(side*1.37f,.035f,-z);
            Wall(curtain,edge,opening,eave-.035f,Vector3.back);
            Solid(room,"入口脇の側幕",new Vector3(side*(x+1.37f)*.5f,eave/2,-z),new Vector3(x-1.37f,eave,.08f));
            binding.Tube(opening,opening+up*eave,.035f);
            // 天井近くの妻側も張り、三角の屋根裏の輪郭を両妻から読めるようにします。
            foreach(float sign in new[]{-1f,1f})
            {
                var end=new Vector3(0,eave,sign*z);var gable=end+up*(crown-eave);
                var corner=end+Vector3.right*(side*x);
                curtain.Quad(end,corner,gable,gable,Vector3.forward*sign,x,crown-eave);
            }
        }
        Wall(curtain,new Vector3(-x,.035f,z),new Vector3(x,.035f,z),eave-.035f,Vector3.forward);
        Solid(room,"奥幕の当たり",new Vector3(0,eave/2,z),new Vector3(Width,eave,.08f));
        metal.Tube(new Vector3(0,crown,-z),new Vector3(0,crown,z),.047f);
        // 透過時も名簿と動画操作盤が本物の取付桟に支えられるよう、各盤の背後に脚を設けます。
        foreach(string anchorName in new[]{"室内の操作盤","動画の操作盤","動画のURL入力"})
        {
            var panel=room.Find(anchorName);
            bool settings=anchorName=="室内の操作盤";
            Vector3 inward=panel.localRotation*(settings ? Vector3.forward : Vector3.back);
            Vector3 right=panel.localRotation*Vector3.right;
            foreach(float sign in new[]{-1f,1f})
            {
                var foot=panel.localPosition-inward*.012f+right*(sign*.52f);
                foot.y=.014f;
                metal.Tube(foot,foot+up*panel.localPosition.y,.023f,8);
                metal.Box(foot,right*.065f,up*.012f,inward*.052f);
            }
        }
        var top=FloorCorners(index);
        for(int i=0;i<top.Length;i++) top[i]=room.InverseTransformPoint(top[i]);
        floor.Quad(top[0],top[1],top[2],top[3],up,Width+.2f,Depth+.2f);
        for(int side=0;side<4;side++)
        {
            var a=top[side];var b=top[(side+1)%4];var outwards=((a+b)*.5f).normalized;
            floor.Quad(a-up*.12f,b-up*.12f,b,a,outwards);
        }
        // 同室の屋根と側幕だけが一つの材質を共有し、ほかの部屋の透過設定から独立させます。
        var cloth=RoomCloth(index,"深緑の帆布",new Color(.145f,.187f,.128f),"天幕の織り地.jpg",-1,0);
        roof.Save(room,"談話テントの縫製幕",cloth);
        curtain.Save(room,"外から見える談話テントの側幕",cloth);
        var roll=new ToyosuMesh();
        roll.Tube(new Vector3(-1.36f,2.79f,-4.07f),new Vector3(1.36f,2.79f,-4.07f),.105f,16);
        roll.Save(room,"巻き上げた正面幕",RoomCloth(index,"巻き幕",new Color(.139f,.174f,.12f),"天幕の織り地.jpg",-1,1));
        foreach(float tie in new[]{-.88f,.88f})
            binding.Tube(new Vector3(tie-.027f,2.79f,-4.07f),new Vector3(tie+.027f,2.79f,-4.07f),.111f,14);
        foreach(var light in new[]{new Vector3(-3.6f,2.87f,-1.7f),new Vector3(3.5f,2.87f,1.8f)})
        {
            metal.Tube(light+up*.03f,light+up*.69f,.011f,8);
            metal.Box(light,Vector3.right*.27f,up*.044f,Vector3.forward*.105f);
            lamps.Box(light-up*.05f,Vector3.right*.243f,up*.011f,Vector3.forward*.09f);
        }
        lamps.Save(room,"室内に吊るす軒灯",RoomCloth(index,"軒灯の乳白色カバー",new Color(1f,.92f,.76f),null,3,1));
        binding.Save(room,"談話テントの縫い縁",RoomCloth(index,"縫い縁の緑",new Color(.087f,.11f,.075f),null,2,1));
        var steel=metal.Save(room,"談話テント"+(index+1)+"の鋼材",RoomCloth(index,"亜鉛引き鋼管",new Color(.53f,.56f,.58f),null,2,1));
        steel.name="談話テントの鋼材";
        floor.Save(room,"談話室の床シート",RoomCloth(index,"織り床",new Color(.48f,.54f,.55f),"天幕の織り地.jpg",1,2));
    }

    /// <summary>
    /// 幕に実寸幅のうねりを入れて空の色と縫い目の明暗を表現します。
    /// 引数は描画先（ToyosuMesh）、両端・外向き法線（Vector3）、軒までの高さ（float）です。返り値はありません。
    /// </summary>
    static void Wall(ToyosuMesh mesh,Vector3 a,Vector3 b,float height,Vector3 normal)
    {
        var delta=b-a;
        int spans=Mathf.CeilToInt(delta.magnitude/.24f);
        for(int i=0;i<spans;i++)
        {
            float t=(float)i/spans,u=(i+1f)/spans;
            var p=Vector3.Lerp(a,b,t);var q=Vector3.Lerp(a,b,u);
            var low=p+normal*(.022f*Mathf.Sin(i*1.8f));var high=q+normal*(.022f*Mathf.Sin((i+1)*1.8f));
            mesh.Quad(low,high,q+Vector3.up*height,p+Vector3.up*height,normal,delta.magnitude/spans,height,t*delta.magnitude);
        }
    }

    /// <summary>
    /// 幕の見えている位置に乗り越しを防ぐ物理面を作ります。
    /// 引数は親（Transform）、名前（string）、室内位置・大きさ（Vector3）です。返り値はありません。
    /// </summary>
    static void Solid(Transform root,string name,Vector3 position,Vector3 size)
    {
        var t=Anchor(root,name,position,Vector3.forward);t.gameObject.AddComponent<BoxCollider>().size=size;
    }

    /// <summary>
    /// 計器の設置面を名前と室内座標で固定します。
    /// 引数は親（Transform）、名前（string）、位置・正面（Vector3）です。返り値は取付点（Transform）です。
    /// </summary>
    static Transform Anchor(Transform parent,string name,Vector3 position,Vector3 forward)
    {
        var t=new GameObject(name).transform;t.SetParent(parent,false);t.localPosition=position;t.localRotation=Quaternion.LookRotation(forward);return t;
    }
}
