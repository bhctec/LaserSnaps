using System;
using System.Windows;
using System.Windows.Input;
using LaserSnaps.Services;

namespace LaserSnaps.Pages
{
    public partial class TextPromptDialog : Window
    {
        private string _result;

        private TextPromptDialog(Window owner, string title, string prefix, string initial)
        {
            InitializeComponent();
            Owner = owner;
            Title = title;
            PromptTitleText.Text = title;
            if (!string.IsNullOrEmpty(prefix))
            {
                PromptPrefixText.Text = prefix;
                PromptPrefixText.Visibility = Visibility.Visible;
            }
            PromptInputBox.Text = initial ?? string.Empty;
            PromptOkButton.Content = LanguageService.Get("btn.ok");
            PromptCancelButton.Content = LanguageService.Get("btn.cancel");
            FlowDirection = LanguageService.IsRightToLeft
                ? FlowDirection.RightToLeft
                : FlowDirection.LeftToRight;
            Loaded += (s, e) => { try { PromptInputBox.Focus(); PromptInputBox.SelectAll(); } catch { } };
        }

        internal static string Show(Window owner, string title, string prefix, string initial)
        {
            try
            {
                var dialog = new TextPromptDialog(owner, title, prefix, initial);
                dialog.ShowDialog();
                return dialog._result;
            }
            catch { return null; }
        }

        private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            }
            catch { }
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            _result = PromptInputBox.Text ?? string.Empty;
            try { DialogResult = true; }
            catch { Close(); }
        }

        private void CancelButton_Click(object sender, RoutedEventArgs e)
        {
            try { DialogResult = false; }
            catch { Close(); }
        }
    }
}
