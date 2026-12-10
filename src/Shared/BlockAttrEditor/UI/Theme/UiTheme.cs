using System.Drawing;
using System.Windows.Forms;

namespace BlockAttrEditor.UI
{
    /// <summary>
    /// UI 级共用视觉主题：字体与颜色常量。
    /// 主窗体、确认框、单条编辑框共同引用，避免跨窗体复制常量
    /// （见 docs/architecture/UI-Guidelines.md 第 3 节）。
    /// </summary>
    public static class UiTheme
    {
        public static readonly Font FontHead = new Font("Microsoft YaHei", 9F, FontStyle.Bold);
        public static readonly Font FontBody = new Font("Microsoft YaHei", 9F);

        public static readonly Color TextMain = Color.FromArgb(26, 26, 26);       // #1A1A1A
        public static readonly Color TextSub = Color.FromArgb(107, 114, 128);     // #6B7280
        public static readonly Color BgBase = Color.White;                        // #FFFFFF
        public static readonly Color BgPanel = Color.FromArgb(247, 248, 250);     // #F7F8FA
        public static readonly Color BgHead = Color.FromArgb(242, 245, 248);      // #F2F5F8
        public static readonly Color Accent = Color.FromArgb(24, 95, 165);        // 主色蓝
        public static readonly Color AccentDisabled = Color.FromArgb(170, 178, 186); // 按钮禁用灰
        public static readonly Color GridLine = Color.FromArgb(214, 219, 225);    // #D6DBE1
        public static readonly Color TableBorder = Color.FromArgb(90, 105, 120);  // #5A6978
        public static readonly Color AltRow = Color.FromArgb(249, 250, 252);      // #F9FAFC

        // 语义色：错误提示、占位文字
        public static readonly Color ErrorText = Color.FromArgb(192, 52, 29);     // 行内错误
        public static readonly Color PlaceholderText = Color.FromArgb(150, 157, 165); // 单元格占位/常量灰化

        // ===== 统一间距刻度：所有窗体共用，禁止各处自己写间距数字 =====
        public const int SpaceXS = 4;              // 紧凑：文字与紧邻元素
        public const int SpaceS = 8;               // 小：同组控件之间
        public const int SpaceM = 12;              // 中：分组之间
        public const int SpaceL = 20;              // 大：区域/页边距
        public const int CtrlH = 24;               // 输入控件（文本框/下拉框）统一高
        public const int LabelH = 22;              // 字段标签统一高
        public const int CheckH = 26;              // 复选框行统一高（与文本行对齐用）
        public const int InputW = 300;             // 弹窗输入框统一宽（单条编辑框三页一致）
        public const int FieldLabelW = 92;         // 弹窗字段标签统一宽

        // ===== 全局按钮规范：主窗口与所有弹窗共用，尺寸/字体/配色完全一致 =====
        public const int BtnW = 110;               // 按钮宽（可容纳"应用到勾选行"6 字）
        public const int BtnH = 30;                // 按钮高
        public const int BtnGap = SpaceM;          // 两按钮间距（12）
        public const int BtnRightMargin = 18;      // 距容器右边缘
        public const int BtnBottomMargin = 16;     // 距容器底边

        /// <summary>
        /// 全局唯一的按钮创建入口：统一尺寸、字体、配色。
        /// primary=true 为主操作（蓝底白字 Flat），false 为普通操作（系统默认样式）。
        /// </summary>
        public static Button CreateButton(string text, bool primary)
        {
            var btn = new Button
            {
                Text = text, Size = new Size(BtnW, BtnH), Font = FontBody
            };
            if (primary)
            {
                btn.BackColor = Accent;
                btn.ForeColor = Color.White;
                btn.FlatStyle = FlatStyle.Flat;
                btn.FlatAppearance.BorderSize = 0;
            }
            return btn;
        }

