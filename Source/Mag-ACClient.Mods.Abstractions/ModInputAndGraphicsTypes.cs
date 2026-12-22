using System;

namespace Mag_ACClient.Mods
{
    public enum ModMouseButton
    {
        Left,
        Right,
        Middle,
        XButton1,
        XButton2
    }

    [Flags]
    public enum ModKeyModifiers
    {
        None = 0,
        Shift = 1,
        Control = 2,
        Alt = 4
    }

    public readonly record struct ModColor(byte R, byte G, byte B, byte A = 255)
    {
        public static ModColor White => new ModColor(255, 255, 255, 255);
        public static ModColor Black => new ModColor(0, 0, 0, 255);
        public static ModColor Transparent => new ModColor(0, 0, 0, 0);
        public static ModColor Gold => new ModColor(235, 200, 95, 255);
        public static ModColor Red => new ModColor(230, 75, 75, 255);
        public static ModColor Green => new ModColor(95, 220, 115, 255);
        public static ModColor Cyan => new ModColor(95, 205, 240, 255);
        public static ModColor Gray => new ModColor(175, 175, 175, 255);

        public ModColor WithAlpha(float alpha) =>
            new ModColor(R, G, B, (byte)Math.Clamp((int)MathF.Round(A * alpha), 0, 255));
    }

    public readonly record struct ModRect(int X, int Y, int Width, int Height)
    {
        public int Right => X + Width;
        public int Bottom => Y + Height;
        public bool IsEmpty => Width <= 0 || Height <= 0;
        public bool Contains(int px, int py) => px >= X && px < Right && py >= Y && py < Bottom;

        public ModRect Intersect(ModRect other)
        {
            var x0 = Math.Max(X, other.X);
            var y0 = Math.Max(Y, other.Y);
            var x1 = Math.Min(Right, other.Right);
            var y1 = Math.Min(Bottom, other.Bottom);
            return new ModRect(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        }
    }
}
