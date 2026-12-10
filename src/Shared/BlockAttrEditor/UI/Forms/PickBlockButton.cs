using System;
using System.Drawing;
using System.Windows.Forms;

namespace BlockAttrEditor.UI.Forms
{
    /// <summary>
    /// 块类型下拉右侧的"拾取块"图标按钮：准星图标（十字+圆圈），
    /// 点击后进入拾取状态等待用户在图纸上点块。图标用 GDI+ 绘制，
    /// 不依赖 Unicode 字形（AutoCAD 宿主渲染不出来）。
    /// 配色统一走 UiTheme，hover/拾取中给视觉反馈。
    /// </summary>
    public class PickBlockButton : Button
    {
        private bool _hover;
        private bool _picking;
        private readonly ToolTip _tip;

        public PickBlockButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            Size = new Size(30, UiTheme.CtrlH);

            // 图标按钮没有文字，靠 hover 提示说明用途（评审 4.6）
            _tip = new ToolTip();
            _tip.SetToolTip(this, "从图纸点选块类型");
        }

        /// <summary>是否处于"等待用户在图纸上点块"的状态。</summary>
        public bool Picking
        {
            get { return _picking; }
            set
            {
                if (_picking == value) return;
                _picking = value;
                Invalidate();
            }
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _tip != null) _tip.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // 不使用 base.OnPaint：系统按钮外观在宿主下与本控件配色不一致
            Graphics g = e.Graphics;
            Color bg = _picking ? UiTheme.Accent
                       : _hover ? UiTheme.BgHead
                       : UiTheme.BgBase;
            Color border = _picking ? UiTheme.Accent
                          : _hover ? UiTheme.Accent
                          : UiTheme.GridLine;
            Color ink = _picking ? Color.White : UiTheme.Accent;

            using (SolidBrush back = new SolidBrush(bg))
                g.FillRectangle(back, 0, 0, Width - 1, Height - 1);
            using (Pen bp = new Pen(border))
                g.DrawRectangle(bp, 0, 0, Width - 1, Height - 1);

            int cx = Width / 2;
            int cy = Height / 2;
            using (Pen p = new Pen(ink, 1))
            {
                g.DrawEllipse(p, cx - 5, cy - 5, 10, 10);
                g.DrawLine(p, cx, cy - 9, cx, cy - 6);
                g.DrawLine(p, cx, cy + 6, cx, cy + 9);
                g.DrawLine(p, cx - 9, cy, cx - 6, cy);
                g.DrawLine(p, cx + 6, cy, cx + 9, cy);
            }
        }
    }
}
