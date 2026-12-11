using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using BlockAttrEditor.Core.Export;
using BlockAttrEditor.Core.Features;
using BlockAttrEditor.Core.Models;
using BlockAttrEditor.Core.Support;
using BlockAttrEditor.UI.Services;

namespace BlockAttrEditor.UI.Forms
{
    /// <summary>
    /// 块属性批量编辑器主控件。承载在 AutoCAD PaletteSet 停靠面板中（Form 不能作为面板子控件）。
    /// 表格用最基础的 Label + CheckBox 手工网格实现：
    /// AutoCAD 宿主下 DataGridView/ListView 的表头与数据绘制不稳定，
    /// 而 Label/CheckBox 这类轻量控件绘制可靠。
    /// </summary>
    public class BlockEditorForm : UserControl
    {
        private BlockAttributeEditor _editor;
        private EditorModel _model;
        private IList<BlockGroup> _groups;
        private Action<string> _diag;
        private DrawingStyleCatalog _catalog;   // 当前图纸可用的样式目录

        private ComboBox _typeCombo;
        private Panel _bottomPanel;   // 底部批量栏（应用按钮以其右下角为锚点）
        private TabControl _batchTabs;    // 批量栏三页页签（宽度随窗口伸缩）
        private TabPage _pageValue;       // “值”页；用于提示隐藏页上的清空标记
        private readonly List<BatchField> _fields = new List<BatchField>();  // 批量栏字段登记表，供自适应布局
        private Panel _gridHost;      // 表格容器
        private VirtualGrid _virtualGrid;  // 虚拟绘制表格（大数据量用，控件数恒定为1）
        private Panel _virtualHeader;     // 虚拟表格的表头行（普通控件，宿主下显示可靠）
        private CheckBox _virtualSelectAll; // 表头全选框
        private Panel _frozenHeaderCell;   // 表头冻结列（勾选框所在）
        private Panel _headerDataPanel;    // 表头数据区：列名容器，左边界=CheckWidth，滚动时由它裁剪
        private Panel _hdrOuterTop, _hdrOuterBottom, _hdrOuterLeft, _hdrOuterRight, _hdrOuterFreeze;
        private readonly List<Panel> _hdrColumnLines = new List<Panel>(); // 表头内部列分隔线（最上层，1px）
        private HScrollBar _hScroll;      // 表格水平滚动条
        private VScrollBar _vScroll;      // 表格垂直滚动条
        private ComboBox _columnCombo;
        // 批量栏：去掉逐字段勾选框，输入框默认可用——填了内容即参与修改、留空/默认=不改。
        private TextBox _valueBox;
        private Button _clearValueBtn;   // 值字段的“清空”入口（值留空本身=不改，需显式清空）
        private bool _clearValueRequested;  // 点了"清空值"→提交空串清空
        private bool _suppressValueChanged; // 程序清空文本框时抑制"取消清空标记"
        private ComboBox _colorCombo;
        private TextBox _heightBox;
        private TextBox _widthBox;
        private ComboBox _layerBox;       // 图层：可编辑下拉，候选来自图纸图层表
        private TextBox _rotationBox;
        private ComboBox _styleBox;       // 文字样式：可编辑下拉，候选来自图纸文字样式表
        private ComboBox _justifyCombo;
        private TextBox _obliqueBox;
        private ComboBox _mirrorXCombo;
        private ComboBox _mirrorYCombo;
        private ComboBox _annotativeCombo;
        private ComboBox _linetypeBox;    // 线型：可编辑下拉，候选来自图纸线型表
        private ComboBox _lineWeightCombo;
        private ComboBox _plotStyleBox;   // 打印样式：可编辑下拉，候选来自图纸观测值
        private Button _applyBtn;
        private Button _discardPendingBtn;   // 放弃所有写失败的单格草稿
        private Label _pendingLabel;         // 失败待重试 N 格 / M 块
        private Button _locateBtn;   // 顶部：定位当前活动行对应的块
        private Button _refreshBtn;  // 顶部：重读图纸 + 重绘图纸显示，更新表格
        private Button _selectBtn;   // 顶部：重新框选一批块，替换当前表格
        private Button _exportBtn;   // 顶部：把当前表格导出为 Excel（.xlsx）
        private PickBlockButton _pickBtn;  // 顶部：下拉右侧准星，从图纸点块切到该类型
        private bool _syncingTypeCombo;    // 防止下拉文字/选中项互相同步时递归
        private readonly DrawingTypeMemory _typeMemory = new DrawingTypeMemory();
        private string _drawingKey;         // 当前图纸完整路径；新图未保存时为 null
        private string _sessionTypeName;    // 未保存新图的会话内记忆
        private bool _suppressTypeMemorySave;  // Reload/恢复记忆时不要反写“默认第一项”
        public string LastTypeMemoryFallback { get; private set; }
        private TwoLineLabel _statusLabel;
        private ToolTip _statusTip;
        // 合并后的唯一状态区：0=普通/选择提示，1=操作提示，2=成功结果，3=警告，4=错误。
        // 高优先级不会被 UpdateStatusVirtual 的选择计数覆盖；成功结果 5 秒后自动回落到选择提示。
        private int _statusPriority;
        private System.Windows.Forms.Timer _statusTimer;

        // ===== 写失败草稿缓冲（P0-3）=====
        // 单格编辑立即写图；只有写失败的格才留在草稿里（键=句柄+\u0001+标签）。
        // 用户可改图后点「应用修改」重试，或直接 Ctrl+Z 撤销已成功的写入。
        private readonly Dictionary<string, PendingCellEdit> _pendingEdits =
            new Dictionary<string, PendingCellEdit>(StringComparer.OrdinalIgnoreCase);

        // 列宽拖动：表头分隔线上按下后，位移越过阈值才进入拖动（未越过仍按单击/双击处理）
        private const int ResizeHitTolerance = 4;    // 分隔线命中半径（像素）
        private const int ResizeDragThreshold = 3;   // 越过多少像素才算拖动
        private int _resizeCol = -1;                 // 命中的列（-1=无）
        private int _resizeStartX;                   // 按下时的表头面板内 x
        private int _resizeStartWidth;               // 按下时的列宽
        private bool _resizing;                      // 已越过阈值，正在拖动
        private bool _suppressHeaderClick;           // 拖动结束后吞掉紧跟的一次表头单击

        private readonly List<string> _columns = new List<string>();
        private readonly List<int> _colWidths = new List<int>();   // 每列独立宽度（属性列，不含勾选列）
        private int _sortColumn = -1;         // 当前排序列（-1=未排序）
        private bool _sortAscending = true;   // 当前是否升序

        // 筛选：_allRows 保留分组全量行，_virtualGrid.Rows 只放筛选后的可见行。
        // 排序作用于 _allRows，再重新取可见行，保证筛选与排序叠加正确。
        // 值用显示文本（与用户所见一致）；键为列索引，切分组时整体清空。
        private IList<VirtualRow> _allRows = new List<VirtualRow>();
        private readonly Dictionary<int, HashSet<string>> _filters = new Dictionary<int, HashSet<string>>();
        // CAD 撤销/重做事件可能连续触发；重入保护，避免一次 Ctrl+Z 重读两次表格。
        private bool _syncingFromDrawing;

        // ===== 统一视觉规范（字号 / 颜色 / 行高 / 间距）=====
        // 字体与颜色统一取自 UiTheme，避免与确认框/单条编辑框重复定义
        private static readonly Font FontHead = UiTheme.FontHead;
        private static readonly Font FontBody = UiTheme.FontBody;
        private static readonly Color TextMain = UiTheme.TextMain;
        private static readonly Color TextSub = UiTheme.TextSub;
        private static readonly Color BgBase = UiTheme.BgBase;
        private static readonly Color BgPanel = UiTheme.BgPanel;
        private static readonly Color BgHead = UiTheme.BgHead;
        private static readonly Color Accent = UiTheme.Accent;
        private static readonly Color GridLine = UiTheme.GridLine;
        private static readonly Color TableBorder = UiTheme.TableBorder;
        private static readonly Color AltRow = UiTheme.AltRow;
        // 表头右侧筛选/排序按钮：常驻浅底色，避免在白底表头上“看不见”；
        // 有筛选或排序时换成浅强调底色 + 强调色边框。
        private static readonly Color HeaderButtonBg = Color.FromArgb(232, 238, 246);
        private static readonly Color HeaderButtonActiveBg = Color.FromArgb(218, 232, 250);
        private static readonly Color HeaderButtonBorder = Color.FromArgb(190, 203, 219);

        // 面板尺寸由 PaletteSet 管理（停靠位置/宽度/高度由 AutoCAD 记住），控件不再自己记窗口状态
        private const int GridMaxH = 15 * 24;   // 内容区最多 15 行；表头另算，合计 16 行
        private const int GridMinH = RowH;       // 表格最少保留一行；窗口再矮优先保证底部按钮，表格内部滚动

        // 顶部工具条
        private const int HeaderH = 46;        // 工具条高度
        private const int TypeComboW = 180;    // 块类型下拉框宽度（顶部还要容纳选块/定位/刷新三按钮）
        private const int HeaderLabelY = 13;   // "块类型"标签纵向位置
        private const int HeaderComboY = 10;   // 下拉框纵向位置
        private const int HeaderComboOffsetX = 46;  // 下拉框相对标签的横向偏移（标签宽度+间距）
        // 顶部四按钮统一宽度：文字都是 2 个字，52px 比原 56px 略窄，视觉更紧凑。
        // 悬停提示保持不变（“定位”仍提示定位到图纸）。
        private const int LocateBtnW = 52;     // 定位（当前活动行对应的块）
        private const int RefreshBtnW = 52;    // 刷新（重绘图纸 + 重读表格）
        private const int SelectBtnW = 52;     // 选块（重新框选一批块）
        private const int ExportBtnW = 52;     // 导出（当前表格 → .xlsx）
        private const int ApplyBtnW = 118;     // 应用修改（含“（N 格）”计数）

        // 列宽与行高
        private const int CheckWidth = 34;   // 第一列：仅全选/勾选框
        private const int AttrWidth = 90;    // 属性列默认宽度（显示时再按内容/表头自适应）
        private const int MinColWidth = 55;  // 自动列宽下限
        private const int ColPad = 14;       // 自动列宽的文字左右留白
        private const int RowH = 24;         // 统一数据行高；12 行内容 + 表头 = 13 行
        private const int StatusH = 38;      // 底部说明默认两行（超长悬停看全文）；比 40 省 2px，保证 792 窗口含标题栏时也能放 12 行内容
        // 表头强制单行：列宽按“列名完整宽度 + 图标占位”计算，窄面板靠水平滚动。
        private const int GridHeaderH = RowH;  // 单行 9pt 表头；列宽保证列名完整
        private const int GridHeaderLabelY = 2;   // 表头列名统一 y；必须与底边框留出 1px，不能被标签盖住
        private const int HeaderIconReserve = 22; // 右侧 20px 方形按钮 + 2px 右留白
        private const int HeaderTextPad = 4;      // 表头文字区左右呼吸位
        private const int Gap = 12;          // 统一水平间距（页边距/标签起点）
        private const int PadTop = 8;        // 表格区距顶部工具条的间距；为 12 行内容多留 4px
        private const int RowStep = 27;      // 批量栏行距

        // 批量栏纵向布局（间距取自 UiTheme 统一刻度，节奏一致）
        private const int BatchTitleY = UiTheme.SpaceS;                          // 标题 y=8
        private const int BatchAttrLabelY = BatchTitleY + UiTheme.LabelH + UiTheme.SpaceS;  // 属性标签 y=38
        private const int BatchAttrCtrlY = BatchAttrLabelY - (UiTheme.CtrlH - UiTheme.LabelH) / 2; // 下拉与标签垂直居中
        private const int BatchTabsY = BatchAttrLabelY + UiTheme.CtrlH + UiTheme.SpaceS;    // Tab y=70
        private const int PageTop = UiTheme.SpaceXS;                             // 页内首行 y=4
        private const int PageRowStep = UiTheme.CtrlH + UiTheme.SpaceXS;         // 页内行距 28
        private const int BatchTabsH = UiTheme.CtrlH + PageTop + 4 * PageRowStep + UiTheme.SpaceS; // 页签区+4行+留白
        // 批量栏高度：Tab 区 + 独立操作底栏（按钮 Dock 其中，绝不被裁）。
        // 原来这里还给“错误提示行”留了一整行，提示合并到表格下方状态区后，
        // 这一行变成空白；去掉它，表格可以多显示 3 行。
        private const int BottomPanelH = BatchTabsY + BatchTabsH
                                       + UiTheme.BtnH + 2 * UiTheme.SpaceS;
        private const int BorderLineW = 1;              // 边框线宽（像素）

        private const int BatchLabelX = Gap;            // 属性行标签 x
        private const int BatchLabelWL = 60;            // 左列标签宽：最长"文字样式"4字（约56px）+余量
        private const int BatchLabelWR = 60;            // 右列标签宽：最长"打印样式"4字（56px）+余量
        private const int BatchAttrCtrlX = 58;          // 属性下拉 x
        private const int BatchAttrCtrlW = 220;         // 属性下拉宽度
        private const string BatchLeaveEmptyHint = "留空表示不修改该字段";  // 常驻说明，和"清空值"互补
        // 页内两列：标签与控件间留 SpaceXS；两列间距在运行期由 LayoutBatchPages 按页宽重算，
        // 下列常量只作为建控件时的初始坐标（设计基准 540 宽）。
        private const int PageLabelLX = UiTheme.SpaceS;              // 8
        private const int PageCtrlLX = PageLabelLX + BatchLabelWL + UiTheme.SpaceXS;  // 58
        private const int PageCtrlLW = 186;             // 左列输入框设计宽度
        private const int PageLabelRX = 290;            // 右列标签设计起点
        private const int PageCtrlRX = PageLabelRX + BatchLabelWR + UiTheme.SpaceXS; // 354
        private const int PageCtrlRW = 186;             // 右列输入框设计宽度
        private const int PagePadRight = UiTheme.SpaceS; // 页内右留白（与左边距对称）
        private const int MinColGap = 20;               // 两列之间的最小间距
        private const int MinCtrlW = 110;               // 输入框最小宽度（再窄无法读数）
        private const int ClearBtnW = 68;              // “清空/取消清空”按钮宽度（4字完整显示）
        private const int BatchCtrlH = 24;              // 输入控件统一高度（下拉框/文本框/按钮）
        private static readonly Color BatchFieldBorderColor = Color.FromArgb(160, 168, 178); // 批量栏字段外框（比表格线深，白底上可辨）

        private const int VScrollWidth = 17;            // 垂直滚动条宽度（SystemInformation.VerticalScrollBarWidth 的稳定运行值）
        private const int HScrollH = 17;                // 水平滚动条高度
        private const int HScrollGap = 4;               // 数据区与水平滚动条的间距
        private const int HScrollRoom = HScrollGap + HScrollH; // 表格区必须为滚动条预留的高度，否则底边会被裁
        private const int GridChromeH = GridHeaderH + 2 * PadTop + HScrollRoom; // 表头 + 上下留白 + 水平滚动条


        // 语义化版本 SemVer：主版本.次版本.修订号
        // 主版本=不兼容重构；次版本=新增功能；修订号=bug修复
        //
        // 版本号不再手写：从程序集版本派生，而程序集版本由仓库根
        // Directory.Build.props 统一设置（<Version> / <FileVersion>）。
        // 这样"DLL 属性里看到的版本 = 日志里的版本 = 面板标题上的版本"，
        // 不会出现改了 csproj 忘了改常量、发布包版本对不上的问题。
        public static readonly string UiVersion =
            typeof(BlockEditorForm).Assembly.GetName().Version.ToString(3);

        public BlockEditorForm(BlockAttributeEditor editor, EditorModel model)
            : this(editor, model, null)
        {
        }

        public BlockEditorForm(BlockAttributeEditor editor, EditorModel model, Action<string> diag)
        {
            _editor = editor;
            _model = model;
            _diag = diag;
            _groups = _editor.GroupByBlockName(model);
            _catalog = _editor.ReadDrawingStyles() ?? new DrawingStyleCatalog();

            D("UI " + UiVersion + " 构造, 分组数=" + _groups.Count
              + " 图层=" + _catalog.Layers.Count + " 线型=" + _catalog.Linetypes.Count
              + " 文字样式=" + _catalog.TextStyles.Count + " 打印样式=" + _catalog.PlotStyles.Count);
            InitializeComponent();
            // 连 FillTypeCombo 一起包住：ComboBox.Add 首项可能自动置 SelectedIndex=0，
            // 若此时事件写记忆，会把“默认第一组”覆盖掉用户上次的选择。
            _suppressTypeMemorySave = true;
            try
            {
                FillTypeCombo();
                if (_groups.Count > 0) _typeCombo.SelectedIndex = 0;
                else ShowGroup(-1);
            }
            finally
            {
                _suppressTypeMemorySave = false;
            }
            Load += Form_Shown;
            D("UI 构造完成");
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _statusTimer != null)
            {
                _statusTimer.Stop();
                _statusTimer.Dispose();
                _statusTimer = null;
            }
            base.Dispose(disposing);
        }

        /// <summary>
        /// 二次 BAE：原地换数据。控件、批量栏字段保持不变（同一图纸样式目录不变），
        /// 只更新分组、下拉项和表格行。避免销毁重建 PaletteSet 导致的标签空白。
        /// </summary>
        public void Reload(BlockAttributeEditor editor, EditorModel model, Action<string> diag,
            bool skipPendingPrompt = false)
        {
            // 换数据会丢掉当前表格，写失败的格草稿必须先确认；否则用户以为还留着。
            // 刷新/重新选块已在入口处确认并清空草稿，传 true 避免弹第二次。
            if (!skipPendingPrompt && !ConfirmDiscardPending("重新载入数据")) return;
            _editor = editor;
            _model = model;
            _diag = diag;
            _groups = _editor.GroupByBlockName(model);
            // 同一图纸的样式目录不会变，保留构造时的 _catalog，避免批量栏控件失效

            ClearLocationHighlight();
            if (_virtualGrid != null) _virtualGrid.Rows = new List<VirtualRow>();
            if (_columnCombo != null) _columnCombo.Items.Clear();
            if (_typeCombo != null) _typeCombo.Items.Clear();

            // 显式调用 ShowGroup，不依赖 SelectedIndexChanged：
            // ComboBox.Add 首项时可能自动置 SelectedIndex=0，随后再赋值 0 不会触发事件，
            // 导致表格行没建出来（表现：面板有框架但表格空白）。
            // 重置到第一组属于程序行为，不能把“第一组”当成用户选择写进记忆；
            // FillTypeCombo 期间同样要抑制，否则 Add 首项就会先把记忆覆盖成第一组。
            _suppressTypeMemorySave = true;
            _syncingTypeCombo = true;
            try
            {
                FillTypeCombo();
                if (_groups.Count > 0)
                {
                    // 直接定位到记忆中的分组，只构建一次表格。
                    // 之前先 ShowGroup(0) 再 RestoreRememberedType，9155 块时会重建两遍。
                    int target = ResolveRememberedGroupIndex();
                    if (target < 0) target = 0;
                    if (_typeCombo != null) _typeCombo.SelectedIndex = target;
                    ShowGroup(target);
                }
                else ShowGroup(-1);
            }
            finally
            {
                _syncingTypeCombo = false;
                _suppressTypeMemorySave = false;
            }
            _statusLabel.ForeColor = UiTheme.TextSub;
            _statusLabel.Text = "已重新载入 " + _groups.Count + " 组数据，共 "
                                + (_virtualGrid.Rows == null ? 0 : _virtualGrid.Rows.Count)
                                + " 行。点表头倒三角筛选，浮层内可升序/降序排序。";
            D("Reload 完成：分组=" + _groups.Count + " 行="
              + (_virtualGrid.Rows == null ? 0 : _virtualGrid.Rows.Count));
            Invalidate();
        }

        private void D(string message)
        {
            if (_diag != null)
            {
                try { _diag(message); } catch (System.Exception) { }
            }
        }

        /// <summary>
        /// 告诉面板当前数据属于哪张图。已保存图纸传完整路径；未保存新图传 null。
        /// 只在切换图纸时改变 key，重复命令仍用同一个 key。
        /// </summary>
        public void SetDrawingKey(string drawingPath)
        {
            string key = string.IsNullOrEmpty(drawingPath) ? null : drawingPath;
            if (string.Equals(_drawingKey, key, StringComparison.OrdinalIgnoreCase)) return;

            // 未保存新图在会话内记住了类型；一旦另存为/首次保存出现路径，
            // 把这个选择迁移到新路径，避免“保存后反而忘了”。
            if (_drawingKey == null && key != null && !string.IsNullOrEmpty(_sessionTypeName))
                _typeMemory.Set(key, _sessionTypeName);

            _drawingKey = key;
        }

        /// <summary>
        /// 解析当前图纸记忆的块类型索引；找不到时把缺失类型放进 LastTypeMemoryFallback。
        /// 返回 -1 表示没有记忆或当前批次没有同名类型。
        /// </summary>
        private int ResolveRememberedGroupIndex()
        {
            LastTypeMemoryFallback = null;
            if (_groups == null || _groups.Count == 0) return -1;

            string remembered = _drawingKey != null
                ? _typeMemory.Get(_drawingKey)
                : _sessionTypeName;
            if (string.IsNullOrEmpty(remembered)) return -1;

            int index = FindGroupIndex(remembered);
            if (index < 0) LastTypeMemoryFallback = remembered;
            return index;
        }

        /// <summary>
        /// 恢复当前图纸上次选择的块类型。只在当前批次里存在同名类型时切换；
        /// 不存在时保持默认第一组，并把缺失的类型名放在 LastTypeMemoryFallback 供调用方提示。
        /// </summary>
        public void RestoreRememberedType()
        {
            LastTypeMemoryFallback = null;
            if (_typeCombo == null || _groups == null || _groups.Count == 0) return;

            int index = ResolveRememberedGroupIndex();
            if (index < 0) return;
            if (_typeCombo.SelectedIndex == index) return;

            _suppressTypeMemorySave = true;
            try
            {
                _typeCombo.SelectedIndex = index;
                ShowGroup(index);
            }
            finally
            {
                _suppressTypeMemorySave = false;
            }
        }

        private string GetCurrentGroupName()
        {
            if (_typeCombo == null || _groups == null) return null;
            int index = _typeCombo.SelectedIndex;
            return index >= 0 && index < _groups.Count ? _groups[index].Name : null;
        }

