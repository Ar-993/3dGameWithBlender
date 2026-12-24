using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Ars3D.Rendering.Weather
{
    internal sealed class SmokeRenderer
    {
        private const int PUFFS = 24;
        private readonly VertexPositionTexture[] _vertices = new VertexPositionTexture[PUFFS * 6];
        private readonly Effect? effect;
        private double elapsed;
        public List<SmokeEmitter> Emitters { get; } = [];
        public SmokeRenderer(Effect effect)
        {
            this.effect = effect;
            var random = new Random();
            Vector2[] corners = [
            new(-1, -1), new(1, -1), new(1, 1), // Первый треугольник
            new(-1, -1), new(1, 1), new(-1, 1) // Второй треугольник
        ];
            for (int i = 0; i < PUFFS; i++)
            {
                var seed = new Vector3(random.NextSingle(), random.NextSingle(), random.NextSingle()); // Одинаков для всех 6 вершин клуба
                for (int j = 0; j < 6; j++)
                {
                    _vertices[i * 6 + j] = new VertexPositionTexture(seed, corners[j]); // Порядок как в SmokeVS: POSITION0 = seed, TEXCOORD0 = corner
                }
            }
        }

        public void Update(double seconds) => elapsed += seconds; // Не зависит от частоты кадров

        public void Draw(Matrix view, Matrix projection, SceneLighting lighting)
        {
            if (Emitters.Count == 0) // Рисовать нечего
                return;

            GraphicsDevice device = effect.GraphicsDevice; // Видеокарта, которой принадлежит шейдер
            EffectParameterCollection p = effect.Parameters; // Глобальные переменные SmokeShader.fx
            Matrix camera = Matrix.Invert(view); // Из матрицы вида получаем положение и оси камеры
            p["ViewProjection"].SetValue(view * projection); // Сначала вид, затем перспектива
            p["Eye"].SetValue(camera.Translation); // Позиция камеры
            p["CameraRight"].SetValue(camera.Right); // Куда у камеры право
            p["CameraUp"].SetValue(camera.Up); // Куда у камеры верх
            p["Time"].SetValue((float)elapsed); // Единственное, что меняется от кадра к кадру у стоящей камеры
            lighting.Fog.Apply(p); // Дым тает в том же тумане, что и модели

            BlendState blend = device.BlendState; // Запоминаем состояния
            DepthStencilState depth = device.DepthStencilState;
            RasterizerState raster = device.RasterizerState;
            try
            {
                device.BlendState = BlendState.NonPremultiplied; // Альфа из пиксельного шейдера смешивает дым с фоном
                device.DepthStencilState = DepthStencilState.DepthRead; // Проверяем глубину, но не записываем
                device.RasterizerState = RasterizerState.CullNone; // Рисуем обе стороны квадрата
                foreach (SmokeEmitter e in Emitters.OrderByDescending( // Дальний дым рисуем раньше ближнего
                    e => Microsoft.Xna.Framework.Vector3.DistanceSquared(e.Position, camera.Translation)))
                {
                    p["Origin"].SetValue(e.Position); // Параметры этого источника
                    p["SmokeColor"].SetValue(e.Color);
                    p["Height"].SetValue(e.Height);
                    p["Radius"].SetValue(e.Radius);
                    p["Size"].SetValue(e.Size);
                    p["Speed"].SetValue(e.Speed);
                    p["Wind"].SetValue(e.Wind);
                    p["Density"].SetValue(e.Density);
                    effect.CurrentTechnique.Passes[0].Apply(); // Отправляем параметры и включаем шейдер
                    device.DrawUserPrimitives(PrimitiveType.TriangleList, _vertices, 0, PUFFS * 2); // Число треугольников
                }
            }
            finally // Возвращаем состояния даже при ошибке
            {
                device.BlendState = blend;
                device.DepthStencilState = depth;
                device.RasterizerState = raster;
            }
        }

    }
}
