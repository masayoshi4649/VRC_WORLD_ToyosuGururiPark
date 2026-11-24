Shader "豊洲/キャビンの夜の窓"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"
            struct InputVertex { float4 vertex : POSITION; float3 normal : NORMAL; float2 uv : TEXCOORD0; float4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Pixel { float4 vertex : SV_POSITION; float2 uv : TEXCOORD0; float3 world : TEXCOORD1; float3 normal : TEXCOORD2; float4 tint : COLOR; UNITY_VERTEX_OUTPUT_STEREO };

            /*
             * 窓ごとに色ガラスの色と室内の点灯量を読み込みます。
             * 引数は頂点（InputVertex）、返り値は画素に渡す値（Pixel）です。
             */
            Pixel vert(InputVertex v)
            {
                Pixel result;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(result);
                result.vertex = UnityObjectToClipPos(v.vertex);
                result.uv = v.uv;
                result.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                result.normal = UnityObjectToWorldNormal(v.normal);
                result.tint = v.color;
                return result;
            }

            // ----------------------------------------

            /*
             * ガラス越しの室奥の間仕切りと天井灯、夜空と園路灯の映り込みを描きます。
             * 引数は補間済みの窓座標（Pixel）、返り値は夜景色（half4）です。
             */
            half4 frag(Pixel input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 view = normalize(_WorldSpaceCameraPos - input.world);
                float3 normal = normalize(input.normal);
                normal *= dot(normal, view) < 0 ? -1 : 1;
                float3 side = normalize(cross(float3(0, 1, 0), normal) + float3(.00001, 0, 0));
                float facing = saturate(dot(view, normal));
                float2 depthOffset = float2(dot(view, side), view.y) / max(.4, facing);
                float along = dot(input.world.xz, side.xz);
                float2 back = float2(along * .36, input.uv.y) - depthOffset * float2(.38, .29);
                float partition = smoothstep(.015, .045, abs(frac(back.x * .73 + .14) - .5));
                float lintel = smoothstep(.13, .30, back.y) * (1 - smoothstep(.78, .89, back.y));
                float room = frac(sin(floor(back.x * .73 + .64) * 13.78 + .6) * 3123.5);
                half3 color = input.tint.rgb * (.41 + lintel * (.32 + .19 * room)) * lerp(.69, 1., partition);
                float ceiling = exp2(-abs(back.y - .80) * 80.) * (1 - smoothstep(.18, .36, abs(frac(back.x) - .5)));
                color += half3(.25, .20, .14) * ceiling * input.tint.a;
                // ----------------------------------------
                float3 reflected = reflect(-view, normal);
                float azimuth = atan2(reflected.x, reflected.z);
                float skyline = .016 + .018 * sin(azimuth * 13.) + .008 * sin(azimuth * 37.);
                float sky = smoothstep(skyline - .018, skyline + .025, reflected.y);
                float fresnel = .13 + .78 * pow(1 - facing, 4.);
                color = lerp(color, lerp(half3(.028,.04,.045), half3(.12,.158,.196), sky), fresnel);
                float glints = exp2(-abs(reflected.y - skyline) * 147.) * pow(saturate(sin(azimuth * 71.) * sin(azimuth * 31.)), 5.);
                color += half3(.13,.11,.08) * glints * (.3 + fresnel);
                #ifndef UNITY_COLORSPACE_GAMMA
                    color = GammaToLinearSpace(color);
                #endif
                return half4(color, 1);
            }
            ENDCG
        }
    }
    FallBack "Unlit/Color"
}
