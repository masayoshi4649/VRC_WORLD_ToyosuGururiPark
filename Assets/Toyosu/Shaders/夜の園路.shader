Shader "Toyosu/ParkFinish"
{
    Properties
    {
        _MainTex ("表面",2D)="white" {}
        _BumpMap ("舗装の凹凸",2D)="bump" {}
        _Illumination ("照度分布",2D)="gray" {}
        _Color ("素材の色",Color)=(1,1,1,1)
        _Emission ("灯具の輝度",Float)=0
        _Mode ("表面の種類",Float)=0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "富士見橋側の園灯.cginc"
            sampler2D _MainTex,_BumpMap,_Illumination;
            float4 _MainTex_ST,_Color;
            float _Emission,_Mode;
            struct O { float4 pos:SV_POSITION; float2 uv:TEXCOORD0; float3 world:TEXCOORD1; float3 normal:TEXCOORD2; UNITY_VERTEX_OUTPUT_STEREO };
            /*
             * 実距離の模様座標と照度参照位置を計算します。
             * 引数は頂点（appdata_base）。返り値は補間する頂点属性（O）。
             */
            O vert(appdata_base v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                O o; UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos=UnityObjectToClipPos(v.vertex);
                o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
                o.normal=UnityObjectToWorldNormal(v.normal);
                float2 uv = _Mode>3.5 ? o.world.xz : v.texcoord;
                if (_Mode>.5 && _Mode<2.5) uv=uv.yx;
                o.uv=TRANSFORM_TEX(uv,_MainTex); return o;
            }
            // ----------------------------------------
            /*
             * 街灯と足元灯の事前計算した照度を表面に合成します。
             * 引数は補間した表面属性（O）。返り値は描画色（float4）。
             */
            float4 frag(O i):SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 n=normalize(i.normal);
                float3 light=tex2D(_Illumination,(i.world.xz+float2(60,85))/160).rgb;
                float2 south=i.world.xz-float2(-13.21,-28.49);
                float along=dot(south,float2(.635,-.7725));
                float inland=dot(south,float2(.7725,.635));
                if (along>46 && along<389 && inland>=-1 && inland<64)
                    light+=float3(.69,.64,.51)*ToyosuSouthLamp(along,inland)*smoothstep(46,58,along);
                float3 diffuse=tex2D(_MainTex,i.uv).rgb*_Color.rgb;
                if (_Mode>3.5)
                {
                    // 東京都点群の広場表面から計測した二方向の帯。距離と起点の単位はメートル。
                    float2 plan=float2(dot(i.world.xz,float2(.77048,.63746)),
                                       dot(i.world.xz,float2(.63634,-.77141)))-float2(1.491,1.997);
                    float2 pitch=float2(2.896,2.888);
                    float2 distanceToBand=abs(frac(plan/pitch+.5)-.5)*pitch;
                    float2 aa=clamp(fwidth(plan)*.55,.0006,.12);
                    float2 bands=1-smoothstep(.075-aa,.075+aa,distanceToBand);
                    float band=max(bands.x,bands.y);

                    // ----------------------------------------
                    // 帯の間に半枚ずつずらした矩形平板を敷き、淡色の帯も短い石に区切る。
                    float2 local=(frac(plan/pitch)*pitch-.075)/(pitch-.15);
                    float2 course=local*float2(9,18);
                    course.x+=.5*fmod(max(0,floor(course.y)),2.);
                    float2 cell=floor(course);
                    float2 tile=frac(course);
                    float2 tileSize=(pitch-.15)/float2(9,18);
                    float2 edge=min(tile,1-tile)*tileSize;
                    float2 join=1-smoothstep(.0025-aa,.0025+aa,edge);
                    float joint=max(join.x,join.y);
                    float2 bandStone=abs(frac(plan/(pitch/10)+.5)-.5)*(pitch/10);
                    float2 edging=1-smoothstep(.0022-aa,.0022+aa,bandStone);
                    float bandJoint=(bands.x>bands.y)?edging.y:edging.x;
                    float2 index=floor(plan/pitch)*float2(9,18)+cell;
                    float variation=frac(sin(dot(index,float2(12.9898,78.233)))*43758.5453);
                    float2 atlas=fmod(abs(index),4.);
                    float2 grainUV=(atlas+.045+tile*.91)*.25;
                    float2 grainStep=.2275/tileSize;
                    float3 grit=tex2Dgrad(_MainTex,grainUV,ddx(plan)*grainStep,ddy(plan)*grainStep).rgb;
                    float3 stone=float3(.511,.479,.412);
                    float3 pale=float3(.695,.687,.682);
                    float average=.51;
                    #ifndef UNITY_COLORSPACE_GAMMA
                    stone=GammaToLinearSpace(stone);
                    pale=GammaToLinearSpace(pale);
                    average=.224;
                    #endif
                    float grain=clamp(dot(grit,float3(.25,.58,.17))/average,.60,1.42);
                    diffuse=lerp(stone*(.94+.12*variation)*(1-.24*joint),
                                 pale*(1-.19*bandJoint),band)*(.82+.18*grain)*_Color.rgb;
                }
                // ----------------------------------------
                float bump=1;
                if (_Mode>.5 && _Mode<1.5)
                    bump=saturate(.89+dot(UnpackNormal(tex2D(_BumpMap,i.uv)).xy,float2(.45,.31)));
                float3 c=diffuse*(float3(.115,.15,.22)+light*1.55)*(.63+.37*max(n.y,0))*bump;
                if (_Mode>2.5 && _Mode<3.5)
                {
                    float fres=pow(1-saturate(dot(n,normalize(_WorldSpaceCameraPos-i.world))),3);
                    c+=float3(.022,.034,.049)*(.24+fres)*(light.r+.29);
                }
                c+=_Emission*_Color.rgb;
                return float4(c,1);
            }
            ENDCG
        }
    }
}
