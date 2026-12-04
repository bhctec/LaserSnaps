using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Threading;
using LaserSnaps.Services;
using WinForms = System.Windows.Forms;

namespace LaserSnaps.Shell
{
    internal sealed class TrayIconController : IDisposable
    {
        private readonly Func<bool> _isShownOnScreen;
        private readonly Dispatcher _dispatcher;

        private WinForms.NotifyIcon _icon;
        private Icon _appIcon;
        private WinForms.ContextMenuStrip _menu;
        private WinForms.ToolStripMenuItem _showItem;
        private WinForms.ToolStripMenuItem _exitItem;

        internal TrayIconController(Func<bool> isShownOnScreen, Dispatcher dispatcher)
        {
            _isShownOnScreen = isShownOnScreen;
            _dispatcher = dispatcher;
        }

        internal event EventHandler ToggleRequested;
        internal event EventHandler ExitRequested;

        internal void Initialize()
        {
            try
            {
                if (_icon != null) return;

                var icon = new WinForms.NotifyIcon();
                try { _appIcon = Icon.ExtractAssociatedIcon(Assembly.GetEntryAssembly().Location); } catch { }
                try { icon.Icon = _appIcon ?? SystemIcons.Application; } catch { }
                icon.Text = "LaserSnaps";
                icon.Visible = true;

                var menu = new WinForms.ContextMenuStrip
                {
                    ShowImageMargin = false,
                    ShowCheckMargin = false,
                    ShowItemToolTips = false,
                    DropShadowEnabled = true
                };
                menu.Opening += (s, e) => ApplyTheme();

                _showItem = new WinForms.ToolStripMenuItem();
                _showItem.Click += (s, e) => Raise(ToggleRequested);
                _exitItem = new WinForms.ToolStripMenuItem();
                _exitItem.Click += (s, e) => Raise(ExitRequested);

                menu.Items.Add(_showItem);
                menu.Items.Add(new WinForms.ToolStripSeparator());
                menu.Items.Add(_exitItem);

                icon.ContextMenuStrip = menu;
                icon.MouseClick += Icon_MouseClick;
                _icon = icon;
                _menu = menu;

                ApplyTheme();
                UpdateTexts();
            }
            catch { }
        }

        internal void SetVisible(bool visible)
        {
            try { if (_icon != null) _icon.Visible = visible; } catch { }
        }

        internal void UpdateTexts()
        {
            try
            {
                if (_icon != null)
                {
                    try { _icon.Text = "LaserSnaps"; } catch { }
                }
                if (_showItem != null)
                {
                    bool shown = _isShownOnScreen != null && _isShownOnScreen();
                    string key = shown ? "tray.hide" : "tray.show";
                    try { _showItem.Text = LanguageService.Get(key); } catch { }
                }
                if (_exitItem != null)
                {
                    try { _exitItem.Text = LanguageService.Get("menu.exit"); } catch { }
                }
            }
            catch { }
        }

        private void ApplyTheme()
        {
            try
            {
                if (_menu == null) return;

                if (WinForms.SystemInformation.HighContrast)
                {
                    _menu.Renderer = new WinForms.ToolStripSystemRenderer();
                    _menu.BackColor = SystemColors.Control;
                    _menu.ForeColor = SystemColors.ControlText;
                    foreach (WinForms.ToolStripItem item in _menu.Items)
                    {
                        item.BackColor = SystemColors.Control;
                        item.ForeColor = SystemColors.ControlText;
                    }
                    return;
                }

                bool dark = ThemeService.EffectiveDark;
                Color back = dark ? Color.FromArgb(0x2B, 0x2B, 0x2B) : Color.FromArgb(0xFF, 0xFF, 0xFF);
                Color fore = dark ? Color.FromArgb(0xF5, 0xF5, 0xF5) : Color.FromArgb(0x1B, 0x1B, 0x1B);
                Color hover = dark ? Color.FromArgb(0x3A, 0x3A, 0x3A) : Color.FromArgb(0xEC, 0xEE, 0xF1);
                Color pressed = dark ? Color.FromArgb(0x4A, 0x4A, 0x4A) : Color.FromArgb(0xE1, 0xE4, 0xE8);
                Color border = dark ? Color.FromArgb(0x3D, 0x3D, 0x3D) : Color.FromArgb(0xD7, 0xDB, 0xE0);
                Color muted = dark ? Color.FromArgb(0xB9, 0xB9, 0xB9) : Color.FromArgb(0x5C, 0x61, 0x69);

                _menu.BackColor = back;
                _menu.ForeColor = fore;
                foreach (WinForms.ToolStripItem item in _menu.Items)
                {
                    item.BackColor = back;
                    item.ForeColor = fore;
                }
                _menu.Renderer = new MenuRenderer(
                    new MenuColorTable(back, hover, pressed, border),
                    back, fore, hover, pressed, muted);
            }
            catch { }
        }

