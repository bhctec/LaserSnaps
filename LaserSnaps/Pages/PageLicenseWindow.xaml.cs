using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LaserSnaps.Dialogs;
using LaserSnaps.Services;

namespace LaserSnaps.Pages
{
    public partial class LicenseWindow : Window
    {
        internal LicenseWindow(Window owner, bool askAcceptance)
        {
            InitializeComponent();
            Owner = owner;
            Title = LanguageService.Get("about.license_title");
            LicenseTitleText.Text = LanguageService.Get("about.license_title");
            LicenseCloseButton.ToolTip = LanguageService.Get("buttons.close");
            LicenseBody.Text = LicenseInfo.ReadText();
            LicenseBody.ContextMenu = TryFindResource("TextContextMenu") as ContextMenu;
            if (askAcceptance)
            {
                LicenseAcceptButton.Content = LanguageService.Get("about.license_continue");
                LicenseAcceptButton.IsDefault = true;
                LicenseAcceptButton.Visibility = Visibility.Visible;
            }
            else
            {
                LicenseCloseActionButton.Content = LanguageService.Get("buttons.close");
                LicenseCloseActionButton.IsDefault = true;
                LicenseCloseActionButton.Visibility = Visibility.Visible;
            }
            FlowDirection = LanguageService.IsRightToLeft
                ? FlowDirection.RightToLeft
                : FlowDirection.LeftToRight;
        }

        private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            try
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            }
            catch { }
        }

        private void Close_Click(object sender, RoutedEventArgs e)
        {
            try { DialogResult = false; }
            catch { Close(); }
        }

        private void Accept_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = true;
        }
    }
}
