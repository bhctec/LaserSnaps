using System;
using System.Collections.Generic;

namespace LaserSnaps.Services.Input
{
    public static class MouseSlots
    {
        public const string Wheel = "wheel";
        public const string Middle = Wheel;
        public const string SideUpper = "side_upper";
        public const string SideLower = "side_lower";
        public const string TopFront = "top_front";
        public const string TopBack = "top_back";
        public const string DpiBottom = "dpi_bottom";
        public const string ProfileBottom = "profile_bottom";
        public const string ThumbExtra = "thumb_extra";
        public const string PointerLeft = "pointer_left";
        public const string PointerRight = "pointer_right";
        public const string WheelLeft = "wheel_left";
        public const string WheelRight = "wheel_right";
        public const string Thumb1 = "thumb_1";
        public const string Thumb2 = "thumb_2";
        public const string Thumb3 = "thumb_3";
        public const string Thumb4 = "thumb_4";
        public const string Thumb5 = "thumb_5";
        public const string Thumb6 = "thumb_6";
        public const string Thumb7 = "thumb_7";
        public const string Thumb8 = "thumb_8";
        public const string Thumb9 = "thumb_9";
        public const string Thumb10 = "thumb_10";
        public const string Thumb11 = "thumb_11";
        public const string Thumb12 = "thumb_12";
        public const string EdgeForward = "edge_forward";
        public const string EdgeBack = "edge_back";

        public static readonly string[] All =
        {
            PointerLeft, PointerRight,
            Middle, WheelLeft, WheelRight,
            TopFront, TopBack,
            SideUpper, SideLower, DpiBottom, ProfileBottom, ThumbExtra,
            EdgeForward, EdgeBack,
            Thumb1, Thumb2, Thumb3, Thumb4, Thumb5, Thumb6,
            Thumb7, Thumb8, Thumb9, Thumb10, Thumb11, Thumb12
        };
        private static readonly Dictionary<string, string> Canonical =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { Wheel, Wheel },
                { "middle", Wheel },
                { "side_upper", SideUpper },
                { "side_up", SideUpper },
                { "side_lower", SideLower },
                { "side_low", SideLower },
                { "top_front", TopFront },
                { "top_forward", TopFront },
                { "top_back", TopBack },
                { "dpi_bottom", DpiBottom },
                { "dpi_bottom_single", DpiBottom },
                { "bottom_dpi", DpiBottom },
                { ProfileBottom, ProfileBottom },
                { "bottom_profile", ProfileBottom },
                { "profile", ProfileBottom },
                { "thumb_extra", ThumbExtra },
                { "thumb", ThumbExtra },
                { "extra", ThumbExtra },
                { PointerLeft, PointerLeft },
                { PointerRight, PointerRight },
                { WheelLeft, WheelLeft },
                { "wheel_tilt_left", WheelLeft },
                { WheelRight, WheelRight },
                { "wheel_tilt_right", WheelRight },
                { Thumb1, Thumb1 }, { Thumb2, Thumb2 }, { Thumb3, Thumb3 },
                { Thumb4, Thumb4 }, { Thumb5, Thumb5 }, { Thumb6, Thumb6 },
                { Thumb7, Thumb7 }, { Thumb8, Thumb8 }, { Thumb9, Thumb9 },
                { Thumb10, Thumb10 }, { Thumb11, Thumb11 }, { Thumb12, Thumb12 },
                { EdgeForward, EdgeForward },
                { "edge_up", EdgeForward },
                { "quick_access_1", EdgeForward },
                { "left_edge_1", EdgeForward },
                { EdgeBack, EdgeBack },
                { "edge_down", EdgeBack },
                { "quick_access_2", EdgeBack },
                { "left_edge_2", EdgeBack }
            };

        public static bool TryNormalize(string raw, out string slot)
        {
            slot = string.Empty;
            try
            {
                if (string.IsNullOrEmpty(raw)) return false;
                return Canonical.TryGetValue(raw.Trim(), out slot);
            }
            catch { return false; }
        }

        public static bool IsPointerSlot(string slot)
        {
            return string.Equals(slot, PointerLeft, StringComparison.OrdinalIgnoreCase)
                || string.Equals(slot, PointerRight, StringComparison.OrdinalIgnoreCase);
        }

        public static string DefaultButtonFor(string slot)
        {
            try
            {
                string s;
                if (!TryNormalize(slot, out s)) return string.Empty;
                switch (s)
                {
                    case Wheel: return MouseButtons.Middle;
                    case SideUpper: return MouseButtons.X2;
                    case SideLower: return MouseButtons.X1;
                    case TopFront: return MouseButtons.DpiPlus;
                    case TopBack: return MouseButtons.DpiMinus;
                    case DpiBottom: return MouseButtons.DpiTop;
                    case ProfileBottom: return MouseButtons.ProfileBottom;
                    case ThumbExtra: return MouseButtons.Extra;
                    case WheelLeft: return MouseButtons.WheelLeft;
                    case WheelRight: return MouseButtons.WheelRight;
                    case Thumb1: return MouseButtons.Thumb1;
                    case Thumb2: return MouseButtons.Thumb2;
                    case Thumb3: return MouseButtons.Thumb3;
                    case Thumb4: return MouseButtons.Thumb4;
                    case Thumb5: return MouseButtons.Thumb5;
                    case Thumb6: return MouseButtons.Thumb6;
                    case Thumb7: return MouseButtons.Thumb7;
                    case Thumb8: return MouseButtons.Thumb8;
                    case Thumb9: return MouseButtons.Thumb9;
                    case Thumb10: return MouseButtons.Thumb10;
                    case Thumb11: return MouseButtons.Thumb11;
                    case Thumb12: return MouseButtons.Thumb12;
                    case EdgeForward: return MouseButtons.EdgeForward;
                    case EdgeBack: return MouseButtons.EdgeBack;
                    default: return string.Empty;
                }
            }
            catch { return string.Empty; }
        }

        public static string DefaultFor(string logicalId)
        {
            if (string.Equals(logicalId, MouseButtons.PointerLeft, StringComparison.OrdinalIgnoreCase))
                return PointerLeft;
            if (string.Equals(logicalId, MouseButtons.PointerRight, StringComparison.OrdinalIgnoreCase))
                return PointerRight;
            switch (MouseButtons.NormalizeButton(logicalId))
            {
                case MouseButtons.Middle: return Wheel;
                case MouseButtons.X2: return SideUpper;
                case MouseButtons.X1: return SideLower;
                case MouseButtons.DpiPlus: return TopFront;
                case MouseButtons.DpiMinus: return TopBack;
                case MouseButtons.DpiTop: return TopFront;
                case MouseButtons.Extra: return ThumbExtra;
                case MouseButtons.ProfileBottom: return ProfileBottom;
                case MouseButtons.EdgeForward: return EdgeForward;
                case MouseButtons.EdgeBack: return EdgeBack;
                case MouseButtons.PointerLeft: return PointerLeft;
                case MouseButtons.PointerRight: return PointerRight;
                default: return string.Empty;
            }
        }
    }
}

