Shader "豊洲/接近時の規制帯"
{
    Properties
    {
        _Reach ("消灯する距離（メートル）", Range(1, 4)) = 2.4
    }
    SubShader
    {
        Tags { "Queue"="Transparent+12" "RenderType"="Transparent" "IgnoreProjector"="True" "DisableBatching"="True" }
        Pass
        {
            Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            float _Reach;
            struct inputVertex { float4 position : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct fragmentData { float4 position : SV_POSITION; float3 world : TEXCOORD0; float2 uv : TEXCOORD1; UNITY_VERTEX_OUTPUT_STEREO };

            /*
             * 各眼の投影位置と、面上で連続するメートル単位の距離を求めます。
             * 引数はメッシュの頂点（inputVertex）。返り値は補間する頂点情報（fragmentData）です。
             */
            fragmentData vert(inputVertex v)
            {
                fragmentData o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(fragmentData,o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.position=UnityObjectToClipPos(v.position);
                o.world=mul(unity_ObjectToWorld,v.position).xyz;
                o.uv=v.uv;
                return o;
            }

            // ----------------------------------------

            /*
             * 観察位置に最も近い面だけに赤い二重警告線と細い菱形の格子を重ねます。
             * 引数は面上の補間位置（fragmentData）。返り値は発光色と不透明度（float4）です。
             */
            float4 frag(fragmentData i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 eye=_WorldSpaceCameraPos;
                #if defined(USING_STEREO_MATRICES)
                eye=(unity_StereoWorldSpaceCameraPos[0]+unity_StereoWorldSpaceCameraPos[1])*.5;
                #endif
                float dist=distance(i.world,eye);
                clip(_Reach-dist);
                float reveal=1.-smoothstep(.55,_Reach,dist);
                float2 lattice=abs(frac(float2(i.uv.x+i.uv.y*.85,i.uv.x-i.uv.y*.85)/.28+.5)-.5);
                float gridInk=1.-smoothstep(.016,.05,min(lattice.x,lattice.y));
                float bar=abs(frac(i.uv.y/.68+.5)-.5)*.68;
                float rail=1.-smoothstep(.011,.019,bar);
                float dashes=step(.35,frac((i.uv.x+i.uv.y*.45)*5.));
                float secondary=(1.-smoothstep(.009,.015,abs(bar-.046)))*dashes;
                float light=max(rail,max(secondary*.77,gridInk*.47));
                return float4(1.0,.025+rail*.085,.035+rail*.075,reveal*(.025+.86*light));
            }
            ENDCG
        }
    }
}
