using UnityEngine;
using System.IO;

/// <summary>大橋の下を歩いて見える鋼板、主桁の下フランジ、横桁、補剛板を組み立てます。</summary>
internal static class ToyosuBridgeUndersides
{
    // 各断面は陸向き距離・測線の始端・終端・中央下面高の順。単位はすべてメートル。
    // 豊洲大橋の端の張り出しを除く下面、晴海大橋の二本は別々の道路床版から採寸。
    static readonly Vector4[] Toyosu = {
        new Vector4(-45,793.0f,824.8f,11.82f), new Vector4(-20,791.4f,823.2f,10.61f),
        new Vector4(0,790.0f,821.8f,9.57f), new Vector4(20,788.6f,820.4f,8.47f),
        new Vector4(23,788.4f,820.2f,8.32f)
    };
    static readonly Vector4[] HarumiSouth = {
        new Vector4(-45,1276.2f,1292.2f,13.78f), new Vector4(-20,1279.6f,1296.6f,12.64f),
        new Vector4(0,1281.4f,1299.4f,11.74f), new Vector4(20,1282.4f,1301.0f,10.88f),
        new Vector4(40,1283,1302,10.26f), new Vector4(47,1283.2f,1302.3f,10.02f)
    };
    static readonly Vector4[] HarumiNorth = {
        new Vector4(-45,1315.8f,1333.2f,12.92f), new Vector4(-20,1312.4f,1331,11.98f),
        new Vector4(0,1310.2f,1329.6f,10.96f), new Vector4(20,1308.6f,1328.5f,9.83f),
        new Vector4(40,1308,1327.2f,8.83f), new Vector4(47,1307.8f,1326.8f,8.45f)
    };

    /// <summary>
    /// 三つの道路床版へ、動画で区別できる下面の部材を付けます。
    /// 引数はシーンの親（Transform）。返り値はありません（void）。
    /// </summary>
    internal static void Build(Transform root)
    {
        var paint = Shader.Find("Toyosu/PaintedBridgeSteel");
        if (!paint) throw new System.IO.InvalidDataException("橋桁用の塗装シェーダーが見つかりません。");
        var web = ToyosuWorld.Store(new Material(paint) { color = new Color(.58f,.61f,.63f) }, "大橋の淡灰色の塗装鋼板");
        var flange = ToyosuWorld.Store(new Material(paint) { color = new Color(.37f,.405f,.43f) }, "大橋の桁下面と下フランジ");
        var deck = ToyosuWorld.Store(new Material(paint) { color = new Color(.31f,.33f,.345f) }, "大橋の奥まった床版裏");
        AddSpan(root, "豊洲大橋", Toyosu, 4, 4.0f, .82f, web, flange, deck);
        AddSpan(root, "晴海大橋南側", HarumiSouth, 3, 3.0f, .91f, web, flange, deck);
        AddSpan(root, "晴海大橋北側", HarumiNorth, 3, 3.0f, .91f, web, flange, deck);
    }

