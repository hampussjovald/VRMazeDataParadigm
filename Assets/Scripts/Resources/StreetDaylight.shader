Shader "City/StreetDaylight"
{
    // Opaque runtime copies only. Keep the project's Lit maps, depth and shadow passes.
    Properties
    {
        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Tint", Color) = (1,1,1,1)
        _Metallic("Metal", Range(0,1)) = 0
        _Smoothness("Smoothness", Range(0,1)) = 0.25
        _MetallicGlossMap("Metal map", 2D) = "white" {}
        [Normal] _BumpMap("Normal", 2D) = "bump" {}
        _BumpScale("Normal strength", Float) = 1
        _OcclusionMap("Occlusion", 2D) = "white" {}
        _OcclusionStrength("Occlusion strength", Float) = 1
        _ParallaxMap("Height", 2D) = "black" {}
        _Parallax("Height scale", Float) = 0
        _DetailMask("Detail mask", 2D) = "white" {}
        _DetailAlbedoMap("Detail", 2D) = "linearGrey" {}
        _DetailAlbedoMapScale("Detail strength", Float) = 0
        [Normal] _DetailNormalMap("Detail normal", 2D) = "bump" {}
        _DetailNormalMapScale("Detail normal strength", Float) = 0
        [HideInInspector] _Cutoff("Cutoff", Float) = 0
        [HideInInspector] _Cull("Cull", Float) = 2
        [HideInInspector] _Surface("Surface", Float) = 0
        [HideInInspector] _ZWrite("Depth", Float) = 1
        [HideInInspector] _AlphaToMask("Coverage", Float) = 0
    }

    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "Street"
            Tags { "LightMode"="UniversalForwardOnly" }
            Cull [_Cull]
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex StreetVertex
            #pragma fragment StreetFragment
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_local _ CITY_GLASS CITY_PLASTER CITY_BRICK CITY_ROAD CITY_PAVING
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            #if !defined(CITY_GLASS)
                #define _NORMALMAP 1
                #define _OCCLUSIONMAP 1
                #if defined(CITY_BRICK) || defined(CITY_PLASTER) || defined(CITY_ROAD) || defined(CITY_PAVING)
                    #define _DETAIL_SCALED 1
                #endif
                #if defined(CITY_PAVING)
                    #define _METALLICSPECGLOSSMAP 1
                #endif
                #if defined(CITY_BRICK)
                    #define _PARALLAXMAP 1
                #endif
            #endif
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl"

            TEXTURE2D(_CitySky); SAMPLER(sampler_CitySky);
            TEXTURE2D(_CityBounce);
            TEXTURE2D(_CityDirection);
            TEXTURE2D(_CityRelief);
            float4 _CityReliefScale;
            float4x4 _CityWorldToLocal;
            float4 _CityBounds;

            Varyings StreetVertex(Attributes attrs, float4 wear : TEXCOORD3, out float4 patina : TEXCOORD10)
            {
                // Only generated wall charts have a negative fourth component.
                // UV0, absent channels and unrelated scan UVs carry no shelter.
                patina = wear.w <= -1.0 ? wear : float4(0,0,0,-1);
                if (patina.x >= 0.0)
                    patina.zw = float2(patina.z, -patina.w - 1.0) * _CityReliefScale.xy;
                return LitPassVertex(attrs);
            }

            half4 StreetFragment(Varyings input, float4 patina : TEXCOORD10) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 pos = input.positionWS;
                half3 n = normalize(input.normalWS);

                #if defined(CITY_GLASS)
                    // Both sides of the scan use the same pane normal. A filtered
                    // cubemap, without a direct solar lobe, cannot produce sun glints.
                    float3 view = GetWorldSpaceNormalizeViewDir(pos);
                    if (abs(n.x) > 0.97h) n = half3(1,0,0);
                    else if (abs(n.z) > 0.97h) n = half3(0,0,1);
                    half grazing = 1.0h - saturate(abs(dot(n,view)));
                    float3 ray = reflect(-view, n);
                    // A slight, fixed bow in the glass bends reflected lines. Keep
                    // the response broad, even at grazing angles and in stereo.
                    float across = dot(pos.xz, float2(-n.z, n.x));
                    ray.y += 0.006 * sin(pos.y * 5.3 + across * 1.8);
                    half3 env = GlossyEnvironmentReflection(ray, pos, 0.24h, 1.0h,
                        GetNormalizedScreenSpaceUV(input.positionCS));
                    half3 navy = _BaseColor.rgb * 0.68h;
                    half luminance = dot(env, half3(0.2126h,0.7152h,0.0722h));
                    half3 soft = lerp(env, luminance.xxx, 0.34h) / (1.0h + luminance * 2.4h);
                    half elevation = smoothstep(-0.15h, 0.65h, ray.y);
                    half amount = 0.076h + 0.052h * elevation + 0.17h * grazing * grazing * grazing;
                    return half4(navy + soft * amount, 1);
                #else
                    float2 uv = input.uv;
                    #if defined(CITY_BRICK)
                        ApplyPerPixelDisplacement(input.viewDirTS, uv);
                    #endif
                    SurfaceData surface;
                    InitializeStandardLitSurfaceData(uv, surface);
                    InputData lighting;
                    InitializeInputData(input, surface.normalTS, lighting);
                    InitializeBakedGIData(input, lighting);

                    // Lookup in generator metres, independent of screen position and eye.
                    // Project bays onto their host facade to keep the stone courses lit together.
                    float3 p = mul(_CityWorldToLocal, float4(pos,1)).xyz;
                    float2 outward = mul((float3x3)_CityWorldToLocal, n).xz;
                    float2 skyPoint = p.xz + outward * 0.16;
                    if (patina.x < -0.5) skyPoint += patina.yz;
                    float2 mapUV = (skyPoint - _CityBounds.xy) * _CityBounds.zw;
                    half4 sky = SAMPLE_TEXTURE2D(_CitySky, sampler_CitySky, mapUV);
                    half4 lightReturn = SAMPLE_TEXTURE2D(_CityBounce, sampler_CitySky, mapUV);
                    half4 direction = SAMPLE_TEXTURE2D(_CityDirection, sampler_CitySky, mapUV) - 0.5h;
                    half2 incident = lerp(direction.xy, direction.zw, saturate((p.y - 1.0) / 6.0));
                    half2 facing = mul((float3x3)_CityWorldToLocal, lighting.normalWS).xz;
                    half side = clamp(1.7h * dot(incident, facing), -0.34h, 0.48h);
                    side *= 1.0h - smoothstep(7.0, 17.0, p.y);
                    half low = saturate((7.0 - p.y) / 6.0);
                    half high = saturate((p.y - 7.0) / 7.0);
                    half3 weights = half3(low, 1.0h - low - high, high);
                    half visible = lerp(dot(weights, sky.rgb), 1.0h, smoothstep(14.0, 22.0, p.y));
                    half walls = dot(weights, lightReturn.rgb) * (1.0h - smoothstep(14.0, 22.0, p.y));
                    half street = lightReturn.a * (1.0h - smoothstep(0.0, 5.0, p.y)) * saturate(1.0h - n.y);

                    // Cool sky in open shade, warmer spill from lit masonry and the street.
                    // The diffuse floor keeps deep courts readable without filling every corner.
                    half3 skylight = lerp(half3(0.45h,0.52h,0.64h), half3(1.43h,1.48h,1.53h), visible);
                    half3 bounce = half3(0.88h,0.64h,0.42h) * (walls + 0.42h * street);
                    // Vary fill with the actual perturbed surface direction. A dark
                    // knot or mortar joint has the same incident light as its edges.
                    lighting.bakedGI *= (skylight + bounce) * (1.0h + side);

                    // Occlude indirect diffuse and specular together, including the stone
                    // returns. Leave URP's direct solar shadow and material normals intact.
                    half edge = saturate(patina.x);
                    half reveal = saturate(patina.x - 1.0);
                    half contact = 0.0h;
                    if (patina.w > 0.0)
                        contact = SAMPLE_TEXTURE2D_LOD(_CityRelief, sampler_CitySky, patina.zw, 0).r;
                    // A kerb or a step isn't the foot of a building. Use distance to
                    // the footprint instead of darkening every low vertical normal.
                    half foot = sky.a * (1.0h - smoothstep(0.13, 0.91, p.y));
                    surface.occlusion *= (1.0h - 0.56h * foot) * (1.0h - contact)
                        * (1.0h - 0.24h * edge - 0.33h * reveal);

                    #if defined(CITY_PLASTER) || defined(CITY_BRICK) || defined(CITY_ROAD)
                        // A second, large-scale sample of the actual scanned surface
                        // breaks repetition. Preserve the brick courses and mortar.
                        float2 macroUV = uv * 0.173 + float2(0.38,0.63);
                        #if defined(CITY_ROAD)
                            // The asphalt scan already carries deep aggregate shadows.
                            // Lift the toe in linear space and avoid double-darkening it.
                            surface.albedo = surface.albedo * half3(1.38h,1.31h,1.19h) + 0.023h;
                            surface.occlusion = lerp(1.0h, surface.occlusion, 0.56h);
                            half3 mineral = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, macroUV).rgb;
                            half grain = clamp((dot(mineral, half3(0.25,0.6,0.15)) - 0.11h) * 1.45h, -0.12h, 0.14h);
                        #else
                            half3 mineral = SAMPLE_TEXTURE2D(_DetailAlbedoMap, sampler_DetailAlbedoMap, macroUV).rgb;
                            half grain = clamp(dot(mineral, half3(0.25,0.6,0.15)) - 0.21h, -0.12h, 0.14h);
                        #endif
                        surface.albedo *= 1.0h + grain * 0.68h;
                        surface.smoothness = saturate(surface.smoothness - grain * 0.42h);
                        #if !defined(CITY_ROAD)
                            // Distances are attached to the actual mesh openings.
                            // The scan modulates weathering, never the light visibility.
                            half runoff = patina.x < -0.5 ? 0.0h : patina.y;
                            half streak = smoothstep(0.24h, 1.02h, runoff + grain * 1.6h);
                            surface.albedo *= lerp(half3(1,1,1), half3(0.77,0.75,0.7), streak);
                            half damp = 1.0h - smoothstep(0.1, 1.12 + grain * 2.0, p.y);
                            surface.albedo *= lerp(half3(1,1,1), half3(0.71,0.69,0.65), damp);
                        #endif
                    #endif
                    // When a single pixel covers several normal directions, widen
                    // the highlight instead of letting it flash between frames.
                    float3 nx = ddx(lighting.normalWS);
                    float3 ny = ddy(lighting.normalWS);
                    float variance = min(0.18, 0.18 * (dot(nx,nx) + dot(ny,ny)));
                    float rough = 1.0 - surface.smoothness;
                    surface.smoothness = 1.0h - saturate(sqrt(rough * rough + variance));
                    half4 lit = UniversalFragmentPBR(lighting, surface);
                    // A gentle toe before ACES retains the grain of shaded stone
                    // without raising black or desaturating sunlit plaster.
                    half luma = dot(lit.rgb, half3(0.2126h,0.7152h,0.0722h));
                    lit.rgb *= 1.0h + 0.48h / (1.0h + 24.0h * max(0.0h, luma));
                    return half4(MixFog(lit.rgb,lighting.fogCoord),1);
                #endif
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
        UsePass "Universal Render Pipeline/Lit/MotionVectors"
        UsePass "Universal Render Pipeline/Lit/XRMotionVectors"
    }
    FallBack "Universal Render Pipeline/Lit"
}
