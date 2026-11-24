// 广告牌 LED 屏幕（内置渲染管线，Standard 光照）
// _MainTex：绘制的像素图（透明处显示屏幕底色 _ScreenColor，即 LED 本身的材质）
// 发光：_GlowMode 0 不发光 / 1 全发光（像素图直接作为自发光图）/ 2 发光颜料（_GlowTex 为黑白遮罩，发光颜料处为原色）
// 动态：_GlowAnim 0 常亮 / 1 呼吸 / 2 闪烁；_ScrollSpeed 横向循环滚动（正 = 向左，负 = 向右，单位：屏/秒）
Shader "ModularBuilding/LED Screen"
{
    Properties
    {
        _MainTex ("Image", 2D) = "black" {}
        _GlowTex ("Glow Mask", 2D) = "black" {}
        _ScreenColor ("Screen Color (transparent area)", Color) = (0.035, 0.035, 0.04, 1)
        [Enum(None,0,Full,1,GlowPaint,2)] _GlowMode ("Glow Mode", Float) = 1
        [Enum(Steady,0,Breath,1,Blink,2)] _GlowAnim ("Glow Anim", Float) = 0
        _GlowIntensity ("Glow Intensity", Range(0, 8)) = 1.5
        _GlowSpeed ("Glow Speed (cycles/sec)", Range(0.1, 10)) = 1
        _ScrollSpeed ("Scroll Speed (screens/sec, + left / - right)", Float) = 0
        _TimeOffset ("Time Offset", Float) = 0
        _PixelCount ("Pixel Count (w, h)", Vector) = (64, 32, 0, 0)
        _GridStrength ("LED Grid", Range(0, 1)) = 0.2
        _Glossiness ("Smoothness", Range(0, 1)) = 0.75
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma target 3.0

        sampler2D _MainTex;
        sampler2D _GlowTex;
        fixed4 _ScreenColor;
        float _GlowMode, _GlowAnim, _GlowIntensity, _GlowSpeed, _ScrollSpeed, _TimeOffset, _GridStrength, _Glossiness;
        float4 _PixelCount;

        struct Input
        {
            float2 uv_MainTex;
        };

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float time = _Time.y + _TimeOffset;

            // 横向循环滚动（frac 实现循环；贴图不使用 mipmap，避免接缝）
            float2 uv = IN.uv_MainTex;
            uv.x = frac(uv.x + _ScrollSpeed * time);

            fixed4 img = tex2D(_MainTex, uv);

            // 发光来源
            fixed3 glow = 0;
            if (_GlowMode > 1.5)      glow = tex2D(_GlowTex, uv).rgb;
            else if (_GlowMode > 0.5) glow = img.rgb * img.a;

            // 发光动态
            float phase = time * _GlowSpeed;
            float anim = 1;
            if (_GlowAnim > 1.5)      anim = step(0.5, frac(phase));                       // 闪烁
            else if (_GlowAnim > 0.5) anim = 0.55 + 0.45 * sin(phase * 6.2831853);         // 呼吸

            // LED 灯珠网格：每个像素格边缘略暗
            float2 cell = abs(frac(uv * _PixelCount.xy) - 0.5) * 2;
            float grid = 1 - _GridStrength * smoothstep(0.55, 1.0, max(cell.x, cell.y));

            o.Albedo = lerp(_ScreenColor.rgb, img.rgb, img.a) * grid;
            o.Emission = glow * (_GlowIntensity * anim * grid);
            o.Metallic = 0;
            o.Smoothness = _Glossiness;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
