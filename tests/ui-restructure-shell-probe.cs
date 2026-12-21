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
using ZeusTweaker;

internal static class UiRestructureShellProbe
{
    private static List<object> checks = new List<object>();
    private static int failures;
    private static Assembly product;
    private static void Check(string name, bool pass)
    { checks.Add(new { name = name, passed = pass }); if (!pass) throw new Exception(name); }
    private static Control Find(Control root, string name)
    { if (root.Name == name) return root; return root.Controls.Find(name, true).FirstOrDefault(); }
    private static void Layout(Control root)
    { root.CreateControl(); root.PerformLayout(); foreach (Control c in root.Controls) Layout(c); }
    private static Rectangle BoundsIn(Control c, Control root)
    {
        Point origin = Point.Empty;
        for (Control current = c; current != null && current != root; current = current.Parent)
            origin.Offset(current.Left, current.Top);
        return new Rectangle(origin, c.ClientSize);
    }
    private static string Hash(byte[] bytes)
    { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
    [STAThread]
    private static int Main(string[] args)
    {
        string error = null, candidate = null;
        try
        {
            product = typeof(ZeusApplicationService).Assembly;
            candidate = Hash(File.ReadAllBytes(product.Location));
            Check("candidate identity", args.Length == 2 && candidate == args[1]);
            Control.CheckForIllegalCrossThreadCalls = true;
            using (var main = (Form)Activator.CreateInstance(product.GetType("ZeusTweaker.MainForm", true), new object[] { null }))
            {
                IntPtr handle = main.Handle;
                var tabs = (TabControl)Find(main, "MainPages");
                Check("four primary pages in approved order", tabs.TabPages.Cast<TabPage>().Select(p => p.Text).SequenceEqual(
                    new[] { "总览", "汉化与修复", "修改与扩展", "自定义编辑" }));
                Check("fixed navigation and separate maintenance", Find(main, "PrimaryNavigation") != null &&
                    Find(main, "NavigateOverview") != null && Find(main, "NavigateLocalization") != null &&
                    Find(main, "NavigateExe") != null && Find(main, "NavigateModel") != null && Find(main, "RestoreOriginal") != null);
                Check("profiles live inside overview", Find(tabs.TabPages[0], "OverviewProfilesHost") != null &&
                    !tabs.TabPages.Cast<TabPage>().Any(p => p.Text == "方案"));
                var sections = (TableLayoutPanel)Find(main, "OverviewSections");
                Check("overview order usage status profiles", sections.GetControlFromPosition(0, 0).Name == "UsageGuideGroup" &&
                    sections.GetControlFromPosition(0, 1).Name == "VersionStatusGroup" && sections.GetControlFromPosition(0, 2).Name == "ProfilesGroup");
                Check("global feature search and both filters", Find(main, "GlobalFeatureSearch") != null &&
                    Find(main, "OnlyPending") != null && Find(main, "OnlyEnabled") != null);
                Check("no execute without checked pending plan", !Find(main, "ExecuteAllChanges").Enabled && !Find(main, "CheckAllChanges").Enabled);
                foreach (Size size in new[] { new Size(820, 600), new Size(1160, 820) })
                {
                    main.Size = size; Layout(main);
                    Rectangle bounds = new Rectangle(Point.Empty, main.ClientSize);
                    foreach (string name in new[] { "PrimaryNavigation", "SharedPendingActions", "GlobalFeatureSearch", "MainPages" })
                    {
                        Rectangle rect = BoundsIn(Find(main, name), main);
                        Check(name + " reachable at " + size + " root=" + bounds + " control=" + rect, bounds.Contains(rect) && rect.Width > 40 && rect.Height > 15);
                    }
                    Check("sidebar outside page content at " + size, BoundsIn(Find(main, "PrimaryNavigation"), main).Right <= BoundsIn(tabs, main).Left);
                    Check("overview content scrollable at " + size, ((Panel)Find(main, "OverviewContent")).AutoScroll);
                }
                main.Scale(new SizeF(1.5F, 1.5F)); Layout(main);
                Check("scaled footer retains nonzero action area", Find(main, "ExecuteAllChanges").Height >= 25 && Find(main, "SharedPendingActions").Height >= 70);
                Check("probe stays hidden", !main.Visible);
            }
        }
        catch (Exception failure) { failures++; error = failure.ToString(); }
        if (args.Length > 0) File.WriteAllText(args[0], new JavaScriptSerializer().Serialize(new {
            passed = failures == 0, failed = failures, candidate_sha256 = candidate, checks = checks, checks_count = checks.Count, error = error,
            scope = "Hidden shell structure and representative layout only; no game files or visible UI" }), new UTF8Encoding(false));
        Console.WriteLine((failures == 0 ? "PASS" : "FAIL") + " shell " + checks.Count);
        if (error != null) Console.Error.WriteLine(error);
        return failures == 0 ? 0 : 1;
    }
}