    /// <summary>
    /// 両橋の実際の路面から描画用の下面にレイを飛ばし、頭上の余裕と表裏を確認します。
    /// 引数はありません。返り値はありません（void）。
    /// </summary>
    internal static void Verify()
    {
        var quay = ToyosuWalkArea.NorthQuay;
        var axis = (quay[1]-quay[0]).normalized;
        var inland = Vector3.Cross(Vector3.up,axis);
        var probe = new GameObject("橋下面の照合用") { hideFlags = HideFlags.HideAndDontSave };
        try
        {
            var surface = probe.AddComponent<MeshCollider>();
            Check("豊洲大橋",805,5);
            Check("晴海大橋南側",1291,27);
            Check("晴海大橋北側",1317,27);

            // ----------------------------------------
            /// <summary>
            /// 動画の通過地点で室外の歩道から道路床版を見上げます。
            /// 引数は橋名（string）、測線距離・陸向き距離（float）。返り値はありません（void）。
            /// </summary>
            void Check(string name, float s, float d)
            {
                var deck = GameObject.Find(name+"の歩道から見上げる床版裏");
                if (!deck || !deck.GetComponent<MeshRenderer>().enabled || !GameObject.Find(name+"の鋼桁の下フランジ"))
                    throw new InvalidDataException(name+"の桁を確認できません。");
                surface.sharedMesh = deck.GetComponent<MeshFilter>().sharedMesh;
                var p = quay[0]+axis*s+inland*d;
                if (!Physics.Raycast(p+Vector3.up*3.25f,Vector3.down,out var floor,3.25f,
                        Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
                    || !surface.Raycast(new Ray(floor.point,Vector3.up),out var soffit,18)
                    || soffit.distance<4.5f || soffit.distance>12 || soffit.normal.y>-.8f)
                    throw new InvalidDataException(name+"の下段遊歩道と桁の高さが整合しません。");
            }
        }
        finally { Object.DestroyImmediate(probe); }
    }

    // ----------------------------------------
    /// <summary>
    /// 動画の鋼板の並びを低い視点でも見分けられる段差として、測量断面の間に連続させます。
    /// 引数は親（Transform）、橋名（string）、断面列（Vector4[]）、主桁数（int）、
    /// 補剛板間隔・桁せい（float）、側板・下フランジ・床版の材質（Material）。返り値はありません（void）。
    /// </summary>
    static void AddSpan(Transform root, string name, Vector4[] sections, int girders, float spacing, float depth,
        Material webMaterial, Material flangeMaterial, Material deckMaterial)
    {
        var web = new ToyosuMesh();
        var flange = new ToyosuMesh();
        var deck = new ToyosuMesh();
        var axis = (ToyosuWalkArea.NorthQuay[1] - ToyosuWalkArea.NorthQuay[0]).normalized;
        var inland = Vector3.Cross(Vector3.up, axis);
        var start = sections[0].x;
        var end = sections[sections.Length - 1].x;
        for (int j = 1; j < sections.Length; j++)
        {
            float a = sections[j-1].x, b = sections[j].x;
            Slab(deck, a, b, .01f, .99f, .08f, -.045f);
            for (int i = 0; i < girders; i++)
            {
                float u = Mathf.Lerp(.065f,.935f,i/(float)(girders-1));
                Slab(web, a, b, u-.003f, u+.003f, -.04f, -depth);
                Slab(flange, a, b, u-.014f, u+.014f, -depth, -depth-.095f);
            }
        }
        for (float d = start + spacing; d < end - .22f; d += spacing)
        {
            for (int i = 0; i < girders; i++)
            {
                float u = Mathf.Lerp(.065f,.935f,i/(float)(girders-1));
                Slab(web, d, d+.045f, u-.012f, u+.012f, -.045f, -depth+.03f);
                Gusset(d,u,-1f);
                Gusset(d,u,1f);
            }
        }
        // 主桁の継手。撮影時に下面を通過すると、添接板と二列のボルトが見えます。
        for (float d=start+spacing*2.4f; d<end-.6f; d+=spacing*4)
        {
            for (int i=0;i<girders;i++)
            {
                float u=Mathf.Lerp(.065f,.935f,i/(float)(girders-1));
                Slab(web,d-.31f,d+.31f,u-.015f,u+.015f,-depth-.094f,-depth-.117f);
                for (int k=-1;k<=1;k++)
                    for (int side=-1;side<=1;side+=2)
                    {
                        var p=Point(d+.205f*k,u+side*.009f,-depth-.123f);
                        flange.Box(p,axis*.021f,Vector3.up*.012f,inland*.022f);
                    }
            }
        }
        for (float d = start + spacing*2; d < end - .28f; d += spacing*3)
        {
            Slab(web, d, d+.095f, .067f, .933f, -.05f, -depth*.72f);
            Slab(flange, d-.045f, d+.14f, .067f, .933f, -depth*.72f, -depth*.72f-.06f);
        }
        web.Save(root, name+"の主桁・横桁・補剛板", webMaterial);
        flange.Save(root, name+"の鋼桁の下フランジ", flangeMaterial);
        deck.Save(root, name+"の歩道から見上げる床版裏", deckMaterial);

        // ----------------------------------------
        /// <summary>
        /// 距離に応じて幅と標高を補間し、鋼板の角をワールド座標に変換します。
        /// 引数は陸向き距離・幅方向の比・下面からの比高（float）。返り値は頂点（Vector3）です。
        /// </summary>
        Vector3 Point(float d, float u, float height)
        {
            int j=1;
            while (j < sections.Length-1 && d > sections[j].x) j++;
            var a=sections[j-1]; var b=sections[j];
            var profile=Vector4.Lerp(a,b,Mathf.InverseLerp(a.x,b.x,d));
            return ToyosuWalkArea.NorthQuay[0]+axis*Mathf.Lerp(profile.y,profile.z,u)+inland*d
                +Vector3.up*(profile.w+height);
        }

        /// <summary>
        /// 歩道から見上げる補剛板の付け根に、桁から床版へ張り出す三角形のハンチを作ります。
        /// 引数は陸向き距離、桁の幅方向の比、張り出す側の符号（float）。返り値はありません（void）。
        /// </summary>
        void Gusset(float d, float u, float side)
        {
            var a=Point(d,u+side*.004f,-.045f);
            var b=a+axis*(side*.48f);
            var c=a+Vector3.down*(depth*.65f);
            var t=inland*.044f;
            web.Quad(a,b,c,c,-inland);
            web.Quad(a+t,b+t,c+t,c+t,inland);
            web.Quad(b,c,c+t,b+t,(axis*side+Vector3.down).normalized);
        }

        /// <summary>
        /// 二断面にまたがる鋼板の上面・下面・側面を同じ頂点位置で閉じます。
        /// 引数は描画先（ToyosuMesh）、両端距離・左右の比・上下の比高（float）。返り値はありません（void）。
        /// </summary>
        void Slab(ToyosuMesh mesh, float a, float b, float left, float right, float top, float bottom)
        {
            var al=Point(a,left,top); var ar=Point(a,right,top);
            var bl=Point(b,left,top); var br=Point(b,right,top);
            var h=Vector3.up*(bottom-top);
            mesh.Quad(al,ar,br,bl,Vector3.up);
            mesh.Quad(al+h,bl+h,br+h,ar+h,Vector3.down);
            mesh.Quad(al,bl,bl+h,al+h,-axis);
            mesh.Quad(ar,ar+h,br+h,br,axis);
            mesh.Quad(al,al+h,ar+h,ar,-inland);
            mesh.Quad(bl,br,br+h,bl+h,inland);
        }
    }
}
