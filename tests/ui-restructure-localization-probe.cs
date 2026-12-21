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

// Hidden controls only. argv: candidate-assembly report.json expected-sha256
// csc /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll
//     /r:System.Web.Extensions.dll ui-restructure-localization-probe.cs
internal static class UiRestructureLocalizationProbe
{
    private static readonly List<object> checks = new List<object>();
    private const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;
    private static Assembly product;
    [STAThread]
    private static int Main(string[] args)
    {
        Exception failure = null;
        try
        {
            if (args.Length != 3) throw new ArgumentException("candidate report expected-sha256");
            using (var sha = SHA256.Create())
                Check(BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(args[0]))).Replace("-", "").ToLowerInvariant() == args[2], "candidate SHA identity");
            product = Assembly.LoadFrom(args[0]);
            Control.CheckForIllegalCrossThreadCalls = true;
            TestRows();
            TestProfileBoundary();
        }
        catch (Exception error) { failure = error; }
        if (args.Length == 3) File.WriteAllText(args[1], new JavaScriptSerializer().Serialize(new
        { passed = failure == null, candidate_sha256 = args[2], failed = failure == null ? 0 : 1,
            checks_count = checks.Count, checks = checks, error = failure == null ? null : failure.ToString(),
            scope = "Hidden presentation controls and declared APIs only; no game files, visible UI, runtime profile merge or game acceptance" }), new UTF8Encoding(false));
        Console.WriteLine(failure == null ? "PASS" : failure.ToString()); return failure == null ? 0 : 1;
    }
    private static void TestRows()
    {
        Type toggleType = product.GetType("ZeusTweaker.TargetToggleButtons", true);
        Type rowType = product.GetType("ZeusTweaker.GreekFeatureRow", true);
        using (var state = new CheckBox { Name = "TestChoice", ThreeState = true, CheckState = CheckState.Indeterminate })
        using (var toggle = (Control)Activator.CreateInstance(toggleType, Internal, null, new object[] { state }, null))
        using (var row = (Control)Activator.CreateInstance(rowType, Internal, null,
            new object[] { "EntityCapacity", "实体上限扩容", "扩大实体数量并保留清楚的目标状态，长文字必须换行。", toggle,
                "重要：扩容存档不能由原版读取，关闭功能不会恢复存档兼容。" }, null))
        {
            Button on = toggle.Controls.OfType<Button>().First(button => button.Name.EndsWith("On"));
            Button off = toggle.Controls.OfType<Button>().First(button => button.Name.EndsWith("Off"));
            Check(!on.Text.Contains("✓") && !off.Text.Contains("✓"), "unknown leaves both target buttons unselected");
            typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(EventArgs) }, null).Invoke(on, new object[] { EventArgs.Empty });
            Check(state.Checked && on.Text.Contains("✓") && !off.Text.Contains("✓"), "enable button updates only bound target state");
            typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(EventArgs) }, null).Invoke(off, new object[] { EventArgs.Empty });
            Check(!state.Checked && off.Text.Contains("✓"), "disable button returns target state");
            rowType.GetMethod("SetState", Internal | BindingFlags.DeclaredOnly).Invoke(row, new object[] { "关闭", "启用", true, true, false });
            Check((bool)rowType.GetMethod("Matches", Internal | BindingFlags.DeclaredOnly).Invoke(row, new object[] { "扩容", true, false }), "pending filter includes changed target");
            Check(!(bool)rowType.GetMethod("Matches", Internal | BindingFlags.DeclaredOnly).Invoke(row, new object[] { "", false, true }), "enabled filter uses actual state rather than pending target");
            int narrowHeight = 0;
            foreach (int width in new[] { 360, 760, 1100 })
            {
                row.Width = width; row.PerformLayout();
                Check(toggle.Right <= row.ClientSize.Width && toggle.Left >= 0, "action stays within row at width " + width);
                Label warning = row.Controls.OfType<Label>().First(label => label.Name == "UnifiedEntityCapacityWarning");
                Check(warning.Bottom <= row.Height && warning.Width <= row.Width, "important warning stays in row at width " + width);
                if (width == 360) narrowHeight = row.Height;
                if (width == 1100) Check(narrowHeight >= row.Height, "narrow layout wraps without smaller font");
            }
            rowType.GetMethod("SetState", Internal | BindingFlags.DeclaredOnly).Invoke(row, new object[] { "启用", "启用", true, false, true });
            Check(!(bool)rowType.GetMethod("Matches", Internal | BindingFlags.DeclaredOnly).Invoke(row, new object[] { "", true, false }), "returning to applied value removes pending appearance");
        }
    }
    private static void TestProfileBoundary()
    {
        Type profile = product.GetType("ZeusTweaker.PlayerProfileManagementForm", true);
        Type localization = product.GetType("ZeusTweaker.UnifiedLocalizationPage", true);
        Check(profile.GetMethod("BindPendingChanges", Internal | BindingFlags.DeclaredOnly) != null && profile.GetMethod("ApplyFeatureFilter", Internal | BindingFlags.DeclaredOnly) != null, "embedded profile exposes session and filter APIs");
        Check(localization.GetMethod("BeginRestoreInitial", Internal | BindingFlags.DeclaredOnly) != null && localization.GetMethod("BeginRecoverTransaction", Internal | BindingFlags.DeclaredOnly) != null,
            "maintenance exposes separate initial and interrupted recovery entries");
        Check(localization.GetMethod("FocusFeature", Internal | BindingFlags.DeclaredOnly) != null, "global search has stable localization focus API");
    }
    private static void Check(bool condition, string name)
    { checks.Add(new { name = name, passed = condition }); if (!condition) throw new InvalidOperationException(name); }
}
