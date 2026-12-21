using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using ZeusTweaker;

// Compile against actual ZeusTools.Dev.dll + System.Core, Drawing, Windows.Forms, Web.Extensions.
// Four arguments: fixed-model-reference new-run-root report.json actual-candidate-sha256.
internal static class MechanismsGameplayProbe
{
    private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly List<object> checks = new List<object>();
    private static Assembly product;
    private static int failed, uiThread;
    private static string candidate;

    [STAThread]
    private static int Main(string[] args)
    {
        string error = null;
        try
        {
            if (args.Length != 4) throw new ArgumentException("model-reference new-run-root report.json candidate-sha256");
            product = typeof(ZeusApplicationService).Assembly;
            candidate = Hash(File.ReadAllBytes(product.Location));
            uiThread = Thread.CurrentThread.ManagedThreadId;
            Control.CheckForIllegalCrossThreadCalls = true;
            Require(candidate == args[3], "actual candidate identity");
            if (Directory.Exists(args[1])) throw new IOException("Use a fresh isolated root");
            CreateFixture(args[0], args[1]);
            Run(args[1]);
        }
        catch (Exception ex)
        {
            error = Unwrap(ex).ToString();
            if (failed == 0) { failed++; checks.Add(new { name = "probe completion", passed = false }); }
        }
        if (args.Length == 4) File.WriteAllText(args[2], new JavaScriptSerializer().Serialize(new
        {
            role = "mechanisms-gameplay", passed = failed == 0, candidate_sha256 = candidate,
            checks_count = checks.Count, failed = failed, checks = checks, error = error,
            scope = "Real fixed sparse Model, canonical EXE and in-memory rendered EXE states; representative injected failure snapshots; hidden requested group membership/order multicolumn parent cards full-row nested multi-column accordions actual-off filtering narrow/large-font bounds tab order and restore behavior; no visible UI/game or applied writes"
        }), new UTF8Encoding(false));
        Console.WriteLine((failed == 0 ? "PASS" : "FAIL") + " grouped gameplay: " + checks.Count + " checks");
        if (error != null) Console.Error.WriteLine(error);
        return failed == 0 ? 0 : 1;
    }

    private static void CreateFixture(string source, string root)
    {
        Directory.CreateDirectory(root);
        var records = (object[])new JavaScriptSerializer().DeserializeObject(File.ReadAllText(Path.Combine(source, "source-manifest.json")));
        foreach (Dictionary<string, object> record in records)
        {
            string path = (string)record["path"];
            if (!path.StartsWith("Model/", StringComparison.Ordinal) || path.Contains("..")) throw new InvalidDataException(path);
            byte[] bytes = File.ReadAllBytes(Path.Combine(source, path));
            if (Hash(bytes) != (string)record["sha256"] || bytes.Length != Convert.ToInt32(record["bytes"])) throw new InvalidDataException("Fixture hash: " + path);
            string output = Path.Combine(root, path); Directory.CreateDirectory(Path.GetDirectoryName(output)); File.WriteAllBytes(output, bytes);
        }
        Require(records.Length > 0, "fixed real Model inputs match source manifest");
        File.WriteAllBytes(Path.Combine(root, "Zeus.exe"), UnifiedPayload.Shared.ReadCanonical(UnifiedPayload.Shared.GetCanonical(false, null, false)));
    }

