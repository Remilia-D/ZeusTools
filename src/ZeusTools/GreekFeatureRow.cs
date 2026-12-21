using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ZeusTweaker
{
    // UI-only row: it never reads a service or a file while laying out/filtering.
    internal sealed class GreekFeatureRow : ModernSurface
    {
        private readonly Label title;
        private readonly Label description;
        private readonly Label state;
        private readonly Label notice;
        private readonly Control action;
        private bool arranging;
        private Font titleFont;
        internal string FeatureId { get; private set; }
        internal string SearchText { get; private set; }
        internal bool Pending { get; private set; }
        internal bool AppliedEnabled { get; private set; }
        internal bool AppliedKnown { get; private set; }

        internal GreekFeatureRow(string id, string name, string detail, Control action, string warning)
        {
            FeatureId = id; Name = "FeatureRow" + id; this.action = action;
            SearchText = name + " " + detail + " " + warning;
            BackColor = EditorVisualTheme.CardBack;
            Margin = new Padding(0, 0, 0, 8);
            Padding = new Padding(16, 10, 16, 10);
            title = NewLabel(name, EditorVisualTheme.Text);
            titleFont = new Font(Font.FontFamily, Font.Size + 0.5F, FontStyle.Bold);
            title.Font = titleFont;
            description = NewLabel(detail, EditorVisualTheme.MutedText);
            state = NewLabel(action is TargetToggleButtons ? String.Empty : "尚未读取", EditorVisualTheme.MutedText);
            state.Name = "CurrentState" + id;
            notice = NewLabel(warning ?? String.Empty, EditorVisualTheme.NoticeText);
            notice.BackColor = EditorVisualTheme.NoticeBack; notice.Padding = new Padding(10, 6, 10, 6);
            notice.Name = id == "EntityCapacity" ? "UnifiedEntityCapacityWarning" : "Notice" + id;
            Controls.AddRange(new Control[] { title, description, state, notice, action });
            action.AccessibleName = name + "目标设置";
            action.SizeChanged += delegate { Arrange(); };
            action.FontChanged += delegate { Arrange(); };
            Height = 116;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        private static Label NewLabel(string value, Color color)
        { return new Label { Text = value, ForeColor = color, AutoSize = false, UseMnemonic = false, BackColor = EditorVisualTheme.CardBack }; }

        internal void SetState(string current, string target, bool known, bool pending, bool enabled)
        {
            string previousText = state.Text;
            Padding previousPadding = state.Padding;
            Pending = pending; AppliedKnown = known; AppliedEnabled = known && enabled; AccentLine = pending;
            string actual = String.IsNullOrWhiteSpace(current) ? "尚未读取" : current;
            string intended = String.IsNullOrWhiteSpace(target) ? "尚未选择" : target;
            state.AccessibleDescription = "当前：" + actual + (pending ? " → 目标：" + intended + " · 待执行" : String.Empty);
            var toggle = action as TargetToggleButtons;
            if (toggle != null)
            {
                toggle.SetObservedState(current, target, known, pending, enabled);
                state.Text = String.Empty;
            }
            else
            {
                // A selected tier already displays the actual value when no draft exists.
                state.Text = pending ? state.AccessibleDescription : known ? String.Empty : actual;
                state.BackColor = pending ? EditorVisualTheme.NoticeBack : EditorVisualTheme.CardBack;
                state.Padding = pending ? new Padding(8, 3, 8, 3) : Padding.Empty;
                state.ForeColor = EditorVisualTheme.NoticeText;
            }
            if (previousText != state.Text || previousPadding != state.Padding) Arrange();
        }

        internal bool Matches(string query, bool pendingOnly, bool enabledOnly)
        { return (!pendingOnly || Pending) && (!enabledOnly || AppliedEnabled) &&
            (String.IsNullOrWhiteSpace(query) || SearchText.IndexOf(query.Trim(), StringComparison.CurrentCultureIgnoreCase) >= 0); }

        protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Arrange(); }
        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); Arrange(); }
        protected override void OnFontChanged(EventArgs e)
        {
            base.OnFontChanged(e);
            if (title == null) return;
            Font previous = titleFont;
            titleFont = new Font(Font.FontFamily, Font.Size + 0.5F, FontStyle.Bold); title.Font = titleFont;
            if (previous != null) previous.Dispose();
            Arrange();
        }
        protected override void Dispose(bool disposing)
        {
            if (disposing && titleFont != null) { titleFont.Dispose(); titleFont = null; }
            base.Dispose(disposing);
        }
        private int Place(Label label, int x, int y, int width)
        {
            if (String.IsNullOrEmpty(label.Text)) { label.Visible = false; return y; }
            label.Visible = true;
            int height = TextRenderer.MeasureText(label.Text, label.Font, new Size(Math.Max(1, width - label.Padding.Horizontal), Int32.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height + label.Padding.Vertical + 2;
            label.SetBounds(x, y, width, height); return y + height + 3;
        }
        private void Arrange()
        {
            if (arranging || title == null || ClientSize.Width < 40) return;
            arranging = true;
            SuspendLayout();
            try
            {
                int available = Math.Max(20, ClientSize.Width - Padding.Horizontal);
                int desiredActionWidth = Math.Max(action.MinimumSize.Width, action.GetPreferredSize(Size.Empty).Width);
                var combo = action as ComboBox;
                if (combo != null)
                {
                    var compact = combo as CompactChoiceComboBox;
                    if (compact != null) { compact.RefreshMetrics(); desiredActionWidth = compact.GetPreferredSize(Size.Empty).Width; }
                    else
                    {
                        desiredActionWidth = Math.Max(160, combo.Items.Cast<object>().Select(item => TextRenderer.MeasureText(combo.GetItemText(item), combo.Font,
                            Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width).DefaultIfEmpty(0).Max() + SystemInformation.VerticalScrollBarWidth + 28);
                        combo.DropDownWidth = desiredActionWidth;
                        combo.ItemHeight = Math.Max(28, combo.Font.Height + 10);
                    }
                }
                var toggle = action as TargetToggleButtons;
                int minimumActionWidth = combo != null ? desiredActionWidth : toggle != null ? toggle.ToggleButton.GetPreferredSize(Size.Empty).Width : 0;
                // Preserve one-line native controls at their full text width; the page may scroll at extreme font/window sizes.
                if (minimumActionWidth > 0) MinimumSize = new Size(minimumActionWidth + Padding.Horizontal, 0);
                available = Math.Max(20, ClientSize.Width - Padding.Horizontal);
                int actionWidth = combo != null ? desiredActionWidth : Math.Min(available, desiredActionWidth);
                if (actionWidth < 80) actionWidth = Math.Min(available, 198);
                int titleWidth = TextRenderer.MeasureText(title.Text, title.Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
                bool inline = available >= desiredActionWidth + Math.Max(120, Math.Min(180, titleWidth)) + 16;
                int textWidth = inline ? available - actionWidth - 16 : available;
                Size actionSize = action.GetPreferredSize(new Size(actionWidth, 0));
                int actionHeight = Math.Max(32, actionSize.Height);
                int y = Place(title, Padding.Left, Padding.Top, textWidth);
                y = Place(description, Padding.Left, y, textWidth);
                y = Place(state, Padding.Left, y, textWidth);
                if (inline) action.SetBounds(ClientSize.Width - Padding.Right - actionWidth, Padding.Top, actionWidth, actionHeight);
                else action.SetBounds(Padding.Left, y + 3, actionWidth, actionHeight);
                y = Math.Max(y, action.Bottom);
                if (!String.IsNullOrEmpty(notice.Text)) y += 6;
                y = Place(notice, Padding.Left, y, available);
                Height = y + Padding.Bottom;
            }
            finally { ResumeLayout(false); arranging = false; }
        }
    }

    // The hidden CheckBox remains the binding boundary. Observing state never stages a change.
    internal sealed class TargetToggleButtons : FlowLayoutPanel
    {
        private readonly CheckBox value;
        private readonly ModernButton toggle;
        private readonly Label actual;
        private bool arranging, observed, known, pending, appliedEnabled;
        private string current = "未读取", target = String.Empty;
        internal Button ToggleButton { get { return toggle; } }

        internal TargetToggleButtons(CheckBox value)
        {
            if (value == null) throw new ArgumentNullException("value");
            this.value = value; AutoSize = false; WrapContents = true;
            Margin = Padding.Empty; Padding = Padding.Empty; BackColor = EditorVisualTheme.CardBack;
            AccessibleName = "目标设置"; TabStop = false;
            toggle = new ModernButton { Kind = ModernButtonKind.Segment, Name = value.Name + "Toggle", Text = "未读取",
                AutoSize = false, MinimumSize = new Size(84, 34), Margin = Padding.Empty, UseMnemonic = false, TabStop = true };
            actual = new Label { Name = value.Name + "Current", AutoSize = false, UseMnemonic = false,
                ForeColor = EditorVisualTheme.MutedText, BackColor = EditorVisualTheme.CardBack, Margin = Padding.Empty, Visible = false };
            value.Visible = false; value.TabStop = false;
            Controls.AddRange(new Control[] { toggle, actual, value });
            toggle.Click += delegate { value.CheckState = value.CheckState == CheckState.Checked ? CheckState.Unchecked : CheckState.Checked; };
            value.CheckStateChanged += delegate
            {
                // Render the new target immediately; the bound stage handler supplies the authoritative observation.
                if (observed)
                {
                    pending = value.CheckState != CheckState.Indeterminate &&
                        (!known || IsPartial(current) || value.Checked != appliedEnabled);
                    target = value.Checked ? "启用" : "关闭";
                }
                RenderState();
            };
            RenderState();
        }

        internal void SetObservedState(string current, string target, bool known, bool pending, bool enabled)
        {
            this.current = String.IsNullOrWhiteSpace(current) ? "未读取" : current;
            this.target = target ?? String.Empty; this.known = known; this.pending = pending;
            appliedEnabled = enabled; observed = true; RenderState();
        }

        private static bool IsPartial(string text)
        { return text.IndexOf("部分", StringComparison.Ordinal) >= 0 || text.IndexOf("混合", StringComparison.Ordinal) >= 0 || text.IndexOf("自定义", StringComparison.Ordinal) >= 0; }
        private string ActualText()
        {
            // Both state presenters use compact middot and detailed semicolon forms.
            // Error states must be classified before normalizing a confirmed partial enable.
            string headline = current.Split(new[] { '·', '；' })[0].Trim();
            if (headline == "尚未读取" || headline == "未知" || headline == "未读取") return "未读取";
            if (current.IndexOf("操作不可用", StringComparison.Ordinal) >= 0 || headline == "状态不可用")
            {
                if (headline.IndexOf("冲突", StringComparison.Ordinal) >= 0) return "冲突不可用";
                if (headline == "状态未知" || headline == "版本未知") return headline;
                return "状态不可用";
            }
            if (headline == "不可用" || headline == "不支持") return headline;
            if (!known)
            {
                if (headline == "读取失败" || headline == "未识别" || headline == "状态未知" || headline == "版本未知") return headline;
                return "未识别";
            }
            if (current.IndexOf("部分", StringComparison.Ordinal) >= 0) return "部分启用";
            if (headline == "启用" || headline == "开启" || headline == "已启用" || headline == "已开启") return "已开启";
            if (headline == "关闭" || headline == "禁用" || headline == "已关闭" || headline.StartsWith("已关闭（", StringComparison.Ordinal)) return "已关闭";
            if (headline.IndexOf("旧范围", StringComparison.Ordinal) >= 0) return "旧范围";
            return headline;
        }
        private void RenderState()
        {
            bool targetOn = target == "关闭" || target == "已关闭" || target == "禁用" ? false :
                target == "启用" || target == "开启" || target == "已开启" ? true : value.CheckState == CheckState.Checked;
            bool mixedTarget = value.CheckState == CheckState.Indeterminate && IsPartial(target);
            string text = pending ? mixedTarget ? (target.IndexOf("部分", StringComparison.Ordinal) >= 0 ? "待部分启用" : "待调整") :
                (targetOn ? "待开启" : "待关闭") : ActualText();
            string actualText = pending ? "当前：" + current : String.Empty;
            bool geometryChanged = toggle.Text != text || actual.Text != actualText;
            SuspendLayout();
            try
            {
                toggle.Text = text;
                toggle.Selected = !pending && known && appliedEnabled && !IsPartial(current);
                toggle.PendingTarget = pending;
                if (actual.Text != actualText) { actual.Text = actualText; actual.Visible = pending; }
                toggle.AccessibleName = text + "，切换待执行目标";
                toggle.AccessibleDescription = "当前：" + current + (pending ? "；目标：" + target + "；待执行，执行变更后生效" : "；点击后仅更改待执行目标");
                AccessibleDescription = toggle.AccessibleDescription;
            }
            finally { ResumeLayout(false); }
            if (geometryChanged)
            {
                PerformLayout();
                if (Parent != null) Parent.PerformLayout(this, "PreferredSize");
            }
        }

        private Size MeasureActual(int width)
        {
            if (String.IsNullOrEmpty(actual.Text)) return Size.Empty;
            return TextRenderer.MeasureText(actual.Text, actual.Font, new Size(Math.Max(1, width), Int32.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
        }
        public override Size GetPreferredSize(Size proposedSize)
        {
            if (toggle == null || actual == null) return base.GetPreferredSize(proposedSize);
            Size button = toggle.GetPreferredSize(Size.Empty);
            if (String.IsNullOrEmpty(actual.Text)) return button;
            int labelWidth = Math.Min(200, TextRenderer.MeasureText(actual.Text, actual.Font, Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width);
            int naturalWidth = button.Width + 8 + labelWidth;
            int width = proposedSize.Width > 0 ? Math.Max(button.Width, Math.Min(proposedSize.Width, naturalWidth)) : naturalWidth;
            bool inline = width >= naturalWidth;
            Size label = MeasureActual(inline ? labelWidth : width);
            return new Size(width, inline ? Math.Max(button.Height, label.Height + 2) : button.Height + 4 + label.Height + 2);
        }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); PerformLayout(); if (Parent != null) Parent.PerformLayout(this, "PreferredSize"); }
        protected override void OnLayout(LayoutEventArgs e)
        {
            if (arranging) return;
            arranging = true;
            try
            {
                base.OnLayout(e);
                if (toggle == null || actual == null) return;
                Size button = toggle.GetPreferredSize(Size.Empty);
                toggle.SetBounds(0, 0, button.Width, button.Height);
                if (String.IsNullOrEmpty(actual.Text)) return;
                int labelWidth = Math.Min(200, TextRenderer.MeasureText(actual.Text, actual.Font, Size.Empty,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width);
                bool inline = ClientSize.Width >= button.Width + 8 + labelWidth;
                int width = inline ? labelWidth : Math.Max(button.Width, ClientSize.Width);
                int height = MeasureActual(width).Height + 2;
                actual.SetBounds(inline ? button.Width + 8 : 0, inline ? Math.Max(0, (button.Height - height) / 2) : button.Height + 4, width, height);
            }
            finally { arranging = false; }
        }
    }
}
