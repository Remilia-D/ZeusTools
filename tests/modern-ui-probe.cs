using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

// Hidden controls and in-memory drawing only. No game input, Show/ShowDialog,
// screenshot file, image preview, or application workflow is used.
// args: candidate.dll report.json expected-candidate-sha256
// csc /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll
//     /r:System.Web.Extensions.dll /r:Accessibility.dll modern-ui-probe.cs
internal static class ModernUiProbe
{
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly List<object> checks = new List<object>();
    private static readonly List<object> observations = new List<object>();
    private static Assembly product;
    private static string candidate;

    [STAThread]
    private static int Main(string[] args)
    {
        Exception failure = null;
        try
        {
            if (args.Length != 3) throw new ArgumentException("candidate.dll report.json expected-sha256");
            candidate = Hash(File.ReadAllBytes(args[0]));
            Check(candidate == args[2], "actual candidate SHA identity");
            product = Assembly.LoadFrom(args[0]);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Control.CheckForIllegalCrossThreadCalls = true;
            Buttons(); SurfacesAndInputs(); FeatureRow(); NavigationHost(); MainWindow();
        }
        catch (Exception error) { failure = Unwrap(error); }
        if (args.Length == 3)
            File.WriteAllText(args[1], new JavaScriptSerializer().Serialize(new
            {
                passed = failure == null, candidate_sha256 = candidate, checks_count = checks.Count,
                checks = checks, observations = observations, error = failure == null ? null : failure.ToString(),
                scope = "Hidden modern control geometry, event semantics and in-memory DrawToBitmap only; no visible UI, saved images, game files or gameplay acceptance"
            }), new UTF8Encoding(false));
        Console.WriteLine(failure == null ? "PASS modern UI " + checks.Count : failure.ToString());
        return failure == null ? 0 : 1;
    }

    private static void Buttons()
    {
        using (var button = (Button)New("ModernButton"))
        {
            button.Text = "&Apply"; button.Size = new Size(180, 38); button.CreateControl();
            int clicks = 0; button.Click += delegate { clicks++; };
            ((IButtonControl)button).PerformClick();
            Check(clicks == 1, "modern action retains IButtonControl and original Click event");
            bool mnemonic = (bool)Invoke(button, "ProcessMnemonic", 'a');
            Check(mnemonic && clicks == 2, "keyboard mnemonic invokes the original action exactly once");
            Invoke(button, "OnKeyDown", new KeyEventArgs(Keys.Space));
            Invoke(button, "OnKeyUp", new KeyEventArgs(Keys.Space));
            Check(clicks == 3, "Space key press and release retains Button activation semantics");
            Set(button, "Selected", true);
            button.Enabled = false;
            ((IButtonControl)button).PerformClick();
            Paint(button);
            Check(clicks == 3 && (bool)Get(button, "Selected") && !button.Enabled,
                "disabled drawing preserves selected state and suppresses activation");
            button.Enabled = true; Set(button, "Selected", false);
            PropertyInfo kind = button.GetType().GetProperty("Kind", Instance);
            foreach (string value in new[] { "Standard", "Primary", "Quiet", "Navigation", "Segment" })
            {
                kind.SetValue(button, Enum.Parse(kind.PropertyType, value), null); Paint(button);
                Check(!(bool)Get(button, "Selected") && button.Enabled, "kind " + value + " preserves state while drawing");
            }
            PropertyInfo icon = button.GetType().GetProperty("Icon", Instance);
            foreach (string value in new[] { "None", "Home", "Display", "Adjust", "Grid", "Restore", "Folder", "Search", "Refresh", "ArrowDown", "Export" })
            { icon.SetValue(button, Enum.Parse(icon.PropertyType, value), null); Paint(button); }
            Check(button.AccessibilityObject.Role == AccessibleRole.PushButton && button.TabStop,
                "all declared icons draw and the button retains accessible button and tab semantics");
        }
    }

