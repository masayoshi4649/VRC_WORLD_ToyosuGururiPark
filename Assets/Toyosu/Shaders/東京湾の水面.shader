Shader "Toyosu/HarbourWater"
{
    Properties
    {
        [HideInInspector] _FireworkLight ("水面に届く色火",Vector)=(0,0,0,0)
        [HideInInspector] _FireworkOrigin ("打ち上げ位置",Vector)=(0,0,0,0)
        _Shore ("対岸の灯り",2D)="black" {}
        _Ripple ("現地の細波",2D)="gray" {}
        _HarbourReflection ("反射する街並み",2D)="black" {}
        _ReflectionOrigin ("反射撮影位置",Vector)=(0,0,0,0)
        [HideInInspector] _MiddleReflection ("市場前の反射と深度",2D)="black" {}
        [HideInInspector] _NorthReflection ("豊洲公園の反射と深度",2D)="black" {}
        [HideInInspector] _NorthDockLight ("クレーンの反射光量",2D)="black" {}
        [HideInInspector] _NorthDockRect ("反射に写ったクレーンの範囲",Vector)=(0,0,0,0)
        [HideInInspector] _MiddleOrigin ("市場前の反射撮影位置",Vector)=(0,0,0,0)
        [HideInInspector] _NorthOrigin ("豊洲公園の反射撮影位置",Vector)=(0,0,0,0)
        _ReflectionCoverage ("対岸写真の方位",2D)="black" {}
        _WaveStrength ("水面の傾き",Range(0,3))=2.0
        _FoamStrength ("時折砕ける波頭",Range(0,1))=1
        [HideInInspector] _WaveTime ("撮影時の秒数",Float)=-1
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+15" }
        Pass
        {
            Stencil { Ref 32 WriteMask 32 Comp Always Pass Replace }
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "反射の参照.cginc"
            #include "園路から見る遠景.cginc"
            sampler2D _Shore,_Ripple;
            float _WaveStrength,_FoamStrength,_WaveTime;
            float4 _FireworkLight, _FireworkOrigin;
            struct O { float4 pos:SV_POSITION; float3 world:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            /*
             * 風向きの異なる二つのうねりの位相を求めます。
             * 引数 p（float2）は水平位置、time（float）は経過秒です。返り値（float2）は位相です。
             */
            float2 WavePhase(float2 p,float time)
            {
                return float2(dot(p,float2(.32,.42))-time*1.12,dot(p,float2(.53,-.17))-time*.86);
            }
            /*
             * 水面頂点を投影します。
             * 引数はモデル座標（appdata_base）。返り値は座標一式（O）。
             */
            O vert(appdata_base v)
            {
                UNITY_SETUP_INSTANCE_ID(v); O o; UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
                float2 edge=min(o.world.xz+160,112-o.world.xz);
                float relief=smoothstep(0,18,min(edge.x,edge.y));
                float2 phase=WavePhase(o.world.xz,_WaveTime<0?_Time.y:_WaveTime);
                o.world.y+=dot(sin(phase),float2(.073,.037))*relief*_WaveStrength;
                o.pos=mul(UNITY_MATRIX_VP,float4(o.world,1)); return o;
            }
            // ----------------------------------------
            /*
             * 水の細波と視線方向の時間変化から反射光を計算します。
             * 引数は補間した水面位置（O）。返り値は不透明な水の色（float4）。
             */
            float4 frag(O i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 v=normalize(i.world-_WorldSpaceCameraPos);
                float2 p=i.world.xz;
                float time=_WaveTime<0?_Time.y:_WaveTime;
                float dist=distance(_WorldSpaceCameraPos,i.world);
                float2 baseUV=float2(dot(p,float2(-.136,.991)),dot(p,float2(-.991,-.136)))/18;
                float2 current=baseUV+float2(.0065,-.0105)*time;
                float2 bend=float2(sin(p.y*.078+time*.09),sin(p.x*.113-time*.101))*.04;
                float primary=tex2D(_Ripple,current+bend).r-.5;
                float fine=tex2D(_Ripple,baseUV*1.83+float2(time*.011,time*.017)+bend.yx).r-.5;
                float swell=tex2D(_Ripple,baseUV*.26+float2(time*.0017,-time*.0046)).r-.5;
                float ripple=primary*.66+fine*.23+swell*.22;
                float az=atan2(v.x,v.z)*.15915494;
                float u=frac(az+.010*ripple+.002*swell);
                float4 photo=tex2D(_Shore,float2(u,.5));
                photo.a*=ToyosuHorizonWeight(_WorldSpaceCameraPos.xz);
                float3 base=float3(.004,.009,.015);
                float spec=smoothstep(-.12,.31,ripple);
                float grazing=1-abs(v.y);
                float contrast=.4+.6*exp(-dist*.008);
                float glints=lerp(.29,.045+1.65*spec*spec,contrast);
                float3 light=lerp(float3(.013,.019,.029),photo.rgb,photo.a);
                float crossWave=tex2D(_Ripple,current*.94+float2(.39,.67)-bend).r-.5;
                float gust=.94+.14*sin(dot(p,float2(.031,.022))-time*.31)
                               +.08*sin(dot(p,float2(-.019,.043))+time*.22);
                float2 slope=float2(primary*.095+fine*.038+swell*.018,crossWave*.079+swell*.047)*gust;
                float2 phase=WavePhase(p,time);
                slope-=.073*float2(.32,.42)*cos(phase.x)+.037*float2(.53,-.17)*cos(phase.y);
                float3 normal=normalize(float3(slope.x*_WaveStrength,1,slope.y*_WaveStrength));
                float3 reflected=ToyosuReflectedHarbour(i.world,_WorldSpaceCameraPos,normal,
                    .35+saturate(dist/250)*.55);
                float fresnel=.18+.47*pow(saturate(grazing),4);
                float3 c=base*(.72+ripple*.55)+reflected*fresnel+light*.22*glints;
                // 風の強い帯で二つの波の山が重なった瞬間だけ、波頭に途切れた細い泡が現れます。
                float crest=dot(sin(phase),float2(.68,.32));
                float breaks=smoothstep(.87,.97,crest+.13*primary)*smoothstep(1.005,1.105,gust);
                float lace=smoothstep(-.04,.20,fine+.64*crossWave+.31*primary);
                float foam=breaks*lace*(1-smoothstep(58,168,dist))*saturate(_WaveStrength)*_FoamStrength;
                c=lerp(c,float3(.43,.52,.59),foam*.84);
                // 夜景の鏡像に加えて、その瞬間に開いた玉の光が波頭に細長く反射します。
                if (_FireworkLight.w > .001)
                {
                    float3 incident=normalize(_FireworkOrigin.xyz-i.world);
                    float3 ray=reflect(v,normal);
                    float2 sky=normalize(incident.xz+float2(.000001,0));
                    float2 waterRay=normalize(ray.xz+float2(.000001,0));
                    float crossAngle=sky.x*waterRay.y-sky.y*waterRay.x;
                    float elevation=(incident.y-ray.y);
                    float spread=exp(-crossAngle*crossAngle*530-elevation*elevation*36)*saturate(dot(sky,waterRay));
                    float wavelet=saturate(.38+primary*1.8+crossWave*.71);
                    c+=_FireworkLight.rgb*spread*pow(wavelet,4)*.85;
                }
                return float4(c,1);
            }
            ENDCG
        }
    }
}

