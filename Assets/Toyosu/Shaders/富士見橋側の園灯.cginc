#ifndef TOYOSU_SOUTH_LAMPS_INCLUDED
#define TOYOSU_SOUTH_LAMPS_INCLUDED

/*
 * 地表色に写った灯柱とその影の配列から、下段と上段の一番近い白色園灯による路面照度を近似します。
 * 引数は沿岸距離・陸側への距離（float、m）。返り値（float）は両列からの照度です。
 */
float ToyosuSouthLamp(float along, float inland)
{
    float lower = clamp(15 + 30 * floor(along / 30), 105, 374.6);
    if (lower > 135 && lower < 225) lower = along < 180 ? 135 : 225;
    float upper = clamp(30 * floor(along / 30 + .5), 60, 360);
    float2 low = float2(along - lower, inland - (10.4 + lower * .00215));
    float2 high = float2(along - upper, inland - (21.03 + upper * .00265));
    return 1 / (1 + dot(low, low) * .052) + .78 / (1 + dot(high, high) * .055);
}

#endif