        /// <summary>
        /// 把 DropDownList 下拉改成白底自绘（OwnerDrawFixed）。
        /// AutoCAD 宿主下 DropDownList 的底色由系统主题绘制，直接设 BackColor 无效；
        /// 自绘可让只读下拉与可编辑下拉（DropDown，天然白底）视觉统一，同时保留不可手打的特性。
        /// </summary>
        public static void ApplyWhiteReadOnlyStyle(ComboBox combo)
        {
            combo.DrawMode = DrawMode.OwnerDrawFixed;
            combo.DrawItem += (sender, e) =>
            {
                if (e.Index < 0 || e.Index >= combo.Items.Count) return;

                // 只有下拉真正展开时（非 ComboBoxEdit 绘制）的高亮项用系统高亮色；
                // 收起状态显示的当前项即使带 Selected 状态也要用白底，否则会出现蓝条白字。
                bool inDropDown = (e.State & DrawItemState.ComboBoxEdit) != DrawItemState.ComboBoxEdit;
                bool highlighted = inDropDown && (e.State & DrawItemState.Selected) == DrawItemState.Selected;
                Color back = highlighted ? SystemColors.Highlight : Color.White;
                Color fore = highlighted ? SystemColors.HighlightText : TextMain;

                // 只填内容区，向内缩 1px，给 ComboBox 原生边框留出位置；
                // 否则 OwnerDraw 会把边框一起刷白，用户会看到“没有边框”的下拉。
                var fill = new Rectangle(e.Bounds.X + 1, e.Bounds.Y + 1,
                                         e.Bounds.Width > 2 ? e.Bounds.Width - 2 : 0,
                                         e.Bounds.Height > 2 ? e.Bounds.Height - 2 : 0);
                using (var brush = new SolidBrush(back))
                    e.Graphics.FillRectangle(brush, fill);

                string text = combo.Items[e.Index] == null ? "" : combo.Items[e.Index].ToString();
                // 右侧留出系统箭头按钮的空间（约20px）。箭头由 ComboBox 自身绘制，
                // 不要再画一个——否则会与系统箭头并存，出现两个重叠的三角。
                var textRect = new Rectangle(e.Bounds.Left + 4, e.Bounds.Top,
                                             e.Bounds.Width - 20, e.Bounds.Height);
                TextRenderer.DrawText(e.Graphics, text, combo.Font, textRect, fore,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            };
        }

        /// <summary>
        /// 创建与 TextBox 视觉一致的"输入式按钮"：白底、1px 细边框、无立体凸起。
        /// 用于工具栏里紧挨输入框的按钮（如"查找"），消除 Button 立体边框与
        /// TextBox 细边框之间的观感高差——两者几何高度相同但视觉厚度不同。
        /// </summary>
        public static Button CreateFlatButton(string text)
        {
            return new Button
            {
                Text = text, Size = new Size(BtnW, BtnH), Font = FontBody,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.White,
                ForeColor = TextMain,
                FlatAppearance = { BorderSize = 1, BorderColor = GridLine }
            };
        }

        /// <summary>
        /// 在窗体右下角放置"确定 / 取消"两个按钮，返回确定按钮供调用方使用。
        /// 位置基于 ClientSize 计算——Height 含标题栏，若用 Height 定位会把按钮裁掉。
        /// </summary>
        public static Button AddDialogButtons(Form form, string okText, string cancelText, bool highlightOk)
        {
            int clientW = form.ClientSize.Width;
            int clientH = form.ClientSize.Height;
            int y = clientH - BtnBottomMargin - BtnH;

            var cancel = CreateButton(cancelText, false);
            cancel.DialogResult = DialogResult.Cancel;
            cancel.Location = new Point(clientW - BtnRightMargin - BtnW, y);

            var ok = CreateButton(okText, highlightOk);
            ok.DialogResult = DialogResult.OK;
            ok.Location = new Point(cancel.Left - BtnGap - BtnW, y);

            form.AcceptButton = ok;
            form.CancelButton = cancel;
            form.Controls.Add(ok);
            form.Controls.Add(cancel);
            return ok;
        }
    }
}
