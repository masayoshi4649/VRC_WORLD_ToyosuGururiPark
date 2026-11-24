#ifndef TOYOSU_WATER_REFLECTION_INCLUDED
#define TOYOSU_WATER_REFLECTION_INCLUDED

sampler2D _HarbourReflection, _ReflectionCoverage;
float4 _ReflectionOrigin;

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
 * 水面に対して鏡映した目から見える街並みを、実際の撮影深度で再投影する。
 * 引数は水面の位置・片眼の位置・上向き単位法線（float3）、粗さに応じたミップ段階（float）。
 * 返り値は街並み、橋、灯り、空を含む反射輝度（float3）。
 */
float3 ToyosuReflectedHarbour(float3 water, float3 eye, float3 normal, float mip)
{
    float3 incident = water - eye;
    float3 ray = reflect(normalize(incident), normal);
    float3 virtualEye = water - ray * length(incident);
    // 撮影した街並みの領域は、波面からの反射線を表示用の円筒に直接交差させる。
    // 空と主塔・ケーブルの境目で異なる深さに収束することを防ぐ。
    float h2 = dot(ray.xz, ray.xz);
    float b = dot(virtualEye.xz, ray.xz);
    float c = dot(virtualEye.xz, virtualEye.xz) - 600.0 * 600.0;
    float disc = b*b - h2*c;
    float3 result = float3(0, 0, 0);
    bool usePhoto = false;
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
            {
                result = photobank.rgb;
                usePhoto = true;
            }
        }
    }
    if (!usePhoto)
    {
        float3 offset = virtualEye - _ReflectionOrigin.xyz;
        float along = dot(offset, ray);
        float perpSq = max(0, dot(offset, offset) - along * along);
        float3 direction = ray;
        [unroll] for (int iteration = 0; iteration < 2; iteration++)
        {
            float alpha = tex2Dlod(_HarbourReflection, float4(ToyosuReflectionUV(direction), 0, 0)).a;
            float radius = exp2(14 * alpha) - 1;
            float discriminant = radius * radius - perpSq;
            float forward = sqrt(max(0, discriminant)) - along;
            if (discriminant > 0 && forward > 0)
                direction = normalize(offset + ray * forward);
        }
        result = tex2Dlod(_HarbourReflection, float4(ToyosuReflectionUV(direction), 0, mip)).rgb;
    }
    return result;
}

#endif