    private static void SurfacesAndInputs()
    {
        using (var surface = (Panel)New("ModernSurface"))
        {
            Set(surface, "CornerRadius", 12); Set(surface, "FillColor", Color.White);
            Set(surface, "BorderColor", Color.LightGray); Set(surface, "AccentLine", true);
            foreach (Size size in new[] { new Size(1, 1), new Size(12, 8), new Size(320, 150) })
            { surface.Size = size; Paint(surface); }
            Check(surface.Controls.Count == 0, "rounded surface paints tiny and normal bounds without altering children");
        }
        using (var native = new CheckBox())
        using (var filter = (CheckBox)New("ModernFilterCheckBox"))
        {
            native.Text = filter.Text = "&Pending"; native.Size = filter.Size = new Size(154, 34);
            native.CreateControl(); filter.CreateControl();
            int nativeChanges = 0, changes = 0, clicks = 0;
            native.CheckedChanged += delegate { nativeChanges++; };
            filter.CheckedChanged += delegate { changes++; }; filter.Click += delegate { clicks++; };
            // Native CheckBox requires focus before mnemonic activation. A parentless
            // offscreen control cannot focus; compare the inherited behavior instead
            // of claiming a visible keyboard interaction occurred in this probe.
            bool nativeMnemonic = (bool)Invoke(native, "ProcessMnemonic", 'p');
            bool mnemonic = (bool)Invoke(filter, "ProcessMnemonic", 'p');
            observations.Add(new { name = "hidden-filter-mnemonic", native_result = nativeMnemonic, modern_result = mnemonic,
                native_checked = native.Checked, modern_checked = filter.Checked, native_changes = nativeChanges, modern_changes = changes,
                native_can_focus = native.CanFocus, modern_can_focus = filter.CanFocus });
            Check(mnemonic == nativeMnemonic && filter.Checked == native.Checked && changes == nativeChanges,
                "hidden filter mnemonic preserves native CheckBox focus-dependent behavior");
            Invoke(native, "OnClick", EventArgs.Empty); Invoke(filter, "OnClick", EventArgs.Empty);
            Check(native.Checked && filter.Checked && changes == nativeChanges && changes == 1 && clicks == 1,
                "filter inherited activation toggles state and emits the original events exactly once");
            Paint(filter); filter.Enabled = false; Paint(filter);
            Check(filter.Checked && changes == 1, "disabled filter paint retains the selected filter");
            filter.Enabled = true; filter.Checked = false; Paint(filter);
            Check(changes == 2, "filter uncheck still emits its original change event");
        }
        using (var input = new TextBox { Name = "ProbeInput", Text = "搜索内容", AccessibleName = "功能搜索", TabIndex = 0 })
        using (var frame = (Panel)New("ModernInputFrame", input, Enum.Parse(product.GetType("ZeusTweaker.ModernIcon", true), "Search")))
        {
            int edits = 0; input.TextChanged += delegate { edits++; }; input.Text = "已编辑";
            foreach (int width in new[] { 150, 420 })
            {
                frame.Size = new Size(width, 40); Layout(frame); Paint(frame);
                Check(input.Parent == frame && input.Width > 40 && input.Height > 0 &&
                    frame.ClientRectangle.Contains(input.Bounds), "input remains within frame at width " + width);
            }
            Check(input.TabStop && input.AccessibleName == "功能搜索" && input.Text == "已编辑" && edits == 1,
                "input framing preserves keyboard entry, accessibility and original TextChanged event");
        }
    }

