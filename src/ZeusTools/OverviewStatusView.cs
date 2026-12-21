using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ZeusTweaker
{
    /// <summary>Compact applied-state grid. Binding and layout perform no file or service reads.</summary>
    internal sealed class OverviewStatusView : Panel
    {
        private readonly TextBox source;
        private readonly Panel content;
        private Font titleFont;
        private readonly ContextMenuStrip copyMenu;
        private readonly List<StatusGroup> groups = new List<StatusGroup>();
        private IList<PlayerFeatureStatus> statuses = new List<PlayerFeatureStatus>();
        private Label placeholder;
        private bool arranging;
        private int preferredHeight = 48;
        internal int PreferredOverviewHeight { get { return preferredHeight; } }
        internal event EventHandler PreferredOverviewHeightChanged;

        internal OverviewStatusView(TextBox diagnosis, Font font)
        {
            source = diagnosis;
            Name = "OverviewStatusView"; Dock = DockStyle.Fill; AutoScroll = false;
            Padding = new Padding(10, 4, 10, 8); Margin = Padding.Empty;
            BackColor = EditorVisualTheme.CardBack; Font = font;
            titleFont = new Font(font, FontStyle.Bold);
            content = new Panel { Name = "OverviewFeatureStatusGrid", BackColor = BackColor, Margin = Padding.Empty };
            Controls.Add(content);
            source.Visible = false; Controls.Add(source);
            copyMenu = new ContextMenuStrip();
            copyMenu.Items.Add("复制功能状态", null, delegate
            {
                if (statuses.Count > 0) Clipboard.SetText(String.Join(Environment.NewLine,
                    statuses.Select(item => item.DisplayName + "：" + item.StateText).ToArray()));
            });
            ContextMenuStrip = copyMenu;
            SizeChanged += delegate { Arrange(); };
            Bind(null, "选择游戏目录后显示当前功能状态。");
        }

        // versionText is only an empty-state hint. The populated grid contains
        // feature names and observed states, not version/file diagnostics.
        internal void Bind(IList<PlayerFeatureStatus> values, string versionText)
        {
            if (IsDisposed || Disposing) return;
            IList<PlayerFeatureStatus> next = values == null ? new List<PlayerFeatureStatus>() : values.Where(item =>
                item.IsEnabled && String.IsNullOrEmpty(item.ParentKey) && !item.StableKey.StartsWith("custom:", StringComparison.Ordinal)).ToList();
            string emptyText = values != null ? "当前没有已确认开启的主功能。" : String.IsNullOrWhiteSpace(versionText)
                ? "选择游戏目录后显示当前功能状态。" : versionText;
            if (SamePresentation(next) && (next.Count != 0 || (placeholder != null && placeholder.Text == emptyText))) return;

            // Statuses are immutable observations. Keep existing controls by feature identity;
            // rebuilding them also retriggers theme subscriptions and parent layout.
            statuses = next;
            SuspendLayout(); content.SuspendLayout();
            try
            {
                if (statuses.Count == 0)
                {
                    foreach (StatusGroup group in groups)
                    {
                        group.Title.Dispose();
                        foreach (StatusCell cell in group.Cells) cell.Dispose();
                    }
                    groups.Clear();
                    if (placeholder == null)
                    {
                        placeholder = new Label { Name = "OverviewStatusPlaceholder", AutoSize = false,
                            ForeColor = EditorVisualTheme.MutedText, BackColor = BackColor, Margin = Padding.Empty };
                        content.Controls.Add(placeholder);
                    }
                    if (placeholder.Text != emptyText) placeholder.Text = emptyText;
                }
                else
                {
                    if (placeholder != null) { placeholder.Dispose(); placeholder = null; }
                    var oldGroups = groups.ToDictionary(group => group.Title.Text, StringComparer.Ordinal);
                    var oldCells = groups.SelectMany(group => group.Cells).ToDictionary(cell => cell.StableKey, StringComparer.Ordinal);
                    var nextGroups = new List<StatusGroup>();
                    string[] order = { "汉化与修复", "修改与扩展", "自定义编辑" };
                    foreach (IGrouping<string, PlayerFeatureStatus> grouping in statuses.GroupBy(item => item.Group)
                        .OrderBy(group => { int index = Array.IndexOf(order, group.Key); return index < 0 ? Int32.MaxValue : index; }))
                    {
                        StatusGroup group;
                        if (oldGroups.TryGetValue(grouping.Key, out group)) oldGroups.Remove(grouping.Key);
                        else
                        {
                            group = new StatusGroup();
                            group.Title = new Label { Name = "StatusGroup" + grouping.Key, Text = grouping.Key, Font = titleFont,
                                AutoSize = false, ForeColor = EditorVisualTheme.Text, BackColor = BackColor, Margin = Padding.Empty };
                            content.Controls.Add(group.Title);
                        }
                        group.Cells.Clear();
                        foreach (PlayerFeatureStatus state in grouping)
                        {
                            StatusCell cell;
                            if (oldCells.TryGetValue(state.StableKey, out cell))
                            {
                                oldCells.Remove(state.StableKey);
                                cell.Bind(state);
                            }
                            else
                            {
                                cell = new StatusCell(state) { ContextMenuStrip = copyMenu };
                                content.Controls.Add(cell);
                            }
                            group.Cells.Add(cell);
                        }
                        nextGroups.Add(group);
                    }
                    foreach (StatusCell cell in oldCells.Values) cell.Dispose();
                    foreach (StatusGroup group in oldGroups.Values) group.Title.Dispose();
                    groups.Clear(); groups.AddRange(nextGroups);
                    int childIndex = 0;
                    foreach (StatusGroup group in groups)
                    {
                        SetChildIndex(group.Title, childIndex++);
                        foreach (StatusCell cell in group.Cells) SetChildIndex(cell, childIndex++);
                    }
                }
                Arrange();
            }
            finally { content.ResumeLayout(false); ResumeLayout(false); }
        }

        private bool SamePresentation(IList<PlayerFeatureStatus> next)
        {
            if (statuses.Count != next.Count) return false;
            for (int i = 0; i < next.Count; i++)
            {
                PlayerFeatureStatus left = statuses[i], right = next[i];
                if (left.StableKey != right.StableKey || left.DisplayName != right.DisplayName || left.Group != right.Group ||
                    left.StateText != right.StateText || left.State != right.State) return false;
            }
            return true;
        }

        private void SetChildIndex(Control child, int index)
        { if (content.Controls.GetChildIndex(child) != index) content.Controls.SetChildIndex(child, index); }

        private void Arrange()
        {
            if (arranging || content == null || IsDisposed || Disposing) return;
            arranging = true;
            int nextHeight;
            try
            {
                int y = LayoutContent(ClientSize.Width, true);
                AutoScrollMinSize = Size.Empty;
                nextHeight = Math.Max(1, y + Padding.Vertical);
            }
            finally { arranging = false; }
            if (preferredHeight != nextHeight)
            {
                preferredHeight = nextHeight;
                EventHandler handler = PreferredOverviewHeightChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            }
        }

        // Measure from the width of the destination card, rather than its previous
        // bounds. This also allows the parent to shrink after a DPI/width change.
        internal int MeasureOverviewHeight(int viewportWidth)
        { return Math.Max(1, LayoutContent(viewportWidth, false) + Padding.Vertical); }

        private int LayoutContent(int viewportWidth, bool position)
        {
            int width = Math.Max(1, viewportWidth - Padding.Horizontal);
            int columns = OverviewStatusPresentation.ResolveColumnCount(width, Font.Height);
            int columnWidth = OverviewStatusPresentation.ColumnWidth(width, columns);
            int y = 0;
            if (placeholder != null)
            {
                int height = Measure(placeholder.Text, Font, width) + 12;
                if (position) placeholder.SetBounds(0, 6, width, height); y = height + 6;
            }
            foreach (StatusGroup group in groups)
            {
                if (y != 0) y += 12;
                int titleHeight = group.Title.Font.Height + 8;
                if (position) group.Title.SetBounds(0, y, width, titleHeight); y += titleHeight;
                for (int start = 0; start < group.Cells.Count; start += columns)
                {
                    int height = 0, count = Math.Min(columns, group.Cells.Count - start);
                    for (int i = 0; i < count; i++) height = Math.Max(height, group.Cells[start + i].MeasureHeight(columnWidth));
                    if (position) for (int i = 0; i < count; i++) group.Cells[start + i].SetBounds(i * (columnWidth + 12), y, columnWidth, height);
                    y += height + 3;
                }
            }
            if (position) content.SetBounds(Padding.Left + AutoScrollPosition.X, Padding.Top + AutoScrollPosition.Y, width, Math.Max(1, y));
            return y;
        }

        private static int Measure(string text, Font font, int width)
        { return TextRenderer.MeasureText(text, font, new Size(Math.Max(1, width), Int32.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height; }

        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (content == null) return;
            Font previous = titleFont;
            titleFont = new Font(Font, FontStyle.Bold);
            foreach (StatusGroup group in groups) group.Title.Font = titleFont;
            if (previous != null) previous.Dispose();
            Arrange();
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { copyMenu.Dispose(); titleFont.Dispose(); }
        }

        private sealed class StatusGroup
        {
            internal Label Title;
            internal readonly List<StatusCell> Cells = new List<StatusCell>();
        }

        private sealed class StatusCell : Panel
        {
            private readonly Label title;
            private readonly Label value;
            private int measuredWidth = -1;
            private int measuredHeight;
            private Font measuredFont;
            internal string StableKey { get; private set; }
            internal StatusCell(PlayerFeatureStatus state)
            {
                StableKey = state.StableKey;
                Name = "StatusFeature:" + StableKey; Margin = Padding.Empty;
                BackColor = EditorVisualTheme.CardBack;
                title = new Label { Name = "FeatureName", AutoSize = false,
                    BackColor = BackColor, ForeColor = EditorVisualTheme.Text, UseMnemonic = false };
                value = new Label { Name = "FeatureState", AutoSize = false,
                    BackColor = BackColor, TextAlign = ContentAlignment.TopRight, UseMnemonic = false };
                Controls.AddRange(new Control[] { title, value });
                Bind(state);
            }
            internal void Bind(PlayerFeatureStatus state)
            {
                bool titleChanged = title.Text != state.DisplayName, valueChanged = value.Text != state.StateText;
                if (titleChanged || valueChanged)
                {
                    SuspendLayout();
                    try
                    {
                        if (titleChanged) title.Text = state.DisplayName;
                        if (valueChanged) value.Text = state.StateText;
                        AccessibleName = state.DisplayName + "：" + state.StateText;
                        measuredWidth = -1;
                    }
                    finally { ResumeLayout(false); }
                }
                Color nextColor = state.State == PlayerFeatureState.Unknown || state.State == PlayerFeatureState.Partial
                    ? EditorVisualTheme.NoticeText : state.State == PlayerFeatureState.Disabled || state.State == PlayerFeatureState.Unsupported
                    ? EditorVisualTheme.MutedText : EditorVisualTheme.Accent;
                if (value.ForeColor != nextColor) value.ForeColor = nextColor;
            }
            internal int MeasureHeight(int width)
            {
                if (measuredWidth != width || !Object.Equals(measuredFont, Font))
                {
                    int right = StateWidth(width), left = Math.Max(1, width - right - 12);
                    measuredHeight = Math.Max(Font.Height + 8, Math.Max(Measure(title.Text, title.Font, left), Measure(value.Text, value.Font, right)) + 8);
                    measuredWidth = width; measuredFont = Font;
                }
                return measuredHeight;
            }
            private int StateWidth(int width) { return Math.Max(1, Math.Min(width / 2, Math.Max(68, width * 36 / 100))); }
            protected override void OnLayout(LayoutEventArgs e)
            {
                base.OnLayout(e); if (title == null) return;
                int right = StateWidth(ClientSize.Width);
                title.SetBounds(0, 4, Math.Max(1, ClientSize.Width - right - 12), Math.Max(1, Height - 8));
                value.SetBounds(Math.Max(0, ClientSize.Width - right), 4, right, Math.Max(1, Height - 8));
            }
        }
    }
}
