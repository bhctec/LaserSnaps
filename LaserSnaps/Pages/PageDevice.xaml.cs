using System.Windows;
using System.Windows.Controls;
using LaserSnaps;

namespace LaserSnaps.Pages
{
    public partial class DevicePage : UserControl, IPage
    {
        internal MainWindow Shell;

        public void OnActivated() { }

        public void OnDeactivated() { }

        public void RefreshTexts() { }

        public DevicePage()
        {
            InitializeComponent();
        }

        internal DevicePage(MainWindow shell)
        {
            Shell = shell;
            InitializeComponent();
        }

        private void AddStageButton_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.AddStageButton_Click(sender, e);
        }

        private void DeviceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Shell != null) Shell.DeviceCombo_SelectionChanged(sender, e);
        }

        private void DetailRenameButton_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.RenameDevice();
        }

        private void DetailResetButton_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.ResetDeviceName();
        }

        private void HzCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Shell != null) Shell.HzCombo_SelectionChanged(sender, e);
        }

        private void ProfileRenameButton_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.RenameProfile();
        }

        private void ProfileAddButton_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.ProfileAddButton_Click(sender, e);
        }

        private void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Shell != null) Shell.ProfileCombo_SelectionChanged(sender, e);
        }

        private void ProfileDeleteButton_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.ProfileDeleteButton_Click(sender, e);
        }

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            if (Shell != null) Shell.RefreshButton_Click(sender, e);
        }

        private void TrackingAsymSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (Shell != null) Shell.TrackingAsymSlider_ValueChanged(sender, e);
        }

        private void TrackingLevelSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (Shell != null) Shell.TrackingLevelSlider_ValueChanged(sender, e);
        }

        private void TrackingModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (Shell != null) Shell.TrackingModeCombo_SelectionChanged(sender, e);
        }
    }
}
