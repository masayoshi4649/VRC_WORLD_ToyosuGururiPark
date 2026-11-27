#ifndef TOYOSU_WATER_REFLECTION_INCLUDED
#define TOYOSU_WATER_REFLECTION_INCLUDED

#include "ドックの演色照明.cginc"

sampler2D _HarbourReflection, _ReflectionCoverage, _MiddleReflection, _NorthReflection, _NorthDockLight;
float4 _ReflectionOrigin, _MiddleOrigin, _NorthOrigin;
float4 _NorthDockRect;

/*
 * 真北から時計回りの方位と、水平線付近を拡大した高さを求める。
 * 引数は正規化した世界方向（float3）。返り値は全方位画像の座標（float2）。
 */
float2 ToyosuReflectionUV(float3 direction)
{
    float u = atan2(direction.x, direction.z) * (0.5 / UNITY_PI);
    float v = sign(direction.y) * log2(1 + 4 * abs(direction.y)) / log2(5.0);
    return float2(frac(u), v * .5 + .5);
}

// ----------------------------------------
/*
 * 撮影した対数距離を使い、反射線と同じ地物が見える方向へ二回再投影する。
 * 引数は色と距離の画像（sampler2D）、撮影位置・仮想の目・反射方向（float3）。
 * 返り値（float2）は再投影した画像座標です。
 */
float2 ToyosuDepthUV(sampler2D panorama, float3 origin, float3 virtualEye, float3 ray)
{
    float3 offset = virtualEye - origin;
    float along = dot(offset, ray);
    float perpSq = max(0, dot(offset, offset) - along * along);
    float3 direction = ray;
    [unroll] for (int iteration = 0; iteration < 2; iteration++)
    {
        float alpha = tex2Dlod(panorama, float4(ToyosuReflectionUV(direction), 0, 0)).a;
        float radius = exp2(14 * alpha) - 1;
        float discriminant = radius * radius - perpSq;
        float forward = sqrt(max(0, discriminant)) - along;
        if (discriminant > 0 && forward > 0)
            direction = normalize(offset + ray * forward);
    }
    return ToyosuReflectionUV(direction);
}

/*
 * 機能：再投影した対岸の輝度を読み取ります。
 * 引数は色と距離の画像（sampler2D）、撮影位置・仮想の目・反射方向（float3）、ミップ段階（float）。
 * 返り値（float3）は指定方向の反射輝度です。
 */
float3 ToyosuDepthReflection(sampler2D panorama, float3 origin, float3 virtualEye, float3 ray, float mip)
{
    float2 uv = ToyosuDepthUV(panorama, origin, virtualEye, ray);
    return tex2Dlod(panorama, float4(uv, 0, mip)).rgb;
}

// ----------------------------------------
/*
 * 機能：豊洲公園の反射に、物陰を除いて写ったクレーンの灯具だけを現時刻の色で重ねます。
 * 引数は仮想の目・反射方向（float3）、ミップ段階（float）。返り値（float3）は合成後の反射輝度です。
 */
float3 ToyosuNorthReflection(float3 virtualEye, float3 ray, float mip)
{
    float2 uv = ToyosuDepthUV(_NorthReflection, _NorthOrigin.xyz, virtualEye, ray);
    float3 color = tex2Dlod(_NorthReflection, float4(uv, 0, mip)).rgb;
    float2 patchUV = (uv - _NorthDockRect.xy) * _NorthDockRect.zw;
    UNITY_BRANCH if (all(patchUV > 0) && all(patchUV < 1))
    {
        float light = tex2Dlod(_NorthDockLight, float4(patchUV, 0, mip)).r;
        half3 lamp = ToyosuDockColor();
        #ifndef UNITY_COLORSPACE_GAMMA
        lamp = GammaToLinearSpace(lamp);
        #endif
        color += light * lamp;
    }
    return color;
}

// ----------------------------------------
/*
 * 北西角の席で実写を貼った円筒と、手前の実物形状を組み合わせる。
 * 引数は仮想の目と反射方向（float3）、粗さに応じたミップ段階（float）。返り値（float3）は先端から見た輝度。
 */
float3 ToyosuSeatingReflection(float3 virtualEye, float3 ray, float mip)
{
    // 撮影した街並みの領域は、波面からの反射線を表示用の円筒に直接交差させる。
    // 空と主塔・ケーブルの境目で異なる深さに収束することを防ぐ。
    float h2 = dot(ray.xz, ray.xz);
    float b = dot(virtualEye.xz, ray.xz);
    float c = dot(virtualEye.xz, virtualEye.xz) - 600.0 * 600.0;
    float disc = b*b - h2*c;
    if (disc > 0 && h2 > .0001)
    {
        float t = (-b + sqrt(disc)) / h2;
        float3 hit = virtualEye + ray * t;
        float bearing = frac(atan2(hit.x, hit.z) * (.5 / UNITY_PI));
        float coverage = tex2Dlod(_ReflectionCoverage, float4(bearing,.5,0,0)).r;
        if (t > 0 && coverage >= .98 && hit.y >= -8 && hit.y <= 160)
        {
            float3 fromCapture = hit - _ReflectionOrigin.xyz;
            float2 uv = ToyosuReflectionUV(normalize(fromCapture));
            float4 photobank = tex2Dlod(_HarbourReflection, float4(uv,0,mip));
            float capturedRadius = exp2(photobank.a * 14) - 1;
            // 撮影点に近い護岸・樹木・欄干は実距離による再投影に任せる。
            if (capturedRadius >= length(fromCapture) * .86)
                return photobank.rgb;
        }
    }
    return ToyosuDepthReflection(_HarbourReflection, _ReflectionOrigin.xyz, virtualEye, ray, mip);
}

// ----------------------------------------
/*
 * 同じ反射線を各撮影点の色と深度の組で再投影し、歩行位置に応じて隣り合う二地点の結果を混ぜる。
 * 引数は水面位置・片眼の位置・単位法線（float3）、ミップ段階（float）。返り値（float3）は街と空の反射輝度。
 */
float3 ToyosuReflectedHarbour(float3 water, float3 eye, float3 normal, float mip)
{
    float3 incident = water - eye;
    float3 ray = reflect(normalize(incident), normal);
    float3 virtualEye = water - ray * length(incident);
    if (_MiddleOrigin.w < .5)
        return ToyosuSeatingReflection(virtualEye, ray, mip);

    float2 axis = _NorthOrigin.xz - _MiddleOrigin.xz;
    float along = dot(eye.xz, normalize(axis));
    float first = smoothstep(75, 290, along);
    if (first <= 0) return ToyosuSeatingReflection(virtualEye, ray, mip);
    float second = smoothstep(.28, .72, dot(eye.xz - _MiddleOrigin.xz, axis) / dot(axis, axis));
    if (second >= 1) return ToyosuNorthReflection(virtualEye, ray, mip);
    float3 market = ToyosuDepthReflection(_MiddleReflection, _MiddleOrigin.xyz, virtualEye, ray, mip);
    if (first < 1) return lerp(ToyosuSeatingReflection(virtualEye, ray, mip), market, first);
    if (second <= 0) return market;
    return lerp(market, ToyosuNorthReflection(virtualEye, ray, mip), second);
}

#endif



