using System;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace LaserSnaps
{
    public partial class App : Application
    {
        private const string InstanceMutexName = @"Local\LaserSnaps.SingleInstance";
        private const string ActivateEventName = @"Local\LaserSnaps.Activate";

        private static Mutex _instanceMutex;
        private static EventWaitHandle _activateEvent;
        private static RegisteredWaitHandle _activateWait;

        public App()
        {
            DispatcherUnhandledException += App_DispatcherUnhandledException;
            AppDomain.CurrentDomain.UnhandledException += App_DomainUnhandledException;
            AppDomain.CurrentDomain.FirstChanceException += App_FirstChanceException;
            Exit += App_Exit;
            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                try { Services.DiagnosticLog.Error("Unobserved task", e.Exception); } catch { }
                try { e.SetObserved(); } catch { }
            };
            try { InputManager.Current.PreProcessInput += InputManager_PreProcessInput; } catch { }
            Log("App constructed (v" + typeof(App).Assembly.GetName().Version + ")");
        }

        private void App_Startup(object sender, StartupEventArgs e)
        {
            Log("Startup: begin");
            try { Shell.ThemeService.Initialize(); } catch { }
            try
            {
                bool hidden = false;
                try { hidden = Services.Storage.StartupService.StartHidden(); } catch { hidden = false; }
                Log("Startup: hidden=" + hidden);

                if (!EnsureSingleInstance(hidden))
                {
                    Log("Startup: another instance is running, exiting");
                    try { Shutdown(); } catch { }
                    return;
                }
                Log("Startup: single-instance OK");

                Log("Startup: license notice");
                ShutdownMode previousMode = ShutdownMode;
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                bool accepted;
                try { accepted = Dialogs.LicenseDialog.EnsureAccepted(); }
                finally { ShutdownMode = previousMode; }
                if (!accepted)
                {
                    Log("Startup: license not accepted, exiting");
                    try { Shutdown(); } catch { }
                    return;
                }

                Log("Startup: creating MainWindow");
                var w = new MainWindow();
                try { MainWindow = w; } catch { }
                Log("Startup: MainWindow created");
                try { Services.Update.UpdateAuto.CleanupOnStartup(); } catch { }
                try { Services.Update.UpdateAuto.StartBackgroundCheck(); } catch { }
                if (hidden)
                {
                    try { w.InitializeBackground(); } catch { }
                    Log("Startup: background init done");
                    return;
                }
                try { w.Show(); } catch { }
                Log("Startup: window shown");
            }
            catch (Exception ex)
            {
                LogException("Startup", ex);
                ShowFatal(ex);
            }
        }

        private static void InputManager_PreProcessInput(object sender, PreProcessInputEventArgs e)
        {
            try
            {
                var mouse = e.StagingItem.Input as MouseButtonEventArgs;
                if (mouse == null || mouse.ChangedButton != MouseButton.Left) return;
                if (mouse.ButtonState != MouseButtonState.Pressed) return;

                var source = mouse.OriginalSource as DependencyObject
                    ?? Mouse.DirectlyOver as DependencyObject;
                if (source == null) return;

                var window = FindAncestor<Window>(source);
                if (window == null) return;
                if (FindAncestor<ComboBox>(source) != null) return;
                if (IsInsideOpenComboBoxPopup(window, source)) return;

                var focusTarget = FindFocusableAncestor(source);
                if (focusTarget != null)
                    Keyboard.Focus(focusTarget);
                else
                    Keyboard.ClearFocus();

                ClearComboBoxes(window);
            }
            catch { }
        }

        private static void ClearComboBoxes(DependencyObject parent)
        {
            VisitComboBoxes(parent, combo =>
            {
                try { combo.IsDropDownOpen = false; } catch { }
                try
                {
                    var textBox = combo.Template.FindName("PART_EditableTextBox", combo) as TextBox;
                    if (textBox != null && textBox.SelectionLength > 0)
                        textBox.SelectionLength = 0;
                }
                catch { }
            });
        }

        private static bool IsInsideOpenComboBoxPopup(Window window, DependencyObject source)
        {
            bool inside = false;
            VisitComboBoxes(window, combo =>
            {
                if (inside) return;
                try
                {
                    var popup = combo.Template.FindName("PART_Popup", combo) as Popup;
                    if (popup != null && popup.IsOpen && popup.Child != null &&
                        (popup.Child == source || popup.Child.IsAncestorOf(source)))
                        inside = true;
                }
                catch { }
            });
            return inside;
        }

        private static void VisitComboBoxes(DependencyObject parent, Action<ComboBox> visit)
        {
            if (parent == null) return;
            var combo = parent as ComboBox;
            if (combo != null) visit(combo);
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
                VisitComboBoxes(VisualTreeHelper.GetChild(parent, i), visit);
        }

        private static UIElement FindFocusableAncestor(DependencyObject source)
        {
            while (source != null && !(source is Window))
            {
                var element = source as UIElement;
                if (element != null && element.Focusable && element.IsVisible && element.IsEnabled)
                    return element;
                source = GetParent(source);
            }
            return null;
        }

        private static T FindAncestor<T>(DependencyObject source) where T : DependencyObject
        {
            while (source != null)
            {
                var match = source as T;
                if (match != null) return match;
                source = GetParent(source);
            }
            return null;
        }

        private static DependencyObject GetParent(DependencyObject child)
        {
            if (child == null) return null;
            if (child is Visual)
            {
                var visualParent = VisualTreeHelper.GetParent(child);
                if (visualParent != null) return visualParent;
            }
            var frameworkElement = child as FrameworkElement;
            if (frameworkElement != null && frameworkElement.Parent != null)
                return frameworkElement.Parent;
            var contentElement = child as FrameworkContentElement;
            if (contentElement != null && contentElement.Parent != null)
                return contentElement.Parent;
            try { return LogicalTreeHelper.GetParent(child); }
            catch { return null; }
        }

        private bool EnsureSingleInstance(bool hidden)
        {
            bool createdNew = false;
            try
            {
                _instanceMutex = new Mutex(true, InstanceMutexName, out createdNew);
            }
            catch (UnauthorizedAccessException)
            {
                createdNew = false;
            }
            catch
            {
                return true;
            }

            if (!createdNew)
            {
                try { _instanceMutex.Dispose(); } catch { }
                _instanceMutex = null;

                if (!hidden) SignalExistingInstance();
                return false;
            }

            try
            {
                _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
                _activateWait = ThreadPool.RegisterWaitForSingleObject(
                    _activateEvent,
                    (state, timedOut) => ActivateExistingWindow(),
                    null,
                    Timeout.Infinite,
                    false);
            }
            catch { }

            return true;
        }

        internal static void ReleaseInstanceLock()
        {
            try
            {
                if (_instanceMutex == null) return;
                _instanceMutex.ReleaseMutex();
                _instanceMutex.Dispose();
                _instanceMutex = null;
            }
            catch { }
        }

        private static void SignalExistingInstance()
        {
            try
            {
                using (var ev = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName))
                    ev.Set();
            }
            catch { }
        }

        private static void ActivateExistingWindow()
        {
            try
            {
                Application app = Application.Current;
                if (app == null) return;
                app.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        var w = app.MainWindow as MainWindow;
                        if (w != null) w.ShowFromSecondInstance();
                    }
                    catch { }
                }));
            }
            catch { }
        }

        private void App_Exit(object sender, ExitEventArgs e)
        {
            try { if (_activateWait != null) _activateWait.Unregister(null); } catch { }
            try { if (_activateEvent != null) _activateEvent.Dispose(); } catch { }
            try { if (_instanceMutex != null) _instanceMutex.ReleaseMutex(); } catch { }
            try { if (_instanceMutex != null) _instanceMutex.Dispose(); } catch { }
            _activateWait = null;
            _activateEvent = null;
            _instanceMutex = null;
        }

        private void App_DispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            try
            {
                e.Handled = true;
                LogException("Dispatcher", e.Exception);
                try
                {
                    MessageBox.Show(
                        Services.LanguageService.Format("crash.unexpected", Shorten(e.Exception?.Message)),
                        "LaserSnaps",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
                catch { }
            }
            catch { e.Handled = true; }
        }

        private static string Shorten(string s)
        {
            if (string.IsNullOrEmpty(s)) return Services.LanguageService.Get("crash.unknown");
            s = s.Trim();
            return s.Length > 200 ? s.Substring(0, 200) : s;
        }


        internal static void Log(string message)
        {
            try { Services.DiagnosticLog.Info(message); } catch { }
        }

        internal static void LogException(string stage, Exception ex)
        {
            try { Services.DiagnosticLog.Error(stage, ex); } catch { }
        }

        private static void ShowFatal(Exception ex)
        {
            try
            {
                string path = string.Empty;
                try { path = Services.DiagnosticLog.WriteReport(null); } catch { }

                MessageBox.Show(
                    Services.LanguageService.Format("crash.start_failed",
                        ex == null
                            ? Services.LanguageService.Get("crash.unknown_error")
                            : ex.GetType().Name + ": " + ex.Message) +
                    (string.IsNullOrEmpty(path) ? string.Empty : "\n\nLog: " + path),
                    "LaserSnaps",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { }
        }

        private void App_DomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            try
            {
                var ex = e.ExceptionObject as Exception;
                LogException("AppDomain (terminating=" + e.IsTerminating + ")", ex);
            }
            catch { }
        }

        private static int _nreLogCount;
        private const int NreLogLimit = 25;

        private static void App_FirstChanceException(object sender, FirstChanceExceptionEventArgs e)
        {
            try
            {
                if (!(e.Exception is NullReferenceException)) return;
                if (Interlocked.Increment(ref _nreLogCount) > NreLogLimit) return;
                Log("FIRST-CHANCE NRE: " + e.Exception.StackTrace);
            }
            catch { }
        }
    }
}


