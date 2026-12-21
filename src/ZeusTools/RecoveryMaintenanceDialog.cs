using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ZeusTweaker
{
    internal enum RecoveryMaintenanceAction
    {
        None, RestoreBeforeUse, KeepLocalizationAndRepairs, RestoreOriginal, RecoverInterruptedOperation
    }

    // Player-facing static copy is kept together for the editable copy inventory.
    internal static class RecoveryMaintenanceCatalog
    {
        internal const string WindowTitle = "恢复与维护";
        internal const string Introduction = "选择恢复范围，先查看影响预览，再确认执行。";
        internal const string PreviewButton = "查看预览";
        internal const string InterruptedButton = "处理未完成操作";
        internal const string CloseButton = "关闭";
        internal static IEnumerable<RecoveryMaintenanceAction> NormalActions
        {
            get { return new[] { RecoveryMaintenanceAction.RestoreBeforeUse,
                RecoveryMaintenanceAction.KeepLocalizationAndRepairs, RecoveryMaintenanceAction.RestoreOriginal }; }
        }
        internal static string Name(RecoveryMaintenanceAction action)
        {
            switch (action)
            {
                case RecoveryMaintenanceAction.RestoreBeforeUse: return "还原使用前状态";
                case RecoveryMaintenanceAction.KeepLocalizationAndRepairs: return "仅保留汉化与修复";
                case RecoveryMaintenanceAction.RestoreOriginal: return "还原原版";
                case RecoveryMaintenanceAction.RecoverInterruptedOperation: return "检测到未完成操作";
                default: throw new ArgumentOutOfRangeException("action");
            }
        }
        internal static string Description(RecoveryMaintenanceAction action)
        {
            switch (action)
            {
                case RecoveryMaintenanceAction.RestoreBeforeUse: return "恢复本工具保存的使用前备份。";
                case RecoveryMaintenanceAction.KeepLocalizationAndRepairs: return "撤销所有修改，保留当前汉化与修复设置。";
                case RecoveryMaintenanceAction.RestoreOriginal: return "撤销本工具管理的全部修改，恢复原版文件与数值。";
                case RecoveryMaintenanceAction.RecoverInterruptedOperation: return "先查看未完成操作的恢复预览，确认后再处理。";
                default: throw new ArgumentOutOfRangeException("action");
            }
        }
        internal static string Notice(RecoveryMaintenanceAction action)
        {
            switch (action)
            {
                case RecoveryMaintenanceAction.RestoreBeforeUse: return "旧版未保存完整备份时，无法保证恢复全部历史状态。";
                case RecoveryMaintenanceAction.RestoreOriginal: return "开启过数据上限翻倍的存档不会自动转换为原版存档。";
                default: return String.Empty;
            }
        }
    }

    internal sealed class RecoveryMaintenanceOption
    {
        internal RecoveryMaintenanceAction Action { get; private set; }
        internal string Description { get; private set; }
        internal bool CanPreview { get; private set; }
        internal string UnavailableReason { get; private set; }

        internal RecoveryMaintenanceOption(RecoveryMaintenanceAction action, string description, bool canPreview, string unavailableReason)
        {
            if (action == RecoveryMaintenanceAction.None || !Enum.IsDefined(typeof(RecoveryMaintenanceAction), action))
                throw new ArgumentOutOfRangeException("action");
            if (!canPreview && String.IsNullOrWhiteSpace(unavailableReason))
                throw new ArgumentException("An unavailable recovery option needs a player-facing reason.", "unavailableReason");
            Action = action;
            Description = RecoveryMaintenanceCatalog.Description(action);
            if (!String.IsNullOrWhiteSpace(description) && description != Description)
                Description += Environment.NewLine + description;
            CanPreview = canPreview;
            UnavailableReason = canPreview ? String.Empty : unavailableReason;
        }
        internal RecoveryMaintenanceOption(RecoveryMaintenanceAction action, bool canPreview, string unavailableReason)
            : this(action, null, canPreview, unavailableReason) { }
    }

    // This window has no service or file dependency. OK means prepare a preview, never apply.
    internal sealed class RecoveryMaintenanceDialog : Form
    {
        private readonly Label introduction;
        private readonly Panel viewport;
        private readonly Panel canvas;
        private readonly ModernButton close;
        private readonly List<RecoveryMaintenanceRow> rows = new List<RecoveryMaintenanceRow>();
        private readonly Font bodyFont;
        private EditorThemeSession themeSession;
        private bool arranging, scrollLayoutQueued;
        internal RecoveryMaintenanceAction SelectedAction { get; private set; }

        internal RecoveryMaintenanceDialog(IEnumerable<RecoveryMaintenanceOption> options,
            RecoveryMaintenanceOption interruptedOperation = null)
        {
            if (options == null) throw new ArgumentNullException("options");
            RecoveryMaintenanceOption[] values = options.ToArray();
            if (values.Length != 3 || values.Any(value => value == null) ||
                !RecoveryMaintenanceCatalog.NormalActions.All(action => values.Count(value => value.Action == action) == 1))
                throw new ArgumentException("Exactly the three normal recovery options are required.", "options");
            if (interruptedOperation != null && interruptedOperation.Action != RecoveryMaintenanceAction.RecoverInterruptedOperation)
                throw new ArgumentException("Only an unfinished operation belongs in the exception entry.", "interruptedOperation");

            Name = "RecoveryMaintenanceDialog";
            Text = RecoveryMaintenanceCatalog.WindowTitle;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96, 96);
            bodyFont = EditorVisualTheme.BodyFont();
            Font = bodyFont;
            BackColor = EditorVisualTheme.PageBack;
            ForeColor = EditorVisualTheme.Text;
            MinimumSize = new Size(480, 280);
            ClientSize = new Size(700, 360);

            introduction = new Label { Name = "RecoveryIntroduction", Text = RecoveryMaintenanceCatalog.Introduction,
                UseMnemonic = false, ForeColor = EditorVisualTheme.MutedText, BackColor = EditorVisualTheme.PageBack };
            viewport = new Panel { Name = "RecoveryOptionsViewport", AutoScroll = true, BackColor = EditorVisualTheme.PageBack, TabStop = false };
            canvas = new Panel { Name = "RecoveryOptionsCanvas", BackColor = EditorVisualTheme.PageBack, TabStop = false };
            viewport.Controls.Add(canvas);
            close = new ModernButton { Name = "CloseRecoveryMaintenance", Text = RecoveryMaintenanceCatalog.CloseButton,
                DialogResult = DialogResult.Cancel, TabIndex = 10 };
            close.Click += delegate { SelectedAction = RecoveryMaintenanceAction.None; };
            CancelButton = close;
            Controls.AddRange(new Control[] { introduction, viewport, close });
            if (interruptedOperation != null) AddOption(interruptedOperation);
            foreach (RecoveryMaintenanceAction action in RecoveryMaintenanceCatalog.NormalActions)
                AddOption(values.Single(value => value.Action == action));

            ArrangeContent();
            ClientSize = new Size(ClientSize.Width, Math.Min(620, canvas.Height + introduction.Height + close.Height + Gap * 5));
            themeSession = EditorVisualTheme.Attach(this);
            ArrangeContent();
        }

        private int Gap { get { return Math.Max(10, Font.Height * 2 / 3); } }
        private void AddOption(RecoveryMaintenanceOption option)
        {
            var row = new RecoveryMaintenanceRow(option) { TabIndex = rows.Count };
            row.PreviewRequested += delegate
            {
                if (!option.CanPreview) return;
                SelectedAction = option.Action;
                DialogResult = DialogResult.OK;
            };
            rows.Add(row);
            canvas.Controls.Add(row);
        }

        protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); ArrangeContent(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); ArrangeContent(); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); ArrangeContent(); }
        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (themeSession != null) { themeSession.Dispose(); themeSession = null; }
                if (bodyFont != null) bodyFont.Dispose();
            }
            base.Dispose(disposing);
        }
        private void ArrangeContent()
        {
            if (arranging || introduction == null || rows.Count == 0) return;
            arranging = true;
            try
            {
                int gap = Gap, width = Math.Max(1, ClientSize.Width - gap * 2);
                int titleHeight = TextRenderer.MeasureText(introduction.Text, introduction.Font, new Size(width, Int32.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 2;
                introduction.SetBounds(gap, gap, width, titleHeight);
                Size button = close.GetPreferredSize(Size.Empty);
                close.SetBounds(ClientSize.Width - gap - button.Width, ClientSize.Height - gap - button.Height, button.Width, button.Height);
                viewport.SetBounds(gap, introduction.Bottom + gap, width, Math.Max(1, close.Top - introduction.Bottom - gap * 2));
                int contentWidth = Math.Max(1, viewport.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 1);
                int y = 0;
                foreach (RecoveryMaintenanceRow row in rows)
                {
                    row.SetBounds(0, y, contentWidth, row.Height);
                    row.ArrangeRow();
                    y = row.Bottom + gap;
                }
                int height = Math.Max(0, y - gap);
                canvas.Size = new Size(contentWidth, height);
                viewport.AutoScrollMinSize = new Size(contentWidth, height);
                canvas.Location = viewport.AutoScrollPosition;
            }
            finally { arranging = false; }
            if (!scrollLayoutQueued && IsHandleCreated && !IsDisposed && !Disposing)
            {
                scrollLayoutQueued = true;
                try
                {
                    BeginInvoke(new Action(delegate
                    {
                        try { if (!IsDisposed && !Disposing) viewport.PerformLayout(); }
                        finally { scrollLayoutQueued = false; }
                    }));
                }
                catch (InvalidOperationException) { scrollLayoutQueued = false; }
            }
        }

        private sealed class RecoveryMaintenanceRow : ModernSurface
        {
            private readonly Label title, description, notice, unavailable;
            private readonly ModernButton preview;
            private Font titleFont;
            private bool arranging;
            internal event EventHandler PreviewRequested;

            internal RecoveryMaintenanceRow(RecoveryMaintenanceOption option)
            {
                Name = "RecoveryOption_" + option.Action;
                BackColor = EditorVisualTheme.CardBack;
                TabStop = false;
                title = Label("RecoveryName_" + option.Action, RecoveryMaintenanceCatalog.Name(option.Action), EditorVisualTheme.Text);
                description = Label("RecoveryDescription_" + option.Action, option.Description, EditorVisualTheme.MutedText);
                notice = Label("RecoveryNotice_" + option.Action, RecoveryMaintenanceCatalog.Notice(option.Action), EditorVisualTheme.NoticeText);
                unavailable = Label("RecoveryUnavailable_" + option.Action, option.UnavailableReason, EditorVisualTheme.NoticeText);
                unavailable.BackColor = EditorVisualTheme.NoticeBack;
                unavailable.Padding = new Padding(8, 5, 8, 5);
                preview = new ModernButton { Name = "PreviewRecovery_" + option.Action,
                    Text = option.Action == RecoveryMaintenanceAction.RecoverInterruptedOperation ? RecoveryMaintenanceCatalog.InterruptedButton : RecoveryMaintenanceCatalog.PreviewButton,
                    Enabled = option.CanPreview, TabIndex = 0, AccessibleName = RecoveryMaintenanceCatalog.Name(option.Action) + "，查看预览" };
                preview.Click += delegate { if (preview.Enabled && PreviewRequested != null) PreviewRequested(this, EventArgs.Empty); };
                Controls.AddRange(new Control[] { title, description, notice, unavailable, preview });
                Height = 90;
                UpdateTitleFont();
            }
            private static Label Label(string name, string text, Color color)
            { return new Label { Name = name, Text = text, ForeColor = color, BackColor = EditorVisualTheme.CardBack, UseMnemonic = false }; }
            private void UpdateTitleFont()
            {
                if (title == null) return;
                Font previous = titleFont;
                titleFont = new Font(Font, FontStyle.Bold);
                title.Font = titleFont;
                if (previous != null) previous.Dispose();
            }
            protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); UpdateTitleFont(); ArrangeRow(); }
            protected override void OnLayout(LayoutEventArgs e) { base.OnLayout(e); ArrangeRow(); }
            protected override void Dispose(bool disposing)
            { if (disposing && titleFont != null) { titleFont.Dispose(); titleFont = null; } base.Dispose(disposing); }
            private static int Place(Label label, int x, int y, int width)
            {
                if (String.IsNullOrEmpty(label.Text)) { label.Visible = false; return y; }
                label.Visible = true;
                int height = TextRenderer.MeasureText(label.Text, label.Font,
                    new Size(Math.Max(1, width - label.Padding.Horizontal), Int32.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + label.Padding.Vertical + 2;
                label.SetBounds(x, y, width, height);
                return label.Bottom + 4;
            }
            internal void ArrangeRow()
            {
                if (arranging || title == null || ClientSize.Width < 40) return;
                arranging = true;
                try
                {
                    int gap = Math.Max(10, Font.Height * 2 / 3), inner = Math.Max(1, ClientSize.Width - gap * 2);
                    Size button = preview.GetPreferredSize(Size.Empty);
                    int minimumText = Math.Max(180, Font.Height * 14);
                    bool stacked = inner < minimumText + button.Width + gap;
                    int textWidth = stacked ? inner : inner - button.Width - gap;
                    int y = Place(title, gap, gap, textWidth);
                    y = Place(description, gap, y, textWidth);
                    y = Place(notice, gap, y, textWidth);
                    preview.SetBounds(stacked ? gap : ClientSize.Width - gap - button.Width,
                        stacked ? y : gap, button.Width, button.Height);
                    y = Math.Max(y, preview.Bottom + 4);
                    y = Place(unavailable, gap, y, inner);
                    Height = y + gap - 4;
                }
                finally { arranging = false; }
            }
        }
    }
}