    private static void FeatureRow()
    {
        using (var action = (Button)New("ModernButton"))
        {
            action.Text = "设置目标"; action.MinimumSize = new Size(100, 34); action.Size = new Size(150, 36);
            using (var row = (Control)New("GreekFeatureRow", "ModernProbe", "实体上限扩容", "这是需要换行的功能说明，用于核对窄窗口下文字与右侧操作的布局边界。", action,
                "扩容存档不能由原版读取；关闭功能不会转换已有存档。"))
            {
                using (var bodyFont = new Font("Microsoft YaHei UI", 9.5F))
                {
                    row.Font = bodyFont;
                    Invoke(row, "SetState", "关闭", "启用", true, true, false);
                    Check((bool)Invoke(row, "Matches", "扩容", true, false) && !(bool)Invoke(row, "Matches", "", false, true),
                        "redrawn feature row retains pending versus actual enabled distinction");
                    int narrow = 0;
                    foreach (int width in new[] { 360, 760 })
                    {
                        row.Width = width; Layout(row); Paint(row);
                        Check(row.ClientRectangle.Contains(action.Bounds) && action.Height >= 30 &&
                            row.Controls.OfType<Label>().Where(label => label.Visible).All(label => row.ClientRectangle.Contains(label.Bounds)),
                            "feature text, warning and action stay inside row at width " + width);
                        if (width == 360) narrow = row.Height;
                        else Check(narrow >= row.Height, "feature row wraps at narrow width without shrinking body text");
                    }
                    Invoke(row, "SetState", "未知", "", false, false, false); Paint(row);
                    Check(!(bool)Invoke(row, "Matches", "", true, false) && !(bool)Invoke(row, "Matches", "", false, true),
                        "unknown feature state remains neither enabled nor pending");
                    Invoke(row, "SetState", "关闭", "关闭", true, false, false); Layout(row);
                    Label summary = row.Controls.OfType<Label>().First(label => label.Text.StartsWith("这是需要换行"));
                    Control notice = Find(row, "NoticeModernProbe");
                    Check(summary.Visible && summary.Height > 0 && notice.Visible && notice.Height > 0 &&
                        notice.Text.Contains("关闭功能不会转换已有存档"),
                        "feature summary and severe save warning remain visible without pending changes");
                    action.Enabled = false; Paint(row);
                    Check(!action.Enabled, "feature repaint keeps disabled target action disabled");
                }
            }
        }
    }

    private static void NavigationHost()
    {
        using (var host = (TabControl)New("NavigationPageHost"))
        {
            host.Size = new Size(420, 180);
            Color pageColor = Color.FromArgb(211, 29, 193);
            host.TabPages.Add(new TabPage("First") { BackColor = pageColor, UseVisualStyleBackColor = false });
            host.TabPages.Add(new TabPage("Second") { BackColor = pageColor, UseVisualStyleBackColor = false });
            Layout(host); host.SelectedIndex = 0; Layout(host);
            using (var bitmap = new Bitmap(host.Width, host.Height))
            {
                host.DrawToBitmap(bitmap, host.ClientRectangle);
                Rectangle tab = host.GetTabRect(0), content = host.DisplayRectangle;
                observations.Add(new { name = "navigation-header-geometry", tab = tab.ToString(), content = content.ToString(), selected = host.SelectedTab.Bounds.ToString() });
                Check(content.Top <= 3 && host.SelectedTab.Top <= 3 && bitmap.GetPixel(host.Width / 2, 3).ToArgb() == pageColor.ToArgb(),
                    "navigation host exposes page pixels at top instead of a duplicate native tab header");
            }
            host.SelectedIndex = 1; Layout(host);
            Check(host.SelectedTab.Text == "Second", "headerless host retains TabControl page selection contract");
        }
    }

