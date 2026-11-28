Shader "豊洲/湾岸の夜景"
{
    Properties
    {
        _MainTex ("窓と外装", 2D) = "white" {}
        _PhotoCoverage ("撮影方位の有効範囲", 2D) = "black" {}
        _MarketShore ("市場正面の国土地理院空中写真", 2D) = "gray" {}
        _ParkGround ("北東護岸の実測範囲", 2D) = "black" {}
        _DockGround ("旧造船所の実測地表", 2D) = "black" {}
        _BridgePhoto ("晴海大橋と高架の外装写真", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "../Shaders/園路から見る遠景.cginc"
            sampler2D _MainTex, _PhotoCoverage, _MarketShore, _ParkGround;
            sampler2D _DockGround, _BridgePhoto;
            struct Input
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct Output
            {
                float4 pos : SV_POSITION;
                float4 worldKind : TEXCOORD0;
                float3 normal : TEXCOORD1;
                float2 uv : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            /*
             * 頂点を投影し、都市材質種別と地理座標を転送します。
             * 引数 v は Input 型のメッシュ頂点です。返り値は Output 型の補間値です。
             */
            Output vert(Input v)
            {
                Output o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(Output, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldKind = float4(mul(unity_ObjectToWorld, v.vertex).xyz, round(v.color.r * 255.0));
                o.normal = UnityObjectToWorldNormal(v.normal);
                o.uv = v.uv;
                return o;
            }

            // ----------------------------------------

            /*
             * 夜景の参照色をプロジェクトの色空間に変換します。
             * 引数 rgb は half3 型のガンマ色です。返り値は half3 型の出力色です。
             */
            half3 NightColor(half3 rgb)
            {
                #ifndef UNITY_COLORSPACE_GAMMA
                return GammaToLinearSpace(rgb);
                #else
                return rgb;
                #endif
            }

            /*
             * 窓の明かり、橋の主塔と吊り材、岸壁面を材質種別ごとに描画します。
             * 引数 i は Output 型の補間値です。返り値は half4 型の不透明色です。
             */
            half4 frag(Output i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float kind = i.worldKind.w;
                float3 p = i.worldKind.xyz;
                if (kind < 15.5 && dot(p.xz,p.xz) > 250.0*250.0)
                {
                    // 実写は原点中心・半径600mの円筒。左右の眼と各座席から同じ円筒へ投影する。
                    float2 eye = _WorldSpaceCameraPos.xz;
                    float2 ray = normalize(p.xz-eye);
                    float along = dot(eye,ray);
                    float t = -along + sqrt(max(0.0,along*along+600.0*600.0-dot(eye,eye)));
                    float2 hit = eye + t*ray;
                    float bearing = frac(atan2(hit.x,hit.y)*.1591549431+1.);
                    float coverage = tex2D(_PhotoCoverage,float2(bearing,.5)).r;
                    // 写真端で徐々に実写が透ける範囲は地物の輪郭を残す。
                    clip(.98-coverage*ToyosuHorizonWeight(eye));
                }
                float3 n = normalize(i.normal);
                half3 c;
                if (kind < 9.0)
                {
                    float2 cell = float2(fmod(kind, 4.0), floor(kind / 4.0));
                    float2 factor = float2(.25, .5);
                    float2 uv = (cell + frac(i.uv)) * factor;
                    c = tex2Dgrad(_MainTex, uv, ddx(i.uv)*factor, ddy(i.uv)*factor).rgb;
                    // 個別の外装資料がない遠方の街区は、窓列の光量を距離に合わせて抑える。
                    float haze=smoothstep(550.,3200.,length(p.xz));
                    c = lerp(c, c*NightColor(half3(.61,.65,.71))+NightColor(half3(.055,.064,.078)),haze);
                    float shade = .74 + .13*n.x + .13*n.z;
                    c *= shade;
                    c = lerp(c, NightColor(half3(.119,.141,.166)) * shade, smoothstep(.20,.68,abs(n.y)));
                }
                else if (kind < 11.5)
                {
                    float along = dot(p.xz-float2(-1183.87,-634.56),float2(.93178,-.363025));
                    float towers = (1.0-smoothstep(4.0,12.0,abs(abs(along)-285.0))) * smoothstep(5.,29.,p.y);
                    float cable = smoothstep(62.,66.,p.y);
                    float nearLamp = abs(frac(along / 11.5)-.5);
                    half3 deck = lerp(half3(.34,.39,.43),half3(.96,.82,.56), (1.-smoothstep(.025,.10,nearLamp)) * smoothstep(48.,53.,p.y));
                    half3 steel = lerp(deck,half3(.48,.71,.69),cable);
                    steel = lerp(steel,half3(.98,.91,.78),towers);
                    c = NightColor(steel * (.85+.15*abs(n.z)));
                }
                else if (kind > 12.5 && kind < 14.5)
                {
                    half3 photo = tex2D(_BridgePhoto,i.uv).rgb;
                    #ifndef UNITY_COLORSPACE_GAMMA
                    photo = LinearToGammaSpace(photo);
                    #endif
                    // 写真に残る防音板・橋脚の目地を保ち、園路を向く側面では道路灯の反射を加える。
                    float side = 1.0 - abs(n.y);
                    // 走行映像4分12秒。下段の鋼桁は淡青色、中央の高速道路の遮音板は白灰色に見える。
                    half3 paint = kind > 13.5 ? half3(.83,.98,1.13) : half3(1.02,1.,.98);
                    c = NightColor(photo*(.46 + .29*side)*paint + half3(.066,.080,.099));
                }
                else if (kind < 15.5)
                {
                    c = NightColor(half3(.30,.32,.33) * (.77+.21*n.y+.08*n.z));
                }
                else if(kind<16.5)
                {
                    ToyosuClipNorthGround(p.xz,_ParkGround);
                    float2 dockUv=(p.xz-float2(1140.,1158.))/512.;
                    if(all(dockUv>=0.) && all(dockUv<=1.) && tex2D(_DockGround,dockUv).r>.5) discard;
                    // 南東沿岸は東京都の測量から復元した遊歩道・芝生・護岸の高さを表示する。
                    float2 shore=p.xz-float2(-13.21,-28.49);
                    float2 park=float2(dot(shore,float2(.635,-.7725)),dot(shore,float2(.7725,.635)));
                    if (all(park>=0.) && all(park<=float2(375.5,60.))) discard;
                    c = NightColor(half3(.085,.099,.106) * (.78+.20*n.y));
                    float2 rel=p.xz-float2(250.,100.);
                    float a=dot(rel,float2(.76822,.64018)),d=dot(rel,float2(-.64018,.76822));
                    float area=smoothstep(-43.,-34.,a)*(1.-smoothstep(366.,383.,a))*smoothstep(32.,40.,d)*(1.-smoothstep(98.,105.,d));
                    if(area>.001)
                    {
                        float2 uv=float2((a+45.)/430.,(d+35.)/160.);
                        half3 ground=tex2D(_MarketShore,uv).rgb;
                        #ifndef UNITY_COLORSPACE_GAMMA
                        ground=LinearToGammaSpace(ground);
                        #endif
                        float lamp1=(frac((a+30.)/20.8+.5)-.5)*20.8;
                        float lamp2=(frac((a+26.)/29.4+.5)-.5)*29.4;
                        float2 offset1=float2(lamp1*.14,(d-47.9)*.14),offset2=float2(lamp2*.13,(d-83.)*.15);
                        float light=.50*exp2(-dot(offset1,offset1))+.58*exp2(-dot(offset2,offset2));
                        half3 appearance=.035+ground*half3(.40,.42,.45)+light*(.13+ground*.73);
                        c=lerp(c,NightColor(appearance),area);
                    }
                }
                else
                {
                    // 低層付属棟の実立面。市場の連続した庇とその下のガラスを冷白色灯が照らす。
                    float along=dot(p.xz-float2(250.,100.),float2(.76822,.64018));
                    float h=p.y-5.77;
                    float joint=abs(frac(along/2.22+.5)-.5);
                    float pane=smoothstep(.023,.11,joint);
                    float glass=smoothstep(1.02,1.27,h)*(1.-smoothstep(3.06,3.34,h));
                    float fixture=(frac((along+30.)/6.9+.5)-.5)*6.9;
                    float rhythm=exp2(-fixture*fixture*.49);
                    float strip=exp2(-abs(h-4.83)*4.);
                    float down=exp2(-abs(h-4.18)*.71);
                    half3 finish=half3(.29,.32,.34)+half3(.17,.19,.21)*down;
                    half3 windows=lerp(half3(.10,.14,.16),half3(.40,.48,.51),pane*(.36+.64*rhythm));
                    finish=lerp(finish,windows,glass);
                    finish+=half3(.38,.43,.49)*(strip*(.64+.36*rhythm)+rhythm*down*.48);
                    c=NightColor(lerp(finish,half3(.25,.28,.31),smoothstep(.50,.86,abs(n.y))));
                }
                return half4(c,1);
            }
            ENDCG
        }
    }
}
