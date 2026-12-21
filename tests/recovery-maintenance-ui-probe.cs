using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows.Forms;

internal static class RecoveryMaintenanceUiProbe
{
    private static Assembly product;
    private static Type actionType, optionType, dialogType;
    private static readonly List<Dictionary<string, object>> checks = new List<Dictionary<string, object>>();
    private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const string LongReason = "缺少完整的首次备份，无法证明使用前的文件状态。请保留现有游戏文件；此项暂不可用。";

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Application.EnableVisualStyles();
            product = Assembly.LoadFrom(args[0]);
            actionType = product.GetType("ZeusTweaker.RecoveryMaintenanceAction", true);
            optionType = product.GetType("ZeusTweaker.RecoveryMaintenanceOption", true);
            dialogType = product.GetType("ZeusTweaker.RecoveryMaintenanceDialog", true);
            using (Form normal = Create(false, false))
            {
                Check("normal window exposes exactly three recovery choices", Descendants(normal).Count(c => c.Name.StartsWith("PreviewRecovery_")) == 3);
                Check("initial selection is none and no default restore action", Selected(normal) == "None" && normal.AcceptButton == null);
                Font initialFont = normal.Font;
                foreach (float size in new[] { 9.5F, 13F })
                using (Font font = new Font("Microsoft YaHei UI", size))
                {
                    normal.Font = font;
                    foreach (Size bounds in new[] { new Size(700, 420), new Size(480, 300), new Size(850, 500) })
                    {
                        normal.ClientSize = bounds; Pump(normal);
                        Check("normal complete geometry " + size + " " + bounds, CompleteGeometry(normal));
                    }
                    normal.Font = initialFont;
                }
                normal.Scale(new SizeF(1.5F, 1.5F)); Pump(normal);
                Check("scaled geometry keeps descriptions and buttons complete", CompleteGeometry(normal));
                Type theme = product.GetType("ZeusTweaker.EditorVisualTheme", true);
                MethodInfo apply = theme.GetMethod("ApplyResolved", BindingFlags.Static | BindingFlags.NonPublic);
                Color light = normal.BackColor;
                apply.Invoke(null, new object[] { true, false }); Pump(normal);
                Check("dialog follows shared dark theme", normal.BackColor != light && CompleteGeometry(normal));
                apply.Invoke(null, new object[] { false, false }); Pump(normal);
                Check("dialog returns to shared light theme", normal.BackColor == light);
            }
            using (Form unavailable = Create(true, false))
            {
                unavailable.ClientSize = new Size(480, 300); Pump(unavailable);
                Button button = (Button)Find(unavailable, "PreviewRecovery_RestoreBeforeUse");
                Check("missing history disables only unavailable choice and displays reason", !button.Enabled &&
                    Find(unavailable, "RecoveryUnavailable_RestoreBeforeUse").Text == LongReason && CompleteGeometry(unavailable));
                Click(button);
                Check("disabled choice cannot return a recovery request", Selected(unavailable) == "None");
            }
            using (Form interrupted = Create(true, true))
            {
                interrupted.ClientSize = new Size(480, 300); Pump(interrupted);
                Check("unfinished operation is visible only in exceptional state", Descendants(interrupted).Count(c => c.Name.StartsWith("PreviewRecovery_")) == 4 && CompleteGeometry(interrupted));
                Click((Button)Find(interrupted, "PreviewRecovery_RecoverInterruptedOperation"));
                Check("exception entry only returns its explicit choice", Selected(interrupted) == "RecoverInterruptedOperation" && interrupted.DialogResult == DialogResult.OK);
            }
            foreach (string action in new[] { "RestoreBeforeUse", "KeepLocalizationAndRepairs", "RestoreOriginal" })
            using (Form selected = Create(false, false))
            {
                Pump(selected); Click((Button)Find(selected, "PreviewRecovery_" + action));
                Check("preview button returns " + action, Selected(selected) == action && selected.DialogResult == DialogResult.OK);
            }
            using (Form cancelled = Create(false, false))
            {
                Pump(cancelled); Click((Button)Find(cancelled, "CloseRecoveryMaintenance"));
                Check("close has no selected recovery action", Selected(cancelled) == "None");
            }
            bool passed = checks.All(c => (bool)c["passed"]);
            File.WriteAllText(args[1], new JavaScriptSerializer().Serialize(new { passed, candidate_sha256 = args[2], checks_count = checks.Count, checks }), System.Text.Encoding.UTF8);
            Console.WriteLine("recovery-maintenance-ui checks=" + checks.Count + " passed=" + passed);
            return passed ? 0 : 1;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 2; }
    }
    private static Form Create(bool unavailable, bool interrupted)
    {
        string[] actions = { "RestoreBeforeUse", "KeepLocalizationAndRepairs", "RestoreOriginal" };
        Array values = Array.CreateInstance(optionType, actions.Length);
        for (int i = 0; i < actions.Length; ++i)
            values.SetValue(Option(actions[i], !(unavailable && i == 0), unavailable && i == 0 ? LongReason : null), i);
        return (Form)Activator.CreateInstance(dialogType, Instance, null,
            new object[] { values, interrupted ? Option("RecoverInterruptedOperation", true, null) : null }, null);
    }
    private static object Option(string action, bool enabled, string reason)
    {
        return Activator.CreateInstance(optionType, Instance, null,
            new object[] { Enum.Parse(actionType, action), null, enabled, reason }, null);
    }
    private static string Selected(Form dialog) { return dialogType.GetProperty("SelectedAction", Instance).GetValue(dialog, null).ToString(); }
    private static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls)
        { yield return child; foreach (Control descendant in Descendants(child)) yield return descendant; }
    }
    private static Control Find(Control root, string name) { return Descendants(root).Single(c => c.Name == name); }
    private static void Click(Button button) { typeof(Button).GetMethod("OnClick", Instance).Invoke(button, new object[] { EventArgs.Empty }); }
    private static void Pump(Form dialog)
    {
        IntPtr handle = dialog.Handle;
        foreach (Control child in Descendants(dialog)) { handle = child.Handle; }
        dialog.PerformLayout();
        Application.DoEvents();
    }
    private static bool CompleteGeometry(Form dialog)
    {
        Control canvas = Find(dialog, "RecoveryOptionsCanvas");
        Control[] rows = canvas.Controls.Cast<Control>().OrderBy(c => c.Top).ToArray();
        int bottom = 0;
        foreach (Control row in rows)
        {
            if (row.Top < bottom || row.Right > canvas.ClientSize.Width || row.Bottom > canvas.ClientSize.Height) return false;
            bottom = row.Bottom;
            Control[] content = row.Controls.Cast<Control>().Where(c => c is Button || !String.IsNullOrEmpty(c.Text)).ToArray();
            foreach (Control control in content)
            {
                if (control.Left < 0 || control.Top < 0 || control.Right > row.ClientSize.Width || control.Bottom > row.ClientSize.Height) return false;
                if (control is Button && (control.Width < control.GetPreferredSize(Size.Empty).Width || control.Height < control.GetPreferredSize(Size.Empty).Height)) return false;
                var label = control as Label;
                if (label != null)
                {
                    Size text = TextRenderer.MeasureText(label.Text, label.Font, new Size(Math.Max(1, label.Width - label.Padding.Horizontal), Int32.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                    if (text.Height + label.Padding.Vertical > label.Height) return false;
                }
                if (content.Any(other => other != control && other.Bounds.IntersectsWith(control.Bounds))) return false;
            }
        }
        return canvas.Height - bottom <= 12;
    }
    private static void Check(string name, bool passed) { checks.Add(new Dictionary<string, object> { { "name", name }, { "passed", passed } }); }
}
