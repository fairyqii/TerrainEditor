// 广告牌 LED 屏幕（URP + 内置渲染管线；当前使用哪条管线就用对应的 SubShader）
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

    // ====================================================================== URP
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        LOD 200

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

        TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
        TEXTURE2D(_GlowTex); SAMPLER(sampler_GlowTex);

        // 所有 Pass 使用相同的材质常量缓冲区（SRP Batcher）
        CBUFFER_START(UnityPerMaterial)
            float4 _MainTex_ST;
            half4 _ScreenColor;
            float4 _PixelCount;
            float _GlowMode, _GlowAnim, _GlowIntensity, _GlowSpeed, _ScrollSpeed, _TimeOffset, _GridStrength, _Glossiness;
        CBUFFER_END

        // 与内置管线版本（下方 surf）相同的计算：输出基础色和自发光
        void LedSurface(float2 uvIn, out half3 albedo, out half3 emission)
        {
            float time = _Time.y + _TimeOffset;

            // 横向循环滚动（frac 实现循环；贴图不使用 mipmap，避免接缝）
            float2 uv = uvIn;
            uv.x = frac(uv.x + _ScrollSpeed * time);

            half4 img = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);

            // 发光来源
            half3 glow = 0;
            if (_GlowMode > 1.5)      glow = SAMPLE_TEXTURE2D(_GlowTex, sampler_GlowTex, uv).rgb;
            else if (_GlowMode > 0.5) glow = img.rgb * img.a;

            // 发光动态
            float phase = time * _GlowSpeed;
            float anim = 1;
            if (_GlowAnim > 1.5)      anim = step(0.5, frac(phase));                       // 闪烁
            else if (_GlowAnim > 0.5) anim = 0.55 + 0.45 * sin(phase * 6.2831853);         // 呼吸

            // LED 灯珠网格：每个像素格边缘略暗
            float2 cell = abs(frac(uv * _PixelCount.xy) - 0.5) * 2;
            float grid = 1 - _GridStrength * smoothstep(0.55, 1.0, max(cell.x, cell.y));

            albedo = lerp(_ScreenColor.rgb, img.rgb, img.a) * grid;
            emission = glow * (_GlowIntensity * anim * grid);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex vert
            #pragma fragment frag

            // URP 光照 / 阴影 / 雾效变体（与 URP 14 自带 Lit 着色器一致的常用部分）
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                float2 lightmapUV : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS   : TEXCOORD2;
                DECLARE_LIGHTMAP_OR_SH(staticLightmapUV, vertexSH, 3);
                half4 fogFactorAndVertexLight : TEXCOORD4; // x：雾，yzw：逐顶点附加光
            #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                float4 shadowCoord : TEXCOORD5;
            #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs nrm = GetVertexNormalInputs(input.normalOS);
                o.positionCS = pos.positionCS;
                o.positionWS = pos.positionWS;
                o.normalWS = NormalizeNormalPerVertex(nrm.normalWS);
                o.uv = TRANSFORM_TEX(input.uv, _MainTex);
                OUTPUT_LIGHTMAP_UV(input.lightmapUV, unity_LightmapST, o.staticLightmapUV);
                OUTPUT_SH(o.normalWS, o.vertexSH);
                o.fogFactorAndVertexLight = half4(ComputeFogFactor(pos.positionCS.z), VertexLighting(pos.positionWS, o.normalWS));
            #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                o.shadowCoord = GetShadowCoord(pos);
            #endif
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);

                half3 albedo, emission;
                LedSurface(i.uv, albedo, emission);

                InputData inputData = (InputData)0;
                inputData.positionWS = i.positionWS;
                inputData.positionCS = i.positionCS;
                inputData.normalWS = NormalizeNormalPerPixel(i.normalWS);
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
            #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                inputData.shadowCoord = i.shadowCoord;
            #elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                inputData.shadowCoord = TransformWorldToShadowCoord(i.positionWS);
            #else
                inputData.shadowCoord = float4(0, 0, 0, 0);
            #endif
                inputData.fogCoord = InitializeInputDataFog(float4(i.positionWS, 1.0), i.fogFactorAndVertexLight.x);
                inputData.vertexLighting = i.fogFactorAndVertexLight.yzw;
                inputData.bakedGI = SAMPLE_GI(i.staticLightmapUV, i.vertexSH, inputData.normalWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                inputData.shadowMask = SAMPLE_SHADOWMASK(i.staticLightmapUV);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo;
                surface.metallic = 0;
                surface.specular = 0;
                surface.smoothness = _Glossiness;
                surface.normalTS = half3(0, 0, 1);
                surface.emission = emission;
                surface.occlusion = 1;
                surface.alpha = 1;

                half4 color = UniversalFragmentPBR(inputData, surface);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                color.a = 1;
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            // Shadows.hlsl 用到 CommonMaterial.hlsl 中的 LerpWhiteTo（URP 自带着色器通过 LitInput.hlsl 间接包含）
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            // 由 URP 在渲染阴影时设置
            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
            };

            Varyings vert(Attributes input)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(input);
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(input.normalOS);
            #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                float3 lightDirectionWS = normalize(_LightPosition - positionWS);
            #else
                float3 lightDirectionWS = _LightDirection;
            #endif
                o.positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));
            #if UNITY_REVERSED_Z
                o.positionCS.z = min(o.positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #else
                o.positionCS.z = max(o.positionCS.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                return o;
            }

            half4 frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            struct Attributes
            {
                float4 positionOS : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                return o;
            }

            half frag(Varyings i) : SV_Target { return i.positionCS.z; }
            ENDHLSL
        }

        // 屏幕空间环境光遮蔽（SSAO）等需要的法线
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 2.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS   : TEXCOORD0;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes input)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
            #if defined(_GBUFFER_NORMALS_OCT)
                float2 oct = PackNormalOctQuadEncode(normalize(i.normalWS));
                return half4(PackFloat2To888(saturate(oct * 0.5 + 0.5)), 0.0);
            #else
                return half4(NormalizeNormalPerPixel(i.normalWS), 0.0);
            #endif
            }
            ENDHLSL
        }
    }

    // ====================================================================== 内置渲染管线（Standard 光照）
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
