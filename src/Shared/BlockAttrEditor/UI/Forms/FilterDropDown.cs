using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace BlockAttrEditor.UI.Forms
{
    /// <summary>
    /// 列筛选下拉菜单，仿 Excel 的"按值筛选"面板：
    /// 顶部升序/降序按钮 → 搜索框（实时过滤）→ 复选列表（首项"全选"）→ 底部确定/取消。
    /// 排序按钮只排序、不提交筛选勾选。
    /// 不承载业务规则，只返回用户勾选的值集合。
    ///
    /// 用 CheckedListBox/TextBox 基础控件而非 ContextMenuStrip/ToolStrip（宿主下有渲染风险）；
    /// 无边框、显示在表头下方，点击外部或 Esc 等同取消。
    /// </summary>
    public class FilterDropDown : Form
    {
        private const int MenuWidth = 240;
        private const int ListRowH = 16;
        // 列表高度固定：面板恒为同一尺寸的长方形，不随列内不同值数量变化。
        // 值少于此行数时留白，多于时滚动。
        private const int FixedVisibleRows = 8;
        private const int MarginX = UiTheme.SpaceS;
        private const int TopPad = UiTheme.SpaceS;

        private const string SelectAllText = "（全选）";
        private const string BlankText = "（空白）";
        private const int EM_SETCUEBANNER = 0x1501;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        private readonly TextBox _search;
        private readonly Panel _listFrame;
        private readonly CheckBox _selectAll;
        private readonly CheckedListBox _list;
        private readonly CheckBox _addToFilter;
        private readonly bool _hasExistingFilter;
        private readonly int _selectH;
        private readonly int _addH;
        private readonly int _listH;
        private Button _ok;
        private Button _cancel;
        private Label _noMatch;
        private Point _anchor;
        private readonly List<string> _values = new List<string>();      // 全部真实值（含空串）
        private readonly List<string> _shown = new List<string>();       // 当前显示项对应的真实值
        private readonly HashSet<string> _checked = new HashSet<string>(StringComparer.Ordinal);
        private readonly OutsideClickFilter _filter;
        private bool _populating;
        private bool _syncingItems;
        private bool _closing;
        private DateTime _shownAt;

        /// <summary>勾选“将当前所选内容添加到筛选器”时，调用方应把结果与已有条件求并集。</summary>
        public bool AddToExistingFilter
        {
            get { return _hasExistingFilter && _addToFilter.Checked; }
        }

        /// <summary>用户点击了浮层顶部的“升序/降序”按钮。为 true 时调用方只排序，
        /// 不提交筛选勾选（避免排序顺带清空勾选或改变筛选条件）。</summary>
        public bool SortRequested { get; private set; }

        /// <summary>SortRequested=true 时有效：true=升序，false=降序。</summary>
        public bool SortAscending { get; private set; }

        /// <summary>用户勾选的真实值（空串表示空白项）。搜索词本身也是筛选条件：
        /// 搜索时只返回“勾选且匹配关键字”的值，和 Excel/WPS 一致。</summary>
        public IList<string> SelectedValues
        {
            get
            {
                string keyword = (_search.Text ?? "").Trim();
                if (keyword.Length == 0) return new List<string>(_checked);
                var result = new List<string>();
                foreach (string value in _checked)
                {
                    string text = value.Length == 0 ? BlankText : value;
                    if (text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                        result.Add(value);
                }
                return result;
            }
        }

        /// <summary>
        /// values：去重后的真实值（可能含空串）；checkedValues：当前已勾选的真实值。
        /// anchor：表头倒三角的屏幕坐标，菜单显示在其下方，超出工作区时自动翻转。
        /// columnName：当前筛选的列名；matchedRows：按现有条件命中的行数，显示在顶部标题。
        /// </summary>
        public FilterDropDown(IList<string> values, ICollection<string> checkedValues, Point anchor,
                              string columnName, int matchedRows)
        {
            Text = "筛选";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;   // CAD 停靠面板是 topmost，筛选浮层必须在其上，否则会被盖住
            Font = UiTheme.FontBody;
            BackColor = UiTheme.BgBase;

            if (values != null)
                foreach (string value in values) _values.Add(value ?? string.Empty);
            if (checkedValues != null)
                foreach (string value in checkedValues) _checked.Add(value ?? string.Empty);
            // 没有条件时默认全选（与新打开 Excel 筛选一致）
            if (checkedValues == null)
                foreach (string value in _values) _checked.Add(value);

            _listH = FixedVisibleRows * ListRowH + 2;
            // 顶部排序按钮：升序/降序各占一半宽度，搜索框和列表整体下移。
            // 排序按钮只排序，不提交筛选勾选；由 OpenFilter 读取 SortRequested 处理。
            int sortY = TopPad;
            int sortH = UiTheme.BtnH;
            int searchY = sortY + sortH + UiTheme.SpaceXS;
            int listY = searchY + UiTheme.CtrlH + UiTheme.SpaceXS;
            // 与列表项同高：列表 ItemHeight=ListRowH，两个复选框行也必须是 ListRowH，
            // 否则“（全选）/添加到筛选器”和下面每一行会出现 26px 对 16px 的错位。
            _selectH = ListRowH;
            _addH = ListRowH;
            // 列表、“全选”和“添加到筛选器”共用同一个外框；后两者在框内顶部，
            // 顺序与 Excel/WPS 一致：“（全选）”在上，“将当前所选内容添加到筛选器”紧随其下。
            // “添加到筛选器”是否显示由搜索词和命中数动态决定，见 UpdateAddToFilterVisibility。
            int frameH = _selectH + _addH + _listH;
            int btnY = listY + frameH + UiTheme.SpaceS;
            int clientH = btnY + UiTheme.BtnH + UiTheme.SpaceS + 1;
            ClientSize = new Size(MenuWidth, clientH);
            _hasExistingFilter = checkedValues != null;

            // 搜索框：Excel 2013+ 的筛选面板都有，输入即时过滤列表。
            // 占位文字用 Windows 原生 cue banner（EM_SETCUEBANNER），不要塞进 Text：
            // 宿主把焦点自动给搜索框时，GotFocus 清空占位会表现为“文字闪一下消失”。
            _search = new TextBox
            {
                Location = new Point(MarginX, searchY),
                Size = new Size(MenuWidth - 2 * MarginX, UiTheme.CtrlH),
                Font = UiTheme.FontBody,
                ForeColor = UiTheme.TextMain,
                BackColor = UiTheme.BgBase,
                BorderStyle = BorderStyle.FixedSingle,
                Text = ""
            };
            _search.TextChanged += (s, e) => PopulateList(true);
            _search.HandleCreated += (s, e) => SetSearchCueBanner();
            Controls.Add(_search);

            // 列表外框：列表本身去边框，由外层 Panel 统一画一个边框；
            // “全选”和“添加到筛选器”都放在这个框内，顺序与 Excel/WPS 一致。
            _listFrame = new Panel
            {
                Location = new Point(MarginX, listY),
                Size = new Size(MenuWidth - 2 * MarginX, frameH),
                BackColor = UiTheme.BgBase,
                BorderStyle = BorderStyle.FixedSingle
            };
            Controls.Add(_listFrame);

            _selectAll = new CheckBox
            {
                Text = SelectAllText,
                AutoSize = false,
                Location = new Point(1, 0),
                Size = new Size(MenuWidth - 2 * MarginX - 2, _selectH),
                Font = UiTheme.FontBody,
                ForeColor = UiTheme.TextMain,
                BackColor = UiTheme.BgBase
            };
            _selectAll.CheckedChanged += SelectAll_CheckedChanged;
            _listFrame.Controls.Add(_selectAll);

            _addToFilter = new CheckBox
            {
                Text = "将当前所选内容添加到筛选器",
                AutoSize = false,
                Location = new Point(1, _selectH),
                Size = new Size(MenuWidth - 2 * MarginX - 2, _addH),
                Font = UiTheme.FontBody,
                ForeColor = UiTheme.TextMain,
                BackColor = UiTheme.BgBase,
                Visible = false,   // 仅在“输入了搜索词且筛出了结果”时显示
                Checked = false
            };
            _listFrame.Controls.Add(_addToFilter);

            // 复选列表：只放真实值；“全选”已移到列表上方。
            _list = new CheckedListBox
            {
                Location = new Point(1, _selectH + _addH),
                Size = new Size(MenuWidth - 2 * MarginX - 2, _listH - 2),
                BorderStyle = BorderStyle.None,
                CheckOnClick = true,
                Font = UiTheme.FontBody,
                BackColor = UiTheme.BgBase,
                ForeColor = UiTheme.TextMain,
                IntegralHeight = false,
                ItemHeight = ListRowH
            };
            _list.ItemCheck += List_ItemCheck;
            _list.MouseWheel += List_MouseWheel;
            _listFrame.Controls.Add(_list);

            // 搜索无命中时，用 Excel 式提示盖住空白列表，而不是留一块白。
            _noMatch = new Label
            {
                Text = "无匹配项",
                TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = UiTheme.TextSub,
                BackColor = UiTheme.BgBase,
                Visible = false
            };
            _listFrame.Controls.Add(_noMatch);
            PopulateList();

            // 顶部排序按钮：仿 Excel/WPS，把排序从“双击表头”搬到可见入口。
            // 没有数据时禁用，避免点了没反应；按钮只排序，不提交筛选。
            int sortW = (MenuWidth - 2 * MarginX - UiTheme.SpaceS) / 2;
            var asc = UiTheme.CreateButton("↑ 升序", false);
            asc.Location = new Point(MarginX, sortY);
            asc.Size = new Size(sortW, sortH);
            asc.Enabled = _values.Count > 0;
            asc.Click += (s, e) => RequestSort(true);
            Controls.Add(asc);
            var desc = UiTheme.CreateButton("↓ 降序", false);
            desc.Location = new Point(MarginX + sortW + UiTheme.SpaceS, sortY);
            desc.Size = new Size(sortW, sortH);
            desc.Enabled = _values.Count > 0;
            desc.Click += (s, e) => RequestSort(false);
            Controls.Add(desc);

            // 底部两个基础按钮，居中；样式统一走 UiTheme
            int totalBtnW = UiTheme.BtnW * 2 + UiTheme.BtnGap;
            int btnX = (MenuWidth - totalBtnW) / 2;
            _ok = UiTheme.CreateButton("确定", true);
            _ok.Location = new Point(btnX, btnY);
            _ok.Click += (s, e) => { Finish(DialogResult.OK); };
            _cancel = UiTheme.CreateButton("取消", false);
            _cancel.Location = new Point(btnX + UiTheme.BtnW + UiTheme.BtnGap, btnY);
            _cancel.Click += (s, e) => { Finish(DialogResult.Cancel); };
            Controls.Add(_ok);
            Controls.Add(_cancel);
            CancelButton = _cancel;
            AcceptButton = _ok;

            _filter = new OutsideClickFilter(this);
            _anchor = anchor;
            UpdateAddToFilterVisibility();
            Location = FitToScreen(anchor, Size);
        }

        /// <summary>点“升序/降序”：只记录排序意图并关闭；筛选勾选不提交。</summary>
        private void RequestSort(bool ascending)
        {
            SortRequested = true;
            SortAscending = ascending;
            Finish(DialogResult.OK);
        }

        /// <summary>
        /// 统一关闭入口：带 _closing 标记，避免按钮/Deactivate/过滤器重复关闭时覆盖结果。
        /// </summary>
        private void Finish(DialogResult result)
        {
            if (_closing) return;
            _closing = true;
            DialogResult = result;
            Close();
        }

        /// <summary>
        /// 点菜单外部（CAD 图纸或面板）时窗体失去激活。AutoCAD 宿主下应用级消息过滤器
        /// 收不到其它窗口的鼠标消息，Deactivate 是可靠的兜底：等同"确定"，保留勾选。
        /// </summary>
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _shownAt = DateTime.UtcNow;
            // CAD 宿主下 ShowDialog 有时不会主动把焦点交给浮层；这里主动激活，
            // 否则一显示就触发 Deactivate，用户会以为“点了没反应”。
            Activate();
            BringToFront();
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (_closing || !Visible) return;
            // 显示后极短时间内失焦通常是宿主抢焦点，不是用户点了外部；
            // 先忽略，交给 OutsideClickFilter 判断真正的点击。
            if ((DateTime.UtcNow - _shownAt).TotalMilliseconds < 300) return;
            Finish(DialogResult.OK);
        }

        private void SetSearchCueBanner()
        {
            if (_search == null || !_search.IsHandleCreated) return;
            // wParam=1：控件获得焦点时仍显示提示文字。这样宿主自动把焦点给搜索框时，
            // 用户看到的是稳定的灰色“搜索值”，而不是文字被清空。
            SendMessage(_search.Handle, EM_SETCUEBANNER, (IntPtr)1, "搜索值");
        }

        /// <summary>按搜索词重建列表。selectMatches=true 时默认勾选全部匹配项
        /// （用户输入搜索词后的默认状态：全选 + “添加到筛选器”不勾选）。</summary>
        private void PopulateList(bool selectMatches = false)
        {
            _populating = true;
            try
            {
                _list.Items.Clear();
                _shown.Clear();
                if (selectMatches) _checked.Clear();

                string keyword = (_search.Text ?? "").Trim();
                foreach (string value in _values)
                {
                    string text = value.Length == 0 ? BlankText : value;
                    if (keyword.Length == 0 || text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _list.Items.Add(text);
                        _shown.Add(value);
                        if (selectMatches) _checked.Add(value);
                    }
                }
                for (int i = 0; i < _shown.Count; i++)
                    _list.SetItemChecked(i, _checked.Contains(_shown[i]));
                RefreshSelectAllState();
                UpdateAddToFilterVisibility();
            }
            finally { _populating = false; }
        }

        /// <summary>
        /// “将当前所选内容添加到筛选器”只在“输入了搜索词 + 筛出了结果 + 该列已有条件”时出现。
        /// 出现/隐藏时同步收缩列表区域和浮层高度，避免留空行；无命中时显示“无匹配项”。
        /// </summary>
        private void UpdateAddToFilterVisibility()
        {
            if (_addToFilter == null || _listFrame == null || _list == null) return;
            string keyword = (_search.Text ?? "").Trim();
            bool noMatch = keyword.Length > 0 && _shown.Count == 0;
            bool showAdd = keyword.Length > 0 && _shown.Count > 0;
            bool showSelectAll = !noMatch;

            _selectAll.Visible = showSelectAll;
            _addToFilter.Visible = showAdd;
            _noMatch.Visible = noMatch;

            int selectH = showSelectAll ? _selectH : 0;
            int addH = showAdd ? _addH : 0;
            int listTop = selectH + addH;
            _list.Top = listTop;
            _list.Height = Math.Max(1, _listH - 2);
            _listFrame.Height = selectH + addH + _listH;
            _list.Visible = !noMatch;

            if (noMatch)
            {
                _noMatch.Bounds = new Rectangle(1, listTop,
                    Math.Max(1, _listFrame.Width - 2), Math.Max(1, _listH - 2));
                _noMatch.BringToFront();
            }

            if (_ok != null && _cancel != null)
            {
                _ok.Enabled = !noMatch;
                _ok.BackColor = noMatch ? UiTheme.AccentDisabled : UiTheme.Accent;
                _ok.ForeColor = Color.White;
                int btnY = _listFrame.Bottom + UiTheme.SpaceS;
                _ok.Top = btnY;
                _cancel.Top = btnY;
                int h = btnY + UiTheme.BtnH + UiTheme.SpaceS + 1;
                if (ClientSize.Height != h)
                {
                    ClientSize = new Size(MenuWidth, h);
                    if (_anchor != Point.Empty) Location = FitToScreen(_anchor, Size);
                }
            }
        }

        /// <summary>列表项勾选变化：更新勾选集合，并同步上方“全选”。</summary>
        private void List_ItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (_populating || _syncingItems) return;
            string value = e.Index >= 0 && e.Index < _shown.Count ? _shown[e.Index] : null;
            if (value == null) return;
            if (e.NewValue == CheckState.Checked) _checked.Add(value);
            else _checked.Remove(value);
            // 勾选变化后用 BeginInvoke 刷新“全选”，避免在 ItemCheck 内递归改选中态
            BeginInvoke(new Action(RefreshSelectAllState));
        }

        /// <summary>
        /// 滚轮按“一行”滚动，而不是 WinForms 默认的一次三行。
        /// 默认三行在 8 行高的筛选浮层里会跳过中间项，视觉上像卡顿；这里接管并标记 Handled，
        /// 阻止原生 CheckedListBox 再滚动一次。
        /// </summary>
        private void List_MouseWheel(object sender, MouseEventArgs e)
        {
            var handled = e as HandledMouseEventArgs;
            if (handled != null) handled.Handled = true;
            if (_shown.Count == 0) return;
            int visibleRows = Math.Max(1, _list.ClientSize.Height / Math.Max(1, _list.ItemHeight));
            int maxTop = Math.Max(0, _shown.Count - visibleRows);
            int step = e.Delta > 0 ? -1 : 1;
            int top = _list.TopIndex + step;
            if (top < 0) top = 0;
            else if (top > maxTop) top = maxTop;
            _list.TopIndex = top;
        }

        /// <summary>“（全选）”切换所有可见值。</summary>
        private void SelectAll_CheckedChanged(object sender, EventArgs e)
        {
            if (_populating || _syncingItems) return;
            _syncingItems = true;
            try
            {
                for (int i = 0; i < _shown.Count; i++)
                    _list.SetItemChecked(i, _selectAll.Checked);
            }
            finally { _syncingItems = false; }
            if (_selectAll.Checked)
            {
                foreach (string item in _shown) _checked.Add(item);
            }
            else
            {
                foreach (string item in _shown) _checked.Remove(item);
            }
        }

        private void RefreshSelectAllState()
        {
            _syncingItems = true;
            try
            {
                int checkedCount = 0;
                for (int i = 0; i < _shown.Count; i++)
                    if (_list.GetItemChecked(i)) checkedCount++;
                int total = _shown.Count;
                _selectAll.Checked = total > 0 && checkedCount == total;
            }
            finally { _syncingItems = false; }
        }

        private static Point FitToScreen(Point anchor, Size size)
        {
            Screen screen = Screen.FromPoint(anchor);
            Rectangle area = screen.WorkingArea;
            int x = anchor.X - MenuWidth / 2;
            int y = anchor.Y + UiTheme.SpaceS;
            if (x < area.Left) x = area.Left;
            if (x + size.Width > area.Right) x = area.Right - size.Width;
            if (y + size.Height > area.Bottom) y = anchor.Y - size.Height - UiTheme.SpaceS;
            if (y < area.Top) y = area.Top;
            return new Point(x, y);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen p = new Pen(UiTheme.TableBorder, 1))
                e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                Finish(DialogResult.Cancel);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _filter != null) _filter.Dispose();
            base.Dispose(disposing);
        }

        /// <summary>
        /// 点击下拉外部等同"确定"：Excel 里勾选即时生效，点外部只是关闭菜单，筛选保留。
        /// Esc 则等同取消（关闭不改变当前勾选）。
        ///
        /// AutoCAD 宿主下，停靠面板的鼠标消息不进 WinForms 应用级消息泵，IMessageFilter
        /// 和 Deactivate 都收不到；必须用系统级低级鼠标钩子 WH_MOUSE_LL 才能捕获。
        /// 回调只做坐标比较（微秒级），通过 BeginInvoke 回到 UI 线程关闭，不卡顿。
        /// 委托必须保持强引用防止 GC 回收，Dispose 时必须卸载钩子。
        /// </summary>
        private class OutsideClickFilter : IDisposable
        {
            private const int WH_MOUSE_LL = 14;
            private const int WM_LBUTTONDOWN = 0x0201;
            private const int WM_RBUTTONDOWN = 0x0204;

            private readonly Form _target;
            private readonly HookProc _proc;   // 强引用，防止 GC 回收
            private IntPtr _hook;
            private bool _disposed;

            [StructLayout(LayoutKind.Sequential)]
            private struct POINT { public int X, Y; }
            [StructLayout(LayoutKind.Sequential)]
            private struct MSLLHOOKSTRUCT
            {
                public POINT pt;
                public int mouseData, flags, time;
                public IntPtr dwExtraInfo;
            }
            private delegate int HookProc(int nCode, IntPtr wParam, IntPtr lParam);

            [DllImport("user32.dll", SetLastError = true)]
            private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn,
                IntPtr hMod, uint dwThreadId);
            [DllImport("user32.dll", SetLastError = true)]
            private static extern bool UnhookWindowsHookEx(IntPtr hhk);
            [DllImport("user32.dll")]
            private static extern int CallNextHookEx(IntPtr hhk, int nCode,
                IntPtr wParam, IntPtr lParam);
            [DllImport("kernel32.dll", CharSet = CharSet.Auto)]
            private static extern IntPtr GetModuleHandle(string lpModuleName);

            public OutsideClickFilter(Form target)
            {
                _target = target;
                _proc = HookCallback;
                IntPtr module = GetModuleHandle(null);
                _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, module, 0);
            }

            private int HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
            {
                if (nCode >= 0 && !_disposed &&
                    (wParam.ToInt32() == WM_LBUTTONDOWN || wParam.ToInt32() == WM_RBUTTONDOWN) &&
                    _target != null && !_target.IsDisposed && _target.Visible)
                {
                    var data = (MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(MSLLHOOKSTRUCT));
                    Point pt = new Point(data.pt.X, data.pt.Y);
                    Rectangle menu = _target.RectangleToScreen(_target.ClientRectangle);
                    if (!menu.Contains(pt))
                    {
                        // 钩子回调线程不安全，回到 UI 线程关闭；只投递一次
                        var dlg = _target as FilterDropDown;
                        if (dlg != null) dlg.BeginInvoke(new Action(delegate { dlg.Finish(DialogResult.OK); }));
                        // 吞掉这次点击：若放行，它会继续到达 AutoCAD，点到命令行/
                        // 工具栏等无效位置时宿主会发出提示音。代价是这一次点击不作用于
                        // 图纸，用户需再点一次——与"首次点击仅关闭浮层"一致。
                        // WM_LBUTTONUP 未纳入监听，会自然放行，不会留下悬挂状态。
                        return 1;
                    }
                }
                return CallNextHookEx(_hook, nCode, wParam, lParam);
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                if (_hook != IntPtr.Zero)
                {
                    UnhookWindowsHookEx(_hook);
                    _hook = IntPtr.Zero;
                }
            }
        }
    }
}
