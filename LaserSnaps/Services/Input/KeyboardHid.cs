using System;
using System.Collections.Generic;
using System.Text;
using System.Windows.Input;

namespace LaserSnaps.Services.Input
{

    public static class KeyboardHid
    {
        public const string Prefix = "key:";

        private static readonly Dictionary<Key, byte> ToUsage = BuildToUsage();
        private static readonly Dictionary<byte, string> Names = BuildNames();
        private static readonly Dictionary<byte, Key> FromUsage = BuildFromUsage();

        public static bool TryUsage(Key key, out byte usage)
        {
            return ToUsage.TryGetValue(key, out usage);
        }

        public static bool TryKey(byte usage, out Key key)
        {
            return FromUsage.TryGetValue(usage, out key);
        }

        public static int ModifierBits(ModifierKeys m)
        {
            int bits = 0;
            if ((m & ModifierKeys.Control) != 0) bits |= 0x01;
            if ((m & ModifierKeys.Shift) != 0) bits |= 0x02;
            if ((m & ModifierKeys.Alt) != 0) bits |= 0x04;
            if ((m & ModifierKeys.Windows) != 0) bits |= 0x08;
            return bits;
        }

        public static string BuildAction(int modBits, byte usage)
        {
            return Prefix + (modBits & 0xFF).ToString("X2") + ":" + usage.ToString("X2");
        }

        public static bool TryParseAction(string action, out int modBits, out int usage)
        {
            modBits = 0;
            usage = 0;
            try
            {
                if (string.IsNullOrEmpty(action)) return false;
                string a = action.Trim().ToLowerInvariant();
                if (!a.StartsWith(Prefix, StringComparison.Ordinal)) return false;
                string rest = a.Substring(Prefix.Length);
                int c = rest.IndexOf(':');
                if (c <= 0 || c >= rest.Length - 1) return false;
                if (!int.TryParse(rest.Substring(0, c),
                    System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out modBits)) return false;
                if (!int.TryParse(rest.Substring(c + 1),
                    System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out usage)) return false;
                if (modBits < 0 || modBits > 0xFF || usage <= 0 || usage > 0xFF) return false;
                return true;
            }
            catch { return false; }
        }

        public static bool IsKeyAction(string action)
        {
            int m;
            int u;
            return TryParseAction(action, out m, out u);
        }

        public static string Label(string action)
        {
            int m;
            int u;
            if (!TryParseAction(action, out m, out u)) return action;
            return ModPrefix(m) + UsageName(u);
        }

        public static string ModPrefix(int bits)
        {
            var sb = new StringBuilder();
            if ((bits & 0x01) != 0) sb.Append("Ctrl+");
            if ((bits & 0x02) != 0) sb.Append("Shift+");
            if ((bits & 0x04) != 0) sb.Append("Alt+");
            if ((bits & 0x08) != 0) sb.Append("Win+");
            return sb.ToString();
        }

        private static string UsageName(int usage)
        {
            int u = usage & 0xFF;
            if (u >= 0x04 && u <= 0x1D) return ((char)('A' + (u - 0x04))).ToString();
            if (u >= 0x1E && u <= 0x26) return ((char)('1' + (u - 0x1E))).ToString();
            if (u == 0x27) return "0";
            string n;
            if (Names.TryGetValue((byte)u, out n)) return n;
            return "0x" + u.ToString("X2");
        }

        private static Dictionary<byte, Key> BuildFromUsage()
        {
            var d = new Dictionary<byte, Key>();
            foreach (var kv in ToUsage)
            {
                if (!d.ContainsKey(kv.Value)) d[kv.Value] = kv.Key;
            }
            return d;
        }

