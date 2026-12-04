using System.Windows;
using System.Windows.Input;
using LaserSnaps.Services;
using LaserSnaps.Services.Input;

namespace LaserSnaps.Pages
{
    public partial class KeyCaptureWindow : Window
    {
        public string ActionCode { get; private set; }

        public KeyCaptureWindow(bool windowsMode)
        {
            InitializeComponent();
            ActionCode = null;
            Title = LanguageService.Get("capture.title");
            CapturePromptText.Text = LanguageService.Get(windowsMode ? "capture.prompt_win" : "capture.prompt_key");
            CapturePreviewText.Text = LanguageService.Get("capture.preview_empty");
            CaptureHintText.Text = LanguageService.Get("capture.hint");
            PreviewKeyDown += OnPreviewKeyDown;
            Loaded += (s, e) => { try { Focus(); } catch { } };
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            try
            {
                e.Handled = true;

                Key key = e.Key;
                if (key == Key.System) key = e.SystemKey;
                if (key == Key.ImeProcessed) key = e.ImeProcessedKey;

                if (key == Key.Escape)
                {
                    DialogResult = false;
                    return;
                }

                if (IsModifierOnly(key))
                {
                    int only = KeyboardHid.ModifierBits(Keyboard.Modifiers);
                    CapturePreviewText.Text = only == 0
                        ? LanguageService.Get("capture.unsupported")
                        : KeyboardHid.ModPrefix(only) + "...";
                    return;
                }

                byte usage;
                if (!KeyboardHid.TryUsage(key, out usage))
                {
                    CapturePreviewText.Text = LanguageService.Get("capture.unsupported");
                    return;
                }

                int bits = KeyboardHid.ModifierBits(Keyboard.Modifiers);
                ActionCode = KeyboardHid.BuildAction(bits, usage);
                CapturePreviewText.Text = KeyboardHid.Label(ActionCode);
                DialogResult = true;
            }
            catch
            {
                ActionCode = null;
                try { DialogResult = false; } catch { }
                try { Close(); } catch { }
            }
        }

        private static bool IsModifierOnly(Key key)
        {
            switch (key)
            {
                case Key.LeftCtrl:
                case Key.RightCtrl:
                case Key.LeftShift:
                case Key.RightShift:
                case Key.LeftAlt:
                case Key.RightAlt:
                case Key.LWin:
                case Key.RWin:
                case Key.System:
                    return true;
                default:
                    return false;
            }
        }
    }
}