        private int FindGroupIndex(string name)
        {
            if (_groups == null || string.IsNullOrEmpty(name)) return -1;
            for (int i = 0; i < _groups.Count; i++)
            {
                if (string.Equals(_groups[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        private void RememberSelectedType()
        {
            if (_suppressTypeMemorySave) return;
            string name = GetCurrentGroupName();
            if (string.IsNullOrEmpty(name)) return;
            if (_drawingKey != null) _typeMemory.Set(_drawingKey, name);
            else _sessionTypeName = name;
        }

        /// <summary>
        /// 把应用按钮放到批量栏的右下角。构造期 ClientSize 未确定，故在 Shown 里定位一次；
        /// 之后靠 Anchor(Right|Bottom) 随窗口缩放自动保持在角落。
        /// </summary>
        private void Form_Shown(object sender, EventArgs e)
        {
            try
            {
                D("UI Shown 触发");
                Form_Resize(this, EventArgs.Empty);   // 首次布局：应用表格上限与提示文字自适应
                ShowGroup(_typeCombo.SelectedIndex);
                _gridHost.Invalidate(true);
                _gridHost.Update();
                // 首次打开也提示排序/筛选入口：提示原来只在 Reload 时出现，
                // 用户第一次打开面板看不到，排序仍然不可发现。
                _statusLabel.ForeColor = UiTheme.TextSub;
                _statusLabel.Text = "点表头倒三角筛选，浮层内可升序/降序排序。";
            }
            catch (System.Exception ex)
            {
                D("UI Shown 异常 " + ex.GetType().Name + " " + ex.Message);
            }
        }

        /// <summary>
        /// 窗口缩放时限制表格区高度：表格是 Dock.Fill，会吃满剩余空间；
        /// 批量栏保持紧凑高度，表格用剩余空间，最多显示 GridMaxH（15 行）。
        /// 多余高度不再塞回批量栏，避免底部出现一大块空白。
        /// </summary>
        private void Form_Resize(object sender, EventArgs e)
        {
            if (_bottomPanel == null || _gridHost == null) return;
            int clientH = ClientSize.Height;
            int available = clientH - HeaderH - StatusH;   // 扣除顶部工具条与两行说明
            int wanted = BottomPanelH;
            int gridTarget = Math.Min(available - wanted - GridChromeH, GridMaxH);
            if (gridTarget < GridMinH)
            {
                gridTarget = GridMinH;
                wanted = Math.Max(BottomPanelH, available - gridTarget - GridChromeH);
            }
            if (_bottomPanel.Height != wanted) _bottomPanel.Height = wanted;

            // 批量栏随宽度伸缩：页签左右对称留 Gap，页内两列按新页宽重排，
            // 否则右列输入框会被页签右边裁掉（窄窗口下尤其明显）。
            if (_batchTabs != null)
            {
                int tabW = ClientSize.Width - 2 * Gap;
                if (tabW < 200) tabW = 200;
                if (_batchTabs.Width != tabW) _batchTabs.Width = tabW;
                LayoutBatchPages();
            }
            // 顶部两按钮贴右边缘，从图纸刷新在定位按钮左边（Anchor=Right 只保持相对距离，首次需显式定位）
            if (_exportBtn != null)
                _exportBtn.Left = ClientSize.Width - ExportBtnW - UiTheme.BtnRightMargin;
            if (_locateBtn != null && _exportBtn != null)
                _locateBtn.Left = _exportBtn.Left - LocateBtnW - UiTheme.SpaceS;
            if (_refreshBtn != null && _locateBtn != null)
                _refreshBtn.Left = _locateBtn.Left - RefreshBtnW - UiTheme.SpaceS;
            if (_selectBtn != null && _refreshBtn != null)
                _selectBtn.Left = _refreshBtn.Left - SelectBtnW - UiTheme.SpaceS;

            // 拾取块按钮并到右侧按钮组，紧挨“选块”左边；窄面板时自动收窄块类型下拉，
            // 避免按钮压到下拉框上。
            if (_pickBtn != null && _selectBtn != null && _typeCombo != null)
            {
                int pickLeft = _selectBtn.Left - _pickBtn.Width - UiTheme.SpaceS;
                int comboLeft = Gap + HeaderComboOffsetX;
                int comboW = pickLeft - UiTheme.SpaceS - comboLeft;
                if (comboW < 120) comboW = 120;
                if (comboW > TypeComboW) comboW = TypeComboW;
                if (_typeCombo.Width != comboW) _typeCombo.Width = comboW;
                _pickBtn.Left = pickLeft;
                _pickBtn.Top = (HeaderH - _pickBtn.Height) / 2;
            }
        }

        private void InitializeComponent()
        {
            // 面板尺寸由 PaletteSet 管；这里给控件本身设下限，但不能高于 CAD 面板的实际可视高度。
            // 旧值 580 在 768 高屏幕上会把控件撑到 580，PaletteSet 只有 ~533 高，底部按钮被裁。
            MinimumSize = new Size(400, 420);
            Resize += Form_Resize;
            Font = FontBody;
            BackColor = BgBase;

            // 顶部工具条：块类型选择（左）+ 统计/列名（右），不再重复画窗体内大标题
            var header = new Panel { Dock = DockStyle.Top, Height = HeaderH, BackColor = BgPanel };
            header.Controls.Add(new Label
            {
                Text = "块类型", Location = new Point(Gap, HeaderLabelY), AutoSize = true,
                ForeColor = TextSub, Font = FontBody
            });
            _typeCombo = new ComboBox
            {
                // DropDown + AutoComplete：让用户在几十个块类型里打字即定位（方案A）。
                // 不用 DropDownList——AutoComplete 在 DropDownList 下不生效。
                DropDownStyle = ComboBoxStyle.DropDown, Width = TypeComboW,
                AutoCompleteSource = AutoCompleteSource.ListItems,
                AutoCompleteMode = AutoCompleteMode.SuggestAppend,
                Location = new Point(Gap + HeaderComboOffsetX, HeaderComboY), Font = FontBody
            };
            UiTheme.ApplyWhiteReadOnlyStyle(_typeCombo);
            _typeCombo.SelectedIndexChanged += TypeCombo_SelectedIndexChanged;
            _typeCombo.TextChanged += TypeCombo_TextChanged;
            _typeCombo.Validated += TypeCombo_Validated;
            header.Controls.Add(_typeCombo);

            // 拾取块：紧贴下拉右侧的准星图标。它是"设定块类型"的另一入口
            // （从列表选 vs 从图纸点），故与下拉放一起；点击后在图纸上点一个块，
            // 自动切到该块所属类型。不高亮行、不滚动（用户决定）。
            _pickBtn = new PickBlockButton();
            _pickBtn.Location = new Point(Gap + HeaderComboOffsetX + TypeComboW + UiTheme.SpaceXS,
                                          HeaderComboY - 1);
            _pickBtn.Click += PickBlockButton_Click;
            header.Controls.Add(_pickBtn);
            // 定位按钮：作用于当前活动单元格所在行，显式操作不会误触。
            // 放在顶部右侧，独占该区域（原先的提示文字会遮住它，已移除）。
            _locateBtn = UiTheme.CreateButton("定位", false);
            // 与“选块”“刷新”统一 56px，三个按钮文字都是 2 个字。
            // 悬停/点击行为不变，仍定位当前活动行对应的块。
            _locateBtn.Size = new Size(LocateBtnW, UiTheme.BtnH);
            _locateBtn.Location = new Point(0, (HeaderH - UiTheme.BtnH) / 2);
            _locateBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _locateBtn.Click += LocateButton_Click;
            header.Controls.Add(_locateBtn);

            // 导出：最右侧，把当前表格（含勾选、块名、句柄、属性列）写成 .xlsx。
            // 默认文件名取当前 CAD 图纸名，扩展名固定 xlsx；样式与其它三个按钮一致。
            _exportBtn = UiTheme.CreateButton("导出", false);
            _exportBtn.Size = new Size(ExportBtnW, UiTheme.BtnH);
            _exportBtn.Location = new Point(0, (HeaderH - UiTheme.BtnH) / 2);
            _exportBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _exportBtn.Click += ExportButton_Click;
            header.Controls.Add(_exportBtn);

            // 从图纸刷新按钮：放在定位按钮左边，按当前这批块的句柄重读图纸最新属性。
            // 表格基于快照，用户在 CAD 里直接改属性或撤销后表格会陈旧；此按钮把表格
            // 重新对齐到图纸真相，避免用旧值覆盖图纸（只读，不进撤销栈）。
            _refreshBtn = UiTheme.CreateButton("刷新", false);
            _refreshBtn.Size = new Size(RefreshBtnW, UiTheme.BtnH);
            _refreshBtn.Location = new Point(0, (HeaderH - UiTheme.BtnH) / 2);
            _refreshBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _refreshBtn.Click += RefreshButton_Click;
            header.Controls.Add(_refreshBtn);

            // 选块：不关面板直接重新框选一批块，原地换表；放在定位/刷新左侧。
            _selectBtn = UiTheme.CreateButton("选块", false);
            _selectBtn.Size = new Size(SelectBtnW, UiTheme.BtnH);
            _selectBtn.Location = new Point(0, (HeaderH - UiTheme.BtnH) / 2);
            _selectBtn.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _selectBtn.Click += SelectBlocksButton_Click;
            header.Controls.Add(_selectBtn);

            Controls.Add(header);

            _statusLabel = new TwoLineLabel
            {
                Text = "", Dock = DockStyle.Bottom, Height = StatusH,
                Padding = new Padding(Gap, 3, Gap, 2),
                ForeColor = TextSub, Font = FontBody, BackColor = BgPanel
            };
            _statusTip = new ToolTip { AutoPopDelay = 30000, InitialDelay = 400, ReshowDelay = 100 };
            if (_refreshBtn != null) _statusTip.SetToolTip(_refreshBtn, "重读图纸中的这批块，并重绘图纸显示");
            if (_selectBtn != null) _statusTip.SetToolTip(_selectBtn, "在图纸中重新框选一批块，替换当前表格");
            if (_exportBtn != null) _statusTip.SetToolTip(_exportBtn, "把当前表格导出为 Excel 文件（.xlsx）");
            _statusLabel.TextChanged += StatusTextChanged;
            _statusLabel.SizeChanged += StatusTextChanged;
            Controls.Add(_statusLabel);
            _statusTimer = new System.Windows.Forms.Timer { Interval = 5000 };
            _statusTimer.Tick += (s, e) =>
            {
                _statusTimer.Stop();
                _statusPriority = 0;
                if (_virtualGrid != null && _virtualGrid.Rows != null)
                    UpdateStatusVirtual(_virtualGrid.Rows);
            };

            // 批量栏：顶部属性下拉（各页共用）+ 三页 TabControl（属性/文字选项/特性）
            _bottomPanel = new Panel
            {
                Dock = DockStyle.Bottom, Height = BottomPanelH,
                BackColor = BgPanel
            };
            var bottom = _bottomPanel;
            BottomLabel(bottom, "批量修改", Gap, BatchTitleY, true);

            // 属性行：选择要修改的属性列（所有页共用）
            BottomLabel(bottom, "属性列", BatchLabelX, BatchAttrLabelY, false);
            _columnCombo = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, Width = BatchAttrCtrlW, Height = BatchCtrlH,
                Location = new Point(BatchAttrCtrlX, BatchAttrCtrlY), Font = FontBody
            };
            UiTheme.ApplyWhiteReadOnlyStyle(_columnCombo);
            _columnCombo.SelectedIndexChanged += BatchInput_Changed;
            bottom.Controls.Add(_columnCombo);
            // 常驻说明：输入框留空=不改，与"清空值"按钮互补。放在属性下拉右侧，
            // 用户不必先触发校验提示就能看到规则。
            var leaveHint = new Label
            {
                Text = BatchLeaveEmptyHint, AutoSize = true, Font = FontBody,
                ForeColor = TextSub, BackColor = BgPanel,
                Location = new Point(BatchAttrCtrlX + BatchAttrCtrlW + UiTheme.SpaceM, BatchAttrLabelY)
            };
            bottom.Controls.Add(leaveHint);

            var tabs = new TabControl
            {
                Location = new Point(Gap, BatchTabsY),
                Size = new Size(Math.Max(200, ClientSize.Width - 2 * Gap), BatchTabsH),
                Font = FontBody
            };
            _batchTabs = tabs;
            bottom.Controls.Add(tabs);

            // ===== 页1：值 =====
            var pageAttr = NewBatchPage("值");
            _pageValue = pageAttr;
            _valueBox = BatchFieldText(pageAttr, "值", 0, false);
            _clearValueBtn = UiTheme.CreateFlatButton("清空值");
            _clearValueBtn.Size = new Size(ClearBtnW, BatchCtrlH);
            _clearValueBtn.Location = new Point(PageCtrlLX + PageCtrlLW - ClearBtnW, PageTop);
            _clearValueBtn.Click += ClearValue_Click;
            pageAttr.Controls.Add(_clearValueBtn);
            _colorCombo = BatchFieldCombo(pageAttr, "颜色", 1, false,
                new object[] { "", "随块 (0)", "随层 (256)", "红 (1)", "黄 (2)", "绿 (3)", "青 (4)", "蓝 (5)", "品红 (6)", "白 (7)" }, 0);
            _heightBox = BatchFieldText(pageAttr, "字高", 0, true);
            _widthBox = BatchFieldText(pageAttr, "宽度因子", 1, true);
            tabs.TabPages.Add(pageAttr);

            // ===== 页2：文字选项 =====
            var pageText = NewBatchPage("文字选项");
            _styleBox = BatchFieldStyleCombo(pageText, "文字样式", 0, false, _catalog.TextStyles);
            _justifyCombo = BatchFieldCombo(pageText, "对齐", 0, true, JustifyOptions.Items, 0);
            _rotationBox = BatchFieldText(pageText, "旋转", 1, false);
            _obliqueBox = BatchFieldText(pageText, "倾斜", 1, true);
            _mirrorXCombo = BatchFieldCombo(pageText, "反向", 2, false, YesNoItems, 0);
            _mirrorYCombo = BatchFieldCombo(pageText, "倒置", 2, true, YesNoItems, 0);
            _annotativeCombo = BatchFieldCombo(pageText, "注释性", 3, false, YesNoItems, 0);
            tabs.TabPages.Add(pageText);

            // ===== 页3：特性 =====
            var pageProp = NewBatchPage("特性");
            _layerBox = BatchFieldStyleCombo(pageProp, "图层", 0, false, _catalog.Layers);
            _linetypeBox = BatchFieldStyleCombo(pageProp, "线型", 0, true, _catalog.Linetypes);
            _lineWeightCombo = BatchFieldCombo(pageProp, "线宽", 1, false, LineWeightItems, 0);
            _plotStyleBox = BatchFieldStyleCombo(pageProp, "打印样式", 1, true, _catalog.PlotStyles);
            tabs.TabPages.Add(pageProp);
            // 清空标记在“值”页设置，但可能在切到别的页后仍然生效；
            // 切页时重算提示，避免用户在看不到红色按钮时误应用清空。
            tabs.SelectedIndexChanged += BatchTabs_SelectedIndexChanged;

            // 状态/校验统一走表格下方的 _statusLabel，批量栏不再单独占一行提示。

            // 应用按钮放在独立的 Dock=Bottom 底栏里，按钮 Dock=Right 垂直居中。
            // 完全不依赖 ClientSize/坐标计算，窗口缩放或被裁切都不会贴到窗口底边。
            var actionBar = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = UiTheme.BtnH + 2 * UiTheme.SpaceS,
                BackColor = BgPanel,
                Padding = new Padding(0, UiTheme.SpaceS, UiTheme.BtnRightMargin, UiTheme.SpaceS)
            };
            _pendingLabel = new Label
            {
                Dock = DockStyle.Left,
                Width = 210,
                Text = "",
                TextAlign = ContentAlignment.MiddleLeft,
                ForeColor = Accent,
                Font = FontBody,
                Visible = false
            };
            _discardPendingBtn = UiTheme.CreateButton("放弃", false);
            _discardPendingBtn.Size = new Size(64, UiTheme.BtnH);
            _discardPendingBtn.Dock = DockStyle.Right;
            _discardPendingBtn.Visible = false;
            _discardPendingBtn.Click += DiscardPending_Click;

            _applyBtn = UiTheme.CreateButton("应用修改", true);
            _applyBtn.Size = new Size(ApplyBtnW, UiTheme.BtnH);
            _applyBtn.Dock = DockStyle.Right;
            _applyBtn.Click += ApplyButton_Click;

            actionBar.Controls.Add(_pendingLabel);
            actionBar.Controls.Add(_discardPendingBtn);
            actionBar.Controls.Add(_applyBtn);
            bottom.Controls.Add(actionBar);
            Controls.Add(bottom);

            // 网格容器：表格控件在其内绝对定位，统一页边距 Gap
            _gridHost = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };

            _virtualGrid = new VirtualGrid
            {
                Location = new Point(Gap, PadTop + GridHeaderH),   // 表头下方，左边缘与其它区统一
                Visible = false,
                RowHeight = RowH,
                CheckWidth = CheckWidth,
                LineColor = GridLine,
                ActiveCellColor = Accent,
                BorderColor = TableBorder,
                RowBack = BgBase,
                AltRowBack = AltRow,
                TextColor = TextMain,
                MutedTextColor = UiTheme.PlaceholderText,
                BodyFont = FontBody,
                MutedFont = new Font("Microsoft YaHei", 9F, FontStyle.Italic)
            };
            _virtualGrid.RowCheckToggled += VirtualRowCheckToggled;
            _virtualGrid.CellDoubleClicked += VirtualCellDoubleClicked;
            _virtualGrid.HorizontalScrollChanged += SyncHorizontalScroll;
            _virtualGrid.VerticalScrollChanged += SyncVerticalScroll;

            // 水平滚动条：内容宽度超出可视区时显示
            _hScroll = new HScrollBar
            {
                Visible = false,
                Height = HScrollH,
                SmallChange = 40,
                LargeChange = 200
            };
            _hScroll.ValueChanged += HScroll_ValueChanged;
            _gridHost.Controls.Add(_hScroll);

            // 垂直滚动条：内容高度超出可视区时显示
            _vScroll = new VScrollBar
            {
                Visible = false,
                SmallChange = RowH,
                LargeChange = RowH * 10
            };
            _vScroll.ValueChanged += VScroll_ValueChanged;
            _gridHost.Controls.Add(_vScroll);

            _gridHost.Resize += (s, e) =>
            {
                if (_virtualGrid.Rows != null)
                {
                    SizeVirtualGrid(_virtualGrid.Rows.Count);
                    UpdateHorizontalScroll();
                    RefreshVirtualHeaderLayout();
                    _virtualGrid.Invalidate();
                }
            };
            _gridHost.Controls.Add(_virtualGrid);

            // 表头行：普通 Panel + Label/CheckBox，宿主下显示可靠
            _virtualHeader = new Panel
            {
                Location = new Point(Gap, PadTop), Size = new Size(600, GridHeaderH),
                BackColor = BgHead, Visible = false
            };
            // 表头勾选列只放复选框本身，不带文字——避免文字溢出遮挡第一列列名。
            // 三态（全选/部分/未选）由 CheckState 表达，不依赖文字标签。
            _virtualSelectAll = new CheckBox
            {
                Text = "", Location = new Point((CheckWidth - 16) / 2, (GridHeaderH - 18) / 2),
                Size = new Size(16, 18),
                ThreeState = true, CheckState = CheckState.Unchecked, Font = FontBody
            };
            _virtualSelectAll.CheckStateChanged += VirtualSelectAll_CheckStateChanged;

            // 数据行勾选框直接抄这个原生 CheckBox 的绘制结果，保证与 CAD 当前主题一致
            _virtualGrid.CheckGlyphTemplate = _virtualSelectAll;

            // 冻结列表头：独立面板占据勾选列，列名放在它右侧的数据区面板里，
            // 水平滚动时列名被数据区面板左边界裁掉，不会压到勾选框上。
            _frozenHeaderCell = new Panel
            {
                Dock = DockStyle.Left, Width = CheckWidth, BackColor = BgHead
            };
            _frozenHeaderCell.Controls.Add(_virtualSelectAll);
            AddFrozenHeaderBorders();
            _virtualHeader.Controls.Add(_frozenHeaderCell);

            _headerDataPanel = new Panel
            {
                Location = new Point(CheckWidth, 0), Size = new Size(600 - CheckWidth, GridHeaderH),
                BackColor = BgHead
            };
            // 列与列之间留 4px 缝，分隔线落在缝里，由面板统一处理悬停/拖动
            _headerDataPanel.MouseMove += HeaderPanelMouseMove;
            _headerDataPanel.MouseDown += HeaderPanelMouseDown;
            _headerDataPanel.MouseUp += HeaderPanelMouseUp;
            _headerDataPanel.MouseLeave += HeaderPanelMouseLeave;
            _virtualHeader.Controls.Add(_headerDataPanel);
            _gridHost.Controls.Add(_virtualHeader);   // 后加的 Dock=Top 位于 Fill 之上
            AddHeaderOuterBorder();
            Controls.Add(_gridHost);
            // Dock 布局：Fill 必须排在最前(索引0)，否则它会覆盖后加的 Top/Bottom 条
            Controls.SetChildIndex(_gridHost, 0);
        }

        private static void BottomLabel(Panel panel, string text, int x, int y, bool bold)
        {
            panel.Controls.Add(new Label
            {
                Text = text, AutoSize = true, Location = new Point(x, y),
                ForeColor = bold ? TextMain : TextSub,
                Font = bold ? FontHead : FontBody
            });
        }

        /// <summary>批量栏字段标签：纯标签，输入框默认可用——填了即改、留空不改。</summary>
        private static Label BatchFieldLabel(Control parent, string text, int x, int y, int width)
        {
            var lab = new Label
            {
                Text = text, Location = new Point(x, y + (BatchCtrlH - UiTheme.LabelH) / 2),
                Size = new Size(width, UiTheme.LabelH),
                ForeColor = TextMain, Font = FontBody
            };
            parent.Controls.Add(lab);
            return lab;
        }

        private static TabPage NewBatchPage(string text)
        {
            return new TabPage { Text = text, BackColor = BgBase };
        }

        private static void BatchFieldHost_Paint(object sender, PaintEventArgs e)
        {
            var host = sender as Control;
            if (host == null) return;
            using (var pen = new Pen(BatchFieldBorderColor))
                e.Graphics.DrawRectangle(pen, 0, 0, Math.Max(0, host.Width - 1), Math.Max(0, host.Height - 1));
        }

        private TextBox BatchText(Control parent, int x, int y, int width)        {
            // 外包一层 1px 边框：CAD 宿主下 TextBox 的原生边框会被主题/焦点绘制吃掉，
            // 用父 Panel 的底色露边最稳定，三页字段也不会出现“有的有框、有的没框”。
            var host = new Panel
            {
                Location = new Point(x - 1, y - 1),
                Size = new Size(width + 2, BatchCtrlH + 2),
                BackColor = Color.White,
                Padding = new Padding(1)
            };
            host.Paint += BatchFieldHost_Paint;
            var box = new TextBox
            {
                Dock = DockStyle.Fill,
                BorderStyle = BorderStyle.None,
                Font = FontBody
            };
            box.TextChanged += BatchInput_Changed;
            host.Controls.Add(box);
            parent.Controls.Add(host);
            return box;
        }

        /// <summary>
        /// 样式类下拉（图层/线型/文字样式/打印样式）：首项留空=不改，其余为图纸目录候选。
        /// 统一走 DropDownList + 自绘白底，与其它下拉视觉一致；值必须来自图纸，不允许手打。
        /// </summary>
        private ComboBox BatchStyleCombo(Control parent, int x, int y, int width, IList<string> candidates)
        {
            var items = new List<object> { "" };
            if (candidates != null)
                foreach (string s in candidates)
                    if (!string.IsNullOrEmpty(s)) items.Add(s);
            return BatchCombo(parent, x, y, width, items.ToArray(), 0);
        }

        private ComboBox BatchCombo(Control parent, int x, int y, int width, object[] items, int selected)
        {
            var host = new Panel
            {
                Location = new Point(x - 1, y - 1),
                Size = new Size(width + 2, BatchCtrlH + 2),
                BackColor = Color.White,
                Padding = new Padding(1)
            };
            host.Paint += BatchFieldHost_Paint;
            var combo = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDownList,
                FlatStyle = FlatStyle.Flat,
                Font = FontBody
            };
            combo.Items.AddRange(items);
            combo.SelectedIndex = selected;
            UiTheme.ApplyWhiteReadOnlyStyle(combo);   // 宿主下自绘白底，与可编辑下拉统一
            combo.SelectedIndexChanged += BatchInput_Changed;
            host.Controls.Add(combo);
            parent.Controls.Add(host);
            return combo;
        }

        /// <summary>批量栏字段登记项：页签 + 标签 + 控件 + 行/列，供页宽变化时重排。</summary>
        private class BatchField
        {
            public TabPage Page;
            public Label Label;
            public Control Ctrl;
            public int Row;
            public bool Right;
        }

        private void AddField(TabPage page, Label label, Control ctrl, int row, bool right)
        {
            _fields.Add(new BatchField { Page = page, Label = label, Ctrl = ctrl, Row = row, Right = right });
        }

        /// <summary>
        /// 页内字段：标签 + 输入框。right=右列（建控件时用设计坐标，运行期由 LayoutBatchPages 重排）。
        /// </summary>
        private TextBox BatchFieldText(TabPage page, string text, int row, bool right)
        {
            Label lab = BatchFieldLabel(page, text, right ? PageLabelRX : PageLabelLX,
                PageTop + row * PageRowStep, right ? BatchLabelWR : BatchLabelWL);
            TextBox box = BatchText(page, right ? PageCtrlRX : PageCtrlLX,
                PageTop + row * PageRowStep, right ? PageCtrlRW : PageCtrlLW);
            AddField(page, lab, box.Parent, row, right);
            return box;
        }

        private ComboBox BatchFieldCombo(TabPage page, string text, int row, bool right, object[] items, int selected)
        {
            Label lab = BatchFieldLabel(page, text, right ? PageLabelRX : PageLabelLX,
                PageTop + row * PageRowStep, right ? BatchLabelWR : BatchLabelWL);
            ComboBox combo = BatchCombo(page, right ? PageCtrlRX : PageCtrlLX,
                PageTop + row * PageRowStep, right ? PageCtrlRW : PageCtrlLW, items, selected);
            AddField(page, lab, combo.Parent, row, right);
            return combo;
        }

        private ComboBox BatchFieldStyleCombo(TabPage page, string text, int row, bool right, IList<string> candidates)
        {
            Label lab = BatchFieldLabel(page, text, right ? PageLabelRX : PageLabelLX,
                PageTop + row * PageRowStep, right ? BatchLabelWR : BatchLabelWL);
            ComboBox combo = BatchStyleCombo(page, right ? PageCtrlRX : PageCtrlLX,
                PageTop + row * PageRowStep, right ? PageCtrlRW : PageCtrlLW, candidates);
            AddField(page, lab, combo.Parent, row, right);
            return combo;
        }

        /// <summary>
        /// 页内两列布局：控件保持设计宽度（186px），窗口变宽时多余空间留在右侧空白，
        /// 不拉伸输入框、不把右列推到最右；只有页宽不够设计布局时才等比压缩两列并右移贴边。
        /// </summary>
        private void LayoutBatchPages()
        {
            if (_batchTabs == null || _fields.Count == 0) return;
            // 未选中的 TabPage 在窗口缩放后 ClientSize 可能还是旧值（只有当前页被重新布局），
            // 直接用它算列宽会让三页布局不一致。统一按 TabControl 宽度推导页宽。
            int sharedPageW = _batchTabs.ClientSize.Width - PagePadRight;
            if (sharedPageW <= 0) return;
            foreach (TabPage page in _batchTabs.TabPages)
            {
                int pageW = sharedPageW;

                int leftX = PageLabelLX + BatchLabelWL + UiTheme.SpaceXS;   // 58
                int designW = PageCtrlLW;                                    // 186
                int designRight = PageCtrlRX + designW + PagePadRight;       // 设计布局右边界=548

                int ctrlW, rightX;
                if (pageW >= designRight)
                {
                    // 页面够宽：左右列都保持设计坐标，剩余宽度留白在右侧
                    ctrlW = designW;
                    rightX = PageCtrlRX;
                }
                else
                {
                    // 页面偏窄：两列等比压缩，右列贴右留 PadRight，保证不被页签裁掉
                    int deficit = designRight - pageW;
                    ctrlW = designW - (deficit + 1) / 2;
                    if (ctrlW < MinCtrlW) ctrlW = MinCtrlW;
                    rightX = Math.Max(PageCtrlRX - deficit / 2, pageW - PagePadRight - ctrlW);
                    if (rightX < leftX + ctrlW + MinColGap) rightX = leftX + ctrlW + MinColGap;
                }
                int rightLabelX = rightX - UiTheme.SpaceXS - BatchLabelWR;

                for (int i = 0; i < _fields.Count; i++)
                {
                    BatchField f = _fields[i];
                    if (f.Page != page) continue;
                    int y = PageTop + f.Row * PageRowStep;
                    f.Label.Location = new Point(f.Right ? rightLabelX : PageLabelLX,
                        y + (BatchCtrlH - UiTheme.LabelH) / 2);
                    f.Ctrl.Location = new Point(f.Right ? rightX : leftX, y);
                    f.Ctrl.Width = ctrlW;
                }

                // 值行：输入框与"清空值"按钮共享左列宽度（输入框外框由 Panel 控制，内层 Dock 填充）
                if (_valueBox != null && _valueBox.Parent != null)
                    _valueBox.Parent.Width = Math.Max(40, ctrlW - ClearBtnW - UiTheme.SpaceXS);
                if (_clearValueBtn != null)
                    _clearValueBtn.Location = new Point(leftX + ctrlW - ClearBtnW, PageTop);
            }
        }

        // 布尔字段下拉：留空=不参与修改 / 是 / 否
        private static readonly object[] YesNoItems = { "", "是", "否" };
        // 线宽选项：索引0留空=不参与修改；其后为可写回的 CAD LineWeight 枚举整数值。
        private static readonly string[] LineWeightItems =
        {
            "", "随层", "随块", "默认", "0.05 mm", "0.09 mm", "0.13 mm",
            "0.18 mm", "0.25 mm", "0.30 mm", "0.35 mm", "0.40 mm", "0.50 mm", "0.60 mm",
            "0.70 mm", "0.80 mm", "0.90 mm", "1.00 mm"
        };
        private static readonly int[] LineWeightValues =
        {
            0, -3, -2, -1, 5, 9, 13, 18, 25, 30, 35, 40, 50, 60, 70, 80, 90, 100
        };

        private void FillTypeCombo()
        {
            bool oldSync = _syncingTypeCombo;
            _syncingTypeCombo = true;   // Add 首项会自动选中，不能让它提前 ShowGroup
            try
            {
                for (int i = 0; i < _groups.Count; i++)
                    _typeCombo.Items.Add(_groups[i].Name + "（" + _groups[i].Blocks.Count + " 个）");
            }
            finally
            {
                _syncingTypeCombo = oldSync;
            }
        }

        private void TypeCombo_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_syncingTypeCombo) return;
            int idx = _typeCombo.SelectedIndex;
            // 可搜索下拉允许自由输入；输入未匹配到项时 SelectedIndex=-1，
            // 此时保持当前表格不变，避免打字过程中表格被清空。
            if (idx < 0) return;
            ResetClearValueMark();
            ShowGroup(idx);
            RememberSelectedType();
        }

        /// <summary>
        /// 可搜索下拉打字时，文字一旦与某个分组项完全一致就切过去。
        /// AutoComplete 的 SuggestAppend 只补文字、不触发 SelectedIndexChanged，
        /// 不补这个处理就会出现"框里显示管道编号、表格还在仪表标识"的错位。
        /// </summary>
        private void TypeCombo_TextChanged(object sender, EventArgs e)
        {
            if (_syncingTypeCombo) return;
            string text = _typeCombo.Text;
            if (string.IsNullOrEmpty(text)) return;
            for (int i = 0; i < _typeCombo.Items.Count; i++)
            {
                if (!string.Equals(_typeCombo.Items[i].ToString(), text, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (_typeCombo.SelectedIndex == i) return;   // 已是该项，避免重复 ShowGroup
                _syncingTypeCombo = true;
                try { _typeCombo.SelectedIndex = i; }
                finally { _syncingTypeCombo = false; }
                ResetClearValueMark();
                ShowGroup(i);
                RememberSelectedType();
                return;
            }
        }

        /// <summary>
        /// 可搜索下拉失焦时，若文字没对应到任何分组项，恢复为当前选中项的文字。
        /// 防止用户输入一半的搜索词留在框里，看起来像选中了一个不存在的块类型。
        /// </summary>
        private void TypeCombo_Validated(object sender, EventArgs e)
        {
            int idx = _typeCombo.SelectedIndex;
            if (idx < 0 || idx >= _typeCombo.Items.Count)
            {
                int cur = _groups.Count > 0 ? 0 : -1;
                if (cur >= 0 && cur < _typeCombo.Items.Count)
                    _typeCombo.Text = _typeCombo.Items[cur].ToString();
            }
            else
            {
                _typeCombo.Text = _typeCombo.Items[idx].ToString();
            }
        }

        /// <summary>
        /// 虚拟绘制模式：从分组构建纯显示数据（无任何逐行控件），灌入 VirtualGrid。
        /// 控件数量恒定为 1，与块数无关，从根上避免上千行时控件爆炸导致的卡死/崩溃。
        /// </summary>
        private void BuildVirtualMode(BlockGroup group)
        {
            // 批量栏的属性下拉框
            _columnCombo.Items.Clear();
            foreach (string tag in group.AttributeTags) _columnCombo.Items.Add(tag);
            if (_columnCombo.Items.Count > 0) _columnCombo.SelectedIndex = 0;

            var vrows = new List<VirtualRow>();
            foreach (var block in group.Blocks)
            {
                var attrMap = new Dictionary<string, AttributeSnapshot>(StringComparer.OrdinalIgnoreCase);
                foreach (var a in block.Attributes)
                    if (!string.IsNullOrEmpty(a.Tag) && !attrMap.ContainsKey(a.Tag)) attrMap[a.Tag] = a;

                int colCount = group.AttributeTags.Count;
                var values = new string[colCount];
                var colors = new int[colCount];
                var states = new CellState[colCount];
                for (int c = 0; c < group.AttributeTags.Count; c++)
                {
                    int col = c;
                    string tag = group.AttributeTags[c];
                    AttributeSnapshot attr;
                    if (attrMap.TryGetValue(tag, out attr))
                    {
                        values[col] = attr.Value ?? "";
                        colors[col] = attr.ColorIndex;
                        if (attr.IsConstant) states[col] = CellState.Constant;
                        else if (string.IsNullOrEmpty(attr.Value)) states[col] = CellState.EmptyValue;
                        else states[col] = CellState.Normal;
                    }
                    else
                    {
                        values[col] = "";
                        colors[col] = 0;
                        states[col] = CellState.Missing;
                    }

                    // 写失败待重试的格：显示草稿值（蓝色），切换分组/排序/筛选后仍可见。
                    PendingCellEdit pending;
                    if (TryGetPending(block, tag, out pending))
                    {
                        values[col] = PendingDisplayValue(pending, block, tag);
                        states[col] = CellState.Pending;
                    }
                }
                vrows.Add(new VirtualRow
                {
                    Tag = block,
                    Values = values,
                    ColorIndices = colors,
                    States = states,
                    Selected = block.IsSelected
                });
            }

            // 列宽按内容撑开，保证内容完整显示（含表头排序箭头+筛选倒三角的预留宽度）
            AutoSizeColumnsToContent(vrows);

            _virtualGrid.Columns = _columns;
            _virtualGrid.ColWidths = _colWidths;
            _allRows = vrows;
            _sortColumn = -1;
            _sortAscending = true;
            _virtualGrid.Visible = true;
            UpdateHorizontalScroll();

            // 重建表头 Label（数量=属性列数，与行数无关）
            RebuildVirtualHeader();
            _virtualHeader.Visible = true;
            _virtualHeader.BringToFront();

            ApplyVisibleRows(true, true);
            D("UI 虚拟模式构建完成，全量行数=" + vrows.Count
              + " 可见行数=" + _virtualGrid.Rows.Count + "（控件数恒为1）");
        }

        /// <summary>
        /// 由 _allRows 按当前筛选条件重算可见行并灌入表格。
        /// 筛选条件之间是"且"关系；被筛掉的行仍留在 _allRows 中，取消筛选后原样恢复。
        /// resetVertical=true 时纵回到首行（切分组、改筛选、排序都用 true）。
        /// resetHorizontal=true 时横向也回到最左，只有整表重载/切分组才用；
        /// 排序、筛选必须保留横向位置，否则双击表头排序会把表格甩回最左边。
        /// </summary>
        private void ApplyVisibleRows(bool resetVertical, bool resetHorizontal = false)
        {
            IList<VirtualRow> rows = _allRows;
            if (_filters.Count > 0)
            {
                var visible = new List<VirtualRow>();
                foreach (var vr in _allRows)
                {
                    bool keep = true;
                    foreach (var kv in _filters)
                    {
                        int col = kv.Key;
                        string value = col < vr.Values.Length ? (vr.Values[col] ?? "") : "";
                        if (!kv.Value.Contains(value)) { keep = false; break; }
                    }
                    if (keep) visible.Add(vr);
                }
                rows = visible;
            }
            _virtualGrid.Rows = rows;
            if (resetVertical)
            {
                _virtualGrid.ResetVerticalScroll();
                _syncingVScroll = true;
                try { _vScroll.Value = 0; }
                finally { _syncingVScroll = false; }
            }
            if (resetHorizontal) _virtualGrid.ResetHorizontalScroll();
            SizeVirtualGrid(rows.Count);
            UpdateHorizontalScroll();
            RefreshVirtualHeaderLayout();
            _virtualGrid.Invalidate();
            UpdateStatusVirtual(rows);
        }

        /// <summary>按列取去重值，供筛选下拉展示。空串原样保留，下拉里显示"（空白）"。</summary>
        private IList<string> CollectFilterValues(int col)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var vr in _allRows)
                if (col < vr.Values.Length) set.Add(vr.Values[col] ?? "");
            var values = new List<string>(set);
            values.Sort(StringComparer.Ordinal);
            return values;
        }

        /// <summary>
        /// 打开列筛选菜单。确定后写入筛选条件并清空所有勾选——
        /// 用户重新勾选后才可应用，从根上避免隐藏行被误写。
        /// </summary>
        private void OpenFilter(int col, SortArrowLabel label)
        {
            if (col < 0 || col >= _columns.Count) return;
            IList<string> values = CollectFilterValues(col);
            HashSet<string> current;
            ICollection<string> checkedValues = null;
            if (_filters.TryGetValue(col, out current)) checkedValues = current;

            Point anchor = label.PointToScreen(new Point(label.FilterIconX + 4,
                                                          label.Height / 2));
            D("UI 筛选 打开 列=[" + _columns[col] + "] 值=" + values.Count
              + " 锚点=" + anchor.X + "," + anchor.Y);
            // 命中行数：按当前筛选条件统计（与 ApplyVisibleRows 同一套判断），供面板标题显示
            int matched = 0;
            foreach (var vr in _allRows)
            {
                bool keep = true;
                foreach (var kv in _filters)
                {
                    int fc = kv.Key;
                    string value = fc < vr.Values.Length ? (vr.Values[fc] ?? "") : "";
                    if (!kv.Value.Contains(value)) { keep = false; break; }
                }
                if (keep) matched++;
            }
            using (var menu = new FilterDropDown(values, checkedValues, anchor,
                                                 _columns[col], matched))
            {
                menu.TopMost = true;
                var owner = FindForm();
                DialogResult result = owner != null ? menu.ShowDialog(owner) : menu.ShowDialog(this);
                D("UI 筛选 关闭 结果=" + result + " 勾选=" + menu.SelectedValues.Count);
                // CAD 停靠面板在浮层关闭后经常只重绘露出的区域，批量输入框会看起来“空了”。
                // 这里强制整控件重绘一次；文本本身不动，只修复宿主留下的脏区。
                Invalidate(true);
                Update();
                if (_valueBox != null && !_valueBox.IsDisposed) _valueBox.Refresh();
                // 排序按钮是独立动作：只排序，不提交筛选勾选，也不清空勾选。
                if (menu.SortRequested)
                {
                    SortByColumn(col, menu.SortAscending);
                    return;
                }
                if (result != DialogResult.OK) return;
                IList<string> selected = menu.SelectedValues;
                HashSet<string> existing;
                bool hasExisting = _filters.TryGetValue(col, out existing);
                if (menu.AddToExistingFilter && hasExisting)
                {
                    // Excel/WPS 的“将当前所选内容添加到筛选器”：并集保留旧值。
                    var merged = new HashSet<string>(existing, StringComparer.Ordinal);
                    merged.UnionWith(selected);
                    if (merged.Count == values.Count) _filters.Remove(col);
                    else _filters[col] = merged;
                }
                else if (selected.Count == values.Count)
                {
                    _filters.Remove(col);   // 全选=不筛选，与 Excel 一致
                }
                else
                {
                    _filters[col] = new HashSet<string>(selected, StringComparer.Ordinal);
                }
            }
            ClearAllSelections();
            ApplyVisibleRows(true);
            D("UI 筛选 列=[" + _columns[col] + "] 条件数=" + _filters.Count
              + " 可见行=" + _virtualGrid.Rows.Count);
        }

        /// <summary>清空所有分组的勾选；筛选确认后调用，确保隐藏行不参与任何写回。</summary>
        private void ClearAllSelections()
        {
            if (_model != null && _model.Blocks != null)
                foreach (var block in _model.Blocks) block.IsSelected = false;
            foreach (var vr in _allRows) vr.Selected = false;
            _syncingVirtualCheck = true;
            try { _virtualSelectAll.CheckState = CheckState.Unchecked; }
            finally { _syncingVirtualCheck = false; }
            _virtualGrid.Invalidate();
            RefreshApplyState();
        }

        /// <summary>当前行数是否超过可视高度（需要垂直滚动条）。与宽度计算无关，可独立判断。</summary>
        private bool HasVerticalScroll
        {
            get
            {
                if (_virtualGrid == null || _virtualGrid.Rows == null) return false;
                int availH = _gridHost.ClientSize.Height - PadTop - GridHeaderH - PadTop;
                if (availH < RowH) availH = RowH;
                return _virtualGrid.Rows.Count * RowH > availH;
            }
        }

        /// <summary>表格可视宽度（数据区控件宽度）= 容器宽 - 左右页边距 - 垂直滚动条宽（若显示）。</summary>
        private int ViewWidth
        {
            get
            {
                int vsw = HasVerticalScroll ? VScrollWidth : 0;
                return Math.Max(CheckWidth + MinColWidth, _gridHost.ClientSize.Width - 2 * Gap - vsw);
            }
        }

        /// <summary>表格内容总宽 = 勾选列 + 各属性列宽之和（可能超过可视宽度）。</summary>
        private int ContentWidth
        {
            get
            {
                int w = CheckWidth;
                for (int i = 0; i < _colWidths.Count; i++) w += _colWidths[i];
                return w;
            }
        }

        /// <summary>表格显示宽度：内容少时=内容宽(右边自然留白)，内容多时=可视宽(水平滚动)。</summary>
        private int TableDisplayWidth
        {
            get { return Math.Min(ContentWidth, ViewWidth); }
        }

        /// <summary>
        /// 列宽按内容自适应：取"表头最小宽（列名 + 排序箭头 + 筛选三角）"与
        /// "该列所有单元格值文字宽 + 留白"的较大值。
        /// 不设上限——内容多宽列就多宽，保证内容完整显示；放不下的部分靠水平滚动。
        /// </summary>
        private void AutoSizeColumnsToContent(IList<VirtualRow> rows)
        {
            using (Graphics g = _gridHost.CreateGraphics())
            {
                for (int c = 0; c < _columns.Count && c < _colWidths.Count; c++)
                {
                    int minW = GetMinColumnWidth(g, c);   // 表头必须放得下，列名不允许被截
                    int maxW = 0;
                    // 同一列大量重复值（XV/AIA/规格等）只测一次；避免几千行逐格 MeasureString。
                    var measured = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (var vr in rows)
                    {
                        if (c >= vr.Values.Length) continue;
                        string text = vr.Values[c] ?? "";
                        if (text.Length == 0) continue;
                        int w;
                        if (!measured.TryGetValue(text, out w))
                        {
                            w = (int)Math.Ceiling(g.MeasureString(text, FontBody).Width);
                            measured[text] = w;
                        }
                        if (w > maxW) maxW = w;
                    }
                    _colWidths[c] = Math.Max(minW, maxW + ColPad);
                }
            }
        }

        /// <summary>
        /// 数据区尺寸：高度随行数自适应（数据少时紧贴内容、不留空白格），
        /// 数据多时填满可用高度并交给 VirtualGrid 垂直滚动。
        /// 宽度为可视宽度，内容超宽部分靠水平滚动。
        /// </summary>
        private void SizeVirtualGrid(int rowCount)
        {
            int availH = _gridHost.ClientSize.Height - PadTop - GridHeaderH - PadTop - HScrollRoom;
            if (availH < RowH) availH = RowH;
            int contentH = rowCount * RowH;
            if (contentH < RowH) contentH = RowH;
            int h = Math.Min(contentH, availH);
            if (h > GridMaxH) h = GridMaxH;   // 最多 12 行，剩余高度留给说明/批量栏
            // 高度不够放全部行时只显示整行：否则末尾会露出半行（文字被裁、没有底边线），
            // 看起来像渲染残缺。宁可底部留几像素空白，也不显示半行。
            if (h < contentH) h = Math.Max(RowH, (h / RowH) * RowH);
            // 表格宽度取"内容宽"与"可视宽"的较小值：
            // 内容少时表格紧贴内容、右边自然留白；内容多时占满可视区并出现水平滚动
            int tableW = TableDisplayWidth;
            _virtualGrid.Size = new Size(tableW, h);
            // 水平滚动条紧贴数据区底部；表格区已预留 HScrollRoom，底边不会被说明栏裁掉
            _hScroll.Location = new Point(Gap, PadTop + GridHeaderH + h + HScrollGap);
            _hScroll.Width = tableW;
            _hScroll.Height = HScrollH;
            // 垂直滚动条紧贴数据区右侧；位置跟着表格右边缘，但不允许被表格/水平条盖住
            int vx = Gap + tableW;
            int maxVx = _gridHost.ClientSize.Width - _vScroll.Width - 1;
            if (vx > maxVx) vx = maxVx;
            _vScroll.Location = new Point(vx, PadTop + GridHeaderH);
            _vScroll.Height = h;
            UpdateVerticalScroll();
            _vScroll.BringToFront();
        }

        /// <summary>根据内容宽度更新水平滚动条的范围与可见性。</summary>
        private void UpdateHorizontalScroll()
        {
            int max = _virtualGrid.HorizontalScrollMax;
            if (max <= 0)
            {
                // 内容不再超宽时必须把旧偏移归零：否则表格变宽、滚动条消失后，
                // 第一列仍停在旧 ScrollX 上，看起来就是“左边被裁掉”。
                _hScroll.Visible = false;
                if (_hScroll.Value != 0) _hScroll.Value = 0;
                if (_virtualGrid.ScrollX != 0) _virtualGrid.ScrollX = 0;
                ApplyHeaderScroll();
                _virtualGrid.Update();
                return;
            }
            _hScroll.Visible = true;
            // HScrollBar 实际最大 Value = Maximum - LargeChange + 1，故加回 LargeChange - 1
            _hScroll.Maximum = max + _hScroll.LargeChange - 1;
            int gridX = Math.Min(_virtualGrid.ScrollX, max);
            if (gridX != _virtualGrid.ScrollX)
            {
                _virtualGrid.ScrollX = gridX;
                ApplyHeaderScroll();
            }
            int v = Math.Min(_hScroll.Value, max);
            if (v != _hScroll.Value) _hScroll.Value = v;
            else ApplyHeaderScroll();
        }

        private void HScroll_ValueChanged(object sender, EventArgs e)
        {
            // 拖动条到最右时 Value 可能超过内容最大偏移，钳制后同步给表格
            int max = _virtualGrid.HorizontalScrollMax;
            int v = Math.Min(_hScroll.Value, max);
            if (_virtualGrid.ScrollX != v)
                _virtualGrid.ScrollX = v;
            ApplyHeaderScroll();
            // 表头是子控件（改 Location 立即生效），数据区是自绘（Invalidate 异步），
            // 宿主下拖动时会出现"表头先走、数据后走"。强制同步重绘一次，两处同帧更新。
            _virtualGrid.Update();
        }

        /// <summary>Shift+滚轮导致表格自身滚动时，反向同步滚动条。</summary>
        private void SyncHorizontalScroll()
        {
            if (_syncingHScroll) return;
            _syncingHScroll = true;
            try
            {
                _hScroll.Value = Math.Min(_virtualGrid.ScrollX, _hScroll.Maximum);
            }
            finally
            {
                _syncingHScroll = false;
            }
            ApplyHeaderScroll();
            _virtualGrid.Update();
        }

        private bool _syncingHScroll;

        /// <summary>根据内容高度更新垂直滚动条的范围与可见性。</summary>
        private void UpdateVerticalScroll()
        {
            int max = _virtualGrid.VerticalScrollMax;
            _vScroll.Visible = max > 0;
            if (!_vScroll.Visible) return;
            // VScrollBar 实际最大 Value = Maximum - LargeChange + 1
            _vScroll.Maximum = max + _vScroll.LargeChange - 1;
            int v = Math.Min(_vScroll.Value, max);
            if (v != _vScroll.Value) _vScroll.Value = v;
            _vScroll.BringToFront();
        }

        private void VScroll_ValueChanged(object sender, EventArgs e)
        {
            if (_syncingVScroll) return;
            int max = _virtualGrid.VerticalScrollMax;
            int v = Math.Min(_vScroll.Value, max);
            if (_virtualGrid.ScrollY != v)
                _virtualGrid.ScrollY = v;
        }

        private bool _syncingVScroll;

        /// <summary>滚轮导致表格自身垂直滚动时，反向同步滚动条滑块。</summary>
        private void SyncVerticalScroll()
        {
            if (_syncingVScroll) return;
            _syncingVScroll = true;
            try
            {
                _vScroll.Value = Math.Min(_virtualGrid.ScrollY, _vScroll.Maximum);
            }
            finally
            {
                _syncingVScroll = false;
            }
        }

        /// <summary>表头列名随水平滚动平移，勾选列全选框保持冻结。</summary>
        private void ApplyHeaderScroll()
        {
            int sx = _virtualGrid.ScrollX;
            foreach (Control ctl in _headerDataPanel.Controls)
            {
                var label = ctl as Label;
                if (label == null || label.Tag == null) continue;
                int col = (int)label.Tag;
                if (col < 0 || col >= _columns.Count) continue;
                label.Location = new Point(ColumnX(col) + 2 - sx - CheckWidth, GridHeaderLabelY);
            }
            RefreshHeaderColumnLines();
        }

        /// <summary>
        /// 重建表头的列名 Label（属性列数很少，用普通控件保证宿主下可靠显示）。
        /// 列名放在起始于 CheckWidth 的数据区面板里：水平滚动时列名左移，被面板左边界裁掉，
        /// 天然不会压到冻结列的勾选框上。
        /// </summary>
        private void RebuildVirtualHeader()
        {
            // 清掉上一组的列名（含边框线），冻结列面板是兄弟控件，不受影响
            for (int i = _headerDataPanel.Controls.Count - 1; i >= 0; i--)
                _headerDataPanel.Controls[i].Dispose();
            _hdrColumnLines.Clear();

            _virtualHeader.Size = new Size(TableDisplayWidth, GridHeaderH);
            _headerDataPanel.Bounds = new Rectangle(CheckWidth, 0,
                Math.Max(0, TableDisplayWidth - CheckWidth), GridHeaderH);
            UpdateHeaderOuterBorder(TableDisplayWidth);
            for (int c = 0; c < _columns.Count; c++)
            {
                int col = c;
                var label = new SortArrowLabel
                {
                    Tag = c,
                    Text = _columns[c],
                    Location = new Point(ColumnX(c) + 2 - _virtualGrid.ScrollX - CheckWidth, GridHeaderLabelY),
                    Size = new Size(_colWidths[c] - 4, GridHeaderH - 4),
                    ForeColor = TextMain, Font = FontHead, BackColor = BgHead,
                    // 属性列都提供筛选。
                    ShowFilter = true, FilterColor = TextSub, FilterActiveColor = Accent,
                    SortColor = Accent,
                    FilterActive = _filters.ContainsKey(c)
                };
                // 筛选/排序一体化图标用真实 Button 子控件承接点击。CAD Palette 对
                // Label 的 Click/MouseUp 事件派发不稳定（MouseMove 能到、按下/抬起
                // 会被吞），独立按钮是宿主下唯一可靠的点击入口；漏斗与排序箭头
                // 都由按钮的 Paint 绘制。
                var filterButton = new Button
                {
                    FlatStyle = FlatStyle.Flat,
                    BackColor = HeaderButtonBg,
                    ForeColor = TextSub,
                    TabStop = false,
                    Cursor = Cursors.Hand,
                    Text = string.Empty,
                    Size = new Size(SortArrowLabel.IconAreaWidth,
                        Math.Min(SortArrowLabel.IconAreaWidth, GridHeaderH - 4)),
                    Location = new Point(
                        Math.Max(0, label.Width - SortArrowLabel.IconAreaWidth - 2), 0),
                    Anchor = AnchorStyles.Top | AnchorStyles.Right
                };
                filterButton.FlatAppearance.BorderSize = 1;
                filterButton.FlatAppearance.BorderColor = HeaderButtonBorder;
                filterButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(228, 234, 242);
                filterButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(214, 224, 238);
                filterButton.Paint += (s, e) =>
                {
                    var g = e.Graphics;
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    bool active = label.FilterActive;
                    SortDirection dir = label.Direction;
                    Color icon = active ? Accent : TextSub;

                    // 左：漏斗（无筛选空心，有筛选实心）。20×20 方按钮内，
                    // 漏斗保持在左上，右下角留给小箭头。
                    // 漏斗位置固定：排序/非排序都从同一 x 起画，只有右下角
                    // 是否出现箭头变化，避免图标看起来左右跳动。
                    int fx = 3;
                    int fy = 2;
                    var funnel = new[]
                    {
                        new Point(fx, fy),
                        new Point(fx + 11, fy),
                        new Point(fx + 7, fy + 4),
                        new Point(fx + 7, fy + 8),
                        new Point(fx + 3, fy + 11),
                        new Point(fx + 3, fy + 4)
                    };
                    if (active)
                    {
                        using (var brush = new SolidBrush(icon))
                            g.FillPolygon(brush, funnel);
                    }
                    else
                    {
                        using (var pen = new Pen(icon, 1.3f))
                            g.DrawPolygon(pen, funnel);
                    }

                    // 右：排序方向（升序向上、降序向下）。箭头放大到 5×8，
                    // 仍贴在漏斗右下角外侧；20×20 按钮内右/下各留 1px。
                    if (dir != SortDirection.None)
                    {
                        int ax = 17;
                        int top = 10;
                        using (var pen = new Pen(Accent, 1.3f))
                        {
                            if (dir == SortDirection.Ascending)
                            {
                                g.DrawLine(pen, ax, top + 6, ax, top + 2);
                                g.FillPolygon(pen.Brush, new[]
                                {
                                    new Point(ax - 2, top + 3),
                                    new Point(ax + 2, top + 3),
                                    new Point(ax, top)
                                });
                            }
                            else
                            {
                                g.DrawLine(pen, ax, top, ax, top + 5);
                                g.FillPolygon(pen.Brush, new[]
                                {
                                    new Point(ax - 2, top + 5),
                                    new Point(ax + 2, top + 5),
                                    new Point(ax, top + 8)
                                });
                            }
                        }
                    }
                };
                filterButton.Click += (s, e) =>
                {
                    D("UI 筛选 按钮命中 列=[" + _columns[col] + "]");
                    OpenFilter(col, label);
                };
                if (_statusTip != null)
                    _statusTip.SetToolTip(filterButton, "筛选和排序");
                label.Controls.Add(filterButton);
                // 表头文字区只负责选择/拖动；筛选和排序统一由右侧真实按钮承接。
                // 保留 MouseDown 转发给表头拖动逻辑，避免整列不能拖动。
                label.MouseDown += (s, e) =>
                {
                    if (e.Button != MouseButtons.Left) return;
                    HeaderMouseDown(PanelPointFrom((Control)s, e.Location));
                };
                label.MouseDoubleClick += (s, e) =>
                {
                    if (_suppressHeaderClick) return;
                    var lb = s as Control;
                    if (lb == null || lb.IsDisposed) return;
                    int hitCol = HeaderDividerAt(PanelPointFrom(lb, e.Location));
                    if (hitCol >= 0) VirtualHeaderEdgeDoubleClicked(hitCol);
                };
                // 分隔线拖动：标签盖住了列宽的大部分，事件转发到面板统一坐标处理
                label.MouseMove += HeaderLabelMouseMove;
                label.MouseDown += HeaderLabelMouseDown;
                label.MouseUp += HeaderLabelMouseUp;
                label.MouseLeave += (s, e) =>
                {
                    var lb = s as Control;
                    if (lb != null && !lb.IsDisposed) lb.Cursor = Cursors.Default;
                };
                _headerDataPanel.Controls.Add(label);
            }
            AddHeaderBorder();
        }

        /// <summary>冻结列表头的边线：面板独立于数据区，四边线在本面板内补画，避免缺边。</summary>
        private void AddFrozenHeaderBorders()
        {
            _frozenHeaderCell.Controls.Add(new Label
            {
                Location = new Point(0, 0), Size = new Size(CheckWidth, BorderLineW),
                BackColor = TableBorder, Enabled = false
            });
            _frozenHeaderCell.Controls.Add(new Label
            {
                Location = new Point(0, GridHeaderH - BorderLineW), Size = new Size(CheckWidth, BorderLineW),
                BackColor = TableBorder, Enabled = false
            });
            _frozenHeaderCell.Controls.Add(new Label
            {
                Location = new Point(0, 0), Size = new Size(BorderLineW, GridHeaderH),
                BackColor = TableBorder, Enabled = false
            });
            // 冻结分隔线（与数据区的 CheckWidth 竖线对齐）
            _frozenHeaderCell.Controls.Add(new Label
            {
                Name = "hdrFreezeLine", Location = new Point(CheckWidth - BorderLineW, 0),
                Size = new Size(BorderLineW, GridHeaderH),
                BackColor = TableBorder, Enabled = false
            });
        }

        /// <summary>
        /// 表头最外层边框：直接挂在 _virtualHeader 上并置顶。原先把线挂在
        /// 冻结面板/数据面板内部，列标签和按钮在部分宿主主题下会把 1px 线盖住，
        /// 表现为表头外沿缺线。外框独立于内部控件，始终盖在最上层。
        /// </summary>
        private void AddHeaderOuterBorder()
        {
            _hdrOuterTop = NewHeaderBorderLabel("hdrOuterTop");
            _hdrOuterBottom = NewHeaderBorderLabel("hdrOuterBottom");
            _hdrOuterLeft = NewHeaderBorderLabel("hdrOuterLeft");
            _hdrOuterRight = NewHeaderBorderLabel("hdrOuterRight");
            _hdrOuterFreeze = NewHeaderBorderLabel("hdrOuterFreeze");
            // 挂到 _gridHost 这一层，而不是 _virtualHeader 内部：它与表头是兄弟控件，
            // 加在表头之后即位于整个表头上方，不会被列标签/按钮/内部面板盖住。
            _gridHost.Controls.Add(_hdrOuterTop);
            _gridHost.Controls.Add(_hdrOuterBottom);
            _gridHost.Controls.Add(_hdrOuterLeft);
            _gridHost.Controls.Add(_hdrOuterRight);
            _gridHost.Controls.Add(_hdrOuterFreeze);
            UpdateHeaderOuterBorder(TableDisplayWidth);
        }

        private Panel NewHeaderBorderLabel(string name)
        {
            // 用 Panel 而不是禁用 Label：部分宿主主题下禁用 Label 的 1px
            // BackColor 不绘制，正是“表头外沿线消失”的来源。Panel 只占 1px，
            // 不会挡列名/按钮的点击。
            return new Panel
            {
                Name = name,
                BackColor = TableBorder,
                TabStop = false
            };
        }

        private void UpdateHeaderOuterBorder(int width)
        {
            if (_hdrOuterTop == null) return;
            int w = Math.Max(1, width);
            int left = Gap;
            int top = PadTop;
            _hdrOuterTop.SetBounds(left, top, w, BorderLineW);
            _hdrOuterBottom.SetBounds(left, top + GridHeaderH - BorderLineW, w, BorderLineW);
            _hdrOuterLeft.SetBounds(left, top, BorderLineW, GridHeaderH);
            _hdrOuterRight.SetBounds(left + w - BorderLineW, top, BorderLineW, GridHeaderH);
            _hdrOuterFreeze.SetBounds(left + CheckWidth - BorderLineW, top, BorderLineW, GridHeaderH);
            foreach (var line in new[] { _hdrOuterTop, _hdrOuterBottom, _hdrOuterLeft, _hdrOuterRight, _hdrOuterFreeze })
                line.BringToFront();
            RefreshHeaderColumnLines();
        }

        /// <summary>
        /// 表头内部列分隔线：每个属性列左边界一条 1px，和下方数据区列线对齐。
        /// 同样挂到 _gridHost 并置顶，避免被表头列标签盖住；1px 面板把鼠标
        /// 事件转回 _headerDataPanel，列宽拖动/双击自适应仍然有效。
        /// </summary>
        private void RefreshHeaderColumnLines()
        {
            if (_gridHost == null) return;
            if (_columns == null || _columns.Count == 0 || _headerDataPanel == null)
            {
                RemoveAllHeaderColumnLines();
                return;
            }

            int sx = _virtualGrid.ScrollX;
            int leftLimit = CheckWidth;
            int rightLimit = TableDisplayWidth - 1;
            var wanted = new HashSet<int>();
            for (int c = 0; c < _columns.Count; c++)
            {
                int x = ColumnX(c) - sx - CheckWidth;
                if (x > leftLimit && x < rightLimit) wanted.Add(c);
            }

            // 拖动列宽时每帧都在这里：只移动已有的 1px 线，不再 Dispose/新建。
            // 旧实现每帧重建子控件，旧线像素来不及擦除，拖动时就会出现重影/延迟。
            for (int i = _hdrColumnLines.Count - 1; i >= 0; i--)
            {
                Panel old = _hdrColumnLines[i];
                int col = old.Tag is int ? (int)old.Tag : -1;
                if (old.IsDisposed || !wanted.Contains(col))
                {
                    if (old.Parent != null) old.Parent.Controls.Remove(old);
                    if (!old.IsDisposed) old.Dispose();
                    _hdrColumnLines.RemoveAt(i);
                }
            }

            foreach (int c in wanted)
            {
                Panel line = null;
                foreach (Panel candidate in _hdrColumnLines)
                {
                    if (candidate.Tag is int && (int)candidate.Tag == c)
                    {
                        line = candidate;
                        break;
                    }
                }
                if (line == null)
                {
                    line = new Panel
                    {
                        Tag = c,
                        Size = new Size(BorderLineW, GridHeaderH),
                        BackColor = TableBorder,
                        TabStop = false,
                        Cursor = Cursors.SizeWE
                    };
                    line.MouseDown += (s, e) => ForwardHeaderMouse((Panel)s, e, 0);
                    line.MouseMove += (s, e) => ForwardHeaderMouse((Panel)s, e, 1);
                    line.MouseUp += (s, e) => ForwardHeaderMouse((Panel)s, e, 2);
                    line.MouseDoubleClick += (s, e) => ForwardHeaderMouse((Panel)s, e, 3);
                    _headerDataPanel.Controls.Add(line);
                    line.BringToFront();
                    _hdrColumnLines.Add(line);
                }
                line.Location = new Point(ColumnX(c) - sx - CheckWidth, 0);
                line.Size = new Size(BorderLineW, GridHeaderH);
            }
            _headerDataPanel.Invalidate(true);
        }

        private void RemoveAllHeaderColumnLines()
        {
            foreach (var line in _hdrColumnLines)
            {
                if (line.Parent != null) line.Parent.Controls.Remove(line);
                if (!line.IsDisposed) line.Dispose();
            }
            _hdrColumnLines.Clear();
        }

        private void ForwardHeaderMouse(Panel line, MouseEventArgs e, int kind)
        {
            // 自动列宽会重排可见列线；双击/拖动产生的后续鼠标消息可能仍指向
            // 已经 Dispose 的 1px Panel，直接 PointToScreen 会抛 ObjectDisposedException。
            if (line == null || line.IsDisposed || _headerDataPanel == null || _headerDataPanel.IsDisposed)
                return;
            Point p = _headerDataPanel.PointToClient(line.PointToScreen(e.Location));
            var args = new MouseEventArgs(e.Button, e.Clicks, p.X, p.Y, e.Delta);
            if (kind == 0) HeaderPanelMouseDown(_headerDataPanel, args);
            else if (kind == 1) HeaderPanelMouseMove(_headerDataPanel, args);
            else if (kind == 2) HeaderPanelMouseUp(_headerDataPanel, args);
            else HeaderPanelMouseDoubleClick(_headerDataPanel, args);
        }

        /// <summary>数据区表头的上/右/下边框（左边框与冻结线由冻结面板负责）。</summary>
        private void AddHeaderBorder()
        {
            int w = Math.Max(0, TableDisplayWidth - CheckWidth);
            _headerDataPanel.Controls.Add(new Label
            {
                Name = "hdrBorder", Location = new Point(0, 0), Size = new Size(w, BorderLineW),
                BackColor = TableBorder, Enabled = false
            });
            _headerDataPanel.Controls.Add(new Label
            {
                Name = "hdrBorderRight", Location = new Point(w - BorderLineW, 0), Size = new Size(BorderLineW, GridHeaderH),
                BackColor = TableBorder, Enabled = false
            });
            // 底边：表头与数据区的分隔线
            _headerDataPanel.Controls.Add(new Label
            {
                Name = "hdrBorder", Location = new Point(0, GridHeaderH - BorderLineW), Size = new Size(w, BorderLineW),
                BackColor = TableBorder, Enabled = false
            });
        }

        /// <summary>列宽变化后同步表头布局。</summary>
        private void RefreshVirtualHeaderLayout()
        {
            int w = TableDisplayWidth;
            int dataW = Math.Max(0, w - CheckWidth);
            int sx = _virtualGrid.ScrollX;
            _virtualHeader.Size = new Size(w, GridHeaderH);
            _headerDataPanel.Bounds = new Rectangle(CheckWidth, 0, dataW, GridHeaderH);
            UpdateHeaderOuterBorder(w);
            foreach (Control ctl in _headerDataPanel.Controls)
            {
                if (ctl.Name == "hdrBorder")
                {
                    ctl.Width = dataW;                                      // 上/下横线
                    if (ctl.Height > 1) ctl.Location = new Point(0, 0);      // 理论上无竖线，保底
                    continue;
                }
                if (ctl.Name == "hdrBorderRight")
                {
                    ctl.Location = new Point(dataW - BorderLineW, 0);   // 右边框竖线保持在最右
                    continue;
                }
                var label = ctl as Label;
                if (label == null || label.Tag == null) continue;
                int col = (int)label.Tag;
                if (col < 0 || col >= _columns.Count) continue;
                label.Location = new Point(ColumnX(col) + 2 - sx - CheckWidth, GridHeaderLabelY);
                label.Size = new Size(_colWidths[col] - 4, GridHeaderH - 4);
                label.Text = _columns[col];
                // 表头文字始终保持深灰；排序/筛选状态只由右侧按钮表达。
                var arrowLabel = label as SortArrowLabel;
                label.ForeColor = TextMain;
                bool sorted = col == _sortColumn;
                bool filtered = _filters.ContainsKey(col);
                if (arrowLabel != null)
                {
                    arrowLabel.Direction = sorted
                        ? (_sortAscending ? SortDirection.Ascending : SortDirection.Descending)
                        : SortDirection.None;
                    arrowLabel.FilterActive = filtered;
                    StyleHeaderButton(arrowLabel, sorted || filtered);
                }
            }
        }

        /// <summary>表头筛选/排序按钮的底色：常驻浅色；有筛选或排序时换浅蓝底和强调色边框。</summary>
        private static void StyleHeaderButton(SortArrowLabel label, bool highlighted)
        {
            if (label == null || label.Controls.Count == 0) return;
            var button = label.Controls[0] as Button;
            if (button == null) return;
            button.BackColor = highlighted ? HeaderButtonActiveBg : HeaderButtonBg;
            button.FlatAppearance.BorderColor = highlighted ? Accent : HeaderButtonBorder;
            button.FlatAppearance.MouseOverBackColor = highlighted
                ? Color.FromArgb(210, 226, 246)
                : Color.FromArgb(218, 228, 240);
            button.FlatAppearance.MouseDownBackColor = Color.FromArgb(202, 218, 238);
            button.Invalidate();
        }

        /// <summary>状态栏改文案或改宽度时同步悬停提示：文字被省略号截断才挂全文，放得下就不弹。</summary>
        private void StatusTextChanged(object sender, EventArgs e)
        {
            if (_statusTip == null || _statusLabel == null) return;
            string text = _statusLabel.Text ?? string.Empty;
            int width = _statusLabel.ClientSize.Width;
            if (width <= 0)
            {
                _statusTip.SetToolTip(_statusLabel, text);
                return;
            }
            int availableH = _statusLabel.ClientSize.Height - _statusLabel.Padding.Vertical;
            Size measured = TextRenderer.MeasureText(
                text, _statusLabel.Font, new Size(width, int.MaxValue),
                TextFormatFlags.NoPadding | TextFormatFlags.WordBreak);
            _statusTip.SetToolTip(_statusLabel, measured.Height > availableH ? text : string.Empty);
        }

        private void UpdateStatusVirtual(IList<VirtualRow> rows)
        {
            // 成功结果/错误/警告优先显示；普通选择计数不覆盖它们。
            // 但全选框三态仍必须同步，不能因为状态区被占用就跳过。
            bool showText = _statusPriority < 2;
            int selected = 0;
            foreach (var r in rows) if (r.Selected) selected++;
            string text = "已选 " + selected + " / " + rows.Count + " 行";
            if (_pendingEdits.Count > 0)
                text += " · 失败待重试 " + _pendingEdits.Count + " 格";
            if (selected == 0)
                text += " · 勾选行后填写批量值，或双击单元格逐格修改";
            else
                text += " · 填写批量值后点“应用修改”";
            if (_filters.Count > 0)
                text += "（筛选后可见 " + rows.Count + " / 共 " + _allRows.Count + " 行；仅对可见勾选行生效）";
            int other = CountSelectedOtherGroups();
            if (other > 0) text += "　（其它分组另有 " + other + " 行勾选，本次仅作用于当前分组）";
            if (showText)
            {
                _statusLabel.ForeColor = UiTheme.TextSub;
                _statusLabel.Text = text;
            }
            int state = selected == 0 ? 0 : selected == rows.Count ? 2 : 1;
            // 同步表头全选框三态（防止 CheckStateChanged 回调全选）
            _syncingVirtualCheck = true;
            try
            {
                _virtualSelectAll.CheckState = state == 0 ? CheckState.Unchecked :
                                               state == 2 ? CheckState.Checked : CheckState.Indeterminate;
            }
            finally
            {
                _syncingVirtualCheck = false;
            }
        }

        /// <summary>定位按钮：把当前活动单元格所在行对应的块居中高亮到图纸。</summary>
        private void LocateButton_Click(object sender, EventArgs e)
        {
            int row, col;
            if (!_virtualGrid.GetActiveCell(out row, out col))
            {
                _statusLabel.Text = "请先单击表格中的一行，再点定位。";
                return;
            }
            if (_virtualGrid.Rows == null || row < 0 || row >= _virtualGrid.Rows.Count) return;
            var block = _virtualGrid.Rows[row].Tag as BlockSnapshot;
            if (block == null || string.IsNullOrEmpty(block.Handle)) return;
            bool ok = _editor.LocateBlock(block.Handle);
            _statusPriority = ok ? 1 : 4;
            _statusLabel.ForeColor = ok ? UiTheme.TextSub : UiTheme.ErrorText;
            _statusLabel.Text = ok ? "已在图纸中定位并高亮该块。"
                                   : (_editor.LastLocateError ?? "定位失败，请重新执行 BLKATTCHANGE 选择块。");
        }

        /// <summary>
        /// CAD 里按了 Ctrl+Z / U / REDO 后由 BlockPalette 调用：重读图纸、刷新表格。
        /// 与「刷新」按钮的区别：这里保留用户的勾选和当前块类型，不弹“放弃草稿”确认，
        /// 因为撤销是用户主动操作，不应该把面板选择也一起清掉。
        /// </summary>
        public void SyncFromDrawing()
        {
            if (_syncingFromDrawing || _editor == null || _model == null || !Visible) return;
            // 用户正在单元格编辑框里按 Ctrl+Z 时，撤销属于文本框，不要掀掉编辑器。
            if (_cellEditor != null && !_cellEditor.IsDisposed) return;

            _syncingFromDrawing = true;
            try
            {
                string groupName = null;
                if (_typeCombo != null && _typeCombo.SelectedIndex >= 0
                    && _typeCombo.SelectedIndex < _groups.Count)
                {
                    groupName = _groups[_typeCombo.SelectedIndex].Name;
                }

                // 跨组勾选也要保留：BlockSnapshot.IsSelected 是跨组状态的唯一来源。
                var selectedHandles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (_model.Blocks != null)
                {
                    foreach (BlockSnapshot b in _model.Blocks)
                    {
                        if (b != null && b.IsSelected && !string.IsNullOrEmpty(b.Handle))
                            selectedHandles.Add(b.Handle);
                    }
                }

                BlockAttributeEditor.RefreshResult result = _editor.RefreshFromDrawing(_model);
                if (result == null || result.Model == null) return;

                SuspendLayout();
                try
                {
                    Reload(_editor, result.Model, _diag, true);   // 跳过草稿确认：撤销不应丢失败草稿
                }
                finally
                {
                    ResumeLayout(true);
                }

                if (_model.Blocks != null)
                {
                    foreach (BlockSnapshot b in _model.Blocks)
                    {
                        if (b != null) b.IsSelected = selectedHandles.Contains(b.Handle);
                    }
                }

                int newIndex = 0;
                if (groupName != null)
                {
                    newIndex = -1;
                    for (int i = 0; i < _groups.Count; i++)
                    {
                        if (string.Equals(_groups[i].Name, groupName, StringComparison.Ordinal))
                        {
                            newIndex = i;
                            break;
                        }
                    }
                    if (newIndex < 0) newIndex = 0;
                }
                if (_typeCombo != null && _groups.Count > 0)
                {
                    _typeCombo.SelectedIndex = newIndex;
                    ShowGroup(newIndex);
                }

                UpdateStatusVirtual(_virtualGrid.Rows);
                RefreshApplyState();
                _virtualGrid.Invalidate();
                _statusPriority = 1;
                _statusLabel.ForeColor = UiTheme.TextSub;
                _statusLabel.Text = "检测到图纸撤销/重做，表格已同步"
                    + (selectedHandles.Count > 0 ? "（保留原勾选）" : "") + "。";
                D("UI 撤销同步：块=" + _model.Blocks.Count + " 勾选=" + selectedHandles.Count
                  + " 移除=" + result.Removed);
            }
            catch (System.Exception ex)
            {
                _statusPriority = 4;
                _statusLabel.ForeColor = UiTheme.ErrorText;
                _statusLabel.Text = "图纸撤销后同步表格失败：" + ex.Message + "；可手动点「刷新」。";
                D("UI 撤销同步异常：" + ex.GetType().Name + " - " + ex.Message);
            }
            finally
            {
                _syncingFromDrawing = false;
            }
        }

        /// <summary>
        /// 导出按钮：把当前表格（勾选、块名、句柄、属性列）写成 .xlsx。
        /// 默认文件名取当前 CAD 图纸名；只导出当前分组、当前筛选后可见的行。
        /// </summary>
        private void ExportButton_Click(object sender, EventArgs e)
        {
            try
            {
                if (_virtualGrid == null || _virtualGrid.Rows == null || _virtualGrid.Rows.Count == 0)
                {
                    _statusPriority = 3;
                    _statusLabel.ForeColor = UiTheme.ErrorText;
                    _statusLabel.Text = "当前表格没有可导出的数据。";
                    return;
                }

                string drawingName = _editor == null ? null : _editor.GetDrawingName();
                string baseName = string.IsNullOrEmpty(drawingName)
                    ? "块属性"
                    : Path.GetFileNameWithoutExtension(drawingName);
                if (string.IsNullOrEmpty(baseName)) baseName = "块属性";

                using (var dialog = new SaveFileDialog())
                {
                    dialog.Title = "导出表格";
                    dialog.Filter = "Excel 工作簿 (*.xlsx)|*.xlsx";
                    dialog.DefaultExt = "xlsx";
                    dialog.AddExtension = true;
                    dialog.OverwritePrompt = true;
                    dialog.FileName = baseName + ".xlsx";
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;

                    var headers = new List<string> { "勾选", "块名", "句柄" };
                    headers.AddRange(_columns);

                    var rows = new List<IList<string>>();
                    foreach (VirtualRow row in _virtualGrid.Rows)
                    {
                        var block = row.Tag as BlockSnapshot;
                        var values = new List<string>
                        {
                            row.Selected ? "是" : "",
                            block == null ? "" : block.EffectiveName,
                            block == null ? "" : block.Handle
                        };
                        for (int c = 0; c < _columns.Count; c++)
                            values.Add(c < row.Values.Length ? row.Values[c] : "");
                        rows.Add(values);
                    }

                    XlsxTableWriter.Write(dialog.FileName, headers, rows);

                    _statusPriority = 2;
                    _statusLabel.ForeColor = UiTheme.TextMain;
                    _statusLabel.Text = "已导出 " + rows.Count + " 行到：" + dialog.FileName;
                    if (_statusTimer != null)
                    {
                        _statusTimer.Stop();
                        _statusTimer.Start();
                    }
                }
            }
            catch (Exception ex)
            {
                _statusPriority = 4;
                _statusLabel.ForeColor = UiTheme.ErrorText;
                _statusLabel.Text = "导出失败：" + ex.Message;
                if (_diag != null) _diag("导出表格失败：" + ex.GetType().Name + " - " + ex.Message);
            }
        }

        /// <summary>
        /// 从图纸刷新按钮：按当前这批块的句柄从图纸重读最新属性，把表格对齐到图纸真相。
        /// 表格基于快照，用户在 CAD 里直接改属性或撤销后表格会陈旧；若不更新就批量应用，
        /// 旧值会覆盖图纸里刚改对的值。只读，不进撤销栈。
        /// 勾选全部清空（用户决定）、失效块移除、筛选清空（Reload→ShowGroup 自带）。
        /// </summary>
        private void RefreshButton_Click(object sender, EventArgs e)
        {
            if (_editor == null)
            {
                _statusLabel.Text = "尚无数据，请先执行 BLKATTCHANGE 选择块。";
                return;
            }
            if (_model == null)
            {
                _editor.RegenDrawing();
                _statusLabel.ForeColor = UiTheme.TextSub;
                _statusLabel.Text = "已刷新图纸显示；当前没有表格数据，请先选择块。";
                return;
            }

            Cursor = Cursors.WaitCursor;
            _refreshBtn.Enabled = false;
            _selectBtn.Enabled = false;
            try
            {
                // 刷新会用图纸当前值重建表格，写失败草稿不能静默丢；先问，再清勾选。
                if (!ConfirmDiscardPending("刷新")) return;
                _pendingEdits.Clear();
                ClearAllSelections();   // 先清勾选：刷新后状态不继承旧选择
                BlockAttributeEditor.RefreshResult result = _editor.RefreshFromDrawing(_model);

                // Reload 原地换数据（保留控件与样式目录）；按图纸记忆恢复用户原分组
                int before = _model.Blocks == null ? 0 : _model.Blocks.Count;
                SuspendLayout();
                try
                {
                    Reload(_editor, result.Model, _diag, true);
                }
                finally
                {
                    ResumeLayout(true);
                }

                // 纯表格刷新只重读数据；图纸本身没有改动，不能全图 REGEN。
                // 9155 个块时 RegenDrawing 会卡好几秒，这是空载点“刷新”卡顿的主因。
                _statusLabel.ForeColor = UiTheme.TextSub;
                string msg = "已重读表格：" + result.Model.Blocks.Count + " 个块";
                if (result.Removed > 0) msg += "；移除 " + result.Removed + " 个已删除的块";
                if (result.Model.Blocks.Count == 0) msg += "（当前图纸已无这些块，请重新执行 BLKATTCHANGE）";
                _statusLabel.Text = msg;
                D("UI 刷新：原=" + before + " 新=" + result.Model.Blocks.Count
                  + " 移除=" + result.Removed);
            }
            catch (System.Exception ex)
            {
                _statusLabel.ForeColor = UiTheme.ErrorText;
                _statusLabel.Text = "刷新失败：" + ex.Message;
                D("UI 刷新异常：" + ex.GetType().Name + " - " + ex.Message);
            }
            finally
            {
                _refreshBtn.Enabled = true;
                _selectBtn.Enabled = true;
                Cursor = Cursors.Default;
            }
        }

        /// <summary>
        /// 选块按钮：不关面板，直接在图纸中重新框选一批块，原地替换表格。
        /// 先选到新数据再确认丢弃旧失败草稿；用户取消选择时保留当前表格和草稿。
        /// </summary>
        private void SelectBlocksButton_Click(object sender, EventArgs e)
        {
            if (_editor == null)
            {
                _statusLabel.Text = "面板尚未载入数据，请先执行 BLKATTCHANGE。";
                return;
            }

            Cursor = Cursors.WaitCursor;
            _selectBtn.Enabled = false;
            _refreshBtn.Enabled = false;
            _statusLabel.ForeColor = UiTheme.TextSub;
            _statusLabel.Text = "请在图纸中框选要编辑的块…";
            Application.DoEvents();   // 先把提示画出来，再进入阻塞的 CAD 选择

            EditorModel model = null;
            try
            {
                model = _editor.Load();
            }
            catch (System.Exception ex)
            {
                _statusLabel.ForeColor = UiTheme.ErrorText;
                _statusLabel.Text = "重新选择块失败：" + ex.Message;
                D("UI 重新选择块异常：" + ex.GetType().Name + " - " + ex.Message);
                return;
            }
            finally
            {
                _selectBtn.Enabled = true;
                _refreshBtn.Enabled = true;
                Cursor = Cursors.Default;
            }

            if (model == null || model.Blocks == null || model.Blocks.Count == 0)
            {
                _statusLabel.ForeColor = UiTheme.TextSub;
                _statusLabel.Text = "未选择到带属性的块，当前表格保持不变。";
                return;
            }

            // 新数据已经选到，再问是否丢弃旧的失败草稿；选“否”则新选择作废、旧表保留。
            if (_pendingEdits.Count > 0 && !ConfirmDiscardPending("重新选择块"))
            {
                _statusLabel.ForeColor = UiTheme.TextSub;
                _statusLabel.Text = "已取消重新选择，当前表格和失败草稿保留。";
                return;
            }

            _pendingEdits.Clear();
            UpdatePendingUi();
            Reload(_editor, model, _diag, true);
            _statusLabel.ForeColor = UiTheme.TextSub;
            string selectMsg = "已重新选择 " + model.Blocks.Count + " 个块（" + _groups.Count
                               + " 组）。双击单元格编辑，改完回车立即写图。";
            if (!string.IsNullOrEmpty(LastTypeMemoryFallback))
                selectMsg += " 上次类型『" + LastTypeMemoryFallback + "』不在本次选择中，已显示第一组。";
            _statusLabel.Text = selectMsg;
            D("UI 重新选择块：块=" + model.Blocks.Count + " 组=" + _groups.Count);
        }

        /// <summary>
        /// 拾取块按钮：进入拾取状态，让用户在图纸上点一个块，自动切到该块所属类型。
        /// 与"定位到图纸"互不冲突——那是表格行→图纸，这是图纸→表格分组。
        /// 只切类型，不高亮行、不滚动（用户决定）。
        /// </summary>
        private void PickBlockButton_Click(object sender, EventArgs e)
        {
            if (_editor == null || _groups.Count == 0)
            {
                _statusLabel.Text = "尚无数据，请先执行 BLKATTCHANGE 选择块。";
                return;
            }

            _pickBtn.Picking = true;
            _statusLabel.ForeColor = UiTheme.TextSub;
            _statusLabel.Text = "请在图纸上点选一个块…";
            Application.DoEvents();   // 让拾取状态先画出来，再进入阻塞的 CAD 选择

            string blockName = null;
            try
            {
                blockName = _editor.PickBlockTypeName();
            }
            catch (System.Exception ex)
            {
                D("UI 拾取块异常：" + ex.GetType().Name + " - " + ex.Message);
            }
            finally
            {
                _pickBtn.Picking = false;
            }

            if (string.IsNullOrEmpty(blockName))
            {
                _statusLabel.Text = "已取消拾取，或点选的不是块。";
                return;
            }

            // 按块名切到对应下拉项（名称比较不区分大小写，与 GroupByBlockName 一致）
            int idx = -1;
            for (int i = 0; i < _groups.Count; i++)
                if (string.Equals(_groups[i].Name, blockName, StringComparison.OrdinalIgnoreCase))
                { idx = i; break; }

            if (idx < 0)
            {
                _statusLabel.ForeColor = UiTheme.ErrorText;
                _statusLabel.Text = "点选的块类型『" + blockName + "』不在当前载入范围内，请重新执行 BLKATTCHANGE。";
                D("UI 拾取块：类型不在范围内 name=" + blockName);
                return;
            }

            if (_typeCombo != null && _typeCombo.SelectedIndex != idx)
                _typeCombo.SelectedIndex = idx;
            else
                ShowGroup(idx);   // 已在同组时 SelectedIndex 不变不会触发事件，直接切
            RememberSelectedType();

            _statusLabel.ForeColor = UiTheme.TextSub;
            _statusLabel.Text = "已切到块类型『" + blockName + "』，共 "
                                + _groups[idx].Blocks.Count + " 个块。";
            D("UI 拾取块：切到组=" + blockName + " idx=" + idx);
        }

        /// <summary>
        /// 图纸已切换：清空表格并显示提示，防止用户拿旧图数据在新图上执行批量写入。
        /// 只清数据，不销毁控件——用户重新执行 BAE 时面板会用新数据重建。
        /// </summary>
        public void ClearForDocumentSwitch()
        {
            // 当前图纸已切走，草稿里的句柄属于旧图，绝不能带到新图；直接丢并明说。
            int discardedDrafts = _pendingEdits.Count;
            _pendingEdits.Clear();
            _sessionTypeName = null;
            LastTypeMemoryFallback = null;
            UpdatePendingUi();
            _virtualGrid.Rows = new List<VirtualRow>();
            _allRows = new List<VirtualRow>();
            _filters.Clear();
            _columns.Clear();
            _colWidths.Clear();
            // 块类型下拉也要清：只清属性下拉会留下"仪表标识（5 个）"这种旧图信息，
            // 与新图无关，容易让人以为旧数据还在。
            // 下拉已改为可搜索的 DropDown：Items.Clear() 不会自动清 Text，须显式置空。
            // （旧 DropDownList 时代不能置空，否则重新 SelectedIndex=0 不显示文字；
            //   DropDown 下无此问题，重新 BAE 时 FillTypeCombo 会重建文字。）
            if (_typeCombo != null)
            {
                _typeCombo.Items.Clear();
                _typeCombo.Text = string.Empty;
            }
            _columnCombo.Items.Clear();
            // 表头列名是独立 Label，清掉 _columns 不会自动消失，这里一并移除，
            // 避免空表格上还挂着上一张图的列名。
            if (_headerDataPanel != null)
            {
                for (int i = _headerDataPanel.Controls.Count - 1; i >= 0; i--)
                    _headerDataPanel.Controls[i].Dispose();
                AddHeaderBorder();
            }
            if (_valueBox != null) _valueBox.Text = string.Empty;   // 旧图的批量值不再保留
            _clearValueRequested = false;
            _sortColumn = -1;
            _virtualGrid.SetActiveCell(-1, -1);
            _editor.ClearLocationHighlight();
            _statusLabel.ForeColor = UiTheme.ErrorText;
            _statusLabel.Text = discardedDrafts > 0
                ? "图纸已切换，请重新执行 BLKATTCHANGE 选择块；写失败的 " + discardedDrafts + " 格草稿已丢弃。"
                : "图纸已切换，请重新执行 BLKATTCHANGE 选择块。";
            _virtualGrid.Invalidate();
            RefreshApplyState();
        }

        /// <summary>面板关闭时取消图纸上的定位高亮。</summary>
        public void ClearLocationHighlight()
        {
            _editor.ClearLocationHighlight();
        }

        private void VirtualRowCheckToggled(int rowIndex, bool newValue)
        {
            if (_virtualGrid.Rows == null || rowIndex < 0 || rowIndex >= _virtualGrid.Rows.Count) return;
            var vr = _virtualGrid.Rows[rowIndex];
            vr.Selected = newValue;
            var block = vr.Tag as BlockSnapshot;
            if (block != null) block.IsSelected = newValue;
            _virtualGrid.Invalidate();
            UpdateStatusVirtual(_virtualGrid.Rows);
            RefreshApplyState();
        }

        private bool _syncingVirtualCheck;

        private void VirtualSelectAll_CheckStateChanged(object sender, EventArgs e)
        {
            if (_syncingVirtualCheck || _virtualGrid.Rows == null) return;
            // Checked → 全选；否则（含 Unchecked/Indeterminate点击）→ 全不选
            bool selectAll = _virtualSelectAll.CheckState == CheckState.Checked;
            _syncingVirtualCheck = true;
            try
            {
                foreach (var vr in _virtualGrid.Rows)
                {
                    vr.Selected = selectAll;
                    var block = vr.Tag as BlockSnapshot;
                    if (block != null) block.IsSelected = selectAll;
                }
                _virtualSelectAll.CheckState = selectAll ? CheckState.Checked : CheckState.Unchecked;
            }
            finally
            {
                _syncingVirtualCheck = false;
            }
            _virtualGrid.Invalidate();
            UpdateStatusVirtual(_virtualGrid.Rows);
            RefreshApplyState();
        }

        // 单元格原地编辑（Excel 式）：覆盖一个 TextBox 在活动单元格上，
        // 回车/失焦提交，Esc 取消。只改属性值，其它字段走下方批量栏。
        private TextBox _cellEditor;
        private int _editRow = -1;
        private int _editCol = -1;
        private string _editOriginal;
        private bool _editCommitting;   // 防止提交时触发 Leave 重入

        private void VirtualCellDoubleClicked(int rowIndex, int colIndex)
        {
            if (_virtualGrid.Rows == null || rowIndex < 0 || rowIndex >= _virtualGrid.Rows.Count) return;
            if (colIndex < 0 || colIndex >= _columns.Count) return;
            var vr = _virtualGrid.Rows[rowIndex];
            var block = vr.Tag as BlockSnapshot;
            if (block == null) return;
            string tag = _columns[colIndex];
            AttributeSnapshot attr = FindAttribute(block, tag);
            if (attr == null)
            {
                _statusLabel.Text = "该块没有『" + tag + "』属性，无法单独修改。";
                return;
            }
            if (attr.IsConstant)
            {
                _statusLabel.Text = "『" + tag + "』是常量属性，只能在块定义中修改。";
                return;
            }

            Rectangle rect;
            if (!_virtualGrid.GetActiveCellRect(out rect)) return;
            // GetActiveCellRect 相对 VirtualGrid；编辑框加在 _gridHost 上，需补上表格容器的偏移
            rect.Offset(_virtualGrid.Location);

            // 若已在编辑，先提交上一个格子
            if (_cellEditor != null) CommitCellEdit();

            _editRow = rowIndex;
            _editCol = colIndex;
            _editOriginal = attr.Value ?? "";
            _editCommitting = false;

            // 编辑框不画自己的边框，让 VirtualGrid 画好的 Excel 式浅蓝底+2px 粗蓝框露出来，
            // 背景与选中底色一致，视觉上仍是同一个单元格。
            //
            // 文字位置必须与未编辑时一致，而且要对齐"字形墨迹"而不是控件坐标：
            // 表格用 GDI+ Graphics.DrawString，绘制原点是 格左+3 / 格顶+4；
            // 编辑框是原生 EDIT 控件走 GDI，文字落点固定在客户区 (+2,+4) —— 
            // TextBox.Padding 对文字位置完全无效（实测设成 (6,8) 也纹丝不动），
            // 所以只能把编辑框本身的客户区挪到 格左+3 / 格顶+4。
            // 尺寸再各收 5/6px，让出 2px 焦点框的位置（右、下各留 2px）。
            // 改 FontBody 字号后这两个落点偏移要重测：FormCheck 的
            // CheckEditTextAlignment 会直接比两边的墨迹包围盒，差 2px 即失败。
            const int TextOriginX = 3;   // 与 VirtualGrid 的 x = 列左 + 3 对应
            const int TextOriginY = 4;   // 与 VirtualGrid 的 y + 4 对应
            _cellEditor = new TextBox
            {
                Text = _editOriginal,
                Location = new Point(rect.Left + TextOriginX, rect.Top + TextOriginY),
                Size = new Size(Math.Max(rect.Width - 5, 40),
                                Math.Max(rect.Height - 6, 16)),
                Font = FontBody,
                BorderStyle = BorderStyle.None,
                BackColor = Color.FromArgb(232, 242, 252),   // 与焦点框底色一致
                Multiline = true,        // 多行模式才能保证 EDIT 不按单行规则重新排版
                WordWrap = false,
                ScrollBars = ScrollBars.None,
                AcceptsTab = false,
                Margin = Padding.Empty
            };
            _cellEditor.KeyDown += CellEditor_KeyDown;
            _cellEditor.Leave += CellEditor_Leave;
            _cellEditor.TextChanged += (s, e) => ResizeCellEditorToText();
            _gridHost.Controls.Add(_cellEditor);
            // 双击进入编辑时允许临时越过本格边界，先把完整文本显示出来；
            // 退出编辑后由 VirtualGrid 按单元格裁剪。
            ResizeCellEditorToText();
            // AutoCAD 宿主下，新控件加入后当轮 Focus() 会被面板布局抢走。
            // 延迟到消息循环下一轮再取焦点，确保编辑框真正获得键盘输入；
            // 同时显示 I-beam 光标，用户一看就知道已进入可输入状态。
            _cellEditor.Cursor = Cursors.IBeam;
            _cellEditor.BringToFront();
            // 注册全局鼠标过滤：点击编辑框外自动提交退出（Leave 在 CAD 宿主下不可靠）
            if (_editMouseFilter == null)
            {
                _editMouseFilter = new CellEditMouseFilter(this);
                Application.AddMessageFilter(_editMouseFilter);
            }
            BeginInvoke(new Action(() =>
            {
                if (_cellEditor == null || _cellEditor.IsDisposed) return;
                _cellEditor.Focus();
                // 光标置于文本末尾而非全选：Excel 式可直接追加/退格删减，不误覆盖原值
                _cellEditor.SelectionStart = _cellEditor.Text.Length;
                _cellEditor.SelectionLength = 0;
            }));
        }

        private void CellEditor_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                CommitCellEdit();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                CancelCellEdit();
            }
            else if (e.KeyCode == Keys.Tab)
            {
                e.SuppressKeyPress = true;
                CommitCellEdit();
            }
        }

        private void CellEditor_Leave(object sender, EventArgs e)
        {
            if (_editCommitting) return;
            CommitCellEdit();
        }

        /// <summary>编辑结束时注销全局鼠标过滤器。</summary>
        private void RemoveEditMouseFilter()
        {
            if (_editMouseFilter != null)
            {
                Application.RemoveMessageFilter(_editMouseFilter);
                _editMouseFilter = null;
            }
        }

        private void CancelCellEdit()
        {
            if (_cellEditor == null) return;
            _editCommitting = true;
            RemoveEditMouseFilter();
            var box = _cellEditor;
            _cellEditor = null;
            box.Dispose();
            _editRow = -1;
            _editCol = -1;
            _editOriginal = null;
        }

        /// <summary>
        /// 编辑框按当前文本测量宽度：双击进入时完整显示长值，可临时占用右侧相邻格；
        /// 提交后编辑框移除，VirtualGrid 的逐格裁剪保证不再溢出。
        /// </summary>
        private void ResizeCellEditorToText()
        {
            if (_cellEditor == null || _cellEditor.IsDisposed) return;
            Rectangle cell;
            if (!_virtualGrid.GetActiveCellRect(out cell)) return;
            int textWidth = TextRenderer.MeasureText(
                _cellEditor.Text ?? string.Empty, FontBody, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width + 14;
            int wanted = Math.Max(cell.Width - 5, textWidth);
            int maxWidth = Math.Max(40, _gridHost.ClientSize.Width - _cellEditor.Left - 2);
            _cellEditor.Width = Math.Min(Math.Max(wanted, 40), maxWidth);
        }

        private void CommitCellEdit()
        {
            if (_cellEditor == null || _editCommitting) return;
            string newValue = _cellEditor.Text;
            int row = _editRow, col = _editCol;
            string original = _editOriginal;
            _editCommitting = true;
            RemoveEditMouseFilter();
            var box = _cellEditor;
            _cellEditor = null;
            box.Dispose();
            _editRow = -1;
            _editCol = -1;
            _editOriginal = null;

            if (newValue == original) return;   // Excel 式：值未变不写回
            if (_virtualGrid.Rows == null || row < 0 || row >= _virtualGrid.Rows.Count) return;
            if (col < 0 || col >= _columns.Count) return;
            var vr = _virtualGrid.Rows[row];
            var block = vr.Tag as BlockSnapshot;
            if (block == null) return;
            string tag = _columns[col];

            // Excel 式：Enter/失焦立即写图，单格一个事务；写失败才保留蓝字草稿供重试。
            string message;
            bool isError;
            bool displayChanged = ApplyCellEditNow(vr, block, tag, newValue, out message, out isError);

            // 编辑列正在筛选时，新值可能不再符合条件：重算可见行（Excel 行为）。
            // 顺序在状态文案之前，避免被 UpdateStatusVirtual 覆盖为计数提示。
            if (displayChanged && _filters.ContainsKey(col))
            {
                _virtualGrid.SetActiveCell(-1, -1);
                ApplyVisibleRows(false);
            }
            else _virtualGrid.Invalidate();

            _statusPriority = isError ? 4 : 2;
            _statusLabel.ForeColor = isError ? UiTheme.ErrorText : UiTheme.TextSub;
            _statusLabel.Text = message;
            if (!isError && _statusTimer != null)
            {
                _statusTimer.Stop();
                _statusTimer.Start();
            }
        }

        /// <summary>
        /// 单格 Enter/失焦立即写图：成功更新快照与行显示；写失败才保留蓝字草稿供重试。
        /// 返回 true 表示该行显示需要刷新（成功、失败或从草稿恢复）。
        /// </summary>
        private bool ApplyCellEditNow(VirtualRow vr, BlockSnapshot block, string tag, string newValue,
            out string message, out bool isError)
        {
            message = "";
            isError = false;
            AttributeSnapshot attr = FindAttribute(block, tag);
            if (attr == null)
            {
                message = "该块没有『" + tag + "』属性，无法修改。";
                isError = true;
                return false;
            }
            if (attr.IsConstant)
            {
                message = "『" + tag + "』是常量属性，不能通过批量编辑修改。";
                isError = true;
                return false;
            }
            if (_editor == null)
            {
                message = "面板尚未载入数据，无法写入。";
                isError = true;
                return false;
            }

            string value = newValue ?? "";
            string key = PendingCellChange.MakeKey(block.Handle, tag);
            int col = _columns.IndexOf(tag);
            if (string.Equals(value, attr.Value ?? "", StringComparison.Ordinal))
            {
                // 改回图纸原值 = 撤销这一格的失败草稿，不写图。
                _pendingEdits.Remove(key);
                if (col >= 0) RestoreCellFromSnapshot(vr, block, col, tag);
                UpdatePendingUi();
                RefreshApplyState();
                message = "值未变化，未写入图纸。";
                return true;
            }

            ApplyResult result = null;
            if (!ConfirmLockedBlockLayers(new List<BlockSnapshot> { block }))
            {
                message = "已取消：块所在图层已锁定，未写入。";
                return false;
            }
            try
            {
                result = _editor.ApplyCells(new List<PendingCellChange>
                {
                    new PendingCellChange
                    {
                        Block = block,
                        AttributeTag = tag,
                        Patch = new AttributePatch { Value = value }
                    }
                });
            }
            catch (System.Exception ex)
            {
                _diag("单格立即写入异常：" + ex.Message);
            }

            bool written = result != null && result.FailedCells == 0 && result.AppliedCells == 1;
            if (written)
            {
                _pendingEdits.Remove(key);
                if (col >= 0) RestoreCellFromSnapshot(vr, block, col, tag);
                UpdatePendingUi();
                RefreshApplyState();
                // 只刷新视口；不要对 9000+ 块做全图 REGEN（回车卡顿的主因）。
                try { _editor.UpdateScreen(); }
                catch (System.Exception ex) { _diag("单格写入后刷新视口失败：" + ex.Message); }
                message = "已修改 " + (block.EffectiveName ?? "") + " / " + tag
                          + "（一次 CAD 事务，可用 UNDO 撤销）。";
                return true;
            }

            // 写失败：保留草稿和蓝字。用户可改图后点「应用修改」重试，也可直接 Ctrl+Z 撤销已成功的其它操作。
            string reason;
            if (result == null || !result.FailedCellMessages.TryGetValue(key, out reason)
                || string.IsNullOrEmpty(reason))
            {
                reason = "图纸未确认修改。";
            }
            _pendingEdits[key] = new PendingCellEdit
            {
                Block = block,
                AttributeTag = tag,
                Value = value,
                Patch = new AttributePatch { Value = value },
                FailureMessage = reason
            };
            if (col >= 0)
            {
                vr.Values[col] = value;
                vr.ColorIndices[col] = attr.ColorIndex;
                vr.States[col] = CellState.Pending;
            }
            UpdatePendingUi();
            RefreshApplyState();
            message = "未写入：" + reason + " 该格草稿已保留（蓝字），处理后可点「应用修改」重试。";
            isError = true;
            return true;
        }

        /// <summary>用内存快照恢复一格（撤销草稿、应用失败回退时用）。</summary>
        private void RestoreCellFromSnapshot(VirtualRow vr, BlockSnapshot block, int col, string tag)
        {
            if (vr == null || vr.Values == null || col < 0 || col >= vr.Values.Length) return;
            AttributeSnapshot attr = FindAttribute(block, tag);
            if (attr == null)
            {
                vr.Values[col] = "";
                vr.ColorIndices[col] = 0;
                vr.States[col] = CellState.Missing;
                return;
            }
            vr.Values[col] = attr.Value ?? "";
            vr.ColorIndices[col] = attr.ColorIndex;
            if (attr.IsConstant) vr.States[col] = CellState.Constant;
            else if (string.IsNullOrEmpty(attr.Value)) vr.States[col] = CellState.EmptyValue;
            else vr.States[col] = CellState.Normal;
        }

        private bool TryGetPending(BlockSnapshot block, string tag, out PendingCellEdit edit)
        {
            edit = null;
            if (block == null || string.IsNullOrEmpty(block.Handle) || string.IsNullOrEmpty(tag)) return false;
            return _pendingEdits.TryGetValue(PendingCellChange.MakeKey(block.Handle, tag), out edit);
        }

        /// <summary>失败草稿显示值：完整补丁只改样式/颜色时，仍显示图纸快照值，不能显示成空白。</summary>
        private static string PendingDisplayValue(PendingCellEdit pending, BlockSnapshot block, string tag)
        {
            if (pending == null) return "";
            if (pending.Patch != null)
            {
                if (pending.Patch.Value != null) return pending.Patch.Value;
                AttributeSnapshot attr = FindAttribute(block, tag);
                return attr == null ? "" : (attr.Value ?? "");
            }
            return pending.Value ?? "";
        }

        private int CountPendingBlocks()
        {
            var handles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in _pendingEdits.Values)
                if (p.Block != null && !string.IsNullOrEmpty(p.Block.Handle)) handles.Add(p.Block.Handle);
            return handles.Count;
        }

        /// <summary>刷新失败草稿计数、放弃按钮和应用按钮文案；不碰 CAD。</summary>
        private void UpdatePendingUi()
        {
            if (_pendingLabel != null)
            {
                bool has = _pendingEdits.Count > 0;
                _pendingLabel.Text = has
                    ? "失败待重试 " + _pendingEdits.Count + " 格 / " + CountPendingBlocks() + " 块"
                    : "";
                _pendingLabel.Visible = has;
            }
            if (_discardPendingBtn != null) _discardPendingBtn.Visible = _pendingEdits.Count > 0;
            if (_applyBtn != null && _applyBtn.Text != "处理中…")
                _applyBtn.Text = _pendingEdits.Count > 0
                    ? "应用修改（" + _pendingEdits.Count + " 格）"
                    : "应用修改";
        }

        /// <summary>
        /// 有写失败的草稿时先确认；确认返回 true 并清空草稿，取消返回 false（调用方必须停止后续动作）。
        /// </summary>
        private bool ConfirmDiscardPending(string action)
        {
            if (_pendingEdits.Count == 0) return true;
            int cells = _pendingEdits.Count;
            int blocks = CountPendingBlocks();
            if (MessageBox.Show(this,
                    "当前有 " + cells + " 格 / " + blocks + " 块写失败的草稿，尚未写入图纸。\n\n"
                    + action + "会丢弃这些草稿，是否继续？",
                    "失败待重试", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
                return false;
            _pendingEdits.Clear();
            UpdatePendingUi();
            RefreshApplyState();
            return true;
        }

        /// <summary>
        /// 块参照自身图层锁定、但属性文字在未锁图层时，AutoCAD 允许写入。
        /// 这是有风险的操作，写前必须让用户明确确认；取消返回 false，调用方必须零写入。
        /// </summary>
        private bool ConfirmLockedBlockLayers(IList<BlockSnapshot> blocks)
        {
            if (_editor == null || blocks == null || blocks.Count == 0) return true;
            IList<string> layers;
            try
            {
                layers = _editor.GetLockedBlockLayerNames(blocks);
            }
            catch (System.Exception ex)
            {
                _diag("读取块图层锁定状态失败：" + ex.Message);
                return true;   // 查询失败不扩大拦截；属性层/目标层仍由写回校验硬拒绝
            }
            if (layers == null || layers.Count == 0) return true;

            var unique = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in layers)
                if (!string.IsNullOrEmpty(name) && seen.Add(name)) unique.Add(name);
            if (unique.Count == 0) return true;

            string layerText = string.Join("、", unique.ToArray());
            return MessageBox.Show(this,
                "以下块所在图层已锁定：" + layerText + "。\n\n"
                + "属性文字本身在未锁图层，AutoCAD 允许写入；继续会修改这些块的属性。\n\n"
                + "是否继续？",
                "锁定图层确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        /// <summary>放弃全部写失败草稿；当前表格恢复为图纸快照值。</summary>
        private void DiscardPending_Click(object sender, EventArgs e)
        {
            if (_pendingEdits.Count == 0) return;
            if (MessageBox.Show(this,
                    "放弃 " + _pendingEdits.Count + " 格写失败的草稿？这些格尚未写入图纸，放弃后无法恢复输入。",
                    "放弃失败草稿", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;

            var pending = new List<PendingCellEdit>(_pendingEdits.Values);
            _pendingEdits.Clear();
            RestorePendingVisuals(pending);
            UpdatePendingUi();
            RefreshApplyState();
            _statusLabel.ForeColor = UiTheme.TextSub;
            _statusLabel.Text = "已放弃 " + pending.Count + " 格失败草稿，表格恢复为图纸当前值。";
        }

        /// <summary>把当前表格里的蓝字失败草稿恢复为快照值（不重建筛选/排序）。</summary>
        private void RestorePendingVisuals(IList<PendingCellEdit> pending)
        {
            if (_allRows == null) return;
            foreach (var p in pending)
            {
                if (p.Block == null) continue;
                int col = _columns.IndexOf(p.AttributeTag);
                if (col < 0) continue;
                foreach (var vr in _allRows)
                {
                    if (!ReferenceEquals(vr.Tag, p.Block)) continue;
                    RestoreCellFromSnapshot(vr, p.Block, col, p.AttributeTag);
                    break;
                }
            }
            _virtualGrid.Invalidate();
        }

        /// <summary>
        /// 表头双击入口（保留给 UI 自动化/兼容旧习惯，界面不再宣传）。
        /// 同列切换方向，换列默认升序。
        /// </summary>
        private void VirtualHeaderDoubleClicked(int colIndex)
        {
            if (_allRows == null || colIndex < 0 || colIndex >= _columns.Count) return;
            bool ascending = _sortColumn == colIndex ? !_sortAscending : true;
            SortByColumn(colIndex, ascending);
        }

        /// <summary>
        /// 按指定列和方向排序。排序作用于全量行，再按筛选条件重算可见行；
        /// 排序不改变筛选条件、不改变勾选，并回到第一行。
        /// </summary>
        private void SortByColumn(int colIndex, bool ascending)
        {
            if (_allRows == null || colIndex < 0 || colIndex >= _columns.Count) return;
            _sortColumn = colIndex;
            _sortAscending = ascending;

            var decorated = new List<SortItem>();
            for (int i = 0; i < _allRows.Count; i++)
            {
                var vr = _allRows[i];
                string val = colIndex < vr.Values.Length ? vr.Values[colIndex] : "";
                decorated.Add(new SortItem { VR = vr, Value = val, Index = i });
            }
            decorated.Sort((a, b) =>
            {
                bool ea = string.IsNullOrEmpty(a.Value), eb = string.IsNullOrEmpty(b.Value);
                if (ea && eb) return a.Index.CompareTo(b.Index);
                if (ea) return 1;
                if (eb) return -1;
                int cmp = string.Compare(a.Value, b.Value, StringComparison.CurrentCultureIgnoreCase);
                if (cmp == 0) return a.Index.CompareTo(b.Index);
                return ascending ? cmp : -cmp;
            });
            var sorted = new List<VirtualRow>();
            foreach (var it in decorated) sorted.Add(it.VR);
            _allRows = sorted;
            ApplyVisibleRows(true);

            // 排序后回到第一行，避免用户停在中间误以为没排。
            _virtualGrid.ScrollY = 0;
            if (_vScroll != null) _vScroll.Value = 0;

            // 表头箭头同步：当前列显示升/降，其他列清除。
            foreach (Control c in _headerDataPanel.Controls)
            {
                var al = c as SortArrowLabel;
                if (al == null || !(al.Tag is int)) continue;
                int ci = (int)al.Tag;
                al.Direction = ci == colIndex
                    ? (ascending ? SortDirection.Ascending : SortDirection.Descending)
                    : SortDirection.None;
            }

            _statusPriority = 1;
            _statusLabel.ForeColor = UiTheme.TextSub;
            _statusLabel.Text = "已按「" + _columns[colIndex] + "」"
                + (ascending ? "升序" : "降序") + "排序。";
            if (_statusTimer != null) { _statusTimer.Stop(); _statusTimer.Start(); }

            D("UI 排序 列=[" + _columns[colIndex] + "] " + (ascending ? "升" : "降") + "序");
        }

        // ===== 列宽拖动（Excel 语义：悬停分隔线变双向箭头，按住拖，双击自适应）=====

        private void HeaderPanelMouseMove(object sender, MouseEventArgs e) { HeaderMouseMove(e.Location); }
        private void HeaderPanelMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) HeaderMouseDown(e.Location);
        }
        private void HeaderPanelMouseUp(object sender, MouseEventArgs e) { HeaderMouseUp(e.Location); }
        private void HeaderPanelMouseDoubleClick(object sender, MouseEventArgs e)
        {
            int col = HeaderDividerAt(e.Location);
            if (col >= 0) VirtualHeaderEdgeDoubleClicked(col);
        }
        private void HeaderPanelMouseLeave(object sender, EventArgs e)
        {
            if (_resizeCol < 0) Cursor = Cursors.Default;
        }

        private void HeaderLabelMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            HeaderMouseDown(PanelPointFrom((Control)sender, e.Location));
        }
        private void HeaderLabelMouseMove(object sender, MouseEventArgs e)
        {
            Point p = PanelPointFrom((Control)sender, e.Location);
            HeaderMouseMove(p);
            // 标签自身也要显示边界光标；只在实际列分隔线附近显示，
            // 不再在筛选按钮左侧留 6px 假命中区。
            var c = sender as Control;
            if (c != null && !c.IsDisposed)
                c.Cursor = HeaderDividerAt(p) >= 0 ? Cursors.SizeWE : Cursors.Default;
        }
        private void HeaderLabelMouseUp(object sender, MouseEventArgs e)
        {
            HeaderMouseUp(PanelPointFrom((Control)sender, e.Location));
        }

        private Point PanelPointFrom(Control source, Point p)
        {
            if (source == null || source.IsDisposed ||
                _headerDataPanel == null || _headerDataPanel.IsDisposed)
                return new Point(-1, -1);
            return source == _headerDataPanel ? p : _headerDataPanel.PointToClient(source.PointToScreen(p));
        }

        private void HeaderMouseDown(Point p)
        {
            _suppressHeaderClick = false;
            int col = HeaderDividerAt(p);
            if (col < 0) return;
            _resizeCol = col;
            _resizeStartX = p.X;
            _resizeStartWidth = _colWidths[col];
            _resizing = false;
        }

        private void HeaderMouseMove(Point p)
        {
            if (_resizeCol < 0)
            {
                Cursor = HeaderDividerAt(p) >= 0 ? Cursors.SizeWE : Cursors.Default;
                return;
            }
            int dx = p.X - _resizeStartX;
            if (!_resizing)
            {
                if (Math.Abs(dx) < ResizeDragThreshold) return;
                _resizing = true;
                _headerDataPanel.Capture = true;   // 拖出表头范围也要收到移动和抬起
            }
            int min = GetMinColumnWidth(_resizeCol);
            int w = ColumnWidthRule.DragWidth(_resizeStartWidth, dx, min);
            if (w != _colWidths[_resizeCol])
            {
                _colWidths[_resizeCol] = w;
                SizeVirtualGrid(_virtualGrid.Rows == null ? 0 : _virtualGrid.Rows.Count);
                UpdateHorizontalScroll();
                RefreshVirtualHeaderLayout();
                // 表头是子控件、立即移动；数据区是自绘、Invalidate 只投递 WM_PAINT。
                // 拖动时鼠标消息密度高，异步重绘会排队，表现就是“表头走了、表格慢半拍”。
                // 这里同步重绘一次，表头线和数据列线同帧更新。
                _virtualGrid.Invalidate();
                _virtualGrid.Update();
            }
            Cursor = Cursors.SizeWE;
        }

        private void HeaderMouseUp(Point p)
        {
            if (_resizeCol < 0) return;
            bool wasResizing = _resizing;
            int col = _resizeCol;
            _resizing = false;
            _resizeCol = -1;
            if (_headerDataPanel.Capture) _headerDataPanel.Capture = false;
            Cursor = HeaderDividerAt(p) >= 0 ? Cursors.SizeWE : Cursors.Default;
            if (wasResizing)
            {
                // 拖动过就不算单击：吞掉抬起后紧跟的 Click/DoubleClick
                _suppressHeaderClick = true;
                BeginInvoke(new Action(() => { _suppressHeaderClick = false; }));
                if (col >= 0 && col < _columns.Count)
                    D("UI 拖动列宽 列=[" + _columns[col] + "] 宽=" + _colWidths[col]);
            }
        }

        /// <summary>表头面板内该点是否压在列分隔线上；返回左侧列索引，没有返回 -1。</summary>
        private int HeaderDividerAt(Point p)
        {
            if (_colWidths.Count == 0 || p.Y < 0 || p.Y > GridHeaderH) return -1;
            int x = p.X + CheckWidth + _virtualGrid.ScrollX;   // 换回表格坐标
            int acc = CheckWidth;
            for (int c = 0; c < _colWidths.Count; c++)
            {
                acc += _colWidths[c];
                if (Math.Abs(x - acc) <= ResizeHitTolerance) return c;
            }
            return -1;
        }

        /// <summary>一列的最小宽度：列名完整 + 排序箭头 + 筛选三角 + 留白，表头永不被截。</summary>
        private int GetMinColumnWidth(int col)
        {
            using (Graphics g = _headerDataPanel.CreateGraphics())
                return GetMinColumnWidth(g, col);
        }

        private int GetMinColumnWidth(Graphics g, int col)
        {
            if (col < 0 || col >= _columns.Count) return MinColWidth;
            string header = _columns[col] ?? "";
            // 表头强制单行：列宽至少放下“列名完整宽度 + 排序/筛选图标 + 留白”。
            // 表头不做换行或省略号，窄面板下靠水平滚动查看完整列。
            int reserve = HeaderIconReserve + HeaderTextPad;
            int textW = TextRenderer.MeasureText(g, header, FontHead, Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            return Math.Max(MinColWidth, textW + reserve + 2);
        }

        private void VirtualHeaderEdgeDoubleClicked(int colIndex)
        {
            if (_virtualGrid.Rows == null || colIndex < 0 || colIndex >= _colWidths.Count) return;
            using (Graphics g = _virtualGrid.CreateGraphics())
            {
                float maxW = 0;   // 表头由 minW（单行完整显示）负责，这里只量单元格内容
                foreach (var vr in _virtualGrid.Rows)
                {
                    if (colIndex < vr.Values.Length)
                    {
                        SizeF size = g.MeasureString(vr.Values[colIndex] ?? "", FontBody);
                        if (size.Width > maxW) maxW = size.Width;
                    }
                }
                int newW = (int)Math.Ceiling(maxW) + ColPad;
                int minW = GetMinColumnWidth(g, colIndex);
                if (newW < minW) newW = minW;
                _colWidths[colIndex] = newW;   // 不设上限，保证内容完整显示
            }
            SizeVirtualGrid(_virtualGrid.Rows.Count);
            UpdateHorizontalScroll();
            RefreshVirtualHeaderLayout();
            _virtualGrid.Invalidate();
            D("UI 虚拟自动列宽 列=[" + _columns[colIndex] + "] 新宽=" + _colWidths[colIndex]);
        }

        private void ShowGroup(int index)
        {
            _columns.Clear();
            _columnCombo.Items.Clear();
            _colWidths.Clear();
            _sortColumn = -1;
            _sortAscending = true;
            // 筛选条件是列索引到值集合的映射，换分组后列语义完全不同，必须清空
            _filters.Clear();
            _allRows = new List<VirtualRow>();

            if (index < 0 || index >= _groups.Count)
            {
                _statusLabel.Text = "已选 0 / 0 行";
                RefreshApplyState();
                return;
            }

            BlockGroup group = _groups[index];
            // 表格只保留勾选列和属性列；块身份用句柄，定位走“定位到图纸”按钮。
            // 初始化每列宽度为默认值
            for (int i = 0; i < group.AttributeTags.Count; i++)
            {
                _colWidths.Add(AttrWidth);
                _columns.Add(group.AttributeTags[i]);
            }
            D("UI ShowGroup(" + index + ") 组=[" + group.Name + "] 块=" + group.Blocks.Count
                + " 属性列=" + group.AttributeTags.Count);

            BuildVirtualMode(group);
            RefreshApplyState();
        }


        private class SortItem
        {
            public VirtualRow VR;
            public string Value;
            public int Index;
        }

        /// <summary>一条写失败的单格草稿。单格只改值；批量失败时保留完整补丁，便于原样重试。</summary>
        private class PendingCellEdit
        {
            public BlockSnapshot Block;
            public string AttributeTag;
            public string Value;
            public AttributePatch Patch;

            /// <summary>最近一次写失败的用户可读原因；用于状态栏、确认框和重试提示。</summary>
            public string FailureMessage;

            public string Key
            {
                get { return PendingCellChange.MakeKey(Block == null ? null : Block.Handle, AttributeTag); }
            }
        }





        /// <summary>第 c 个属性列的左边缘 x（不含勾选列）。</summary>
        private int ColumnX(int c)
        {
            int x = CheckWidth;
            for (int i = 0; i < c && i < _colWidths.Count; i++) x += _colWidths[i];
            return x;
        }



        // ===== 批量栏状态机：判断与渲染分离，单一刷新入口 =====

        /// <summary>批量栏当前是否可应用，以及不可应用的原因（纯数据，不碰控件）。</summary>
        private class ApplyState
        {
            public bool CanApply;
            public string Error;   // 真正的校验错误，红色
            public string Warning; // 破坏性操作提示（清空值），红色但不阻止应用
            public string Hint;    // 前置状态提示/本次将修改的项，中性灰色
        }

        // 清空标记的占位提示文字（值框被禁用时显示，表明"将清空此属性值"）
        private const string ClearPlaceholder = "（将清空此属性值）";

        /// <summary>
        /// 同步"清空值"按钮与输入框外观，让用户一眼看出当前是否处于清空标记态：
        /// 标记态=按钮红底"取消清空"+值框禁用显示占位；默认态=按钮白底"清空值"+值框可用。
        /// </summary>
        private void UpdateClearValueState()
        {
            if (_clearValueBtn == null || _valueBox == null) return;
            if (_clearValueRequested)
            {
                _clearValueBtn.Text = "取消清空";
                _clearValueBtn.BackColor = UiTheme.ErrorText;
                _clearValueBtn.ForeColor = Color.White;
                _clearValueBtn.FlatAppearance.BorderColor = UiTheme.ErrorText;
                // 程序改文本要抑制 TextChanged，否则会被当成"用户输入"取消标记
                _suppressValueChanged = true;
                _valueBox.Text = ClearPlaceholder;
                _valueBox.ForeColor = UiTheme.PlaceholderText;
                _valueBox.Enabled = false;
                _suppressValueChanged = false;
            }
            else
            {
                _clearValueBtn.Text = "清空值";
                _clearValueBtn.BackColor = Color.White;
                _clearValueBtn.ForeColor = UiTheme.TextMain;
                _clearValueBtn.FlatAppearance.BorderColor = UiTheme.GridLine;
                if (_valueBox.Text == ClearPlaceholder)   // 只在占位态才清，不误删用户输入
                {
                    _suppressValueChanged = true;
                    _valueBox.Text = "";
                    _suppressValueChanged = false;
                }
                _valueBox.ForeColor = UiTheme.TextMain;
                _valueBox.Enabled = true;
            }
        }

        /// <summary>点"清空值"/"取消清空"：切换标记态。</summary>
        private void ClearValue_Click(object sender, EventArgs e)
        {
            _clearValueRequested = !_clearValueRequested;
            UpdateClearValueState();
            RefreshApplyState();
        }

        private void BatchInput_Changed(object sender, EventArgs e)
        {
            // 切换目标属性列时重置清空标记，避免把"清空"带到别的列误操作
            if (sender == _columnCombo)
            {
                ResetClearValueMark();
                RefreshApplyState();
                return;
            }
            // 用户手动改了值输入框，取消"清空"标记（程序改文本时不算）
            if (sender == _valueBox && !_suppressValueChanged && _clearValueRequested)
            {
                _clearValueRequested = false;
                UpdateClearValueState();
            }
            RefreshApplyState();
        }

        /// <summary>切换分组/属性列时重置清空标记，避免带着标记到别处误清空。</summary>
        private void ResetClearValueMark()
        {
            if (!_clearValueRequested) return;
            _clearValueRequested = false;
            UpdateClearValueState();
        }

        /// <summary>切页时重算提示：清空值标记在其它页也要看得见。</summary>
        private void BatchTabs_SelectedIndexChanged(object sender, EventArgs e)
        {
            RefreshApplyState();
        }

        /// <summary>统一刷新入口：所有输入变化都走这里。</summary>
        private void RefreshApplyState()
        {
            // 构造期间控件可能尚未创建完，防御性跳过
            if (_applyBtn == null || _statusLabel == null || _columnCombo == null) return;
            RenderApplyState(EvaluateApplyState());
        }

        /// <summary>只做判断，不碰任何控件。</summary>
        private ApplyState EvaluateApplyState()
        {
            var state = new ApplyState { CanApply = false, Error = null, Hint = null };

            string tag = _columnCombo.SelectedItem as string;
            int pendingCount = _pendingEdits.Count;

            // 填了内容即参与修改；文本留空/下拉默认=不改（值清空用专门的"清空值"按钮）
            bool val = _clearValueRequested || !string.IsNullOrEmpty(_valueBox.Text);
            bool color = ParseColorIndex(_colorCombo.SelectedIndex).HasValue;
            bool h = !TextUtil.IsNullOrWhiteSpace(_heightBox.Text);
            bool w = !TextUtil.IsNullOrWhiteSpace(_widthBox.Text);
            bool layer = !TextUtil.IsNullOrWhiteSpace(_layerBox.Text);
            bool rot = !TextUtil.IsNullOrWhiteSpace(_rotationBox.Text);
            bool style = !TextUtil.IsNullOrWhiteSpace(_styleBox.Text);
            bool justify = _justifyCombo.SelectedIndex > 0;   // 索引0=不改
            bool oblique = !TextUtil.IsNullOrWhiteSpace(_obliqueBox.Text);
            bool mirX = _mirrorXCombo.SelectedIndex > 0;      // 索引0=不改
            bool mirY = _mirrorYCombo.SelectedIndex > 0;
            bool anno = _annotativeCombo.SelectedIndex > 0;
            bool ltype = !TextUtil.IsNullOrWhiteSpace(_linetypeBox.Text);
            bool lw = _lineWeightCombo.SelectedIndex > 0;     // 索引0=随层默认
            bool plot = !TextUtil.IsNullOrWhiteSpace(_plotStyleBox.Text);
            bool anyBatchField = val || color || h || w || layer || rot || style || justify
                                 || oblique || mirX || mirY || anno || ltype || lw || plot;

            // 批量输入只有在“选了属性列 + 当前分组有勾选 + 至少填了一项”时才参与提交；
            // 只有失败草稿时，不要求属性列/勾选，也不校验批量栏里的残留输入。
            bool hasBatch = !string.IsNullOrEmpty(tag) && CountSelectedRows() > 0 && anyBatchField;

            // 失败行仍勾选且批量栏有残留值时，若当前属性列的所有勾选行都已有失败草稿，
            // 本次实际只会重试草稿，批量值不会写入；摘要按“仅重试”显示，避免误导。
            if (hasBatch)
            {
                int selectedRows = CountSelectedRows();
                int conflictRows = 0;
                if (selectedRows > 0 && _virtualGrid.Rows != null)
                {
                    foreach (var vr in _virtualGrid.Rows)
                    {
                        if (!vr.Selected || !(vr.Tag is BlockSnapshot)) continue;
                        var b = (BlockSnapshot)vr.Tag;
                        if (_pendingEdits.ContainsKey(PendingCellChange.MakeKey(b.Handle, tag)))
                            conflictRows++;
                    }
                }
                if (selectedRows > 0 && conflictRows >= selectedRows) hasBatch = false;
            }

            if (pendingCount == 0)
            {
                if (string.IsNullOrEmpty(tag))
                {
                    state.Hint = "请先选择要修改的属性列，或双击表格单元格逐格修改。";
                    return state;
                }
                if (CountSelectedRows() == 0)
                {
                    state.Hint = "请勾选要修改的行（仅当前分组），或双击表格单元格逐格修改。";
                    return state;
                }
                if (!anyBatchField)
                {
                    state.Hint = "填写要修改的内容，留空表示不改；或点\"清空值\"；也可双击单元格逐格修改。";
                    return state;
                }
            }
            else if (!hasBatch)
            {
                // 失败草稿可以重试；批量栏残留的非法数字不参与本次，不拦。
            }

            // 只有批量输入会参与时才校验；失败草稿不被批量栏的残留非法值卡住。
            if (hasBatch)
            {
                if (h && !ParsePositive(_heightBox.Text).HasValue)
                {
                    state.Error = "字高必须为大于 0 的数字。";
                    return state;
                }
                if (w && !ParsePositive(_widthBox.Text).HasValue)
                {
                    state.Error = "字宽必须为大于 0 的数字。";
                    return state;
                }
                if (rot && !ParseDouble(_rotationBox.Text).HasValue)
                {
                    state.Error = "旋转角度必须为数字（度）。";
                    return state;
                }
                if (oblique && !ParseDouble(_obliqueBox.Text).HasValue)
                {
                    state.Error = "倾斜角度必须为数字（度）。";
                    return state;
                }
            }

            state.CanApply = true;

            // 待修改摘要：这些字段分布在三个页签里，只显示当前页会让隐藏页的
            // 修改（尤其“清空值”）不可见。应用前把本次将改的项统一列出来。
            var changed = new List<string>();
            if (_clearValueRequested) changed.Add("值（清空）");
            else if (val) changed.Add("值");
            if (color) changed.Add("颜色");
            if (h) changed.Add("字高");
            if (w) changed.Add("宽度因子");
            if (layer) changed.Add("图层");
            if (rot) changed.Add("旋转");
            if (style) changed.Add("文字样式");
            if (justify) changed.Add("对齐");
            if (oblique) changed.Add("倾斜");
            if (mirX) changed.Add("反向");
            if (mirY) changed.Add("倒置");
            if (anno) changed.Add("注释性");
            if (ltype) changed.Add("线型");
            if (lw) changed.Add("线宽");
            if (plot) changed.Add("打印样式");

            string summary;
            if (hasBatch)
            {
                summary = "本次将提交：批量将改 " + changed.Count + " 项（"
                          + CountSelectedRows() + " 行）："
                          + string.Join("、", changed.ToArray());
                if (pendingCount > 0)
                    summary += "；另重试失败 " + pendingCount + " 格 / " + CountPendingBlocks() + " 块";
            }
            else
            {
                summary = "本次将重试失败草稿 " + pendingCount + " 格 / " + CountPendingBlocks()
                          + " 块（尚未写入）。";
            }

            if (hasBatch && _clearValueRequested && _pageValue != null
                && _batchTabs != null && _batchTabs.SelectedTab != _pageValue)
            {
                state.Warning = "注意：值已标记为清空（在「值」页）。" + summary;
            }
            else
            {
                state.Hint = summary;
            }
            return state;
        }

        /// <summary>只改控件外观。</summary>
        private void RenderApplyState(ApplyState state)
        {
            _applyBtn.Enabled = state.CanApply;
            _applyBtn.BackColor = state.CanApply ? Accent : UiTheme.AccentDisabled;
            // 状态区已合并到表格下方：错误/警告红色常驻；普通提示灰色；
            // 成功结果由调用方设为优先级 2，5 秒内不被提示覆盖。
            if (!string.IsNullOrEmpty(state.Error) || !string.IsNullOrEmpty(state.Warning))
            {
                string text = !string.IsNullOrEmpty(state.Error) ? state.Error : state.Warning;
                _statusPriority = string.IsNullOrEmpty(state.Error) ? 3 : 4;
                _statusLabel.ForeColor = UiTheme.ErrorText;
                _statusLabel.Text = text;
                return;
            }
            // 校验错误/警告已消失：回到普通提示；成功结果仍保留到 5 秒定时器。
            if (_statusPriority >= 2 && _statusPriority != 3 && _statusPriority != 4) return;
            _statusPriority = 1;
            _statusLabel.ForeColor = UiTheme.TextSub;
            _statusLabel.Text = state.Hint ?? "";
        }

        private int CountSelectedRows()
        {
            int n = 0;
            if (_virtualGrid.Rows != null)
                foreach (var vr in _virtualGrid.Rows) if (vr.Selected) n++;
            return n;
        }

        /// <summary>统计其它分组中仍处于勾选状态的行数（跨组勾选保留）。</summary>
        private int CountSelectedOtherGroups()
        {
            int n = 0;
            int current = _typeCombo != null ? _typeCombo.SelectedIndex : -1;
            for (int g = 0; g < _groups.Count; g++)
            {
                if (g == current) continue;
                foreach (var b in _groups[g].Blocks) if (b.IsSelected) n++;
            }
            return n;
        }

        /// <summary>把 CAD 对齐枚举名转成界面中文（如 MiddleCenter → 正中）。</summary>
        private static string JustifyText(string value)
        {
            int i = JustifyOptions.IndexOfValue(value);
            return i > 0 ? JustifyOptions.Items[i].Text : value;
        }

        private IList<string> BuildChangeLines(AttributePatch patch, int colorIndex)
        {
            var lines = new List<string>();
            if (patch.Value != null)
                lines.Add("值 → " + (patch.Value.Length == 0 ? "（清空）" : patch.Value));
            if (patch.ColorIndex.HasValue)
                lines.Add("颜色 → " + ParseColorName(colorIndex));
            if (patch.Height.HasValue)
                lines.Add("字高 → " + patch.Height.Value.ToString("0.###", CultureInfo.InvariantCulture));
            if (patch.WidthFactor.HasValue)
                lines.Add("字宽 → " + patch.WidthFactor.Value.ToString("0.###", CultureInfo.InvariantCulture));
            if (patch.Layer != null)
                lines.Add("图层 → " + patch.Layer);
            if (patch.RotationDegrees.HasValue)
                lines.Add("旋转 → " + patch.RotationDegrees.Value.ToString("0.###", CultureInfo.InvariantCulture) + "°");
            if (patch.TextStyleName != null)
                lines.Add("文字样式 → " + patch.TextStyleName);
            if (patch.Justify != null)
                lines.Add("对齐 → " + JustifyText(patch.Justify));
            if (patch.ObliqueDegrees.HasValue)
                lines.Add("倾斜 → " + patch.ObliqueDegrees.Value.ToString("0.###", CultureInfo.InvariantCulture) + "°");
            if (patch.IsMirroredInX.HasValue)
                lines.Add("反向 → " + (patch.IsMirroredInX.Value ? "是" : "否"));
            if (patch.IsMirroredInY.HasValue)
                lines.Add("倒置 → " + (patch.IsMirroredInY.Value ? "是" : "否"));
            if (patch.Annotative.HasValue)
                lines.Add("注释性 → " + (patch.Annotative.Value ? "是" : "否"));
            if (patch.Linetype != null)
                lines.Add("线型 → " + patch.Linetype);
            if (patch.LineWeight.HasValue)
                lines.Add("线宽 → " + LineWeightText(patch.LineWeight.Value));
            if (patch.PlotStyleName != null)
                lines.Add("打印样式 → " + patch.PlotStyleName);
            return lines;
        }

        /// <summary>把 CAD 线宽枚举整数转成界面/确认框可读的文字。</summary>
        private static string LineWeightText(int value)
        {
            for (int i = 0; i < LineWeightValues.Length && i < LineWeightItems.Length; i++)
            {
                if (LineWeightValues[i] != value) continue;
                if (!string.IsNullOrEmpty(LineWeightItems[i])) return LineWeightItems[i];
            }
            return value.ToString(CultureInfo.InvariantCulture);
        }

        private static string ParseColorName(int comboIndex)
        {
            switch (comboIndex)
            {
                case 1: return "随块 (0)";
                case 2: return "随层 (256)";
                case 3: return "红 (1)";
                case 4: return "黄 (2)";
                case 5: return "绿 (3)";
                case 6: return "青 (4)";
                case 7: return "蓝 (5)";
                case 8: return "品红 (6)";
                case 9: return "白 (7)";
                default: return "不变";
            }
        }

        /// <summary>成功后清空批量栏输入（不改动块类型下拉）。</summary>
        private void ResetBatchInputs()
        {
            _clearValueRequested = false;
            UpdateClearValueState();   // 恢复按钮外观并把值框从占位文字清空、重新启用
            _heightBox.Text = "";
            _widthBox.Text = "";
            _rotationBox.Text = "";
            _obliqueBox.Text = "";
            _layerBox.SelectedIndex = 0;
            _styleBox.SelectedIndex = 0;
            _linetypeBox.SelectedIndex = 0;
            _plotStyleBox.SelectedIndex = 0;
            _colorCombo.SelectedIndex = 0;
            _justifyCombo.SelectedIndex = 0;
            _mirrorXCombo.SelectedIndex = 0;
            _mirrorYCombo.SelectedIndex = 0;
            _annotativeCombo.SelectedIndex = 0;
            _lineWeightCombo.SelectedIndex = 0;
            RefreshApplyState();
        }

        /// <summary>
        /// 应用后只保留失败行的勾选，其余清空。失败行留在当前表里，
        /// 用户可点“定位到图纸”逐行核对。
        /// </summary>
        private void KeepOnlyFailedSelection(ISet<string> failedHandles)
        {
            bool any = false, all = true;
            if (_virtualGrid.Rows != null)
            {
                foreach (var vr in _virtualGrid.Rows)
                {
                    var block = vr.Tag as BlockSnapshot;
                    bool keep = block != null && failedHandles != null
                                && !string.IsNullOrEmpty(block.Handle)
                                && failedHandles.Contains(block.Handle);
                    vr.Selected = keep;
                    if (block != null) block.IsSelected = keep;
                    if (keep) any = true;
                    else all = false;
                }
            }
            _syncingVirtualCheck = true;
            try
            {
                _virtualSelectAll.CheckState = !any ? CheckState.Unchecked
                    : all ? CheckState.Checked : CheckState.Indeterminate;
            }
            finally { _syncingVirtualCheck = false; }
            _virtualGrid.Invalidate();
            UpdateStatusVirtual(_virtualGrid.Rows);
            RefreshApplyState();
        }

        /// <summary>只清除当前分组的勾选；其它分组的勾选保留。</summary>
        private void ClearCurrentGroupSelection()
        {
            if (_virtualGrid.Rows != null)
            {
                foreach (var vr in _virtualGrid.Rows)
                {
                    vr.Selected = false;
                    var block = vr.Tag as BlockSnapshot;
                    if (block != null) block.IsSelected = false;
                }
            }
            _syncingVirtualCheck = true;
            try { _virtualSelectAll.CheckState = CheckState.Unchecked; }
            finally { _syncingVirtualCheck = false; }
            _virtualGrid.Invalidate();
            UpdateStatusVirtual(_virtualGrid.Rows);
            RefreshApplyState();
        }

        /// <summary>
        /// 由批量栏当前输入生成补丁。文本留空/下拉首项=null（不改）；
        /// 点过"清空值"必须写空串，绝不能把禁用值框里的占位提示当成新值写回。
        /// </summary>
        private AttributePatch BuildPatchFromInputs()
        {
            return new AttributePatch
            {
                Value = _clearValueRequested ? string.Empty
                      : !string.IsNullOrEmpty(_valueBox.Text) ? _valueBox.Text : null,
                ColorIndex = ParseColorIndex(_colorCombo.SelectedIndex),
                Height = ParsePositive(_heightBox.Text),
                WidthFactor = ParsePositive(_widthBox.Text),
                Layer = !TextUtil.IsNullOrWhiteSpace(_layerBox.Text) ? _layerBox.Text : null,
                RotationDegrees = ParseDouble(_rotationBox.Text),
                TextStyleName = !TextUtil.IsNullOrWhiteSpace(_styleBox.Text) ? _styleBox.Text : null,
                Justify = _justifyCombo.SelectedIndex > 0
                    ? (_justifyCombo.SelectedItem as ComboItem)?.Value : null,
                ObliqueDegrees = ParseDouble(_obliqueBox.Text),
                IsMirroredInX = _mirrorXCombo.SelectedIndex > 0 ? ParseYesNo(_mirrorXCombo.SelectedIndex) : (bool?)null,
                IsMirroredInY = _mirrorYCombo.SelectedIndex > 0 ? ParseYesNo(_mirrorYCombo.SelectedIndex) : (bool?)null,
                Annotative = _annotativeCombo.SelectedIndex > 0 ? ParseYesNo(_annotativeCombo.SelectedIndex) : (bool?)null,
                Linetype = !TextUtil.IsNullOrWhiteSpace(_linetypeBox.Text) ? _linetypeBox.Text : null,
                LineWeight = _lineWeightCombo.SelectedIndex > 0 ? LineWeightValues[_lineWeightCombo.SelectedIndex] : (int?)null,
                PlotStyleName = !TextUtil.IsNullOrWhiteSpace(_plotStyleBox.Text) ? _plotStyleBox.Text : null
            };
        }

        private void ApplyButton_Click(object sender, EventArgs e)
        {
            // 状态机已保证合法性；此处只取数据，不再弹校验 MessageBox
            ApplyState state = EvaluateApplyState();
            if (!state.CanApply) { RefreshApplyState(); return; }

            string tag = _columnCombo.SelectedItem as string;
            var patch = BuildPatchFromInputs();
            bool hasBatch = !string.IsNullOrEmpty(tag) && patch != null && patch.HasChange;

            var targets = new List<BlockSnapshot>();
            if (hasBatch && _virtualGrid.Rows != null)
                foreach (var vr in _virtualGrid.Rows)
                    if (vr.Selected && vr.Tag is BlockSnapshot) targets.Add((BlockSnapshot)vr.Tag);
            if (hasBatch && targets.Count == 0) hasBatch = false;

            string groupName = _typeCombo.SelectedIndex >= 0 && _typeCombo.SelectedIndex < _groups.Count
                ? _groups[_typeCombo.SelectedIndex].Name : "";
            int otherSelected = CountSelectedOtherGroups();

            // 失败草稿先收集（可能来自其它分组），再把批量目标追加进来。
            // 同一格两者都有时草稿优先：批量值不覆盖用户逐格改过的内容。
            var pendingList = new List<PendingCellEdit>(_pendingEdits.Values);
            string pendingTag = null;
            bool pendingTagMixed = false;
            foreach (var p in pendingList)
            {
                if (string.IsNullOrEmpty(pendingTag)) pendingTag = p.AttributeTag;
                else if (!string.Equals(pendingTag, p.AttributeTag, StringComparison.OrdinalIgnoreCase))
                    pendingTagMixed = true;
            }
            var changes = new List<PendingCellChange>();
            int conflict = 0;
            if (hasBatch)
            {
                foreach (var b in targets)
                {
                    string key = PendingCellChange.MakeKey(b.Handle, tag);
                    if (_pendingEdits.ContainsKey(key)) { conflict++; continue; }
                    changes.Add(new PendingCellChange { Block = b, AttributeTag = tag, Patch = patch });
                }
            }
            int batchCount = changes.Count;
            foreach (var p in pendingList)
            {
                changes.Add(new PendingCellChange
                {
                    Block = p.Block,
                    AttributeTag = p.AttributeTag,
                    Patch = p.Patch ?? new AttributePatch { Value = p.Value }
                });
            }
            if (changes.Count == 0) { RefreshApplyState(); return; }

            var lockCheckBlocks = new List<BlockSnapshot>();
            foreach (var c in changes)
                if (c.Block != null) lockCheckBlocks.Add(c.Block);
            var lockedBlockLayers = new List<string>();
            if (_editor != null)
            {
                try
                {
                    IList<string> names = _editor.GetLockedBlockLayerNames(lockCheckBlocks);
                    if (names != null) lockedBlockLayers.AddRange(names);
                }
                catch (System.Exception ex)
                {
                    _diag("读取块图层锁定状态失败：" + ex.Message);
                }
            }

            // 确认框与结果同口径：按“格”统计，先把无此属性/常量/无效算出来。
            int missing = 0, constant = 0, invalid = 0, clearCells = 0;
            var blockHandles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in changes)
            {
                if (c.Block == null || string.IsNullOrEmpty(c.Block.Handle))
                {
                    invalid++;
                    continue;
                }
                blockHandles.Add(c.Block.Handle);
                AttributeSnapshot a = FindAttribute(c.Block, c.AttributeTag);
                if (a == null) missing++;
                else if (a.IsConstant) constant++;
                if (c.Patch != null && c.Patch.Value != null && c.Patch.Value.Length == 0) clearCells++;
            }

            var preview = new ApplyPreview
            {
                BlockTypeName = groupName,
                TotalBlocks = blockHandles.Count,
                TotalCells = changes.Count,
                PendingCellCount = pendingList.Count,
                BatchCellCount = batchCount,
                ConflictCellCount = conflict,
                ClearCellCount = clearCells,
                PendingLines = BuildPendingLines(pendingList),
                LockedBlockLayerNames = lockedBlockLayers,
                CurrentGroupSelected = targets.Count,
                OtherGroupsSelected = otherSelected,
                // 只有真正有批量格时才显示列名/批量内容；全部冲突时只展示失败草稿及原因。
                AttributeTag = batchCount > 0 ? tag : (pendingTagMixed ? null : pendingTag),
                MissingAttributeCount = missing,
                ConstantAttributeCount = constant,
                ChangeLines = batchCount > 0
                    ? BuildChangeLines(patch, _colorCombo.SelectedIndex)
                    : new List<string>()
            };

            // 修改前摘要确认：取消则零写回
            using (var confirm = new ApplyConfirmDialog(preview))
            {
                if (confirm.ShowDialog(this) != DialogResult.OK) return;
            }

            // 忙碌态：刷新关键控件强制重绘，不用 DoEvents
            _applyBtn.Enabled = false;
            _applyBtn.Text = "处理中…";
            _statusLabel.Text = "正在提交…";
            _applyBtn.Refresh();
            _statusLabel.Refresh();
            Cursor = Cursors.WaitCursor;
            ApplyResult result = null;
            try
            {
                result = _editor.ApplyCells(changes);
            }
            catch (System.Exception ex)
            {
                _diag("批量提交失败：" + ex.Message);
            }
            finally
            {
                Cursor = Cursors.Default;
                // 先把忙碌文案复位，否则 UpdatePendingUi 的“处理中…”保护会把按钮永久卡住。
                _applyBtn.Text = "应用修改";
                _applyBtn.Enabled = true;
            }

            if (result == null)
            {
                UpdatePendingUi();
                RefreshApplyState();
                _statusLabel.ForeColor = UiTheme.ErrorText;
                _statusLabel.Text = "提交失败：未取到写回结果，图纸未确认改动；批量输入和失败草稿已保留，可重试。";
                return;
            }

            // 批量写回后只刷新视口；全图 REGEN 在几千块时会明显卡顿。
            try { _editor.UpdateScreen(); }
            catch (System.Exception ex) { _diag("批量写入后刷新视口失败：" + ex.Message); }

            // 成功格（含被跳过的无属性/常量/无效格）从草稿移除；失败格保留，方便修图后重试。
            var failedKeys = new HashSet<string>(result.FailedCellKeys, StringComparer.OrdinalIgnoreCase);
            foreach (var p in pendingList)
            {
                if (!failedKeys.Contains(p.Key)) _pendingEdits.Remove(p.Key);
            }

            // 批量失败格也进入失败草稿，保留完整补丁（值/颜色/字高/样式等），这样确认框里的“失败格蓝字”不是空话。
            foreach (var c in changes)
            {
                if (!failedKeys.Contains(c.Key)) continue;
                string reason;
                if (!result.FailedCellMessages.TryGetValue(c.Key, out reason)
                    || string.IsNullOrEmpty(reason))
                {
                    reason = "图纸未确认修改。";
                }
                _pendingEdits[c.Key] = new PendingCellEdit
                {
                    Block = c.Block,
                    AttributeTag = c.AttributeTag,
                    Value = c.Patch == null ? null : c.Patch.Value,
                    Patch = c.Patch,
                    FailureMessage = reason
                };
            }

            // 只刷新本次提交涉及的格；失败格仍保留草稿（蓝字）。
            var affectedKeys = new List<string>(changes.Count);
            foreach (var c in changes) affectedKeys.Add(c.Key);
            RefreshRowsFromSnapshots(affectedKeys);
            var failedHandles = new HashSet<string>(result.FailedHandles, StringComparer.OrdinalIgnoreCase);
            KeepOnlyFailedSelection(failedHandles);
            if (result.FailedCells == 0) ResetBatchInputs();
            UpdatePendingUi();
            RefreshApplyState();

            // 结果反馈：按格闭合，成功/无此属性/常量/无效/失败全部列出。
            string msg = (batchCount > 0 ? "本次提交 " : "本次重试 ")
                       + changes.Count + " 格（" + blockHandles.Count + " 个块）：更新 "
                       + result.AppliedCells;
            if (result.SkippedMissingCells > 0) msg += "；无此属性跳过 " + result.SkippedMissingCells;
            if (result.SkippedConstantCells > 0) msg += "；常量跳过 " + result.SkippedConstantCells;
            if (result.SkippedInvalidCells > 0) msg += "；无效格跳过 " + result.SkippedInvalidCells;
            if (result.FailedCells > 0)
            {
                var reasons = new List<string>();
                foreach (var pair in result.FailedCellMessages)
                {
                    if (!reasons.Contains(pair.Value)) reasons.Add(pair.Value);
                    if (reasons.Count >= 3) break;
                }
                string reasonText = reasons.Count == 0 ? "图纸未确认修改" : string.Join("；", reasons.ToArray());
                msg += "；失败 " + result.FailedCells + " 格（" + reasonText
                       + "；失败格保留在蓝字草稿，处理后重试；失败行已保留勾选，可点“定位”核对）";
            }
            else
                msg += "；全部写入成功";
            msg += batchCount > 0
                ? "；本次（批量+失败重试）在一个事务内提交，按一次 Ctrl+Z 可撤销本次（关闭窗口不会撤销）"
                : "；本次失败重试在一个事务内提交，按一次 Ctrl+Z 可撤销本次（关闭窗口不会撤销）";

            _statusPriority = result.FailedCells > 0 ? 4 : 2;
            _statusLabel.ForeColor = result.FailedCells > 0 ? UiTheme.ErrorText : UiTheme.TextSub;
            _statusLabel.Text = msg;
            if (result.FailedCells == 0 && _statusTimer != null)
            {
                _statusTimer.Stop();
                _statusTimer.Start();
            }
        }

        /// <summary>把失败草稿按属性标签汇总成确认框明细，例如“PARTNO × 3 格（含 1 格清空）”。</summary>
        private static IList<string> BuildPendingLines(IList<PendingCellEdit> pending)
        {
            var lines = new List<string>();
            var order = new List<string>();
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var clears = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var reasons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in pending)
            {
                string tag = p.AttributeTag ?? "";
                if (!counts.ContainsKey(tag)) { order.Add(tag); counts[tag] = 0; clears[tag] = 0; }
                counts[tag]++;
                bool clearsValue = p.Patch != null
                    ? p.Patch.Value != null && p.Patch.Value.Length == 0
                    : string.IsNullOrEmpty(p.Value);
                if (clearsValue) clears[tag]++;
                if (!string.IsNullOrEmpty(p.FailureMessage) && !reasons.ContainsKey(tag))
                    reasons[tag] = p.FailureMessage;
            }
            foreach (string tag in order)
            {
                string line = tag + " × " + counts[tag] + " 格";
                if (clears[tag] > 0) line += "（含 " + clears[tag] + " 格清空）";
                string reason;
                if (reasons.TryGetValue(tag, out reason)) line += "；原因：" + reason;
                lines.Add(line);
            }
            return lines;
        }

        /// <summary>
        /// 只刷新本次提交涉及的单元格：成功/跳过格回快照，失败格继续叠加草稿。
        /// 避免应用后遍历全表（几千块时明显卡顿）。
        /// </summary>
        private void RefreshRowsFromSnapshots(IList<string> cellKeys)
        {
            if (_allRows == null || _columns.Count == 0 || cellKeys == null || cellKeys.Count == 0)
                return;

            var byHandle = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (string key in cellKeys)
            {
                if (string.IsNullOrEmpty(key)) continue;
                int sep = key.IndexOf('\u0001');
                if (sep <= 0 || sep >= key.Length - 1) continue;
                string handle = key.Substring(0, sep);
                string tag = key.Substring(sep + 1);
                HashSet<string> tags;
                if (!byHandle.TryGetValue(handle, out tags))
                {
                    tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    byHandle[handle] = tags;
                }
                tags.Add(tag);
            }
            if (byHandle.Count == 0) return;

            foreach (var vr in _allRows)
            {
                var block = vr.Tag as BlockSnapshot;
                if (block == null || string.IsNullOrEmpty(block.Handle)) continue;
                HashSet<string> tags;
                if (!byHandle.TryGetValue(block.Handle, out tags)) continue;
                for (int col = 0; col < _columns.Count && col < vr.Values.Length; col++)
                {
                    string tag = _columns[col];
                    if (!tags.Contains(tag)) continue;
                    PendingCellEdit pending;
                    if (TryGetPending(block, tag, out pending))
                    {
                        vr.Values[col] = PendingDisplayValue(pending, block, tag);
                        vr.States[col] = CellState.Pending;
                    }
                    else
                    {
                        RestoreCellFromSnapshot(vr, block, col, tag);
                    }
                }
            }
            if (_filters.Count > 0) ApplyVisibleRows(false);
            else _virtualGrid.Invalidate();
        }

        /// <summary>应用后按快照重建当前分组全部单元格，并叠加剩余失败草稿（仍蓝）。</summary>
        private void RefreshAllRowsFromSnapshots()
        {
            if (_allRows == null || _columns.Count == 0) return;
            foreach (var vr in _allRows)
            {
                var block = vr.Tag as BlockSnapshot;
                if (block == null || vr.Values == null) continue;
                for (int col = 0; col < _columns.Count && col < vr.Values.Length; col++)
                {
                    string tag = _columns[col];
                    PendingCellEdit pending;
                    if (TryGetPending(block, tag, out pending))
                    {
                        vr.Values[col] = PendingDisplayValue(pending, block, tag);
                        vr.States[col] = CellState.Pending;
                    }
                    else
                    {
                        RestoreCellFromSnapshot(vr, block, col, tag);
                    }
                }
            }
            if (_filters.Count > 0) ApplyVisibleRows(false);
            else _virtualGrid.Invalidate();
        }





        private static AttributeSnapshot FindAttribute(BlockSnapshot block, string tag)
        {
            foreach (var attr in block.Attributes)
                if (string.Equals(attr.Tag, tag, StringComparison.OrdinalIgnoreCase)) return attr;
            return null;
        }

        private static int? ParseColorIndex(int comboIndex)
        {
            switch (comboIndex)
            {
                case 0: return null;
                case 1: return 0;     // ByBlock
                case 2: return 256;   // ByLayer
                case 3: return 1;
                case 4: return 2;
                case 5: return 3;
                case 6: return 4;
                case 7: return 5;
                case 8: return 6;
                case 9: return 7;
                default: return null;
            }
        }

        private static double? ParsePositive(string text)
        {
            if (TextUtil.IsNullOrWhiteSpace(text)) return null;
            double v;
            if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0)
                return v;
            return null;
        }

        /// <summary>布尔字段下拉：1=是→true，2=否→false，0=不改→null。</summary>
        private static bool? ParseYesNo(int index)
        {
            if (index == 1) return true;
            if (index == 2) return false;
            return null;
        }

        /// <summary>解析角度（度）：允许 0、负数、小数。</summary>
        private static double? ParseDouble(string text)
        {
            if (TextUtil.IsNullOrWhiteSpace(text)) return null;
            double v;
            if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v))
                return v;
            return null;
        }

        /// <summary>
        /// 编辑期间的全局鼠标过滤器：点击编辑框以外任何地方（包括 CAD 图纸区、
        /// 其它面板、工具栏）都提交并退出编辑。AutoCAD 宿主下控件的 Leave 事件
        /// 在点击宿主区域时不可靠，必须用消息过滤器兜底。
        /// </summary>
        private class CellEditMouseFilter : IMessageFilter
        {
            private readonly BlockEditorForm _owner;
            public CellEditMouseFilter(BlockEditorForm owner) { _owner = owner; }

            public bool PreFilterMessage(ref Message m)
            {
                // WM_LBUTTONDOWN / WM_RBUTTONDOWN：点击别处即退出编辑
                if (m.Msg != 0x0201 && m.Msg != 0x0204) return false;
                if (_owner._cellEditor == null || _owner._cellEditor.IsDisposed) return false;
                Rectangle box = _owner._cellEditor.RectangleToScreen(_owner._cellEditor.ClientRectangle);
                int x = unchecked((short)(uint)m.LParam.ToInt64());
                int y = unchecked((short)(((uint)m.LParam.ToInt64()) >> 16));
                // lParam 是屏幕坐标的只有 WM_MOUSEMOVE 等；按钮消息是客户区坐标，
                // 但跨窗口时统一按屏幕坐标判断：取光标实际位置最可靠。
                Point cursor = Cursor.Position;
                if (box.Contains(cursor)) return false;
                _owner.CommitCellEdit();
                return false;   // 不吞掉消息，让点击继续作用于被点控件
            }
        }

        private CellEditMouseFilter _editMouseFilter;

        /// <summary>
        /// 底部说明：固定两行，按可用宽度自动换行；超过两行的部分由 ToolTip 补全。
        /// 原单行 Label 的 AutoEllipsis 在中文长句下几乎总是省略，用户必须悬停才能读全。
        /// </summary>
        private sealed class TwoLineLabel : Control
        {
            public TwoLineLabel()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                         ControlStyles.OptimizedDoubleBuffer, true);
            }

            protected override void OnTextChanged(EventArgs e)
            {
                base.OnTextChanged(e);
                Invalidate();
            }

            protected override void OnFontChanged(EventArgs e)
            {
                base.OnFontChanged(e);
                Invalidate();
            }

            protected override void OnForeColorChanged(EventArgs e)
            {
                base.OnForeColorChanged(e);
                Invalidate();
            }

            protected override void OnBackColorChanged(EventArgs e)
            {
                base.OnBackColorChanged(e);
                Invalidate();
            }

            protected override void OnPaddingChanged(EventArgs e)
            {
                base.OnPaddingChanged(e);
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                e.Graphics.Clear(BackColor);
                if (string.IsNullOrEmpty(Text)) return;

                Rectangle rect = ClientRectangle;
                rect.X += Padding.Left;
                rect.Y += Padding.Top;
                rect.Width -= Padding.Horizontal;
                rect.Height -= Padding.Vertical;
                if (rect.Width <= 0 || rect.Height <= 0) return;

                // 固定两行：中文长句在 TextRenderer 的 WordBreak 下不一定会换行，
                // 这里按实际像素宽度手动切行，保证默认显示两行、不被右边裁掉。
                string text = (Text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
                var lines = new List<string>();
                foreach (string raw in text.Split('\n'))
                {
                    if (raw.Length == 0) { lines.Add(""); continue; }
                    if (MeasureWidth(raw) <= rect.Width)
                    {
                        lines.Add(raw);
                    }
                    else
                    {
                        int fit = FitLength(raw, rect.Width);
                        lines.Add(raw.Substring(0, fit));
                        if (fit < raw.Length) lines.Add(raw.Substring(fit));
                    }
                    if (lines.Count >= 2) break;
                }

                for (int i = 0; i < lines.Count && i < 2; i++)
                {
                    int y = rect.Y + i * Font.Height;
                    if (y + Font.Height > rect.Bottom) break;
                    TextRenderer.DrawText(e.Graphics, lines[i], Font,
                        new Rectangle(rect.X, y, rect.Width, Font.Height), ForeColor,
                        TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.SingleLine |
                        TextFormatFlags.NoPrefix);
                }
            }

            private int MeasureWidth(string value)
            {
                return TextRenderer.MeasureText(value, Font,
                    new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
            }

            private int FitLength(string value, int width)
            {
                int fit = 0;
                for (int i = 1; i <= value.Length; i++)
                {
                    if (MeasureWidth(value.Substring(0, i)) > width) break;
                    fit = i;
                }
                return Math.Max(1, fit);
            }
        }

    }
}
