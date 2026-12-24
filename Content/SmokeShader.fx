#include "ShaderPlatform.fxh"
#include "SceneFog.fxh"

float4x4 ViewProjection;
float3 Eye;
float3 CameraRight;
float3 CameraUp;

float Time;

float3 Origin; // Точка, откуда идёт дым
float3 SmokeColor; // Цвет дыма
float Height; // Высота подъёма
float Radius; // Разброс у основания
float Size; // Размер клуба в конце жизни
float Speed; // Доля жизни за секунду
float Wind; // Снос по X
float Density; // Непрозрачность клуба

struct SmokeVertex
{
    float4 Position : SV_POSITION;
    float2 Corner : TEXCOORD0;
    float2 AlphaSeed : TEXCOORD1;
};

SmokeVertex SmokeVS(float3 seed : POSITION0, float2 corner : TEXCOORD0)
{
    SmokeVertex o;
    float age = frac(seed.x + Time * Speed); // Возраст от 0 до 1, затем клуб рождается заново

    float3 center = Origin; // Начинаем в источнике
    center.xz += (seed.yz - 0.5) * 2.0 * Radius; // Сдвигаем в случайную сторону
    center.y += Height * age; // Чем старше, тем выше
    center.x += Wind * age * age; // Ветер заметнее наверху
    center.z += sin(age * 5.0 + seed.y * 6.28) * 0.25 * age; // Лёгкое покачивание

    float angle = seed.z * 6.28 + age * (seed.y - 0.5) * 3.0; // Начальный поворот и медленное вращение
    float s = sin(angle);
    float c = cos(angle);
    float2 turned = float2(corner.x * c - corner.y * s, corner.x * s + corner.y * c); // Поворачиваем угол квадрата
    float size = Size * (0.3 + 0.7 * age); // Клуб растёт с 30 до 100 процентов
    float3 world = center + (CameraRight * turned.x + CameraUp * turned.y) * size; // Квадрат всегда лицом к камере

    float d = distance(Eye, center); // Расстояние до камеры
    float alpha = Density * smoothstep(0.0, 0.15, age); // Плавное появление
    alpha *= 1.0 - smoothstep(0.4, 1.0, age); // Плавное исчезновение
    alpha *= smoothstep(0.5, 2.0, d); // Не закрываем экран, когда игрок стоит в дыму
    alpha *= 1.0 - CalculateFogAmount(d); // Вдали дым тает в тумане

    o.Position = mul(float4(world, 1.0), ViewProjection); // Точка мира становится точкой экрана
    o.Corner = corner; // Неповёрнутый угол нужен для рисунка клуба
    o.AlphaSeed = float2(alpha, seed.y * 37.0 + seed.z * 11.0); // У каждого клуба будет свой узор
    return o;
}

float Hash(float2 p)
{
    return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453);
}

float Noise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    float a = Hash(i);
    float b = Hash(i + float2(1.0, 0.0));
    float c = Hash(i + float2(0.0, 1.0));
    float d = Hash(i + float2(1.0, 1.0));
    float2 u = f * f * (3.0 - 2.0 * f);
    return lerp(a, b, u.x) + (c - a) * u.y * (1.0 - u.x) + (d - b) * u.x * u.y;
}

float4 SmokePS(SmokeVertex input) : COLOR0
{
    float2 uv = input.Corner * 0.5 + 0.5; // Переводим угол квадрата в координаты текстуры
    float noise = Noise(uv * 10.0 + input.AlphaSeed.y); // Узоры на клубе
    float circle = saturate(1.0 - length(input.Corner)); // 1 в центре, 0 на краю: без этого видны квадраты
    float alpha = input.AlphaSeed.x * smoothstep(0.0, 0.5, circle) * (0.55 + 0.45 * noise); // Мягкий круг с узором
    return float4(SmokeColor, alpha);
}

technique Smoke
{
    pass P0
    {
        VertexShader = compile VS_SHADERMODEL SmokeVS(); // Где рисовать
        PixelShader = compile PS_SHADERMODEL SmokePS(); // Каким цветом
    }
}