        private static Dictionary<Key, byte> BuildToUsage()
        {
            var d = new Dictionary<Key, byte>();
            byte b;
            for (b = 0x04; b <= 0x1D; b++) d[(Key)((int)Key.A + (b - 0x04))] = b;
            d[Key.D1] = 0x1E; d[Key.D2] = 0x1F; d[Key.D3] = 0x20; d[Key.D4] = 0x21;
            d[Key.D5] = 0x22; d[Key.D6] = 0x23; d[Key.D7] = 0x24; d[Key.D8] = 0x25;
            d[Key.D9] = 0x26; d[Key.D0] = 0x27;
            d[Key.Return] = 0x28; d[Key.Escape] = 0x29; d[Key.Back] = 0x2A;
            d[Key.Tab] = 0x2B; d[Key.Space] = 0x2C;
            d[Key.OemMinus] = 0x2D; d[Key.OemPlus] = 0x2E;
            d[Key.OemOpenBrackets] = 0x2F; d[Key.OemCloseBrackets] = 0x30;
            d[Key.OemPipe] = 0x31; d[Key.OemSemicolon] = 0x33; d[Key.OemQuotes] = 0x34;
            d[Key.OemTilde] = 0x35; d[Key.OemComma] = 0x36; d[Key.OemPeriod] = 0x37;
            d[Key.OemQuestion] = 0x38; d[Key.Capital] = 0x39;
            for (b = 0x3A; b <= 0x45; b++) d[(Key)((int)Key.F1 + (b - 0x3A))] = b;
            d[Key.PrintScreen] = 0x46; d[Key.Scroll] = 0x47; d[Key.Pause] = 0x48;
            d[Key.Insert] = 0x49; d[Key.Home] = 0x4A; d[Key.PageUp] = 0x4B;
            d[Key.Delete] = 0x4C; d[Key.End] = 0x4D; d[Key.PageDown] = 0x4E;
            d[Key.Right] = 0x4F; d[Key.Left] = 0x50; d[Key.Down] = 0x51; d[Key.Up] = 0x52;
            d[Key.NumLock] = 0x53; d[Key.Divide] = 0x54; d[Key.Multiply] = 0x55;
            d[Key.Subtract] = 0x56; d[Key.Add] = 0x57; d[Key.Decimal] = 0x63;
            for (b = 0x59; b <= 0x61; b++) d[(Key)((int)Key.NumPad1 + (b - 0x59))] = b;
            d[Key.NumPad0] = 0x62;
            return d;
        }

        private static Dictionary<byte, string> BuildNames()
        {
            var d = new Dictionary<byte, string>();
            d[0x28] = "Enter"; d[0x29] = "Esc"; d[0x2A] = "Backspace";
            d[0x2B] = "Tab"; d[0x2C] = "Space";
            d[0x2D] = "-"; d[0x2E] = "="; d[0x2F] = "["; d[0x30] = "]";
            d[0x31] = "\\"; d[0x33] = ";"; d[0x34] = "'"; d[0x35] = "`";
            d[0x36] = ","; d[0x37] = "."; d[0x38] = "/"; d[0x39] = "CapsLock";
            byte b;
            for (b = 0x3A; b <= 0x45; b++) d[b] = "F" + (b - 0x3A + 1);
            d[0x46] = "PrintScreen"; d[0x47] = "ScrollLock"; d[0x48] = "Pause";
            d[0x49] = "Insert"; d[0x4A] = "Home"; d[0x4B] = "PageUp";
            d[0x4C] = "Delete"; d[0x4D] = "End"; d[0x4E] = "PageDown";
            d[0x4F] = "Right"; d[0x50] = "Left"; d[0x51] = "Down"; d[0x52] = "Up";
            d[0x53] = "NumLock"; d[0x54] = "Numpad /"; d[0x55] = "Numpad *";
            d[0x56] = "Numpad -"; d[0x57] = "Numpad +"; d[0x58] = "Numpad Enter";
            for (b = 0x59; b <= 0x61; b++) d[b] = "Numpad " + (b - 0x59 + 1);
            d[0x62] = "Numpad 0"; d[0x63] = "Numpad .";
            return d;
        }
    }
}
