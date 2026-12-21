using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ZeusTweaker
{
    internal enum EditorThemeMode { System, Light, Dark }
    internal enum ThemeColor
    {
        PageBack, SidebarBack, CardBack, CardBorder, BorderStrong, GroupHeaderBack,
        Text, MutedText, Accent, AccentSoft, HoverBack, NavigationBack,
        EnabledBack, EnabledText, DisabledBack, DisabledText, NoticeBack, NoticeText,
        PrimaryText, PrimaryHover, PrimaryPressed, GridLine, AlternateBack
    }

    internal sealed class EditorThemePalette
    {
        private readonly Color[] colors;
        internal readonly bool Dark, HighContrast;
        internal Color this[ThemeColor role] { get { return colors[(int)role]; } }
        internal EditorThemePalette(bool dark, bool highContrast)
        {
            Dark = dark && !highContrast; HighContrast = highContrast;
            colors = new Color[Enum.GetValues(typeof(ThemeColor)).Length];
            Set(ThemeColor.PageBack, Dark ? 0x18222D : 0xF5F7FA);
            Set(ThemeColor.SidebarBack, Dark ? 0x1C2935 : 0xEEF2F6);
            Set(ThemeColor.CardBack, Dark ? 0x22303D : 0xFFFFFF);
            Set(ThemeColor.CardBorder, Dark ? 0x415264 : 0xDFE5EC);
            Set(ThemeColor.BorderStrong, Dark ? 0x63788B : 0xBECAD7);
            Set(ThemeColor.Text, Dark ? 0xE8EFF5 : 0x182230);
            Set(ThemeColor.MutedText, Dark ? 0xAEBECC : 0x667085);
            Set(ThemeColor.Accent, Dark ? 0x64C6D8 : 0x0F6C81);
            Set(ThemeColor.AccentSoft, Dark ? 0x274653 : 0xE5F2F7);
            Set(ThemeColor.HoverBack, Dark ? 0x304658 : 0xEBF2F7);
            Set(ThemeColor.EnabledBack, Dark ? 0x214539 : 0xE8F5EF);
            Set(ThemeColor.EnabledText, Dark ? 0x8DD5AE : 0x1E6C49);
            Set(ThemeColor.DisabledBack, Dark ? 0x273340 : 0xF1F4F8);
            Set(ThemeColor.NoticeBack, Dark ? 0x443A28 : 0xFFF8EB);
            Set(ThemeColor.NoticeText, Dark ? 0xF0C78A : 0x8F5513);
            Set(ThemeColor.PrimaryText, Dark ? 0x10232E : 0xFFFFFF);
            Set(ThemeColor.PrimaryHover, Dark ? 0x8DD7E3 : 0x0B596C);
            Set(ThemeColor.PrimaryPressed, Dark ? 0x4AB2C5 : 0x084656);
            Set(ThemeColor.GridLine, Dark ? 0x354655 : 0xE9EEF4);
            Set(ThemeColor.AlternateBack, Dark ? 0x263542 : 0xFAFBFD);
            colors[(int)ThemeColor.GroupHeaderBack] = this[ThemeColor.PageBack];
            colors[(int)ThemeColor.NavigationBack] = this[ThemeColor.SidebarBack];
            colors[(int)ThemeColor.DisabledText] = this[ThemeColor.MutedText];
            if (highContrast)
            {
                foreach (ThemeColor role in Enum.GetValues(typeof(ThemeColor)))
                    colors[(int)role] = IsForeground(role) ? SystemColors.WindowText : SystemColors.Window;
                foreach (ThemeColor role in new[] { ThemeColor.CardBorder, ThemeColor.BorderStrong, ThemeColor.GridLine })
                    colors[(int)role] = SystemColors.WindowText;
                foreach (ThemeColor role in new[] { ThemeColor.Accent, ThemeColor.PrimaryHover, ThemeColor.PrimaryPressed })
                    colors[(int)role] = SystemColors.Highlight;
                colors[(int)ThemeColor.PrimaryText] = SystemColors.HighlightText;
                colors[(int)ThemeColor.MutedText] = SystemColors.WindowText;
                colors[(int)ThemeColor.DisabledText] = SystemColors.GrayText;
            }
        }
        private void Set(ThemeColor role, int rgb)
        { colors[(int)role] = Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
        private static bool IsForeground(ThemeColor role)
        { return role == ThemeColor.Text || role == ThemeColor.MutedText || role == ThemeColor.EnabledText ||
            role == ThemeColor.DisabledText || role == ThemeColor.NoticeText || role == ThemeColor.PrimaryText; }
        internal bool SameColors(EditorThemePalette other)
        {
            if (Dark != other.Dark || HighContrast != other.HighContrast) return false;
            for (int i = 0; i < colors.Length; i++)
                if (colors[i].ToArgb() != other.colors[i].ToArgb()) return false;
            return true;
        }
    }

    internal static partial class EditorVisualTheme
    {
        internal const string PreferenceKey = @"Software\ZeusTools\Preferences";
        private static EditorThemePalette palette = new EditorThemePalette(false, SystemInformation.HighContrast);
        private static readonly EditorThemePalette lightPalette = new EditorThemePalette(false, false);
        private static readonly EditorThemePalette darkPalette = new EditorThemePalette(true, false);
        private static Dictionary<int, ThemeColor> roleLookup = BuildRoleLookup();
        private static bool initialized;
        internal static EditorThemeMode Mode { get; private set; }
        internal static bool IsDark { get { return palette.Dark; } }
        internal static bool IsHighContrast { get { return palette.HighContrast; } }
        internal static event EventHandler Changed;

        internal static void Initialize()
        {
            if (initialized) return;
            initialized = true; Mode = ReadPreference(PreferenceKey); RefreshSystemTheme();
        }
        internal static EditorThemeMode ParsePreference(string value)
        {
            if (String.Equals(value, "light", StringComparison.OrdinalIgnoreCase)) return EditorThemeMode.Light;
            if (String.Equals(value, "dark", StringComparison.OrdinalIgnoreCase)) return EditorThemeMode.Dark;
            return EditorThemeMode.System;
        }
        internal static EditorThemeMode ReadPreference(string keyPath)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(keyPath))
                    return ParsePreference(key == null ? null : key.GetValue("ThemeMode") as string);
            }
            catch (System.Security.SecurityException) { return EditorThemeMode.System; }
            catch (UnauthorizedAccessException) { return EditorThemeMode.System; }
            catch (System.IO.IOException) { return EditorThemeMode.System; }
        }
        internal static bool WritePreference(string keyPath, EditorThemeMode mode)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(keyPath))
                {
                    if (key == null) return false;
                    key.SetValue("ThemeMode", SerializePreference(mode), RegistryValueKind.String);
                    return true;
                }
            }
            catch (System.Security.SecurityException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (System.IO.IOException) { return false; }
        }
        internal static bool SetMode(EditorThemeMode mode, bool persist)
        {
            if (!Enum.IsDefined(typeof(EditorThemeMode), mode)) throw new ArgumentOutOfRangeException("mode");
            Mode = mode; RefreshSystemTheme();
            return !persist || WritePreference(PreferenceKey, mode);
        }
        internal static string SerializePreference(EditorThemeMode mode)
        {
            if (!Enum.IsDefined(typeof(EditorThemeMode), mode)) throw new ArgumentOutOfRangeException("mode");
            return mode.ToString().ToLowerInvariant();
        }
        internal static bool ResolveDark(EditorThemeMode mode, object appsUseLightTheme, bool highContrast)
        {
            if (highContrast || mode == EditorThemeMode.Light) return false;
            if (mode == EditorThemeMode.Dark) return true;
            // The Windows setting is a DWORD. Missing/invalid values include Windows 7.
            return appsUseLightTheme is int && (int)appsUseLightTheme == 0;
        }
        private static object ReadSystemTheme()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                    return key == null ? null : key.GetValue("AppsUseLightTheme");
            }
            catch (System.Security.SecurityException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (System.IO.IOException) { return null; }
        }
        internal static void RefreshSystemTheme()
        { ApplyResolved(ResolveDark(Mode, ReadSystemTheme(), SystemInformation.HighContrast), SystemInformation.HighContrast); }
        internal static void ApplyResolved(bool dark, bool highContrast)
        {
            var next = new EditorThemePalette(dark, highContrast);
            if (palette.SameColors(next)) return;
            palette = next;
            roleLookup = BuildRoleLookup();
            EventHandler handler = Changed; if (handler != null) handler(null, EventArgs.Empty);
        }
        internal static EditorThemeSession Attach(Control root, bool observeSystem)
        { return new EditorThemeSession(root, observeSystem); }
        internal static EditorThemeSession Attach(Control root) { return Attach(root, false); }

        internal static bool TryRole(Color color, out ThemeColor role)
        {
            return roleLookup.TryGetValue(color.ToArgb(), out role);
        }
        private static Dictionary<int, ThemeColor> BuildRoleLookup()
        {
            var result = new Dictionary<int, ThemeColor>();
            foreach (EditorThemePalette source in new[] { palette, lightPalette, darkPalette })
                foreach (ThemeColor value in Enum.GetValues(typeof(ThemeColor)))
                    if (!result.ContainsKey(source[value].ToArgb())) result.Add(source[value].ToArgb(), value);
            AddSystemColor(result, SystemColors.WindowText, ThemeColor.Text);
            AddSystemColor(result, SystemColors.ControlText, ThemeColor.Text);
            AddSystemColor(result, SystemColors.Window, ThemeColor.CardBack);
            AddSystemColor(result, SystemColors.Control, ThemeColor.PageBack);
            AddSystemColor(result, Color.FromArgb(55, 65, 81), ThemeColor.Text);
            return result;
        }
        private static void AddSystemColor(Dictionary<int, ThemeColor> map, Color color, ThemeColor role)
        { if (!map.ContainsKey(color.ToArgb())) map.Add(color.ToArgb(), role); }
        internal static Color ColorFor(ThemeColor role) { return palette[role]; }
        internal static Color Remap(Color value)
        {
            if (value.IsEmpty || value.A == 0) return value;
            ThemeColor role; return TryRole(value, out role) ? ColorFor(role) : value;
        }
        internal static void ApplyGridColors(DataGridView grid)
        {
            grid.BackgroundColor = CardBack; grid.GridColor = GridLine; grid.EnableHeadersVisualStyles = false;
            grid.DefaultCellStyle.BackColor = CardBack; grid.DefaultCellStyle.ForeColor = Text;
            grid.DefaultCellStyle.SelectionBackColor = Accent; grid.DefaultCellStyle.SelectionForeColor = PrimaryText;
            grid.ColumnHeadersDefaultCellStyle.BackColor = SidebarBack; grid.ColumnHeadersDefaultCellStyle.ForeColor = Text;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = SidebarBack; grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = Text;
            grid.RowHeadersDefaultCellStyle.BackColor = SidebarBack; grid.RowHeadersDefaultCellStyle.ForeColor = Text;
            grid.AlternatingRowsDefaultCellStyle.BackColor = AlternateBack;
            grid.Invalidate();
        }
    }

    // A window owns its bindings. Disposing it releases both static and SystemEvents subscriptions.
    // Dynamic pages are attached through ControlAdded; there is no timer or idle-tree polling.
    internal sealed class EditorThemeSession : IDisposable
    {
        private sealed class ColorBinding
        {
            private ThemeColor role;
            private Color last;
            private bool mapped;
            private readonly bool foreground;
            internal ColorBinding(Color value) : this(value, false) { }
            internal ColorBinding(Color value, bool foreground) { this.foreground = foreground; Update(value); }
            internal Color Update(Color value)
            {
                if (value.IsEmpty || value.A == 0) return value;
                if (!mapped || value.ToArgb() != last.ToArgb())
                {
                    if (foreground && EditorVisualTheme.IsHighContrast &&
                        value.ToArgb() == SystemColors.WindowText.ToArgb())
                    { mapped = true; role = ThemeColor.Text; }
                    else mapped = EditorVisualTheme.TryRole(value, out role);
                }
                last = mapped ? EditorVisualTheme.ColorFor(role) : value;
                return last;
            }
        }
        private sealed class Binding
        {
            internal readonly ColorBinding Back, Fore, Fill, Border;
            internal Binding(Control control)
            {
                Back = new ColorBinding(control.BackColor); Fore = new ColorBinding(control.ForeColor, true);
                var surface = control as ModernSurface;
                if (surface != null) { Fill = new ColorBinding(surface.FillColor); Border = new ColorBinding(surface.BorderColor); }
            }
            internal void Apply(Control control)
            {
                control.BackColor = Back.Update(control.BackColor); control.ForeColor = Fore.Update(control.ForeColor);
                var surface = control as ModernSurface;
                if (surface != null) { surface.FillColor = Fill.Update(surface.FillColor); surface.BorderColor = Border.Update(surface.BorderColor); }
                var grid = control as DataGridView;
                if (grid != null) EditorVisualTheme.ApplyGridColors(grid);
                var button = control as ButtonBase;
                if (button != null)
                {
                    button.UseVisualStyleBackColor = false;
                    button.FlatAppearance.BorderColor = EditorVisualTheme.CardBorder;
                    button.FlatAppearance.MouseOverBackColor = EditorVisualTheme.HoverBack;
                }
                var page = control as TabPage; if (page != null) page.UseVisualStyleBackColor = false;
                var strip = control as ToolStrip;
                if (strip != null)
                {
                    strip.BackColor = EditorVisualTheme.CardBack; strip.ForeColor = EditorVisualTheme.Text;
                    strip.Renderer = new ToolStripProfessionalRenderer(new ThemeMenuColors());
                    ApplyMenuItems(strip.Items);
                }
                control.Invalidate();
            }
            private static void ApplyMenuItems(ToolStripItemCollection items)
            {
                foreach (ToolStripItem item in items)
                {
                    item.BackColor = EditorVisualTheme.CardBack; item.ForeColor = EditorVisualTheme.Text;
                    var drop = item as ToolStripDropDownItem;
                    if (drop != null && drop.HasDropDownItems)
                    {
                        drop.DropDown.BackColor = EditorVisualTheme.CardBack;
                        drop.DropDown.Renderer = new ToolStripProfessionalRenderer(new ThemeMenuColors());
                        ApplyMenuItems(drop.DropDownItems);
                    }
                }
            }
        }
        private readonly Control root;
        private readonly Action refreshSystem;
        private readonly Dictionary<Control, Binding> controls = new Dictionary<Control, Binding>();
        private bool disposed, observesSystem;
        private int refreshQueued;
        internal bool ObservesSystem { get { return observesSystem; } }
        internal bool IsDisposed { get { return disposed; } }
        internal int TrackedControlCount { get { return controls.Count; } }
        internal EditorThemeSession(Control root, bool observeSystem)
            : this(root, observeSystem, EditorVisualTheme.RefreshSystemTheme) { }
        internal EditorThemeSession(Control root, bool observeSystem, Action refreshSystem)
        {
            if (root == null) throw new ArgumentNullException("root");
            if (refreshSystem == null) throw new ArgumentNullException("refreshSystem");
            this.root = root;
            this.refreshSystem = refreshSystem;
            AttachTree(root);
            EditorVisualTheme.Changed += ThemeChanged;
            if (observeSystem)
            {
                try { SystemEvents.UserPreferenceChanged += UserPreferenceChanged; observesSystem = true; }
                catch (InvalidOperationException) { observesSystem = false; }
            }
            root.Disposed += RootDisposed;
        }
        private void AttachTree(Control control)
        {
            if (disposed || control.IsDisposed || controls.ContainsKey(control)) return;
            var binding = new Binding(control); controls.Add(control, binding);
            control.ControlAdded += ControlAdded; control.Disposed += ControlDisposed;
            control.ContextMenuStripChanged += MenuChanged; control.HandleCreated += HandleCreated;
            var grid = control as DataGridView; if (grid != null) grid.CellFormatting += FormatCell;
            binding.Apply(control);
            if (control.ContextMenuStrip != null) AttachTree(control.ContextMenuStrip);
            foreach (Control child in control.Controls) AttachTree(child);
            ApplyTitleBar(control as Form);
        }
        private void ControlAdded(object sender, ControlEventArgs e) { AttachTree(e.Control); }
        private void MenuChanged(object sender, EventArgs e)
        { var control = (Control)sender; if (control.ContextMenuStrip != null) AttachTree(control.ContextMenuStrip); }
        private void HandleCreated(object sender, EventArgs e)
        {
            if (disposed) return;
            ApplyTitleBar(sender as Form);
            if (Object.ReferenceEquals(sender, root) && observesSystem) refreshSystem();
        }
        private void ControlDisposed(object sender, EventArgs e)
        { Detach((Control)sender); }
        private void RootDisposed(object sender, EventArgs e) { Dispose(); }
        private void Detach(Control control)
        {
            if (!controls.Remove(control)) return;
            control.ControlAdded -= ControlAdded; control.Disposed -= ControlDisposed;
            control.ContextMenuStripChanged -= MenuChanged; control.HandleCreated -= HandleCreated;
            var grid = control as DataGridView; if (grid != null) grid.CellFormatting -= FormatCell;
        }
        private void FormatCell(object sender, DataGridViewCellFormattingEventArgs e)
        {
            // Remap the formatting copy; do not enumerate/unshare all model rows or mutate their data.
            e.CellStyle.BackColor = EditorVisualTheme.Remap(e.CellStyle.BackColor);
            e.CellStyle.ForeColor = EditorVisualTheme.Remap(e.CellStyle.ForeColor);
            e.CellStyle.SelectionBackColor = EditorVisualTheme.Accent;
            e.CellStyle.SelectionForeColor = EditorVisualTheme.PrimaryText;
        }
        private void ThemeChanged(object sender, EventArgs e)
        {
            if (disposed || root.IsDisposed) return;
            root.SuspendLayout();
            try
            {
                foreach (var pair in controls.ToArray())
                    if (!pair.Key.IsDisposed) { pair.Value.Apply(pair.Key); ApplyTitleBar(pair.Key as Form); }
            }
            finally { if (!root.IsDisposed) root.ResumeLayout(false); }
            root.Invalidate(true);
        }
        private void UserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (disposed || root.IsDisposed || !root.IsHandleCreated || Interlocked.Exchange(ref refreshQueued, 1) != 0) return;
            try
            {
                root.BeginInvoke((Action)delegate
                {
                    Interlocked.Exchange(ref refreshQueued, 0);
                    if (!disposed && !root.IsDisposed) refreshSystem();
                });
            }
            catch (InvalidOperationException) { Interlocked.Exchange(ref refreshQueued, 0); }
        }
        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr handle, int attribute, ref int value, int size);
        private static void ApplyTitleBar(Form form)
        {
            if (form == null || !form.TopLevel || !form.IsHandleCreated) return;
            int value = EditorVisualTheme.IsDark ? 1 : 0;
            try
            {
                if (DwmSetWindowAttribute(form.Handle, 20, ref value, sizeof(int)) != 0)
                    DwmSetWindowAttribute(form.Handle, 19, ref value, sizeof(int));
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true; EditorVisualTheme.Changed -= ThemeChanged;
            if (observesSystem) { SystemEvents.UserPreferenceChanged -= UserPreferenceChanged; observesSystem = false; }
            root.Disposed -= RootDisposed;
            foreach (Control control in controls.Keys.ToArray()) Detach(control);
        }
    }

    internal sealed class ThemeMenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return EditorVisualTheme.CardBack; } }
        public override Color ImageMarginGradientBegin { get { return EditorVisualTheme.CardBack; } }
        public override Color ImageMarginGradientMiddle { get { return EditorVisualTheme.CardBack; } }
        public override Color ImageMarginGradientEnd { get { return EditorVisualTheme.CardBack; } }
        public override Color MenuBorder { get { return EditorVisualTheme.CardBorder; } }
        public override Color MenuItemBorder { get { return EditorVisualTheme.Accent; } }
        public override Color MenuItemSelected { get { return EditorVisualTheme.HoverBack; } }
        public override Color MenuItemSelectedGradientBegin { get { return EditorVisualTheme.HoverBack; } }
        public override Color MenuItemSelectedGradientEnd { get { return EditorVisualTheme.HoverBack; } }
        public override Color MenuItemPressedGradientBegin { get { return EditorVisualTheme.AccentSoft; } }
        public override Color MenuItemPressedGradientMiddle { get { return EditorVisualTheme.AccentSoft; } }
        public override Color MenuItemPressedGradientEnd { get { return EditorVisualTheme.AccentSoft; } }
        public override Color SeparatorDark { get { return EditorVisualTheme.CardBorder; } }
        public override Color SeparatorLight { get { return EditorVisualTheme.CardBack; } }
    }
}
