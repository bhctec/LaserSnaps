using System;

namespace LaserSnaps.Services.Input
{
    public static class MouseSettingsService
    {
        public const int MinDpi = 100;
        public const int MaxDpi = 45000;
        public const int DefaultDpi = 1600;

        public static readonly int[] AllowedHz = { 125, 250, 500, 1000, 2000, 4000, 8000 };
        public const int DefaultHz = 1000;

        public static int ClampDpi(int v) => Math.Max(MinDpi, Math.Min(MaxDpi, v));

        public static int ClampHz(int v)
        {
            int best = DefaultHz;
            int bestDiff = int.MaxValue;
            foreach (int h in AllowedHz)
            {
                int d = Math.Abs(h - v);
                if (d < bestDiff) { bestDiff = d; best = h; }
            }
            return best;
        }
    }
}