    private static void MainWindow()
    {
        using (var main = (Form)New("MainForm", (object)null))
        {
            IntPtr unused = main.Handle;
            float dpi;
            using (Graphics graphics = main.CreateGraphics()) dpi = graphics.DpiX;
            observations.Add(new { name = "window-before-resize", dpi = dpi, size = main.Size.ToString(), minimum = main.MinimumSize.ToString(), font = main.Font.ToString(), auto_scale_dimensions = main.AutoScaleDimensions.ToString() });
            Check(main.Text.Contains("宙斯与波塞冬游戏工具") && !main.Visible && ((TextBox)Find(main, "TargetPath")).Text.Length == 0,
                "new main window retains full title and starts hidden without a selected game directory");
            Control pageTitle = Find(main, "PageTitle");
            Check(pageTitle != null && pageTitle.Text == "总览", "main content has the current page title");
            Check(!Find(main, "CheckAllChanges").Enabled && !Find(main, "ExecuteAllChanges").Enabled,
                "unselected directory cannot check or execute modifications");
            foreach (Size size in new[] { new Size(820, 600), new Size(1160, 820) })
            {
                // The noninteractive Windows desktop may clamp windows to its
                // maximum tracking size. Use the native Form limit for large
                // requests while retaining the exact 96-DPI minimum boundary.
                Size nativeSize;
                using (var native = new Form())
                {
                    IntPtr nativeHandle = native.Handle;
                    native.Size = size; nativeSize = native.Size;
                }
                main.Size = size; Layout(main);
                observations.Add(new { name = "window-resize", requested = size.ToString(), actual = main.Size.ToString(),
                    native_size = nativeSize.ToString(), system_maximum_tracking = SystemInformation.MaxWindowTrackSize.ToString(), client = main.ClientSize.ToString() });
                Check(Math.Abs(dpi - 96F) > 1F || (main.Size == nativeSize &&
                    (size.Width != 820 || main.Size == size)),
                    "96-DPI window retains minimum size and matches native desktop sizing limits: " + size);
                Rectangle viewport = new Rectangle(Point.Empty, main.ClientSize);
                foreach (string name in new[] { "PrimaryNavigation", "MainPages", "GlobalFeatureSearch", "BrowseGameDirectory", "RefreshTarget", "SharedPendingActions", "CheckAllChanges", "ExecuteAllChanges", "DiscardAllChanges" })
                {
                    Control control = Find(main, name); Rectangle rect = BoundsIn(control, main);
                    Check(viewport.Contains(rect) && rect.Width > 20 && rect.Height > 15,
                        name + " stays within the actual window at " + size);
                }
                Rectangle search = BoundsIn(Find(main, "GlobalFeatureSearch"), main), filter = BoundsIn(Find(main, "OnlyPending"), main);
                Check(search.Width >= 100 && !search.IntersectsWith(filter), "search and filter retain usable nonoverlapping bounds at " + size);
                Rectangle summary = BoundsIn(Find(main, "PendingChangesSummary"), main), execute = BoundsIn(Find(main, "ExecuteAllChanges"), main);
                Check(!summary.IntersectsWith(execute) && summary.Left < execute.Left,
                    "pending summary stays separate from the right-side execute action at " + size);
                Paint(main);
            }
            Check(!main.Visible, "all main-window rendering remains hidden");
        }
    }

    private static object New(string name, params object[] args)
    { return Activator.CreateInstance(product.GetType("ZeusTweaker." + name, true), Instance, null, args, null); }
    private static object Get(object value, string name) { return value.GetType().GetProperty(name, Instance).GetValue(value, null); }
    private static void Set(object value, string name, object setting)
    {
        PropertyInfo property = value.GetType().GetProperty(name, Instance);
        if (property == null) throw new MissingMemberException(value.GetType().Name, name);
        if (property.PropertyType == typeof(float) && setting is int) setting = Convert.ToSingle(setting);
        property.SetValue(value, setting, null);
    }
    private static object Invoke(object value, string name, params object[] args)
    {
        MethodInfo method = value.GetType().GetMethod(name, Instance, null,
            args.Select(argument => argument.GetType()).ToArray(), null);
        if (method == null) throw new MissingMethodException(value.GetType().Name, name);
        return method.Invoke(value, args);
    }
    private static Control Find(Control root, string name)
    { return root.Name == name ? root : root.Controls.Find(name, true).FirstOrDefault(); }
    private static void Layout(Control control)
    { control.CreateControl(); control.PerformLayout(); foreach (Control child in control.Controls) Layout(child); }
    private static Rectangle BoundsIn(Control control, Control root)
    {
        if (control == null) throw new InvalidOperationException("Missing expected control");
        Point point = Point.Empty;
        for (Control current = control; current != null && current != root; current = current.Parent) point.Offset(current.Left, current.Top);
        return new Rectangle(point, control.ClientSize);
    }
    private static void Paint(Control control)
    {
        using (var bitmap = new Bitmap(Math.Max(1, control.Width), Math.Max(1, control.Height)))
            control.DrawToBitmap(bitmap, new Rectangle(0, 0, bitmap.Width, bitmap.Height));
    }
    private static string Hash(byte[] bytes)
    { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
    private static void Check(bool passed, string name)
    { checks.Add(new { name = name, passed = passed }); if (!passed) throw new InvalidOperationException(name); }
    private static Exception Unwrap(Exception error)
    { while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException; return error; }
}
