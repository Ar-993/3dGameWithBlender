#include "ShaderPlatform.fxh"

// Настройки постобработки
float Exposure = 1.0;
float Saturation = 1.0;
float VignetteStrength = 0.0;
float VignetteAspectRatio = 1.0;

// Исходное изображение сцены
sampler2D SceneSampler : register(s0);

// Настройки Bloom
float BloomThreshold;
float BloomIntensity;
float2 BlurStep;

// Ширина ореола: больше значение, гуще "дымка" вокруг ламп
static const float BloomSpread = 1.6;

// Ночная цветокоррекция: холодные тени, тёплые света
static const float3 ShadowTint = float3(0.90, 1.00, 1.12);
static const float3 HighlightTint = float3(1.07, 1.00, 0.92);

// Текстура размытого свечения
texture BloomTexture;

sampler2D BloomSampler : register(s1) = sampler_state
{
    Texture = <BloomTexture>;
    MinFilter = Linear;
    MagFilter = Linear;
    AddressU = Clamp;
    AddressV = Clamp;
};

// ШАГ 1. Выделяем яркие пиксели
float4 ExtractPS(float2 uv : TEXCOORD0) : COLOR0
{
    float3 rgb = tex2D(SceneSampler, uv).rgb;

    float peak = max(rgb.r, max(rgb.g, rgb.b));

    float mask = smoothstep(
        BloomThreshold - 0.1,
        BloomThreshold + 0.1,
        peak
    );

    return float4(rgb * mask, 1);
}

// ШАГ 2. Размываем яркие пиксели
float4 BlurPS(float2 uv : TEXCOORD0) : COLOR0
{
    float3 sum = tex2D(SceneSampler, uv).rgb * 0.227027;

    sum += (
        tex2D(SceneSampler, uv + BlurStep * BloomSpread * 1.384615).rgb
        + tex2D(SceneSampler, uv - BlurStep * BloomSpread * 1.384615).rgb
    ) * 0.316216;

    sum += (
        tex2D(SceneSampler, uv + BlurStep * BloomSpread * 3.230769).rgb
        + tex2D(SceneSampler, uv - BlurStep * BloomSpread * 3.230769).rgb
    ) * 0.070270;

    return float4(sum, 1);
}

// ШАГ 3. Собираем финальное изображение
float4 PostProcessPS(
    float4 vertexColor : COLOR0,
    float2 uv : TEXCOORD0
) : COLOR0
{
    float4 source = tex2D(SceneSampler, uv);

    // Получаем свечение
    float3 glow = tex2D(BloomSampler, uv).rgb * BloomIntensity;

    // Добавляем Bloom к сцене
    float3 color = (source.rgb + glow) * Exposure;

    // Рассчитываем яркость
    float luminance = dot(
        color,
        float3(0.2126, 0.7152, 0.0722)
    );

    // Насыщенность
    color = lerp(
        float3(luminance, luminance, luminance),
        color,
        Saturation
    );

    // Холодные тени и тёплые света
    color *= lerp(ShadowTint, HighlightTint, smoothstep(0.05, 0.6, luminance));

    // Виньетка
    float2 centered = (uv - 0.5)
        * float2(VignetteAspectRatio, 1.0);

    float edge = smoothstep(
        0.15,
        0.75,
        dot(centered, centered)
    );

    color *= 1.0 - saturate(VignetteStrength) * edge;

    // Лёгкое зерно убирает полосы на тёмных градиентах тумана
    float noise = frac(sin(dot(uv, float2(12.9898, 78.233))) * 43758.5453);
    color += (noise - 0.5) * (2.0 / 255.0);

    return float4(color, source.a);
}

// Финальная постобработка
technique PostProcessTechnique
{
    pass PostProcess
    {
        PixelShader = compile PS_SHADERMODEL PostProcessPS();
    }
};

// Выделение ярких областей
technique BloomExtract
{
    pass P0
    {
        PixelShader = compile PS_SHADERMODEL ExtractPS();
    }
}

// Размытие
technique BloomBlur
{
    pass P0
    {
        PixelShader = compile PS_SHADERMODEL BlurPS();
    }
}
