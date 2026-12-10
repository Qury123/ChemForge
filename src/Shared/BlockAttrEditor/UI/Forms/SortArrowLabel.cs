using System;
using System.Drawing;
using System.Windows.Forms;

namespace BlockAttrEditor.UI.Forms
{
    /// <summary>
    /// 表头列名标签：右端显示一组图标——排序箭头（升序↑/降序↓，带柄实心箭头，
    /// 两者严格镜像对称）与筛选按钮（下拉三角）。排序箭头与筛选三角形状不同，
    /// 不混淆；有排序时才画排序箭头。图标用 GDI+ 几何绘制，不依赖 Unicode 字形。
    ///
    /// 命中区（自右向左）互不重叠：
    ///   1. 右端图标组 → 单击弹筛选菜单；
    ///   2. 图标组左侧窄条 → 双击自动列宽（光标双向箭头）；
    ///   3. 其余文字区 → 双击排序。
    /// </summary>
    public class SortArrowLabel : Label
    {
        private SortDirection _direction = SortDirection.None;
        private bool _filterActive;
        private bool _showFilter;

        public SortArrowLabel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);
        }

        /// <summary>排序方向：无 / 升序 / 降序。</summary>
        public SortDirection Direction
        {
            get { return _direction; }
            set
            {
                if (_direction == value) return;
                _direction = value;
                Invalidate();
            }
        }

        /// <summary>是否显示筛选下拉三角。</summary>
        public bool ShowFilter
        {
            get { return _showFilter; }
            set
            {
                if (_showFilter == value) return;
                _showFilter = value;
                Invalidate();
            }
        }

        /// <summary>该列是否有生效的筛选条件（生效时筛选三角用强调色）。</summary>
        public bool FilterActive
        {
            get { return _filterActive; }
            set
            {
                if (_filterActive == value) return;
                _filterActive = value;
                Invalidate();
            }
        }

        /// <summary>筛选三角颜色，由窗体按主题注入；未注入时回退到 ForeColor。</summary>
        public Color FilterColor { get; set; }
        public Color FilterActiveColor { get; set; }
        /// <summary>排序指示三角颜色（激活态），由窗体注入。</summary>
        public Color SortColor { get; set; }

        // 排序箭头：用逐行像素宽度表绘制，升/降直接正序/倒序读同一张表——
        // 像素级严格镜像。不用 FillPolygon：上下三角的光栅化规则不同，
        // 同样坐标算出的像素行数不一样（实测升序头3行、降序头4行）。
        private const int SortArrowW = 9;
        private static readonly int[] SortArrowRows =
        {
            1, 3, 5, 7, 9,         // 三角头：尖→宽，5 行，每行 +2（标准 45° 斜率）
            3, 3, 3, 3, 3, 3       // 箭杆：6 行，宽 3（头宽 1/3，标准 ↑ 比例）
        };
        private const int SortArrowH = 11;  // = SortArrowRows.Length

        // 筛选下拉三角
        private const int IconW = 9;
        private const int IconH = 6;
        private const int IconGap = 3;
        private const int IconRightPad = 5;
        private const int EdgeHitW = 6;

        /// <summary>右端图标组命中宽度（自控件右边缘向左）。</summary>
        public int FilterHitWidth
        {
            get
            {
                int w = IconRightPad + IconW;                              // 筛选三角
                if (_direction != SortDirection.None) w += IconGap + SortArrowW;  // 排序箭头
                return w + 2;
            }
        }

        /// <summary>筛选三角左边缘 x（供窗体定位下拉锚点）。</summary>
        public int FilterIconX { get { return Width - IconRightPad - IconW; } }

        /// <summary>鼠标 x 是否落在右端图标组（筛选按钮）。</summary>
        public bool IsFilterButtonHit(int x)
        {
            return _showFilter && x >= Width - FilterHitWidth && x <= Width;
        }

        /// <summary>鼠标 x 是否落在图标组左侧的列右缘分隔线区（调列宽）。</summary>
        public bool IsEdgeHit(int x)
        {
            if (_showFilter)
                return x >= Width - FilterHitWidth - EdgeHitW && x < Width - FilterHitWidth;
            return x >= Width - EdgeHitW && x <= Width;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (IsFilterButtonHit(e.X)) Cursor = Cursors.Hand;
            else if (IsEdgeHit(e.X)) Cursor = Cursors.VSplit;
            else Cursor = Cursors.Default;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            Cursor = Cursors.Default;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            using (Brush bg = new SolidBrush(BackColor))
                g.FillRectangle(bg, ClientRectangle);

            // 表头强制单行：文字区固定给右侧图标组让位。
            // 最小列宽由窗体按“单行文字完整宽度 + 图标占位”计算，不用换行/省略号兜底。
            const int iconReserve = IconRightPad + IconW + IconGap + SortArrowW + 2;
            int textW = Width - Padding.Left - Padding.Right - iconReserve;
            if (textW > 0 && !string.IsNullOrEmpty(Text))
            {
                Rectangle textRect = new Rectangle(Padding.Left, 1, textW, Height - 2);
                TextRenderer.DrawText(g, Text, Font, textRect, ForeColor,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            }

            // 非筛选列不显示筛选：右侧只为排序箭头留位置，避免出现一个不可点的三角。
            int rightLimit = Math.Max(0, Width - IconRightPad - (_showFilter ? IconW : 0));
            if (rightLimit < Padding.Left + 4) return;   // 极窄列不画图标，避免压字
            int cy = (Height - IconH) / 2;

            // 排序箭头：逐行像素绘制。升/降读同一张行宽表，一个正序、一个倒序，
            // 保证像素级严格镜像（FillPolygon 的上下三角光栅化不对称，不能用）。
            if (_direction != SortDirection.None)
            {
                int ax = rightLimit - IconGap - SortArrowW;
                int top = (Height - SortArrowH) / 2;
                Color sc = SortColor.IsEmpty ? ForeColor : SortColor;
                using (Brush sb = new SolidBrush(sc))
                {
                    for (int r = 0; r < SortArrowH; r++)
                    {
                        int idx = _direction == SortDirection.Ascending ? r : SortArrowH - 1 - r;
                        int w = SortArrowRows[idx];
                        int x = ax + (SortArrowW - w) / 2;
                        g.FillRectangle(sb, x, top + r, w, 1);
                    }
                }
            }

            // 筛选下拉三角：最右侧，与排序三角同高、同一基线；非筛选列不画。
            if (!_showFilter) return;
            Point[] ftri =
            {
                new Point(rightLimit, cy),
                new Point(rightLimit + IconW, cy),
                new Point(rightLimit + IconW / 2, cy + IconH)
            };
            Color fc = _filterActive ? FilterActiveColor : FilterColor;
            using (Brush fb = new SolidBrush(fc.IsEmpty ? ForeColor : fc))
                g.FillPolygon(fb, ftri);
        }
    }

    /// <summary>排序方向。</summary>
    public enum SortDirection
    {
        None,
        Ascending,
        Descending
    }
}
