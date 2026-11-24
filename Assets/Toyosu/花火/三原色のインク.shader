Shader "豊洲/三原色のインク"
{
    Properties
    {
        _Channel ("主成分（赤0・緑1・青2）",Float)=0
        _Ribbon ("保存した線の幅を展開",Float)=0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+2" "DisableBatching"="True" }
        Pass
        {
            Cull Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            float _Channel,_Ribbon;
            struct Input { float4 vertex:POSITION; float3 tangent:NORMAL; float2 uv:TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Surface { float4 position:SV_POSITION; float distance:TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            /*
             * 筆跡の接線に直交する方向に線幅を展開します。引数 v（Input）は頂点です。返り値（Surface）は投影位置と筆先からの距離です。
             */
            Surface vert(Input v)
            {
                Surface o; UNITY_SETUP_INSTANCE_ID(v); UNITY_INITIALIZE_OUTPUT(Surface,o); UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                float3 p=mul(unity_ObjectToWorld,v.vertex).xyz;
                if (_Ribbon>.5)
                {
                    float3 direction=mul((float3x3)unity_ObjectToWorld,v.tangent);
                    float3 side=cross(direction,_WorldSpaceCameraPos-p);
                    if (dot(side,side)<1.e-10) side=UNITY_MATRIX_I_V._m00_m10_m20;
                    p+=normalize(side)*v.uv.y*.0075;
                }
                o.position=UnityWorldToClipPos(p); o.distance=v.uv.x; return o;
            }

            // ----------------------------------------
            /*
             * ＵＶに記録した距離から静的なｓＲＧＢ色を決めます。引数 i（Surface）は描画点です。返り値（float4）は色空間を合わせた色です。
             */
            float4 frag(Surface i):SV_Target
            {
                float angle=i.distance*(6.28318530718/.76);
                float a=.41+.36*sin(angle);
                float b=.32+.25*sin(angle+2.1);
                float3 rgb=_Channel<.5 ? float3(1.,a,b) : (_Channel<1.5 ? float3(b,1.,a) : float3(a,b,1.));
                #ifndef UNITY_COLORSPACE_GAMMA
                rgb=GammaToLinearSpace(rgb);
                #endif
                return float4(rgb,1);
            }
            ENDCG
        }
    }
}