        private sealed class MenuColorTable : WinForms.ProfessionalColorTable
        {
            private readonly Color _back;
            private readonly Color _hover;
            private readonly Color _pressed;
            private readonly Color _border;

            internal MenuColorTable(Color back, Color hover, Color pressed, Color border)
            {
                _back = back;
                _hover = hover;
                _pressed = pressed;
                _border = border;
                UseSystemColors = false;
            }

            public override Color ToolStripDropDownBackground => _back;
            public override Color ImageMarginGradientBegin => _back;
            public override Color ImageMarginGradientMiddle => _back;
            public override Color ImageMarginGradientEnd => _back;
            public override Color MenuBorder => _border;
            public override Color ToolStripBorder => _border;
            public override Color MenuItemBorder => _hover;
            public override Color MenuItemSelected => _hover;
            public override Color MenuItemSelectedGradientBegin => _hover;
            public override Color MenuItemSelectedGradientEnd => _hover;
            public override Color MenuItemPressedGradientBegin => _pressed;
            public override Color MenuItemPressedGradientMiddle => _pressed;
            public override Color MenuItemPressedGradientEnd => _pressed;
            public override Color SeparatorDark => _border;
            public override Color SeparatorLight => _border;
        }

        private sealed class MenuRenderer : WinForms.ToolStripProfessionalRenderer
        {
            private readonly Color _back;
            private readonly Color _fore;
            private readonly Color _hover;
            private readonly Color _pressed;
            private readonly Color _muted;

            internal MenuRenderer(WinForms.ProfessionalColorTable table,
                Color back, Color fore, Color hover, Color pressed, Color muted)
                : base(table)
            {
                _back = back;
                _fore = fore;
                _hover = hover;
                _pressed = pressed;
                _muted = muted;
                RoundedEdges = true;
            }

            protected override void OnRenderMenuItemBackground(WinForms.ToolStripItemRenderEventArgs e)
            {
                if (e.Item == null) return;
                bool highlighted = e.Item.Selected || e.Item.Pressed;
                if (!highlighted)
                {
                    using (var brush = new SolidBrush(_back))
                        e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
                    return;
                }
                var bounds = new Rectangle(1, 1, e.Item.Width - 2, e.Item.Height - 2);
                if (bounds.Width <= 0 || bounds.Height <= 0) return;
                using (var brush = new SolidBrush(e.Item.Pressed ? _pressed : _hover))
                    e.Graphics.FillRectangle(brush, bounds);
            }

            protected override void OnRenderItemText(WinForms.ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = e.Item.Enabled ? _fore : _muted;
                base.OnRenderItemText(e);
            }
        }

        private void Icon_MouseClick(object sender, WinForms.MouseEventArgs e)
        {
            try
            {
                if (e == null || e.Button != WinForms.MouseButtons.Left || e.Clicks > 1) return;
                Raise(ToggleRequested);
            }
            catch { }
        }

        private void Raise(EventHandler handler)
        {
            try
            {
                if (handler == null) return;
                if (_dispatcher != null && !_dispatcher.CheckAccess())
                {
                    _dispatcher.BeginInvoke(new Action(() => handler(this, EventArgs.Empty)));
                    return;
                }
                handler(this, EventArgs.Empty);
            }
            catch { }
        }

        public void Dispose()
        {
            try
            {
                if (_icon == null) return;
                _icon.Visible = false;
                if (_menu != null)
                {
                    try { _menu.Dispose(); } catch { }
                    _menu = null;
                }
                _icon.Dispose();
                _icon = null;
                if (_appIcon != null)
                {
                    try { _appIcon.Dispose(); } catch { }
                    _appIcon = null;
                }
                _showItem = null;
                _exitItem = null;
            }
            catch { }
        }
    }
}
