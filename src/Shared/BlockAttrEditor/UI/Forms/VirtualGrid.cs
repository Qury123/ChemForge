using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BlockAttrEditor.UI.Forms
{
    /// <summary>
    /// 虚拟绘制表格：只绘制视口内可见的行，控件数量恒定为 1 个，
    /// 与数据行数无关。解决传统"每行每格一个控件"在 AutoCAD 宿主下
    /// 上千行会卡死/崩溃的问题。
    ///
    /// 交互（命中检测全部用鼠标坐标数学计算，不依赖子控件）：
    ///   - 单击勾选框 / 表头全选框
    ///   - 双击单元格 → 编辑
    ///   - 双击表头列名 → 排序；双击列名右缘/边框 → 自动列宽
    ///   - 鼠标滚轮 → 滚动
    /// </summary>
    public class VirtualGrid : Control
    {
        // ===== 视觉与几何常量（由窗体注入）=====
        public int RowHeight { get; set; }
        public int CheckWidth { get; set; }
        public IList<int> ColWidths { get; set; }
        public IList<string> Columns { get; set; }
        public IList<VirtualRow> Rows { get; set; }

        public Color LineColor { get; set; }
        public Color ActiveCellColor { get; set; }   // 活动单元格焦点框颜色，由窗体按主题注入
        public Color BorderColor { get; set; }
        public Color RowBack { get; set; }
        public Color AltRowBack { get; set; }
        public Color TextColor { get; set; }
        public Color MutedTextColor { get; set; }   // 空值/缺失/常量占位文字（浅灰）
        public Font BodyFont { get; set; }
        public Font MutedFont { get; set; }         // 缺失/常量占位文字（斜体）

        /// <summary>勾选框样式来源：直接取表头原生 CheckBox 的绘制结果，保证与 CAD 当前主题一致。</summary>
        public CheckBox CheckGlyphTemplate { get; set; }
        private Bitmap _glyphChecked;
        private Bitmap _glyphUnchecked;

        private const int CheckBoxSize = 14;
        private const int CheckBoxX = 8;

        // 滚动偏移：垂直（行）、水平（属性列）
        private int _scrollY;
        private int _scrollX;

        /// <summary>水平滚动偏移（像素），由窗体滚动条驱动。</summary>
        public int ScrollX
        {
            get { return _scrollX; }
            set
            {
                int max = Math.Max(0, TableWidth - Width);
                int v = Math.Max(0, Math.Min(value, max));
                if (v == _scrollX) return;
                _scrollX = v;
                Invalidate();
            }
        }

        /// <summary>内容总宽超出可视宽度的部分（水平滚动条最大值）。</summary>
        public int HorizontalScrollMax { get { return Math.Max(0, TableWidth - Width); } }

        /// <summary>垂直滚动偏移（像素），由窗体滚动条或滚轮驱动。</summary>
        public int ScrollY
        {
            get { return _scrollY; }
            set
            {
                int max = Math.Max(0, DataHeight - ViewHeight);
                int v = Math.Max(0, Math.Min(value, max));
                if (v == _scrollY) return;
                _scrollY = v;
                Invalidate();
            }
        }

        /// <summary>内容总高超出可视高度的部分（垂直滚动条最大值）。</summary>
        public int VerticalScrollMax { get { return Math.Max(0, DataHeight - ViewHeight); } }

        // 活动单元格（Excel 式）：单击选中、双击编辑，与勾选状态相互独立
        private int _activeRow = -1;
        private int _activeCol = -1;

        /// <summary>当前活动单元格；无选中时返回 false。</summary>
        public bool GetActiveCell(out int row, out int col)
        {
            row = _activeRow;
            col = _activeCol;
            return row >= 0 && col >= 0;
        }

        /// <summary>设置活动单元格（夹紧到有效范围）。</summary>
        public void SetActiveCell(int row, int col)
        {
            if (row == _activeRow && col == _activeCol) return;
            _activeRow = row;
            _activeCol = col;
            Invalidate();
        }

        /// <summary>
        /// 活动单元格在控件客户区中的矩形，供窗体叠加行内编辑框。
        /// 返回 false 表示当前没有有效活动单元格。
        /// </summary>
        public bool GetActiveCellRect(out Rectangle rect)
        {
            rect = Rectangle.Empty;
            if (_activeRow < 0 || _activeCol < 0 || Rows == null || ColWidths == null) return false;
            if (_activeRow >= Rows.Count || _activeCol >= ColWidths.Count) return false;
            int maxScroll = Math.Max(0, DataHeight - Height);
            int sy = Math.Max(0, Math.Min(_scrollY, maxScroll));
            int first = sy / RowHeight;
            int y = -(sy % RowHeight) + (_activeRow - first) * RowHeight;
            int x = ColumnX(_activeCol) - _scrollX;
            rect = new Rectangle(x, y, ColWidths[_activeCol], RowHeight);
            return true;
        }

        // 事件（供窗体处理业务逻辑）
        public event Action<int, bool> RowCheckToggled;          // 行索引, 新选中状态
        public event Action<int, int> CellClicked;               // 单击数据单元格（非勾选框）：设为活动格
        public event Action<int, int> CellDoubleClicked;         // 数据行索引, 列索引
        public event Action HorizontalScrollChanged;             // 水平滚动条需同步
        public event Action VerticalScrollChanged;               // 垂直滚动条需同步

        public VirtualGrid()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     // 自定义 Control 默认不发双击事件，必须显式开启，否则 OnMouseDoubleClick
                     // 永不触发，双击单元格编辑/表头排序全部失效（表现：双击没反应）。
                     ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, true);
            _scrollY = 0;
        }

        private int TableWidth
        {
            get
            {
                int w = CheckWidth;
                if (ColWidths != null)
                    for (int i = 0; i < ColWidths.Count; i++) w += ColWidths[i];
                return w;
            }
        }

        private int DataHeight
        {
            get { return Rows == null ? 0 : Rows.Count * RowHeight; }
        }

        /// <summary>第 c 列的左边缘 x。</summary>
        private int ColumnX(int c)
        {
            int x = CheckWidth;
            for (int i = 0; i < c && ColWidths != null && i < ColWidths.Count; i++) x += ColWidths[i];
            return x;
        }

        /// <summary>数据区可视高度（扣掉表头）。</summary>
        private int ViewHeight { get { return Height; } }

        /// <summary>确保滚动偏移在合法范围内。</summary>
        private void ClampScroll()
        {
            int max = Math.Max(0, DataHeight - ViewHeight);
            if (_scrollY < 0) _scrollY = 0;
            if (_scrollY > max) _scrollY = max;
        }

        /// <summary>只重置纵向滚动到顶部（排序/筛选时用，横向位置保持不变）。</summary>
        public void ResetVerticalScroll()
        {
            _scrollY = 0;
            Invalidate();
        }

        /// <summary>只重置横向滚动到最左（整表重载时用）。</summary>
        public void ResetHorizontalScroll()
        {
            _scrollX = 0;
            Invalidate();
        }

protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.Clear(RowBack);
            if (Rows == null || Columns == null || ColWidths == null) return;

            using (Pen pen = new Pen(LineColor, 1))
            {
                // ===== 数据区（只画可见行；表头由外部普通控件承担，宿主下更可靠）=====
                int viewH = Height;
                if (viewH <= 0) return;
                int maxScroll = Math.Max(0, DataHeight - viewH);
                if (_scrollY > maxScroll) _scrollY = maxScroll;
                if (_scrollY < 0) _scrollY = 0;

                int first = _scrollY / RowHeight;
                int visible = viewH / RowHeight + 2;   // 多画1行避免边缘空白
                int last = Math.Min(Rows.Count, first + visible);
                int y0 = -(_scrollY % RowHeight);
                Rectangle activeRect = Rectangle.Empty;   // 活动单元格焦点框，最后绘制

                // 可视列范围（水平滚动 + 只画可见列，列多时也高效）
                int colFirst = 0, colLast = Columns.Count - 1;
                for (int c = 0; c < ColWidths.Count; c++)
                {
                    if (ColumnX(c) + ColWidths[c] - _scrollX < CheckWidth) colFirst = c + 1;
                    if (ColumnX(c) - _scrollX < Width) colLast = c;
                }

                // 数据区裁剪：勾选列是冻结列，水平滚动时首列文字不允许滑进它的范围，
                // 否则会盖住勾选框（表现：文字与方框重叠）。
                Rectangle dataClip = new Rectangle(CheckWidth, 0,
                    Math.Max(0, Width - CheckWidth), Height);

                for (int r = first; r < last; r++)
                {
                    int y = y0 + (r - first) * RowHeight;
                    var row = Rows[r];

                    // 背景铺满可视区（Width 而非内容宽）
                    if (row.Selected)
                    {
                        using (Brush sel = new SolidBrush(Color.FromArgb(232, 242, 252)))
                            g.FillRectangle(sel, 0, y, Width, RowHeight);
                    }
                    else if ((r & 1) == 1 && AltRowBack != RowBack)
                    {
                        using (Brush alt = new SolidBrush(AltRowBack))
                            g.FillRectangle(alt, 0, y, Width, RowHeight);
                    }

                    // 勾选列冻结：不随水平滚动。与表头全选框一样用系统主题绘制，风格一致
                    DrawCheckBox(g, y, row.Selected);
                    pen.Color = LineColor;

                    // 数据列文字：x 减去水平偏移；按单元格状态区分显示
                    g.SetClip(dataClip);
                    for (int c = colFirst; c <= colLast && c < row.Values.Length; c++)
                    {
                        int x = ColumnX(c) - _scrollX + 3;
                        // Excel 式：活动格先铺浅蓝底，再画文字（文字在上不被盖住）
                        if (r == _activeRow && c == _activeCol)
                        {
                            using (Brush ab = new SolidBrush(Color.FromArgb(232, 242, 252)))
                                g.FillRectangle(ab, x - 3, y, ColWidths[c], RowHeight);
                        }
                        CellState state = row.States != null && c < row.States.Length
                            ? row.States[c] : CellState.Normal;
                        string text;
                        Font font = BodyFont;
                        Color fc;
                        if (state == CellState.Missing)
                        {
                            text = "无此属性";
                            fc = MutedTextColor;
                            font = MutedFont;
                        }
                        else if (state == CellState.EmptyValue)
                        {
                            // 值为空就留白：不往单元格里写任何说明文字
                            text = "";
                            fc = MutedTextColor;
                        }
                        else if (state == CellState.Constant)
                        {
                            // 常量：值以浅灰斜体显示，表示只读；双击时另有状态栏说明
                            text = row.Values[c] ?? "";
                            fc = MutedTextColor;
                            font = MutedFont;
                        }
                        else if (state == CellState.Pending)
                        {
                            // 待提交草稿：蓝色，与"已写图"的黑色/属性颜色区分；
                            // 空值显示占位符，否则蓝字看上去像没有修改。
                            text = string.IsNullOrEmpty(row.Values[c]) ? "（空）" : row.Values[c];
                            fc = ActiveCellColor;
                        }
                        else
                        {
                            text = row.Values[c] ?? "";
                            fc = row.ColorIndices != null && c < row.ColorIndices.Length
                                ? ColorForIndex(row.ColorIndices[c]) : TextColor;
                        }
                        // Excel 行为：单元格内文字只在本格边界内显示，不压到右侧相邻列。
                        // 编辑时由 TextBox 临时越界显示完整内容，提交后回到这里的裁剪。
                        GraphicsState textState = g.Save();
                        try
                        {
                            g.SetClip(new Rectangle(x - 3, y, ColWidths[c], RowHeight),
                                CombineMode.Intersect);
                            using (Brush cb = new SolidBrush(fc))
                                g.DrawString(text, font, cb, x, y + 4);
                        }
                        finally
                        {
                            g.Restore(textState);
                        }

                        // 焦点框不能在这里画：随后横竖表格线会覆盖它（1px 框被 1px 线完全盖住，
                        // 表现就是"单击后没有任何高亮"）。记录位置，所有线画完后最后绘制。
                        if (r == _activeRow && c == _activeCol)
                            activeRect = new Rectangle(x - 3, y, ColWidths[c], RowHeight);
                    }
                    g.ResetClip();

                    g.DrawLine(pen, 0, y + RowHeight - 1, Width, y + RowHeight - 1);
                }

                // 内部竖线：只画到数据实际结束处；数据列竖线随水平滚动，勾选列分隔线固定
                int dataEnd = Math.Min(Height, (Rows.Count - first) * RowHeight + y0);
                if (dataEnd < 0) dataEnd = 0;
                int right = Width - 1;
                g.DrawLine(pen, CheckWidth, 0, CheckWidth, dataEnd);
                for (int c = colFirst; c <= colLast; c++)
                {
                    int x = ColumnX(c) + ColWidths[c] - _scrollX;
                    if (x > CheckWidth && x < Width)
                        g.DrawLine(pen, x, 0, x, dataEnd);
                }

                // 外边框：左、右、下（顶边由表头负责），围成可视区完整表格
                using (Pen border = new Pen(BorderColor, 1))
                {
                    g.DrawLine(border, 0, 0, 0, Height - 1);
                    g.DrawLine(border, right, 0, right, Height - 1);
                    g.DrawLine(border, 0, Height - 1, right, Height - 1);
                }

                // Excel 式选中：浅蓝底 + 2px 主色粗框，最后绘制不被表格线覆盖。
                // 四条边用 FillRectangle 画（不用 Pen），宽度精确 2px、四边绝对均匀。
                if (!activeRect.IsEmpty)
                {
                    using (Brush edge = new SolidBrush(ActiveCellColor))
                    {
                        g.FillRectangle(edge, activeRect.Left, activeRect.Top, activeRect.Width, 2);            // 上
                        g.FillRectangle(edge, activeRect.Left, activeRect.Bottom - 2, activeRect.Width, 2);     // 下
                        g.FillRectangle(edge, activeRect.Left, activeRect.Top, 2, activeRect.Height);           // 左
                        g.FillRectangle(edge, activeRect.Right - 2, activeRect.Top, 2, activeRect.Height);      // 右
                    }
                }
            }
        }

        /// <summary>
        /// 首次绘制时从表头原生 CheckBox 抄出勾选/未勾选两种字形（去掉背景），
        /// 之后每行只 DrawImage。这样无论 CAD 用经典主题还是视觉样式，
        /// 行勾选框都与表头完全同一套方框和对勾，不靠猜颜色。
        /// </summary>
        private void EnsureGlyphs()
        {
            if (_glyphChecked != null) return;
            try
            {
                int w = CheckGlyphTemplate != null && CheckGlyphTemplate.Width > 8 ? CheckGlyphTemplate.Width : 16;
                int h = CheckGlyphTemplate != null && CheckGlyphTemplate.Height > 8 ? CheckGlyphTemplate.Height : 18;
                using (var probe = new CheckBox
                {
                    Text = "",
                    Size = new Size(w, h),
                    FlatStyle = FlatStyle.System,
                    Appearance = Appearance.Normal,
                    BackColor = CheckGlyphTemplate != null ? CheckGlyphTemplate.BackColor : SystemColors.Control,
                    ThreeState = false,
                    CheckState = CheckState.Checked
                })
                {
                    _glyphChecked = RenderGlyph(probe, w, h);
                    probe.CheckState = CheckState.Unchecked;
                    _glyphUnchecked = RenderGlyph(probe, w, h);
                }
            }
            catch (System.Exception)
            {
                _glyphChecked = null;
                _glyphUnchecked = null;
            }
        }

        private static Bitmap RenderGlyph(CheckBox box, int w, int h)
        {
            var bmp = new Bitmap(w, h);
            box.DrawToBitmap(bmp, new Rectangle(0, 0, w, h));
            bmp.MakeTransparent(bmp.GetPixel(0, 0));   // 去掉控件底色，只留原生方框/对勾
            return bmp;
        }

        private void DrawCheckBox(Graphics g, int rowY, bool checkedState)
        {
            EnsureGlyphs();
            Bitmap glyph = checkedState ? _glyphChecked : _glyphUnchecked;
            if (glyph != null)
            {
                int gx = (CheckWidth - glyph.Width) / 2;
                int gy = rowY + (RowHeight - glyph.Height) / 2;
                g.DrawImage(glyph, gx, gy);
                return;
            }

            // 抄取失败时的兜底：深灰空框 / 深灰对勾（经典主题样式）
            const int box = 13;
            int x = (CheckWidth - box) / 2;
            int y = rowY + (RowHeight - box) / 2;
            using (Pen pen = new Pen(Color.FromArgb(51, 51, 51), 1))
            {
                g.DrawRectangle(pen, x + 0.5f, y + 0.5f, box - 1, box - 1);
                if (checkedState)
                {
                    g.DrawLine(pen, x + 3, y + 6, x + 5, y + 9);
                    g.DrawLine(pen, x + 5, y + 9, x + 10, y + 3);
                }
            }
        }

        private static Color ColorForIndex(int idx)
        {
            switch (idx)
            {
                case 1: return Color.FromArgb(192, 0, 0);
                case 2: return Color.FromArgb(180, 160, 0);
                case 3: return Color.FromArgb(0, 128, 0);
                case 4: return Color.FromArgb(0, 128, 128);
                case 5: return Color.FromArgb(0, 0, 192);
                case 6: return Color.FromArgb(150, 0, 150);
                case 7: return Color.FromArgb(80, 80, 80);
                default: return Color.FromArgb(26, 26, 26);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            if ((ModifierKeys & Keys.Shift) != 0 && HorizontalScrollMax > 0)
            {
                // Shift + 滚轮：水平滚动，并通知窗体同步滚动条
                int old = _scrollX;
                ScrollX = _scrollX - e.Delta;
                if (_scrollX != old && HorizontalScrollChanged != null) HorizontalScrollChanged();
            }
            else
            {
                int old = _scrollY;
                _scrollY -= e.Delta;
                ClampScroll();
                if (_scrollY != old && VerticalScrollChanged != null) VerticalScrollChanged();
                Invalidate();
            }
        }

        /// <summary>由鼠标 y 求数据行索引（考虑当前滚动），越界返回 -1。</summary>
        private int HitTestRow(int y)
        {
            int maxScroll = Math.Max(0, DataHeight - ViewHeight);
            int sy = Math.Min(_scrollY, maxScroll);
            int first = sy / RowHeight;
            int y0 = -(sy % RowHeight);
            int r = first + (y - y0) / RowHeight;
            if (r < 0 || r >= Rows.Count) return -1;
            return r;
        }

        /// <summary>由鼠标屏幕 x 求属性列索引（换算水平偏移）；落在冻结勾选列返回 -1。</summary>
        private int HitTestColumn(int screenX)
        {
            if (screenX < CheckWidth || ColWidths == null) return -1;
            int contentX = screenX + _scrollX;
            int acc = CheckWidth;
            for (int c = 0; c < ColWidths.Count; c++)
            {
                acc += ColWidths[c];
                if (contentX < acc) return c;
            }
            return -1;
        }

        /// <summary>
        /// 鼠标按下即处理单击（选中/勾选），不等抬起后合成的 <c>OnMouseClick</c>。
        ///
        /// 原因：双击进入编辑后，编辑框正好盖住原单元格，同一次双击的第二个
        /// <c>WM_LBUTTONUP</c> 会投递给编辑框而不是本控件。旧实现靠"吞掉双击后
        /// 那一次 UP"来避免重复 Click，标记因此永远清不掉，结果下一次单击的第一下
        /// 被吃掉——用户必须点两下才能换格。Excel 是按下即选中，这里对齐该行为。
        ///
        /// 双击识别不能只依赖 <c>WM_LBUTTONDBLCLK</c>：WinForms 自绘控件的窗口类
        /// 没有 <c>CS_DBLCLKS</c>，系统不会把第二次按下翻译成双击消息（实测
        /// .NET Framework 4.8 + AutoCAD 2022：真实双击只来两个 WM_LBUTTONDOWN）。
        /// 因此按"两次按下 + 时间/距离阈值"自行判定，两条路径都能触发。
        /// </summary>
        protected override void WndProc(ref Message m)
        {
            const int WmMouseDown = 0x0201;        // WM_LBUTTONDOWN
            const int WmMouseDoubleClick = 0x0203; // WM_LBUTTONDBLCLK

            if (m.Msg != WmMouseDown && m.Msg != WmMouseDoubleClick)
            {
                base.WndProc(ref m);
                return;
            }

            int x = unchecked((short)(long)m.LParam);
            int y = unchecked((short)((long)m.LParam >> 16));
            bool isDouble = m.Msg == WmMouseDoubleClick;
            if (m.Msg == WmMouseDown && _lastDownTick != 0)
            {
                int dt = unchecked(Environment.TickCount - _lastDownTick);
                System.Drawing.Size sz = SystemInformation.DoubleClickSize;
                if (dt >= 0 && dt <= SystemInformation.DoubleClickTime
                    && Math.Abs(x - _lastDownPoint.X) <= sz.Width / 2
                    && Math.Abs(y - _lastDownPoint.Y) <= sz.Height / 2)
                    isDouble = true;
            }
            _lastDownTick = m.Msg == WmMouseDown ? Environment.TickCount : 0;
            _lastDownPoint = new System.Drawing.Point(x, y);

            if (isDouble)
            {
                // 第二次按下：只开编辑，不再切换勾选，也不让基类再合成一次点击
                _lastDownTick = 0;
                int drow = HitTestRow(y);
                int dcol = HitTestColumn(x);
                if (drow >= 0 && dcol >= 0)
                {
                    SetActiveCell(drow, dcol);
                    if (CellDoubleClicked != null) CellDoubleClicked(drow, dcol);
                }
                return;
            }

            int row = HitTestRow(y);
            // 数据行勾选框：按下即切换
            if (x >= CheckBoxX - 2 && x <= CheckBoxX + CheckBoxSize + 2)
            {
                if (row >= 0 && RowCheckToggled != null)
                    RowCheckToggled(row, !Rows[row].Selected);
                base.WndProc(ref m);   // 只是让基类处理焦点
                return;
            }
            // 数据区：按下即设为活动单元格（Excel 式），不触发任何图纸动作
            int col = HitTestColumn(x);
            if (row >= 0 && col >= 0)
            {
                SetActiveCell(row, col);
                if (CellClicked != null) CellClicked(row, col);
            }
            base.WndProc(ref m);
        }

        private int _lastDownTick;
        private System.Drawing.Point _lastDownPoint;
    }

    /// <summary>单元格显示状态：正常值 / 空值 / 属性不存在 / 常量不可改。</summary>
    public enum CellState
    {
        Normal,
        EmptyValue,
        Missing,
        Constant,
        Pending   // 已编辑、尚未提交到图纸（蓝色）
    }

    /// <summary>虚拟表格的一行数据（与 BlockSnapshot 解耦的显示数据）。</summary>
    public class VirtualRow
    {
        public object Tag;                 // 携带业务对象（如 BlockSnapshot）
        public string[] Values;            // 各列显示文本
        public int[] ColorIndices;         // 各列文字颜色索引
        public CellState[] States;         // 各列显示状态（与 Values 平行）
        public bool Selected;              // 勾选状态
    }
}
