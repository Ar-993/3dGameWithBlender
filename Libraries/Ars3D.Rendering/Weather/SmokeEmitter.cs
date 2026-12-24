using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Ars3D.Rendering.Weather
{
    public class SmokeEmitter
    {
        public Vector3 Position { get; init; } // Мировая точка, где дым рождается
        public Vector3 Color { get; init; } = new(0.20f, 0.26f, 0.34f); // RGB от 0 до 1, ночью нужен тёмный серый
        public float Height { get; init; } = 4f; // На сколько единиц поднимается клуб за жизнь
        public float Radius { get; init; } = 0.3f; // Разброс точек рождения вокруг Position
        public float Size { get; init; } = 1.2f; // Половина стороны клуба в конце жизни
        public float Speed { get; init; } = 0.2f; // Доля жизни за секунду: 0.2 означает 5 секунд
        public float Wind { get; init; } = 0.8f; // Снос вдоль оси X к концу жизни
        public float Density { get; init; } = 0.35f; // Непрозрачность одного клуба от 0 до 1

    }
}
