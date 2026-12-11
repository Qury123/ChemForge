using System;
using System.Drawing;
using System.Windows.Forms;

namespace BlockAttrEditor.UI.Forms
{
    /// <summary>
    /// 表头列名标签：只负责文字，不再自己画排序箭头/筛选三角。
    /// 右侧固定留出一体化“筛选/排序”按钮的位置，按钮由 BlockEditorForm 创建，
    /// 负责绘制状态并接收点击（CAD 面板下 Button 比 Label 的点击可靠）。
    /// 命中区：右侧按钮归按钮；按钮左侧 6px 为列宽拖拽区；其余为表头文字区。
    /// </summary>
    public class SortArrowLabel : Label
    {
        /// <summary>右侧一体化方形按钮占用的逻辑宽度（20×20，表头高 24 不超出）。</summary>
        public const int IconAreaWidth = 20;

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
                InvalidateState();
            }
        }

        /// <summary>是否启用筛选/排序按钮（所有属性列都启用）。</summary>
        public bool ShowFilter
        {
            get { return _showFilter; }
            set
            {
                if (_showFilter == value) return;
                _showFilter = value;
                InvalidateState();
            }
        }

        /// <summary>该列是否有生效的筛选条件（生效时漏斗用强调色/实心）。</summary>
        public bool FilterActive
        {
            get { return _filterActive; }
            set
            {
                if (_filterActive == value) return;
                _filterActive = value;
                InvalidateState();
            }
        }

        /// <summary>兼容旧调用：按钮颜色由按钮自己按主题绘制。</summary>
        public Color FilterColor { get; set; }
        public Color FilterActiveColor { get; set; }
        public Color SortColor { get; set; }

        /// <summary>右侧一体化按钮左边缘 x（供窗体定位下拉锚点）。</summary>
        public int FilterIconX
        {
            get { return Math.Max(0, Width - IconAreaWidth - 2); }
        }

        /// <summary>鼠标 x 是否落在按钮左侧的列右缘分隔线区（调列宽）。</summary>
        public bool IsEdgeHit(int x)
        {
            int edge = FilterIconX;
            return x >= edge - 6 && x < edge;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = IsEdgeHit(e.X) ? Cursors.VSplit : Cursors.Default;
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

            // 文字区给右侧 20px 方形按钮让位；表头仍强制单行，不换行、不省略。
            int textW = Width - Padding.Left - Padding.Right - IconAreaWidth - 4;
            if (textW <= 0 || string.IsNullOrEmpty(Text)) return;

            Rectangle textRect = new Rectangle(Padding.Left, 1, textW, Height - 2);
            TextRenderer.DrawText(g, Text, Font, textRect, ForeColor,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        }

        /// <summary>状态变化时连子按钮一起重绘，否则按钮还停在旧图标。</summary>
        private void InvalidateState()
        {
            Invalidate();
            for (int i = 0; i < Controls.Count; i++)
                Controls[i].Invalidate();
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
