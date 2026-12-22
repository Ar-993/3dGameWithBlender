namespace Ars3D.Rendering; // Оставляем общее пространство имён библиотеки

public sealed class SnowSettings // Один объект с настройками на одну сцену
{ // Начало параметров
    public bool Enabled { get; set; } // По умолчанию false, включим только там, где нужно
    public int Count { get; set; } = 6000; // Число частиц во всём кубе, включая те, что за спиной
    public float Range { get; set; } = 18f; // На таком расстоянии снег окончательно исчезает
    public float Speed { get; set; } = 1.4f; // Средняя скорость падения в единицах мира за секунду
    public float Wind { get; set; } = 0.35f; // Положительное значение сносит снег по мировой оси X
    public float Size { get; set; } = 1f; // Множитель размера квадратов на экране
    public float Brightness { get; set; } = 0.65f; // Базовая яркость вне луча фонарика
    public int AnimationFps { get; set; } = 20; // Частота движения снега, независимо от FPS игры
} // Конец настроек
