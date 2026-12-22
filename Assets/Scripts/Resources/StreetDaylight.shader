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
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_local _ CITY_GLASS CITY_PLASTER CITY_BRICK CITY_ROAD CITY_PAVING CITY_ROOF CITY_TILE CITY_STONE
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
            TEXTURE3D(_CityIndirect);
            float4 _CityIndirectSettings;
            float4 _CityReliefScale;
            float4x4 _CityWorldToLocal;
            float4 _CityBounds;
            float4 _CityHaze; // density per metre, start distance, strength
            float4 _CityWeather; // x: strength of the weathering (Look Weathering)

            // Aerial perspective: far surfaces take on the colour of the sky low above the
            // horizon in their direction. The sky map is the scene's own, so the haze always
            // matches the skybox. Nothing within the start distance changes.
            half3 CityHaze(half3 color, float3 pos)
            {
                UNITY_BRANCH if (_CityHaze.x <= 0.0) return color;
                float3 toPixel = pos - GetCameraPositionWS();
                float dist = length(toPixel);
                half amount = (half)((1.0 - exp(-max(0.0, dist - _CityHaze.y) * _CityHaze.x)) * _CityHaze.z);
                UNITY_BRANCH if (amount < 0.002h) return color;
                float3 dir = toPixel / max(dist, 0.001);
                dir.y = max(dir.y * 0.35, 0.03);
                half4 skyMap = SAMPLE_TEXTURECUBE_LOD(_GlossyEnvironmentCubeMap,
                    sampler_GlossyEnvironmentCubeMap, normalize(dir), 6.0);
                half3 haze = DecodeHDREnvironment(skyMap, _GlossyEnvironmentCubeMap_HDR);
                return lerp(color, haze, amount);
            }

            // Smooth value noise in metres. Every use has features of 0.3 m or more,
            // so it never shimmers in the distance or between the eyes.
            float CityHash(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float CityNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = CityHash(i);
                float b = CityHash(i + float2(1.0, 0.0));
                float c = CityHash(i + float2(0.0, 1.0));
                float d = CityHash(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            #if defined(CITY_GLASS)
            TEXTURE3D(_CityHorizon); SAMPLER(sampler_CityHorizon);
            float4 _CityHorizonScale;
            float4 _CityGlassSettings; // GlassStyle, strength

            // Filter in position, viewing angle and floor height before evaluating
            // visibility. A sparse max of individual roof hits left wedges on close panes.
            half ReflectedSky(float2 uv, float height, float3 direction, half3 weights, half openSky)
            {
                float3 ray = normalize(direction);
                float azimuth = atan2(ray.z, ray.x + 1e-6) * (0.5 / PI);
                float4 field = SAMPLE_TEXTURE3D_LOD(_CityHorizon, sampler_CityHorizon,
                    float3(uv * _CityHorizonScale.xy, azimuth), 0);
                float sky = dot(field.rgb, weights) / max(field.a, 0.001);
                sky = lerp(sky, 1.0, smoothstep(14.0, 22.0, height));
                sky = lerp(openSky, sky, smoothstep(0.0, 0.24, field.a));
                // SkyFraction is cos² of the roof angle. Compare in the same
                // space with a soft transition and fade out below the horizon.
                float up = saturate(ray.y);
                float visible = smoothstep(-0.20, 0.20, up * up + sky - 1.0);
                return lerp(visible, 1.0, smoothstep(0.95, 1.0, up)) * smoothstep(0.0, 0.20, up);
            }

            // Compress HDR highlights before raising the response at grazing angles.
            half3 GlassTone(half3 light, half desaturate, half shoulder)
            {
                half luma = dot(light, half3(0.2126h,0.7152h,0.0722h));
                return lerp(light, luma.xxx, desaturate) / (1.0h + luma * shoulder);
            }
            #endif

            Varyings StreetVertex(Attributes attrs, float4 wear : TEXCOORD3, out float4 patina : TEXCOORD10)
            {
                #if defined(CITY_ROOF) || defined(CITY_TILE)
                    // Roofs carry their own channel: x = height on the slope, 0 at the
                    // eave and 1 at the ridge, marked by w = 2. Others sit mid-slope.
                    patina = wear.w > 1.5 ? wear : float4(0.5, 0, 0, 0);
                #else
                    // Only generated wall charts have a negative fourth component.
                    // UV0, absent channels and unrelated scan UVs carry no shelter.
                    patina = wear.w <= -1.0 ? wear : float4(0,0,0,-1);
                    if (patina.x >= 0.0)
                        patina.zw = float2(patina.z, -patina.w - 1.0) * _CityReliefScale.xy;
                #endif
                return LitPassVertex(attrs);
            }

            half4 StreetFragment(Varyings input, float4 patina : TEXCOORD10) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float3 pos = input.positionWS;
                half3 n = normalize(input.normalWS);

                #if defined(CITY_GLASS)
                    // Both sides of the scan share a pane normal. No direct sun lobe.
                    float3 view = GetWorldSpaceNormalizeViewDir(pos);
                    if (abs(n.x) > 0.97h) n = half3(1,0,0);
                    else if (abs(n.z) > 0.97h) n = half3(0,0,1);
                    half grazing = 1.0h - saturate(abs(dot(n,view)));
                    float3 ray = reflect(-view, n);
                    // A slight, fixed bow in the glass bends reflected lines. Keep
                    // the response broad, even at grazing angles and in stereo.
                    float across = dot(pos.xz, float2(-n.z, n.x));
                    ray.y += 0.006 * sin(pos.y * 5.3 + across * 1.8);
                    half3 navy = _BaseColor.rgb * 0.68h;
                    half elevation = smoothstep(-0.15h, 0.65h, ray.y);
                    float mode = _CityGlassSettings.x;
                    half strength = _CityGlassSettings.y;
                    half edge = grazing * grazing * grazing;
                    float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                    UNITY_BRANCH if (mode < 0.5)
                    {
                        half3 env = GlossyEnvironmentReflection(ray, pos, 0.24h, 1.0h, screenUV);
                        half amount = 0.076h + 0.052h * elevation + 0.17h * edge;
                        return half4(CityHaze(navy + GlassTone(env, 0.34h, 2.4h) * amount, pos), 1);
                    }

                    // Start outside the reveal, even on reversed or recessed panes.
                    float3 p = mul(_CityWorldToLocal, float4(pos,1)).xyz;
                    float3 outward = dot(n,view) < 0 ? -n : n;
                    float2 start = p.xz + mul((float3x3)_CityWorldToLocal, outward).xz * 0.48;
                    float2 uv = (start - _CityBounds.xy) * _CityBounds.zw;
                    half low = saturate((7.0 - p.y) / 6.0);
                    half high = saturate((p.y - 7.0) / 7.0);
                    half3 weights = half3(low, 1.0h - low - high, high);
                    half openSky = dot(weights, SAMPLE_TEXTURE2D_LOD(_CitySky, sampler_CitySky, uv, 0).rgb);
                    openSky = lerp(openSky, 1.0h, smoothstep(14.0, 22.0, p.y));

                    UNITY_BRANCH if (mode > 1.5 && mode < 2.5)
                    {
                        // Buildings have parallax. Clouds are effectively at infinity.
                        // Use the skyline at the pane, not the one at the capture
                        // point several floors below, to separate the two.
                        ray = normalize(ray);
                        half visibleSky = ReflectedSky(uv, p.y, mul((float3x3)_CityWorldToLocal, ray), weights, openSky);
                        half farPane = smoothstep(8.0, 48.0, distance(GetCameraPositionWS(), pos));
                        half roughness = lerp(0.086h, 0.16h, farPane);
                        half3 street = GlossyEnvironmentReflection(ray, pos, roughness, 1.0h, screenUV);
                        half3 buildings = GlassTone(street, 0.26h, 1.95h);
                        UNITY_BRANCH if (visibleSky > 0.001h)
                        {
                            half mip = PerceptualRoughnessToMipmapLevel(roughness);
                            half4 skyMap = SAMPLE_TEXTURECUBE_LOD(_GlossyEnvironmentCubeMap,
                                sampler_GlossyEnvironmentCubeMap, ray, mip);
                            half3 clouds = DecodeHDREnvironment(skyMap, _GlossyEnvironmentCubeMap_HDR);
                            buildings = lerp(buildings, GlassTone(clouds, 0.32h, 2.15h), visibleSky);
                        }

                        // A dark room behind the glass stays visible face-on. Roll
                        // off the reflection at grazing angles without a sun glint.
                        half fresnel = edge * grazing * grazing;
                        half amount = 0.125h + 0.065h * elevation + 0.34h * fresnel;
                        return half4(CityHaze(navy + buildings * amount * strength, pos), 1);
                    }

                    half sunlit = dot(weights, SAMPLE_TEXTURE2D_LOD(_CityBounce, sampler_CitySky, uv, 0).rgb);
                    half3 daylight = EvaluateAmbientProbeSRGB(half3(0,1,0));
                    half3 masonry = daylight * (0.055h + 0.13h * openSky)
                        + _MainLightColor.rgb * half3(0.38h, 0.29h, 0.21h) * sunlit;
                    half amount = strength * (0.105h + 0.065h * elevation + 0.24h * edge);

                    // Soft Daylight has no sharp reflected image, just broad light
                    // from the sky and the walls facing the opening.
                    UNITY_BRANCH if (mode < 1.5)
                    {
                        half3 wash = lerp(masonry, daylight, elevation * (0.16h + 0.68h * openSky));
                        return half4(CityHaze(navy + GlassTone(wash, 0.36h, 2.1h) * amount, pos), 1);
                    }

                    // Old Glass bends both the silhouette and the street image.
                    // The ripples are fixed in metres, independent of time and eye.
                    UNITY_BRANCH if (mode > 3.5)
                    {
                        float2 wave = sin(float2(across * 8.3 + pos.y * 1.7, pos.y * 6.2 - across * 2.8));
                        ray += float3(-n.z,0,n.x) * (0.013 * wave.x);
                        ray.y += 0.011 * wave.y;
                        ray = normalize(ray);
                    }
                    half visible = ReflectedSky(uv, p.y, mul((float3x3)_CityWorldToLocal, ray), weights, openSky);
                    half3 reflected = GlassTone(lerp(masonry, daylight, visible), 0.32h, 1.8h);
                    UNITY_BRANCH if (mode > 3.5)
                    {
                        half3 env = GlossyEnvironmentReflection(ray, pos, 0.21h, 1.0h, screenUV);
                        reflected = lerp(reflected, GlassTone(env, 0.42h, 2.1h), 0.48h);
                    }
                    return half4(CityHaze(navy + reflected * amount, pos), 1);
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
                    #if defined(CITY_ROOF) || defined(CITY_TILE)
                        float4 shelter = float4(0,0,0,0);
                    #else
                        float4 shelter = patina;
                    #endif
                    half weather = (half)_CityWeather.x;

                    // Lookup in generator metres, independent of screen position and eye.
                    // Project bays onto their host facade to keep the stone courses lit together.
                    float3 p = mul(_CityWorldToLocal, float4(pos,1)).xyz;
                    float2 outward = mul((float3x3)_CityWorldToLocal, n).xz;
                    float2 skyPoint = p.xz + outward * 0.16;
                    if (shelter.x < -0.5) skyPoint += shelter.yz;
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

                    // Slice centres are at 1, 7 and 14 metres. A single filtered
                    // lookup carries both diffuse bounces and local enclosure.
                    half blend = _CityIndirectSettings.x;
                    half4 indirect = SAMPLE_TEXTURE3D_LOD(_CityIndirect, sampler_CitySky,
                        float3(mapUV, (1.5 - low + high) / 3.0), 0);
                    half fade = 1.0h - smoothstep(14.0, 22.0, p.y);
                    indirect *= fade;
                    half3 openLight = half3(1.43h,1.48h,1.53h);
                    half3 original = lerp(half3(0.45h,0.52h,0.64h), openLight, visible)
                        + half3(0.88h,0.64h,0.42h) * (walls + 0.42h * street);
                    // Keep the open sky exposure. Let sheltered streets darken
                    // progressively, with the sunlit ground returning light upwards.
                    half exposure = visible * (1.0h + 0.28h * (1.0h - visible));
                    half3 skylight = lerp(half3(0.14h,0.17h,0.215h), openLight, exposure);
                    half3 reflected = indirect.rgb * half3(1.58h,1.38h,1.18h)
                        + half3(0.32h,0.23h,0.16h) * street;
                    half3 fill = skylight + reflected * _CityIndirectSettings.y;
                    lighting.bakedGI *= lerp(original, fill, blend) * (1.0h + side);

                    // Occlude indirect diffuse and specular together, including the stone
                    // returns. Leave URP's direct solar shadow and material normals intact.
                    half edge = saturate(shelter.x);
                    half reveal = saturate(shelter.x - 1.0);
                    half contact = 0.0h;
                    if (shelter.w > 0.0)
                        contact = SAMPLE_TEXTURE2D_LOD(_CityRelief, sampler_CitySky, shelter.zw, 0).r;
                    // A kerb or a step isn't the foot of a building. Use distance to
                    // the footprint instead of darkening every low vertical normal.
                    half foot = sky.a * (1.0h - smoothstep(0.13, 0.91, p.y));
                    // The local horizon attenuates glossy ambient as well as diffuse.
                    // Avoid multiplying three deep shadows at a recessed threshold.
                    half cavity = 0.24h * edge + 0.33h * reveal;
                    half oldAO = (1.0h - 0.56h * foot) * (1.0h - contact) * (1.0h - cavity);
                    half enclosure = 1.0h - 0.46h * indirect.a;
                    half localAO = max(0.20h, (1.0h - 0.42h * foot) * (1.0h - contact)
                        * (1.0h - cavity) * enclosure);
                    surface.occlusion *= lerp(oldAO, localAO, blend);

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
                            half runoff = shelter.x < -0.5 ? 0.0h : shelter.y;
                            half streak = smoothstep(0.24h, 1.02h, runoff + grain * 1.6h);
                            surface.albedo *= lerp(half3(1,1,1), half3(0.77,0.75,0.7), streak);
                            half damp = 1.0h - smoothstep(0.1, 1.12 + grain * 2.0, p.y);
                            surface.albedo *= lerp(half3(1,1,1), half3(0.71,0.69,0.65), damp);
                        #endif
                    #endif
                    #if defined(CITY_PLASTER) || defined(CITY_BRICK) || defined(CITY_STONE)
                        // Weathering seen from the street, on the upright faces. The paint
                        // and the stone are not one even colour (broad patches of 5 to 10 m),
                        // rain washes dirt down the walls in long faint runs, and splashes
                        // and street dust darken the lowest storey with a ragged top edge.
                        // Every feature is 0.6 m or more across: steady in the distance.
                        UNITY_BRANCH if (weather > 0.001h)
                        {
                            float alongWall = dot(pos.xz, float2(-n.z, n.x));
                            half upright = 1.0h - saturate(abs(n.y) * 1.5h);
                            half tint = CityNoise(float2(alongWall * 0.13, p.y * 0.09) + pos.xz * 0.02) - 0.5h;
                            half runs = smoothstep(0.52h, 0.92h, CityNoise(float2(alongWall * 1.7 + 3.1, p.y * 0.11)));
                            half reach = 2.4h + 0.9h * CityNoise(float2(alongWall * 0.55, 7.3));
                            half grime = 1.0h - smoothstep(0.2h, reach, p.y);
                            half dirt = saturate(runs * 0.5h + grime * 0.8h) * upright * weather;
                            surface.albedo *= 1.0h + tint * 0.12h * weather;
                            surface.albedo *= lerp(half3(1,1,1), half3(0.82h, 0.79h, 0.75h), saturate(dirt));
                            surface.smoothness *= 1.0h - 0.3h * saturate(grime * upright * weather);
                        }
                    #endif
                    #if defined(CITY_ROOF) || defined(CITY_TILE)
                        // Weather on the roofing, kept faint: broad patches break the repeat
                        // of the texture and vary the sheen a little, rain leaves light
                        // streaks down the slope towards the eave.
                        float2 downhill = n.xz;
                        float run = dot(downhill, downhill);
                        float2 eaveDir = run > 0.0001 ? float2(-downhill.y, downhill.x) * rsqrt(run) : float2(1.0, 0.0);
                        float across = dot(pos.xz, eaveDir);
                        half rise = saturate(patina.x);
                        half blotch = CityNoise(pos.xz * 0.41 + float2(17.3, 5.1)) * 0.65h
                                   + CityNoise(pos.xz * 1.37 + float2(3.7, 41.9)) * 0.35h;
                        half streak = CityNoise(float2(across * 2.3, pos.y * 0.37 + 11.7));
                        streak = smoothstep(0.45h, 0.95h, streak) * (1.0h - rise) * (1.0h - rise);
                        half3 roofing = surface.albedo * (1.0h + (0.08h * blotch - 0.04h) * weather);
                        roofing *= 1.0h - saturate(0.1h * streak * weather);
                        surface.smoothness = saturate(surface.smoothness * (1.0h + (0.2h * blotch - 0.1h) * weather));
                        surface.albedo = roofing;
                    #endif
                    #if defined(CITY_STONE)
                        // Stone and cast trims. Two broad samples of the scan itself vary
                        // the tone without repeating; dust and soot settle on the upper
                        // faces (sills, steps, cornice tops) and dull them.
                        half3 broadA = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv * 0.21 + float2(0.71, 0.29)).rgb;
                        half3 broadB = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv * 0.083 + float2(0.13, 0.57)).rgb;
                        half tone = clamp(dot(broadA - broadB, half3(0.25h, 0.6h, 0.15h)) * 1.3h, -0.1h, 0.1h);
                        surface.albedo *= 1.0h + tone * min(weather, 1.0h);
                        half top = smoothstep(0.55h, 0.9h, n.y);
                        half dust = CityNoise(pos.xz * 1.9 + pos.y * 0.7) * 0.6h + 0.4h;
                        surface.albedo *= 1.0h - saturate(0.24h * top * dust * weather);
                        surface.smoothness *= 1.0h - saturate(0.5h * top * weather);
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
                    lit.rgb = CityHaze(lit.rgb, pos);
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
