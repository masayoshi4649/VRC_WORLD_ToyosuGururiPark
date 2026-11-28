Shader "豊洲/地物別の夜景"
{
    Properties
    {
        _MainTex ("原典の外装写真", 2D) = "gray" {}
        _Textured ("写真を持つ面", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float _Textured;
            struct V { float4 vertex:POSITION; float3 normal:NORMAL; float4 color:COLOR;
                float2 uv:TEXCOORD0; float2 face:TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct F { float4 pos:SV_POSITION; float4 world:TEXCOORD0; float3 normal:TEXCOORD1;
                float2 uv:TEXCOORD2; float2 face:TEXCOORD3; UNITY_VERTEX_OUTPUT_STEREO };
            /*
             * 実座標・地物種別と外装写真のＵＶを補間します。
             * 引数 v は V 型の頂点です。返り値は F 型の描画位置です。
             */
            F vert(V v)
            {
                F o;
                UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_OUTPUT(F,o); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex); o.world = float4(mul(unity_ObjectToWorld,v.vertex).xyz,round(v.color.r*255.));
                o.normal = UnityObjectToWorldNormal(v.normal); o.uv=v.uv; o.face=v.face;
                return o;
            }
            // ----------------------------------------
            /*
             * 同じ階・開口の明かりを左右の眼で一致させます。
             * 引数 p は float2 型の窓位置、返り値は float 型の0～1の点灯差です。
             */
            float Room(float2 p) { return frac(sin(dot(p,float2(53.217,21.327)))*9523.7373); }

            /*
             * 測量写真と、元解像度で抽出した開口の陰影の面積率を読みます。
             * 引数 uv は float2 型の写真座標です。返り値は half4 型の写真色と開口の割合です。
             */
            half4 Photo(float2 uv)
            {
                half4 rgba=tex2D(_MainTex,uv);
                #ifndef UNITY_COLORSPACE_GAMMA
                rgba.rgb=LinearToGammaSpace(rgba.rgb);
                #endif
                return rgba;
            }

            /*
             * 格子部材の中心からの距離と画面上の幅から、遠方でも滑らかな線を描きます。
             * 引数 phase は float 型の周期座標、width は float 型の部材半幅です。返り値は float 型の被覆率です。
             */
            float Steel(float phase,float width)
            {
                float aa=clamp(fwidth(phase)*.5,.015,.44);
                return 1.-smoothstep(width-aa,width+aa,abs(frac(phase+.5)-.5));
            }

            /*
             * 戸境や梁に遮られる一枚の窓の面積を、カメラの画素幅でなめらかに求めます。
             * 引数は周期座標・窓の半幅（float）。返り値は発光面の被覆率（float）です。
             */
            float Aperture(float phase,float halfWidth)
            {
                float aa=clamp(fwidth(phase)*.55,.014,.48);
                return 1.-smoothstep(halfWidth-aa,halfWidth+aa,abs(frac(phase)-.5));
            }

            /*
             * 測量外装の濃淡に、住戸・階ごとに独立した明かり、戸境柱と片側のカーテンを合わせます。
             * 引数は補間値（F）、測量写真と開口（half4）、壁の垂直率（float）。返り値は夜間の外装色（half3）です。
             */
            half3 BuildingAtNight(F i,half4 photo,float vertical)
            {
                float kind=i.world.w;
                bool residential=kind<3.5;
                float2 dim=residential?float2(4.34,3.23):float2(3.15,4.03);
                float2 face=(i.face-float2(1.32,2.8))/dim;
                float2 unit=floor(face);
                float random=Room(unit*.67+floor(unit/4.)*.89);
                float occupied=smoothstep(residential?.59:.47,residential?.75:.67,random);
                float width=residential?(.27+.075*Room(unit+4.7)):.36;
                float glazing=Aperture(face.x,width)*Aperture(face.y,residential?.255:.27);
                float panes=.68+.32*Aperture(face.x*2.,.42);
                float curtain=lerp(.53,1.,smoothstep(.14,.34,frac(face.x)+.25*Room(unit.yx+5.1)));
                float alpha=photo.a;
                float measured=.27+.73*smoothstep(.11,.72,alpha);
                half3 panel=(.023+photo.rgb*half3(.139,.151,.167))*(.86+.14*abs(i.normal.z));
                panel*=.76+.24*Aperture(face.y,.43);
                half3 light=lerp(half3(.85,.66,.40),half3(1.,.94,.79),Room(unit+11.3));
                if (!residential) light=lerp(light,half3(.78,.85,.86),.58);
                float paneLight=glazing*panes*curtain*(.038+occupied*measured*.99);
                return lerp(.037+photo.rgb*half3(.19,.19,.215),panel+light*paneLight,vertical);
            }

            /*
             * ららぽーとの低層棟では長いガラスの開口、落ち着いた上階と柱で切れる明るい店先を分けます。
             * 引数は補間値（F）、原典写真（half4）、壁の垂直率（float）。返り値は施設外装色（half3）です。
             */
            half3 RetailAtNight(F i,half4 photo,float vertical)
            {
                float2 module=(i.face-float2(1.7,3.1))/float2(5.9,5.05);
                float pane=Aperture(module.x,.412)*Aperture(module.y,.30);
                float opening=smoothstep(.14,.68,photo.a);
                float shop=.24+.76*Room(float2(floor(module.x*.5),floor(module.y)));
                float spill=exp2(-abs(i.world.y-8.8)*.30);
                half3 base=(.04+photo.rgb*half3(.235,.25,.27));
                half3 glow=lerp(half3(.85,.65,.39),half3(.75,.79,.77),shop*.83);
                return base+vertical*pane*opening*glow*(.06+.24*shop+.38*spill);
            }

            /*
             * 実写外装から外壁・ガラス・屋根を描き分け、塔および橋脚には撮影時の灯色を適用します。
             * 引数 i は F 型の補間値、返り値は half4 型の不透明色です。
             */
            half4 frag(F i):SV_Target
            {
                float kind=i.world.w; float3 p=i.world.xyz;
                half3 n=normalize(i.normal); half3 c;
                if(kind < 4.5)
                {
                    half4 facade=Photo(i.uv);
                    half3 day=facade.rgb;
                    half3 luma=half3(.28,.57,.15);
                    half lum=dot(day,luma);
                    float vertical = 1.-smoothstep(.26,.71,abs(n.y));
                    c=(.038+day*half3(.37,.38,.40))*(.88+.08*n.y+.06*n.z);
                    if(kind>2.5 && _Textured>.5)
                        c=BuildingAtNight(i,facade,vertical);
                    else if(kind<2.5)
                    {
                        c+=half3(.045,.052,.060)*vertical*_Textured*smoothstep(.47,.85,lum);
                    }
                }
                else if(kind<5.5)
                {
                    // 展望デッキからアンテナへ、撮影に写る淡金・緑・白の順に灯色が連なります。
                    float2 radial=p.xz-float2(3117.57,7511.26);
                    float az=atan2(radial.x,radial.y)*.15915494;
                    float decks=max(1.-smoothstep(6.,13.,abs(p.y-346.)),1.-smoothstep(4.,10.,abs(p.y-449.)));
                    float crossbars=max(Steel(az*12.+p.y/29.,.065),Steel(az*12.-p.y/29.,.065));
                    float rib=max(crossbars,Steel(az*15.,.075));
                    float roundness=.60+.40*abs(dot(normalize(radial+float2(.001,0)),float2(-.77,-.64)));
                    c=lerp(half3(.17,.20,.24),half3(.86,.74,.51),smoothstep(140.,315.,p.y));
                    c=lerp(c,half3(.32,.81,.56),smoothstep(448.,528.,p.y));
                    c=lerp(c,half3(.91,.94,.91),smoothstep(590.,610.,p.y));
                    float steelShade=lerp(.21+.75*rib,.82+.16*Steel(p.y/4.,.2),decks);
                    c*=roundness*lerp(steelShade,.82+.18*Steel(p.y/11.,.16),smoothstep(493.,523.,p.y));
                    if(p.y<70.) c=half3(.11,.13,.15)*(.74+.22*abs(n.z));
                }
                else if(kind<6.5 || (kind>8.5 && kind<9.5))
                {
                    float2 rel=p.xz-float2(464.74794,731.841);
                    float along=dot(rel,float2(-.5828,.8125)), across=abs(dot(rel,float2(.8125,.5828)));
                    float deckHeight=19.76-9.1*pow(abs(along)/275.,1.72);
                    float edge=exp2(-abs(p.y-deckHeight+.63)*1.30)*smoothstep(9.,15.1,across);
                    float delta=(frac(along/9.7+.5)-.5)*9.7;
                    float lamp=exp2(-delta*delta*.29);
                    c=half3(.27,.31,.33)*(.81+.17*n.y);
                    float deck=(1.-smoothstep(273.,282.,abs(along)))*smoothstep(7.,10.,p.y);
                    c+=deck*edge*(half3(.24,.31,.25)+half3(.49,.48,.43)*lamp);
                    if(kind>8.5) c=half3(.46,.55,.48)+half3(.50,.45,.41)*lamp;
                }
                else if(kind<8.5)
                {
                    float2 rel=p.xz-float2(464.74794,731.841);
                    float along=dot(rel,float2(-.5828,.8125));
                    float across=dot(rel,float2(.8125,.5828));
                    float foot=abs(along)<125.?65.:185.;
                    float arm=along-sign(along)*foot;
                    float d=abs(arm);
                    // 水面の根本の投光器から斜材へ向かって開く配光を側面・内側で描き分ける。
                    float centerLine=1.8+.95*max(0.,p.y-2.25);
                    float spread=(d-centerLine)/max(1.25,.22*p.y);
                    float beam=exp2(-spread*spread);
                    float facing=.30+.70*saturate(abs(dot(n.xz,float2(.8125,.5828))));
                    float spot=beam*(.68+.25*exp(-abs(p.y-5.)*.32))*facing;
                    float edge=1.-smoothstep(.15,.75,abs(d-centerLine-2.35));
                    float inner=1.-smoothstep(-.6,2.3,d-centerLine);
                    float blue=kind>7.5?1.:smoothstep(.5,4.2,arm)*(.48+.52*inner);
                    half3 light=lerp(half3(.61,.91,.33),half3(.16,.58,.97),blue);
                    half3 whiteCore=half3(.27,.22,.24)*smoothstep(.35,.77,spot);
                    c=half3(.16,.19,.18)+(light*(.20+1.04*spot+.15*edge)+whiteCore)*(.90+.10*smoothstep(2.,11.,abs(across)));
                }
                else if(kind<10.5)
                {
                    // 指定の市場夜景の銀灰色外装。上部の傾き、外装の分割目地、庇下の白色光を再現する。
                    float across=dot(p.xz-float2(250.,100.),float2(.768,.640));
                    float repeat=frac((across-37.)/71.88)*71.88;
                    float edge=min(min(abs(repeat-.4),abs(repeat-16.6)),min(abs(repeat-24.2),abs(repeat-40.1)));
                    float wide=1.42+.055*(p.y-18.);
                    float gold=exp2(-edge*edge/(wide*wide))*smoothstep(17.5,19.2,p.y);
                    float joint=smoothstep(.017,.07,abs(frac(across/1.82-p.y*.095+.5)-.5));
                    c=(half3(.38,.405,.43)*(.88+.12*joint)+half3(.50,.37,.18)*gold)*(.94+.06*n.y);
                }
                else if(kind<11.5) c=half3(.115,.134,.155);
                else if(kind<12.5)
                {
                    float a=dot(p.xz-float2(250.,100.),float2(.76822,.64018));
                    float pane=smoothstep(.055,.11,abs(frac(a/1.5+.5)-.5));
                    float alternating=.5+.5*cos(a*.83);
                    c=lerp(half3(.16,.18,.20),half3(.29,.37,.40)+half3(.20,.22,.23)*alternating,pane);
                }
                else if(kind<13.5) c=half3(.88,.94,1.);
                else if(kind<14.5) c=half3(.54,.50,.43);
                else if(kind<15.5) c=half3(.90,.15,.17);
                else if(kind<17.5) c=half3(.16,.18,.205)*(.73+.28*abs(n.y));
                else if(kind<18.5) c=half3(.27,.29,.30)*(.81+.18*abs(n.z));
                else if(kind<20.5) c=half3(.94,.97,1.);
                else if(kind<21.5)
                {
                    // 市場の設備塔には航空写真の縦目地・狭い開口を残し、足元と頂部の灯を別々に当てる。
                    half3 day=Photo(i.uv).rgb;
                    float2 local=p.xz-float2(353.01,253.22);
                    float cross=dot(local,float2(-.922,.388));
                    float3 normal=normalize(i.normal);
                    float face=.78+.22*abs(dot(normal.xz,float2(.768,.640)));
                    float fromLamp=(cross-3.2)/max(.9,(35.2-p.y)*.18);
                    float amber=exp2(-fromLamp*fromLamp)*exp2(-abs(p.y-27.4)*.13);
                    float low=exp2(-abs(p.y-6.8)*.195)*(.58+.42*exp2(-abs(cross+1.)*.60));
                    float tangent=dot(local,normalize(float2(normal.z+.0001,-normal.x)));
                    float2 join=abs(frac(float2(tangent/2.36,p.y/6.8)+.5)-.5);
                    float panel=smoothstep(.003,.011,min(join.x,join.y));
                    c=(.082+day*.54)*face*(.88+.12*panel)+half3(.34,.25,.13)*amber+half3(.32,.37,.42)*low;
                }
                else if(kind<22.5)
                {
                    half3 day=Photo(i.uv).rgb;
                    float glow=exp2(-abs(p.y-8.2)*.68)*(.45+.55*abs(n.z));
                    c=(.06+day*half3(.44,.48,.50))+half3(.09,.11,.13)*glow;
                }
                else if(kind < 23.5) c=RetailAtNight(i,Photo(i.uv),1.-smoothstep(.26,.71,abs(n.y)));
                else
                {
                    // 沿岸の小屋、展示施設・劇場は、原典写真の実際の開口・外壁材と庇を見せる。
                    half3 measured=Photo(i.uv).rgb;
                    float side=.85+.095*n.y+.075*dot(n.xz,float2(-.64,.77));
                    c=(.034+measured*half3(.39,.42,.46))*side;
                    if(kind>24.5 && kind<28.5)
                    {
                        float vertical=1.-smoothstep(.27,.75,abs(n.y));
                        float ribPitch=kind<25.5?.124:(kind<26.5?.188:.238);
                        float rib=Steel(i.face.x/ribPitch,.145)*vertical;
                        float panel=Steel(i.face.x/(kind<25.5?.91:1.82),.016)*vertical;
                        float flashing=Steel((p.y-6.24)/(kind<25.5?2.35:3.65),.012)*vertical;
                        half light=dot(measured,half3(.25,.61,.14));
                        c=(.050+measured*half3(.48,.49,.50))*side;
                        c*=1.-.18*rib-.21*panel-.11*flashing;
                        c+=half3(.026,.029,.032)*vertical*Steel(i.face.x/ribPitch-.18,.14);
                        if(kind>25.5 && kind<26.5)
                        {
                            // 劇場の鋼板と、原写真の看板・魚模様は同じ掲出高さで描き分けます。
                            float trim=smoothstep(12.9,13.5,p.y)*(1-smoothstep(21.5,22.1,p.y));
                            half chroma=max(measured.r,max(measured.g,measured.b))-min(measured.r,min(measured.g,measured.b));
                            c+=trim*(.045+measured*.28)*smoothstep(.035,.16,chroma)*vertical;
                            c+=.022*light*vertical;
                        }
                    }
                    else if(kind>28.5)
                        c=(.10+measured*half3(.65,.68,.70))*side;
                }
                #ifndef UNITY_COLORSPACE_GAMMA
                c=GammaToLinearSpace(c);
                #endif
                return half4(c,1);
            }
            ENDCG
        }
    }
}