    private static void Run(string root)
    {
        var files = new TrackedFiles();
        var app = new ZeusApplicationService(root, files, new NoGame());
        Type pageType = product.GetType("ZeusTweaker.GameplayAdjustmentPage", true);
        Func<Control> create = null;
        ExecutablePatchInspection changedExecutable = null;
        Worker(delegate
        {
            create = (Func<Control>)pageType.GetMethod("Prepare", Statics).Invoke(null, new object[] { app });
            var editor = app.CreateExecutableEditor(app.LoadExecutablePatchCatalog());
            var plan = (ExecutablePatchPlan)Call(editor, "CreateUnifiedProfilePlan",
                new Dictionary<string, bool> { { "load-pause-after-load", true } },
                new Dictionary<string, string> { { "storage-storehouse-capacity", "128" }, { "production-farm", "64" } }, false);
            changedExecutable = (ExecutablePatchInspection)Call(editor, "InspectBytes", plan.OutputBytes);
        });
        Require(changedExecutable.SupportedVersion && files.UiReads == 0 && files.Writes == 0,
            "canonical original and representative enabled tier partial bytes inspected on worker without applying");
        var gameplay = create();
        var host = new Form { Visible = false, Size = new Size(1024, 700) };
        host.Controls.Add(gameplay);
        IntPtr handle = host.Handle; handle = gameplay.Handle;
        object pending = Property(app, "PendingChanges");
        var catalog = app.LoadModelCapabilities(); var schema = app.LoadModelFieldSchema();
        var model = app.CreateModelBatchEditor(catalog, schema);
        try
        {
            IDictionary rows = (IDictionary)Field(gameplay, "rows");
            object snapshot = Field(gameplay, "snapshot");
            var baselineExe = (ExecutablePatchInspection)Field(snapshot, "Executable");
            object paused = rows["load-pause-after-load"];
            object storehouse = rows["storage-storehouse-capacity"];
            object production = rows["production-ordinary-all"];
            object fire = rows["model:single:building-fire-off"];
            files.Reset();
            var navigationType = product.GetType("ZeusTweaker.FeatureNavigationCatalog", true);
            var entries = ((IEnumerable)navigationType.GetProperty("Entries", Statics).GetValue(null, null)).Cast<object>().ToArray();
            var publicRows = entries.Where(entry => (string)Property(entry, "PageId") == "Exe").ToArray();
            Require(rows.Count == publicRows.Length && publicRows.All(entry => rows.Contains(Property(entry, "StableKey"))),
                "all public main functions and nested options retain their navigation mapping");
            Require(rows.Values.Cast<object>().All(row => ((Control)Field(row, "Toggle")).Controls.Cast<Control>().Count(c => c is Button) == 1),
                "every executable and numeric row has one switch button");
            Require(Toggle(paused).Text == "已关闭" && !Selected(paused) && State(paused).Length == 0 &&
                Toggle(fire).Text == "已关闭" && State(fire).Length == 0, "ordinary off state is on the single switch without another current row");
            Click(Toggle(paused));
            Require(Toggle(paused).Text == "待开启" && Actual(paused).Contains("已关闭") &&
                Feedback(paused).Contains("目标：启用") && !(bool)Field(paused, "ActualEnabled"),
                "single click stages enable while preserving actual off feedback");
            Click(Toggle(paused));
            Require(Toggle(paused).Text == "已关闭" && Actual(paused).Length == 0 && !(bool)Property(pending, "HasChanges"),
                "second click cancels target back to actual state");

            SetField(snapshot, "Executable", changedExecutable); Call(pending, "ObserveExecutable", changedExecutable); Call(gameplay, "RenderStates");
            Require(Toggle(paused).Text == "已开启" && Selected(paused) && State(paused).Length == 0, "actual enabled feature uses selected switch only");
            Require(Toggle(storehouse).Text == "已开启" && ((ComboBox)Field(storehouse, "Choice")).Text.Contains("128") && State(storehouse).Length == 0,
                "actual tier appears in compact selector without repeating a current paragraph");
            Require((Toggle(production).Text.Contains("部分") || Toggle(production).Text.Contains("混合")) && !Selected(production), "partially enabled aggregate remains explicit");
            Click(Toggle(paused));
            Require(Toggle(paused).Text == "待关闭" && Actual(paused).Contains("已开启") && Feedback(paused).Contains("目标：关闭"),
                "pending closure preserves actual enabled feedback");
            Call(pending, "DiscardAll");
            string beforeReadOnly = Feedback(storehouse);
            Call(gameplay, "SetReadOnlyOperation", true);
            Require(Feedback(storehouse) == beforeReadOnly && Selected(storehouse) && !Toggle(storehouse).Enabled,
                "background read gate disables actions without replacing observed state");
            Call(gameplay, "SetReadOnlyOperation", false);

            var unknownStates = new Dictionary<string, ExecutablePatchState>(changedExecutable.PatchStates);
            unknownStates["load-pause-after-load"] = ExecutablePatchState.Conflict;
            var unknown = (ExecutablePatchInspection)Activator.CreateInstance(typeof(ExecutablePatchInspection), Members, null,
                new object[] { changedExecutable.ExecutablePath, changedExecutable.Fingerprint, true, "presentation conflict boundary", unknownStates,
                    changedExecutable.CurrentVariantIds, null, null, null }, null);
            SetField(snapshot, "Executable", unknown); Call(gameplay, "RenderStates");
            Require(State(paused).Contains("冲突") && !Toggle(paused).Text.Contains("已关闭") && !Selected(paused) && !Toggle(paused).Enabled,
                "conflicting state is disabled with a visible reason rather than shown off");
            SetField(snapshot, "ExecutableError", new IOException("representative read failure")); Call(gameplay, "RenderStates");
            Require(State(paused).Contains("不可用") && State(paused).Contains("representative read failure"), "read failure reason remains visible");
            SetField(snapshot, "ExecutableError", null); SetField(snapshot, "Executable", baselineExe);
            Call(pending, "ObserveExecutable", baselineExe); Call(gameplay, "RenderStates");

            Click(Toggle(fire));
            var draft = (IDictionary<string, int>)Property(model, "DraftValues");
            Require(Toggle(fire).Text == "待开启" && Actual(fire) == "当前：关闭", "numeric preset separates actual off from pending enable");
            Require(draft.Count > 0 && draft.All(pair => ((IDictionary<string, int>)Property(model, "ObservedValues"))[pair.Key] ==
                catalog.Capabilities.Single(c => c.Id == pair.Key).BaselineValue),
                "numeric presets remain drafts and preserve observed original values");
            string changedId = draft.Keys.First();
            model.SetValue(changedId, catalog.Capabilities.Single(c => c.Id == changedId).BaselineValue);
            Require(Toggle(fire).Text == "待调整" && Feedback(fire).Contains("目标：自定义／混合值") && !Selected(fire),
                "partially edited numeric target is not mislabeled pending off");
            model.DiscardDraft();
            Require(Toggle(fire).Text == "已关闭" && Actual(fire).Length == 0 && !(bool)Property(pending, "HasChanges"),
                "discard returns compact numeric feedback to actual state");
            object definition = Field(((IEnumerable)Field(Field(fire, "Model"), "Options")).Cast<object>().First(), "Definition");
            MethodInfo describeModel = pageType.GetMethod("DescribeModelState", Statics);
            string unavailableValue = DescribeModelBoundary(describeModel, fire, definition, false, "不可用：原版值未登记", false);
            string legacyValue = DescribeModelBoundary(describeModel, fire, definition, true, "已开启旧范围；可更新范围", true);
            string mixedValue = DescribeModelBoundary(describeModel, fire, definition, true, "自定义/混合值", false);
            Require(unavailableValue.StartsWith("不可用") && legacyValue.Contains("旧范围") && mixedValue == "自定义／混合值",
                "unavailable legacy and custom numeric states remain distinct");
            object tiered = rows.Values.Cast<object>().First(row => Field(row, "Model") != null && Field(row, "Choice") != null && Toggle(row).Enabled);
            var modelTier = (ComboBox)Field(tiered, "Choice"); modelTier.SelectedIndex = Math.Min(1, modelTier.Items.Count - 1);
            if (!(bool)Field(tiered, "Pending")) Click(Toggle(tiered));
            Require(Toggle(tiered).Text == "待开启" && Actual(tiered).Contains("关闭") && Feedback(tiered).Contains(modelTier.Text),
                "selecting numeric tier stages enable and states actual off");
            Call(pending, "DiscardAll");
            SetField(snapshot, "ModelError", new IOException("numeric read failure")); Call(gameplay, "RenderStates");
            Require(State(fire).Contains("不可用") && !Toggle(fire).Text.Contains("已关闭") && !Toggle(fire).Enabled,
                "unavailable numeric preset is not presented as closed");
            SetField(snapshot, "ModelError", null); Call(gameplay, "RenderStates");

            object eliteRow = rows["model:elite-population"];
            var eliteChoice = (ComboBox)Field(eliteRow, "Choice");
            var quick = (ModelQuickToggleService)Field(snapshot, "Quick");
            Require(eliteChoice.Items.Count == 2 && eliteChoice.SelectedIndex == 0,
                "merged elite row exposes corresponding two-times and four-times choices");
            long eliteRevision = (long)Property(pending, "Revision");
            Click(Toggle(eliteRow));
            Require(EliteDraftMatches(model, quick, 2) && (long)Property(pending, "Revision") == eliteRevision + 1 &&
                Toggle(eliteRow).Text == "待开启" && !(bool)Field(eliteRow, "ActualEnabled"),
                "merged switch stages population armor and horse-chariot two-times targets in one event");
            eliteRevision = (long)Property(pending, "Revision");
            eliteChoice.SelectedIndex = 1;
            Require(EliteDraftMatches(model, quick, 4) && (long)Property(pending, "Revision") == eliteRevision + 1 &&
                Feedback(eliteRow).Contains("4 倍"),
                "merged selector change stages all three four-times targets in one event");
            eliteRevision = (long)Property(pending, "Revision");
            Click(Toggle(eliteRow));
            Require(((IDictionary<string, int>)Property(model, "DraftValues")).Count == 0 &&
                (long)Property(pending, "Revision") == eliteRevision + 1 && Toggle(eliteRow).Text == "已关闭",
                "merged off switch restores all three families together without applying");
            eliteChoice.SelectedIndex = 0;
            Require(EliteDraftMatches(model, quick, 2),
                "choosing a tier while the merged switch is off stages all three two-times targets");
            var armorTargets = (IDictionary<string, int>)Call(quick, "GetPendingTargets", "armor-storage-2x", true);
            var armorField = catalog.Capabilities.First(c => armorTargets.ContainsKey(c.Id) &&
                armorTargets[c.Id] != c.BaselineValue);
            model.SetValue(armorField.Id, armorField.BaselineValue);
            Require(Toggle(eliteRow).Text == "待调整" && Feedback(eliteRow).Contains("自定义／混合值") &&
                (bool)Field(eliteRow, "Pending") && !Selected(eliteRow),
                "editing one linked storage field shows mixed target without incorrectly retaining enabled feedback");
            Call(pending, "DiscardAll");
            Require(Toggle(eliteRow).Text == "已关闭" && !(bool)Field(eliteRow, "Pending"),
                "discard clears mixed linked drafts and restores observed original feedback");

            object walker = rows["walker-speed-maximum"], immigrant = rows["walker-speed-unit-1"];
            var speed = catalog.Capabilities.First(c => c.Section == "ALL FIGURES" && c.Field == "Speed" && c.ObjectName == "Immigrant");
            int speedValue = Enumerable.Range(1, 255).First(value => value != speed.BaselineValue && speed.IsValueAllowed(value));
            Require(!(bool)Field(walker, "ShowRestoreSpeed"), "original speeds do not add an unnecessary restore action");
            model.SetValue(speed.Id, speedValue);
            Require((bool)Field(walker, "ShowRestoreSpeed") && (bool)Field(immigrant, "ShowRestoreSpeed") &&
                ((Button)Field(walker, "Expand")).AccessibleDescription.Contains("恢复原版速度"), "closed walker with custom speed has discoverable restore entry");
            Call(gameplay, "FocusFeature", "walker-speed-maximum"); Click((Button)Field(walker, "Expand"));
            Require(OwnVisible((Control)Field(walker, "RestoreSpeed")), "restore speed action is reachable inside expanded group");
            Click((Button)Field(walker, "RestoreSpeed"));
            Require(!((IDictionary<string, int>)Property(model, "DraftValues")).ContainsKey(speed.Id) && !(bool)Field(walker, "ShowRestoreSpeed"),
                "restore entry stages the existing close action and clears custom draft speed without applying");
            Call(pending, "DiscardAll");
            var observedSpeeds = (Dictionary<string, int>)Field(snapshot, "WalkerValues");
            int oldSpeed = observedSpeeds[speed.Id]; observedSpeeds[speed.Id] = speedValue; Call(gameplay, "RenderStates");
            Require((bool)Field(walker, "ShowRestoreSpeed"), "representative observed old-speed residue also exposes restore action");
            observedSpeeds[speed.Id] = oldSpeed; Call(gameplay, "RenderStates");

            object tradePort = entries.Single(entry => (string)Property(entry, "StableKey") == "trade-port-count");
            object resolution = entries.Single(entry => (string)Property(entry, "StableKey") == "Resolution");
            Require((string)Property(tradePort, "Description") == "解除原版最多10座贸易港的数量限制。" &&
                (string)Property(resolution, "Description") == "取代原版1024x768分辨率并自动应用。",
                "trade port wording uses the registered original limit and resolution uses the requested wording");
            object animation = entries.Single(entry => (string)Property(entry, "StableKey") == "Animation");
            object adventure = entries.Single(entry => (string)Property(entry, "StableKey") == "CustomAdventure");
            object entity = entries.Single(entry => (string)Property(entry, "StableKey") == "EntityCapacity");
            Require((string)Property(animation, "Description") == "修复动画速度不正常和长期开机后的动画静止问题。" &&
                ((string)Property(adventure, "Description")).Contains("文件夹名与冒险名不一致") &&
                (string)Property(entity, "ImportantNotice") == "开启后存档无法被原版读取，关闭此功能也不会转换存档。",
                "three requested descriptions match approved wording and adventure capability");
            Require((bool)Call(animation, "Matches", "慢动画") && (bool)Call(Field(walker, "Entry"), "Matches", "Speed") &&
                (bool)Call(entries.Single(entry => (string)Property(entry, "StableKey") == "diplomatic-request-autocomplete"), "Matches", "CT"),
                "old search wording remains available without exposing it in the new prose");

            string[] groupNames = { "生产/销售/存储类", "单位类", "住宅类", "战斗类", "扩展类", "机制类" };
            var headings = groupNames.Select(name => Find(gameplay, "GameplayGroupHeading_" + name)).ToArray();
            Require(Find(gameplay, "GameplayGroupNavigation") == null && headings.All(heading => heading != null && OwnVisible(heading)) &&
                publicRows.All(entry => ((string)Property(entry, "ParentKey")).Length > 0 || (bool)Field(rows[Property(entry, "StableKey")], "Visible")),
                "six compact inline headings show every function without group tabs");
            string[] productionKeys = { "production-ordinary-all", "storage-storehouse-capacity", "storage-granary-capacity", "market-stall-stock",
                "annual-trade-quantity", "trade-storage-capacity", "storage-logistics-load", "trade-logistics-load", "all-industry-fast", "all-industry-input" };
            string[] unitKeys = { "model:single:military-max-health@player-combat", "model:single:military-max-attack@player-combat",
                "model:single:military-max-defense@player-combat", "model:single:military-max-speed@player-combat",
                "model:single:military-max-missile-range-32@player-combat", "model:single:military-max-missile-rate-50@player-combat",
                "walker-speed-maximum", "city-service-roam-distance", "market-delivery-roam-distance" };
            string[] housingKeys = { "advanced-housing-no-build-requirements", "city-no-plague", "all-housing-supply",
                "model:regular-population", "model:elite-population", "model:housing-tax", "model:single:housing-crime-off" };
            string[] battleKeys = { "auto-defense-tactics", "enemy-invasion-size", "enemy-invasion-frequency" };
            string[] extensionKeys = { "sanctuary-count", "trade-port-count", "load-pause-after-load", "new-storage-default-reject" };
            var remaining = publicRows.Where(entry => ((string)Property(entry, "ParentKey")).Length == 0 &&
                (string)Property(entry, "Group") == "机制类").Select(entry => (string)Property(entry, "StableKey")).ToArray();
            Require(productionKeys.All(key => (string)Property(Field(rows[key], "Entry"), "Group") == groupNames[0]) &&
                unitKeys.All(key => (string)Property(Field(rows[key], "Entry"), "Group") == groupNames[1]) &&
                housingKeys.All(key => (string)Property(Field(rows[key], "Entry"), "Group") == groupNames[2]) &&
                battleKeys.All(key => (string)Property(Field(rows[key], "Entry"), "Group") == groupNames[3]) &&
                extensionKeys.All(key => (string)Property(Field(rows[key], "Entry"), "Group") == groupNames[4]) && remaining.Length == 12,
                "requested original-number membership has 10 production 9 unit 7 housing 3 battle 4 extension and 12 mechanism functions");
            Require(!rows.Contains("model:horse-storage") && !rows.Contains("model:armor-storage") && rows.Contains("model:elite-population") &&
                (string)Property(Field(rows["model:elite-population"], "Entry"), "Description") == "按同一档位提高高级住宅的人口容量、铠甲及战马／战车储量。",
                "three elite capacity controls are represented by the single merged public row");
            Require(publicRows.Count(entry => ((string)Property(entry, "ParentKey")).Length == 0) == 45 &&
                publicRows.Count(entry => ((string)Property(entry, "ParentKey")).Length > 0) == 83 &&
                publicRows.Where(entry => ((string)Property(entry, "ParentKey")).Length > 0).All(entry =>
                    (string)Property(entry, "Group") == (string)Property(Field(rows[Property(entry, "ParentKey")], "Entry"), "Group")),
                "all forty-five remaining main controls and eighty-three nested controls retain their correct parent group");
            const string removedWarning = "按各难度原版数值调整；关闭会恢复原版数值，包括自定义修改。";
            Require(publicRows.All(entry => !((string)Property(entry, "ImportantNotice")).Contains(removedWarning)) &&
                ((string)Property(entries.Single(entry => (string)Property(entry, "StableKey") == "model:single:military-max-health@player-combat"), "ImportantNotice")).Contains("游戏稳定上限尚未确认") &&
                ((Label)Field(walker, "Notice")).Text.Contains("市场摊贩"),
                "the requested generic warning is removed while specific compatibility and restoration notices remain");
            var orderedParents = ((IEnumerable)Field(gameplay, "parentRows")).Cast<object>().ToArray();
            Require(orderedParents.Select(row => (string)Property(Field(row, "Entry"), "StableKey")).SequenceEqual(
                productionKeys.Concat(unitKeys).Concat(housingKeys).Concat(battleKeys).Concat(extensionKeys).Concat(remaining)),
                "grouped parent reading and keyboard order follows the requested group and member order");
            object housing = rows["all-housing-supply"];
            var children = rows.Values.Cast<object>().Where(row => ((string)Property(Field(row, "Entry"), "ParentKey")).Length > 0).ToArray();
            Require(children.All(row => {
                string parent = (string)Property(Field(row, "Entry"), "ParentKey");
                return ((Control)Field(row, "Card")).Parent == Field(rows[parent], "Children") &&
                    ((Label)Field(row, "Description")).Text.Length == 0 && ((Label)Field(row, "Notice")).Text.Length == 0;
            }), "every child belongs to its parent panel and contains no ordinary description or notice paragraph");
            bool hadChanges = (bool)Property(pending, "HasChanges");
            Click((Button)Field(housing, "Expand"));
            Require((bool)Field(housing, "ChildrenExpanded") && (bool)Field(rows["housing-supply-food"], "Visible") &&
                hadChanges == (bool)Property(pending, "HasChanges"), "expanding the parent reveals children without staging a change");
            Click((Button)Field(housing, "Expand")); Click(Toggle(housing));
            Require(!(bool)Field(housing, "ChildrenExpanded") && !(bool)Field(rows["housing-supply-food"], "Visible") &&
                (bool)Field(housing, "Pending"), "parent switch stages children while its accordion remains collapsed");
            Call(pending, "DiscardAll");
            SetField(snapshot, "Executable", changedExecutable); Call(pending, "ObserveExecutable", changedExecutable); Call(gameplay, "RenderStates");
            Call(gameplay, "ApplyFeatureFilter", String.Empty, false, true);
            Require(!(bool)Field(paused, "Visible") && !(bool)Field(storehouse, "Visible") && (bool)Field(production, "Visible") &&
                !(bool)Field(rows["production-farm"], "Visible") && (bool)Field(rows["production-horse-maximum"], "Visible"),
                "actual-off filter hides enabled functions and reveals the disabled children of a partially enabled parent");
            Click(Toggle(fire));
            Call(gameplay, "ApplyFeatureFilter", String.Empty, true, true);
            Require((bool)Field(fire, "Visible") && rows.Values.Cast<object>().Where(row => (bool)Field(row, "Visible") &&
                ((string)Property(Field(row, "Entry"), "ParentKey")).Length == 0).All(row => (bool)Field(row, "Pending") && (bool)Field(row, "ActualDisabled")),
                "pending and actual-off filters intersect without treating staged enable as already enabled");
            Call(pending, "DiscardAll");
            SetField(snapshot, "Executable", unknown); Call(pending, "ObserveExecutable", unknown); Call(gameplay, "RenderStates");
            Call(gameplay, "ApplyFeatureFilter", String.Empty, false, true);
            Require(!(bool)Field(paused, "Visible") && !(bool)Field(paused, "ActualDisabled"),
                "an unknown conflicting function is not classified as disabled");
            SetField(snapshot, "Executable", baselineExe); Call(pending, "ObserveExecutable", baselineExe); Call(gameplay, "RenderStates");
            Call(gameplay, "ApplyFeatureFilter", String.Empty, false, false);
            var expanded = (HashSet<string>)Field(gameplay, "expanded");
            foreach (object row in rows.Values) if (Field(row, "Expand") != null)
                expanded.Add((string)Property(Field(row, "Entry"), "StableKey"));
            Call(gameplay, "FilterRows");
            Font originalFont = gameplay.Font;
            foreach (var size in new[] { new Size(320, 95), new Size(1000, 95), new Size(1900, 95), new Size(3400, 95), new Size(400, 145), new Size(2400, 145) })
            using (var font = new Font("Microsoft YaHei UI", size.Height / 10F))
            {
                gameplay.Font = font;
                var area = (Control)Field(gameplay, "features"); area.Dock = DockStyle.None; area.Size = new Size(size.Width, 500);
                Call(gameplay, "LayoutRows");
                var active = rows.Values.Cast<object>().Where(row => (bool)Field(row, "Visible")).ToArray();
                var main = orderedParents.Where(row => (bool)Field(row, "Visible")).ToArray();
                int columns = main.Select(row => ((Control)Field(row, "Card")).Left).Distinct().Count();
                if (size.Width < 500 && columns != 1 || size.Width >= 1900 && columns < 3 || size.Width == 1000 && columns != 2)
                    throw new InvalidDataException("Automatic parent columns " + size + ": " + columns);
                var canvas = (Control)Field(gameplay, "featureCanvas");
                foreach (object row in active)
                {
                    var card = (Control)Field(row, "Card"); var actions = (Control)Field(row, "Actions");
                    RequireBounds(card.Parent, card); RequireBounds(card, actions);
                    foreach (string name in new[] { "Name", "Description", "State", "Notice" })
                    {
                        var label = (Label)Field(row, name); if (label.Text.Length == 0) continue;
                        RequireBounds(card, label);
                        int measured = TextRenderer.MeasureText(label.Text, label.Font, new Size(label.Width, Int32.MaxValue),
                            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
                        if (label.Height < measured || label.Bounds.IntersectsWith(actions.Bounds)) throw new InvalidDataException("Text layout " + label.Text);
                    }
                    var expand = (Control)Field(row, "Expand");
                    if (expand != null)
                    {
                        RequireBounds(card, expand);
                        if (expand.Bounds.IntersectsWith(actions.Bounds) || expand.Bounds.IntersectsWith(((Control)Field(row, "Name")).Bounds))
                            throw new InvalidDataException("Separate expansion control " + expand.Name);
                    }
                    foreach (Control action in actions.Controls) RequireBounds(actions, action);
                    RequireBounds((Control)Field(row, "Toggle"), Toggle(row));
                    var combo = (ComboBox)Field(row, "Choice");
                    if (combo != null)
                    {
                        int required = (int)Property(combo, "RequiredContentWidth");
                        if (combo.Width < required || combo.DropDownWidth < required || combo.ItemHeight < combo.Font.Height + 8)
                            throw new InvalidDataException("Complete tier text " + ((Label)Field(row, "Name")).Text + ": " + combo.Width + " < " + required);
                    }
                    var childPanel = (Control)Field(row, "Children");
                    if (childPanel != null && OwnVisible(childPanel))
                    {
                        RequireBounds(card, childPanel);
                        if (childPanel.Top <= actions.Bottom || childPanel.Top <= ((Control)Field(row, "Name")).Bottom)
                            throw new InvalidDataException("Child panel overlaps parent header");
                    }
                }
                int previousY = -1, previousX = -1, expectedTab = 0;
                foreach (object row in main)
                {
                    var card = (Control)Field(row, "Card");
                    if (card.Top < previousY || card.Top == previousY && card.Left <= previousX || card.TabIndex != expectedTab++)
                        throw new InvalidDataException("Stable reading/tab order " + card.Name);
                    previousY = card.Top; previousX = card.Left;
                    bool hasChildren = Field(row, "Children") != null && (bool)Field(row, "ChildrenExpanded");
                    if (hasChildren)
                    {
                        var panel = (Control)Field(row, "Children");
                        if (card.Width != canvas.Width || card.Left != 0) throw new InvalidDataException("Expanded parent must span the canvas");
                        var nested = ((IEnumerable)Field(row, "ChildRows")).Cast<object>().Where(child => (bool)Field(child, "Visible")).ToArray();
                        int childColumns = nested.Select(child => ((Control)Field(child, "Card")).Left).Distinct().Count();
                        if (nested.Length > 10 && size.Width >= 1000 && childColumns < 2 || size.Width < 500 && childColumns != 1)
                            throw new InvalidDataException("Automatic child columns " + card.Name + " at " + size + ": " + childColumns);
                        int childY = -1, childX = -1, childTab = 0;
                        foreach (object child in nested)
                        {
                            var childCard = (Control)Field(child, "Card");
                            if (childCard.Top < childY || childCard.Top == childY && childCard.Left <= childX || childCard.TabIndex != childTab++)
                                throw new InvalidDataException("Stable child reading/tab order " + childCard.Name);
                            childY = childCard.Top; childX = childCard.Left;
                        }
                        RequireNoOverlap(nested.Select(child => (Control)Field(child, "Card")).ToArray());
                        if (((Control)Field(row, "Expand")).TabIndex >= ((Control)Field(row, "Actions")).TabIndex ||
                            ((Control)Field(row, "Actions")).TabIndex >= panel.TabIndex)
                            throw new InvalidDataException("Parent action and child focus ordering");
                    }
                }
                RequireNoOverlap(main.Select(row => (Control)Field(row, "Card")).Concat(headings.Where(OwnVisible)).ToArray());
                foreach (var heading in headings.Where(OwnVisible)) RequireBounds(canvas, heading);
                foreach (string group in groupNames)
                {
                    var heading = Find(gameplay, "GameplayGroupHeading_" + group);
                    var groupCards = main.Where(row => (string)Property(Field(row, "Entry"), "Group") == group)
                        .Select(row => (Control)Field(row, "Card")).ToArray();
                    if (groupCards.Any(card => card.Top <= heading.Bottom)) throw new InvalidDataException("Group heading order " + group);
                }
                Require(true, "grouped parents and expanded children have automatic columns complete labels stable order and no overlaps at " + size);
                gameplay.Font = originalFont;
            }
            var measuredArea = (Control)Field(gameplay, "features");
            var measuredCanvas = (Control)Field(gameplay, "featureCanvas");
            int sameWidth = measuredArea.ClientSize.Width;
            int sameGeneration = (int)Field(gameplay, "appliedLayoutGeneration");
            Size sameCanvas = measuredCanvas.Size;
            int repeatedLayouts = 0;
            LayoutEventHandler countRepeated = delegate { repeatedLayouts++; };
            Control[] observedContainers = rows.Values.Cast<object>().Select(row => (Control)Field(row, "Actions"))
                .Concat(new[] { measuredCanvas }).ToArray();
            foreach (Control container in observedContainers) container.Layout += countRepeated;
            Call(gameplay, "LayoutRows"); Call(gameplay, "LayoutRows"); Call(gameplay, "LayoutRows");
            foreach (Control container in observedContainers) container.Layout -= countRepeated;
            Require((int)Field(gameplay, "appliedLayoutGeneration") == sameGeneration && measuredCanvas.Size == sameCanvas && repeatedLayouts == 0,
                "unchanged actual width and layout generation skip repeated whole-page layout");
            measuredArea.Height += 20;
            Call(gameplay, "LayoutRows");
            Require((int)Field(gameplay, "appliedLayoutWidth") == measuredArea.ClientSize.Width &&
                (measuredArea.ClientSize.Width != sameWidth || (int)Field(gameplay, "appliedLayoutGeneration") == sameGeneration),
                "height-only changes reuse geometry while any real scrollbar client-width change is remeasured");
            int invalidated = (int)Field(gameplay, "appliedLayoutGeneration");
            Click((Button)Field(walker, "Expand"));
            Require(!(bool)Field(walker, "ChildrenExpanded") && (int)Field(gameplay, "appliedLayoutGeneration") > invalidated,
                "collapsing a full-width parent invalidates the layout cache");
            invalidated = (int)Field(gameplay, "appliedLayoutGeneration");
            Click((Button)Field(walker, "Expand"));
            Require((bool)Field(walker, "ChildrenExpanded") && (bool)Field(immigrant, "Visible") &&
                (int)Field(gameplay, "appliedLayoutGeneration") > invalidated,
                "expansion restores children and remeasures at the same window width");
            invalidated = (int)Field(gameplay, "appliedLayoutGeneration");
            Call(gameplay, "ApplyFeatureFilter", "迁入移民", false, false);
            Require((bool)Field(immigrant, "Visible") && (bool)Field(walker, "Visible") &&
                (int)Field(gameplay, "appliedLayoutGeneration") > invalidated,
                "search filtering invalidates geometry while retaining the child and its parent");
            Require(OwnVisible(headings[1]) && headings.Where((heading, index) => index != 1).All(heading => !OwnVisible(heading)),
                "child search keeps its group heading and hides all empty groups");
            Call(gameplay, "ApplyFeatureFilter", "__no_matching_function__", false, false);
            Require(headings.All(heading => !OwnVisible(heading)) && OwnVisible((Control)Field(gameplay, "empty")),
                "empty search shows one empty-state message with no empty group headings");
            Call(gameplay, "ApplyFeatureFilter", String.Empty, false, false);
            invalidated = (int)Field(gameplay, "appliedLayoutGeneration");
            model.SetValue(speed.Id, speedValue);
            Require((bool)Field(walker, "ShowRestoreSpeed") && OwnVisible((Control)Field(walker, "RestoreSpeed")) &&
                (int)Field(gameplay, "appliedLayoutGeneration") > invalidated,
                "changed model draft and recovery action invalidate cached geometry");
            Call(pending, "DiscardAll");
            invalidated = (int)Field(gameplay, "appliedLayoutGeneration");
            Call(gameplay, "RenderStates");
            Require((int)Field(gameplay, "appliedLayoutGeneration") > invalidated,
                "state rendering explicitly invalidates whole-page geometry");
            invalidated = (int)Field(gameplay, "appliedLayoutGeneration");
            using (var changedFont = new Font("Microsoft YaHei UI", 13F))
            {
                gameplay.Font = changedFont; Call(gameplay, "LayoutRows");
                Require((int)Field(gameplay, "appliedLayoutGeneration") > invalidated &&
                    (int)Field(gameplay, "appliedLayoutGeneration") == (int)Field(gameplay, "layoutGeneration"),
                    "font change invalidates geometry and publishes the updated generation");
                gameplay.Font = originalFont;
            }
            expanded.Clear();
            Call(gameplay, "ApplyFeatureFilter", "农场产量", false, false);
            Require((bool)Field(rows["production-farm"], "Visible") && (bool)Field(production, "Visible"),
                "search reveals a matching child inside its parent even when initially collapsed");
            Click((Button)Field(production, "Expand"));
            Require(!(bool)Field(rows["production-farm"], "Visible") && (bool)Field(production, "Visible"),
                "a search-expanded parent can still be collapsed without losing its search match");
            Call(gameplay, "FocusFeature", "production-farm");
            Require((bool)Field(rows["production-farm"], "Visible") && (bool)Field(production, "ChildrenExpanded"),
                "global child navigation reopens the parent and locates the nested row");
            object view = Call(gameplay, "CaptureViewState");
            Call(gameplay, "ApplyFeatureFilter", String.Empty, false, false); expanded.Clear(); Call(gameplay, "FilterRows");
            Call(gameplay, "RestoreViewState", view);
            Require((string)Field(gameplay, "query") == "农场产量" && (bool)Field(rows["production-farm"], "Visible"),
                "view restoration retains query nested expansion and shared scroll state");
            Click(Toggle(rows["production-farm"]));
            Call(gameplay, "ApplyFeatureFilter", String.Empty, true, false);
            Require((bool)Field(rows["production-farm"], "Visible") && rows.Values.Cast<object>().Where(row => (bool)Field(row, "Visible") &&
                ((string)Property(Field(row, "Entry"), "ParentKey")).Length > 0).All(row => (bool)Field(row, "Pending")),
                "pending filter respects staged child state");
            Call(pending, "DiscardAll");
            Require(files.Reads == 0 && files.Writes == 0 && !host.Visible,
                "rendering staging numeric overlays filters and layout use cached snapshots without target I/O or visible UI");
        }
        finally { host.Dispose(); }
    }
    private static string State(object row) { return ((Label)Field(row, "State")).Text; }
    private static bool EliteDraftMatches(ModelEditBatchService model, ModelQuickToggleService quick, int tier)
    {
        var expected = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string id in new[] { "elite-population", "horse-storage", "armor-storage" })
            foreach (var target in (IDictionary<string, int>)Call(quick, "GetPendingTargets", id + "-" + tier + "x", true))
                expected[target.Key] = target.Value;
        var observed = (IDictionary<string, int>)Property(model, "ObservedValues");
        expected = expected.Where(pair => observed[pair.Key] != pair.Value)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var actual = (IDictionary<string, int>)Property(model, "DraftValues");
        return actual.Count == expected.Count && expected.All(pair => actual.ContainsKey(pair.Key) && actual[pair.Key] == pair.Value);
    }
    private static Button Toggle(object row) { return (Button)Property(Field(row, "Toggle"), "ToggleButton"); }
    private static string Feedback(object row) { return Toggle(row).AccessibleDescription; }
    private static string Actual(object row) { return ((Label)Field(Field(row, "Toggle"), "actual")).Text; }
    private static bool Selected(object row) { return (bool)Property(Toggle(row), "Selected"); }
    private static bool OwnVisible(Control control) { return (bool)typeof(Control).GetMethod("GetState", Members).Invoke(control, new object[] { 2 }); }
    private static void SetField(object target, string name, object value) { target.GetType().GetField(name, Members).SetValue(target, value); }
    private static void RequireBounds(Control parent, Control child)
    { if (!parent.ClientRectangle.Contains(child.Bounds)) throw new InvalidDataException("Bounds: " + child.Name); }
    private static string DescribeModelBoundary(MethodInfo describe, object row, object definition, bool available, string text, bool legacy)
    {
        var state = (ModelQuickToggleState)Activator.CreateInstance(typeof(ModelQuickToggleState), Members, null,
            new object[] { definition, available, false, text, legacy }, null);
        return (string)describe.Invoke(null, new object[] { row, new List<ModelQuickToggleState> { state } });
    }

