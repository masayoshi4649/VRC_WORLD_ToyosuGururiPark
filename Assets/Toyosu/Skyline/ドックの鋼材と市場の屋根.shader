Shader "豊洲/ドックの鋼材と市場の屋根"
{
    Properties
    {
        _MainTex ("市場の屋根の測量色", 2D) = "white" {}
        _Mode ("描画種別", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Geometry" "RenderType"="Opaque" }
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            #include "../Shaders/ドックの演色照明.cginc"
            sampler2D _MainTex;
            float _Mode;
            float _ToyosuDockBake;
            struct Source { float4 vertex:POSITION; float3 normal:NORMAL; float2 uv:TEXCOORD0;
                float4 color:COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Surface { float4 position:SV_POSITION; float3 normal:TEXCOORD0; float2 uv:TEXCOORD1;
                float3 world:TEXCOORD2; half3 color:COLOR; UNITY_VERTEX_OUTPUT_STEREO };

            /*
             * 機能：左右の目に同一位置のトラス、建築の軒、屋根を投影します。
             * 引数は原典の頂点（Source型）。返り値は補間用の頂点情報（Surface型）です。
             */
            Surface Vert(Source v)
            {
                Surface o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(Surface,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position=UnityObjectToClipPos(v.vertex);
                o.normal=UnityObjectToWorldNormal(v.normal);
                o.world=mul(unity_ObjectToWorld,v.vertex).xyz;
                o.uv=v.uv;
                o.color=v.color.rgb;
                return o;
            }

            // ----------------------------------------

            /*
             * 機能：屋上緑地・機器・採光帯に夜光を当て、鋼製部材は面の向きと実測色で描きます。
             * 引数は補間後の Surface 型。返り値はピクセルの不透明色（half4型）です。
             */
            half4 Frag(Surface i):SV_Target
            {
                half3 n=normalize(i.normal);
                half3 color=i.color*(.67+.19*abs(n.y)+.14*abs(n.z));
                if (_Mode>.5 && _Mode<1.5)
                {
                    half3 lamp=ToyosuDockColor();
                    if (_ToyosuDockBake > .5) lamp = _ToyosuDockBake > 1.5 ? 1 : 0;
                    color=lamp*(.83+.14*abs(n.y)+.08*abs(n.z));
                }
                else if (_Mode>1.5 && _Mode<2.5) color=i.color;
                else if (_Mode>9.5)
                {
                    float along=dot(i.world.xz-float2(250.,100.),float2(.76822,.64018));
                    float section=frac((along-37.)/71.88)*71.88;
                    float edge=min(min(abs(section-.4),abs(section-16.6)),min(abs(section-24.2),abs(section-40.1)));
                    float gold=exp2(-edge*edge*.34);
                    color=i.color*(.70+.09*abs(n.y))+half3(.37,.27,.13)*gold;
                }
                else if (_Mode>7.5)
                {
                    float3 p=i.world;
                    float leaf=sin(p.x*6.3+p.z*3.7+p.y*7.1)*sin(p.z*4.9-p.x*2.7+p.y*2.6);
                    float cluster=.62+.22*sin(p.x*2.6+p.z*1.7)+.13*sin(p.y*2.3-p.z*1.6);
                    color=i.color*(.75+.23*cluster+.16*leaf)*(.89+.11*abs(n.y));
                }
                else if (_Mode>6.5)
                {
                    float along=dot(i.world.xz,normalize(float2(n.z,-n.x)));
                    float course=(i.world.y+.14)/.62;
                    float seam=max(1.-smoothstep(.012,.055,abs(frac(course+.5)-.5)),
                        1.-smoothstep(.008,.026,abs(frac(along/2.16+floor(course)*.5+.5)-.5)));
                    float damp=smoothstep(-.28,1.25,i.world.y);
                    color=i.color*(.59+.22*damp-.12*seam+.09*abs(n.z));
                }
                else if (_Mode>4.5)
                {
                    half3 day=tex2D(_MainTex,i.uv).rgb;
                    #ifndef UNITY_COLORSPACE_GAMMA
                    day=LinearToGammaSpace(day);
                    #endif
                    color=_Mode>5.5 ? day : (.026+day*half3(.36,.40,.48))*(.88+.12*abs(n.y));
                }
                #ifndef UNITY_COLORSPACE_GAMMA
                color=GammaToLinearSpace(color);
                #endif
                return half4(color,1);
            }
            ENDCG
        }
    }
}