    private sealed class NoGame : IGameProcessInspector { public bool IsRunning(string path) { return false; } }
    private sealed class TrackedFiles : IModelFileOperations
    {
        private readonly PhysicalModelFileOperations physical = new PhysicalModelFileOperations();
        internal int Reads, UiReads, Writes;
        internal void Reset() { Reads = UiReads = Writes = 0; }
        public bool FileExists(string p) { Reads++; if (Thread.CurrentThread.ManagedThreadId == uiThread) UiReads++; return File.Exists(p); }
        public byte[] ReadAllBytes(string p) { Reads++; if (Thread.CurrentThread.ManagedThreadId == uiThread) UiReads++; return File.ReadAllBytes(p); }
        public void WriteAllBytes(string p, byte[] b) { Writes++; physical.WriteAllBytes(p, b); }
        public void WriteAllText(string p, string t) { Writes++; physical.WriteAllText(p, t); }
        public void CreateDirectory(string p) { Writes++; physical.CreateDirectory(p); }
        public void DeleteFile(string p) { Writes++; physical.DeleteFile(p); }
        public bool ReplaceContentsIfUnchanged(string p, string h, string t, byte[] b) { Writes++; return physical.ReplaceContentsIfUnchanged(p, h, t, b); }
    }
    private static void Worker(Action work)
    {
        Exception error = null; var thread = new Thread(delegate() { try { work(); } catch (Exception ex) { error = ex; } });
        thread.Start(); thread.Join(); if (error != null) throw error;
    }
    private static object Property(object o, string n) { return o.GetType().GetProperty(n, Members).GetValue(o, null); }
    private static object Field(object o, string n) { return o.GetType().GetField(n, Members).GetValue(o); }
    private static object Call(object o, string n, params object[] args) { return o.GetType().GetMethod(n, Members).Invoke(o, args); }
    private static IEnumerable<Control> Walk(Control root)
    { yield return root; foreach (Control child in root.Controls) foreach (Control nested in Walk(child)) yield return nested; }
    private static void RequireNoOverlap(Control[] controls)
    { for (int i = 0; i < controls.Length; i++) for (int j = i + 1; j < controls.Length; j++)
        if (controls[i].Bounds.IntersectsWith(controls[j].Bounds)) throw new InvalidDataException("Overlapping cards: " + controls[i].Name + " / " + controls[j].Name); }
    private static Control Find(Control root, string n) { if (root.Name == n) return root; foreach (Control child in root.Controls) { Control found = Find(child, n); if (found != null) return found; } return null; }
    private static void Click(Button button) { typeof(Button).GetMethod("OnClick", Members).Invoke(button, new object[] { EventArgs.Empty }); }
    private static Exception Unwrap(Exception ex) { while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException; return ex; }
    private static void Require(bool ok, string name) { checks.Add(new { name = name, passed = ok }); if (!ok) { failed++; throw new InvalidDataException(name); } }
    private static string Hash(byte[] bytes) { using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
