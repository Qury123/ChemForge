using System;
using System.IO;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.Windows;
using BlockAttrEditor.Core.Features;
using BlockAttrEditor.Core.Models;
using BlockAttrEditor.UI.Forms;

namespace BlockAttrEditor.Adapter.AutoCAD
{
    /// <summary>
    /// 块属性编辑器的停靠面板。承载 BlockEditorForm（UserControl），
    /// 像图层/特性面板一样可停靠、可自动隐藏，位置与宽度由 AutoCAD 记住。
    ///
    /// 生命周期采用 Autodesk 社区通用的 PaletteSet 模式：
    /// 静态实例 + 固定 GUID + 文档切换事件自动隐藏，避免句柄指向另一张图纸。
    /// </summary>
    public sealed class BlockPalette : PaletteSet
    {
        // 固定 GUID：AutoCAD 用它记住停靠位置/宽度/可见性。
        // 2026-11-25 换新 GUID：清掉测试期间记住的"可见"状态——否则用户开 CAD 会自动弹出面板挡住图纸。
        // 配合 BAECLOSE 命令，测试收尾主动关闭面板，避免再次污染。
        private static readonly Guid PaletteId = new Guid("27939656-1447-4F6A-8CCC-2EF3AD1F17C0");
        private const string PaletteName = "块属性批量编辑器";
        private const string ShowCommand = "BLKATTCHANGE";
        private const string TabName = "块属性";
        // 默认尺寸：停靠面板的 MinimumSize 无效，靠 Dock=None → Size → Dock 的顺序强制生效。
        private const int DefaultPaletteWidth = 560;
        // 高度不能太大：768 高屏幕上 CAD 停靠区实际约 533，旧默认 640 会压到命令行，
        // 底部“应用修改”按钮被裁。520 能完整容纳批量栏，并保留 4~5 行表格。
        private const int DefaultPaletteHeight = 520;

        private static BlockPalette _instance;
        private static bool _shownOnce;   // 首次显示强制默认尺寸，之后保留用户调整
        private static bool _eventsHooked;  // 文档事件只订阅一次，重建实例时避免重复订阅
        private static bool _wasVisible;
        // 表格数据所属的图纸。换图后旧 handle/ObjectId 失效，必须清空表格避免误操作。
        private static Document _loadedDoc;
        // 当前挂了 CommandEnded 的图纸。用户按 Ctrl+Z/U 撤销后，插件必须重读表格；
        // 这是 CAD 自己执行的命令，插件不主动刷新就会“图纸回退、表格停在旧值”。
        private static Document _commandDoc;

        private BlockEditorForm _control;

        private BlockPalette()
            // 不再把 BLKATTCHANGE 注册成 PaletteSet 的 showCommand。
            // 否则用户在面板打开状态下退出 CAD，AutoCAD 下次启动会为了恢复面板
            // 自动执行 BLKATTCHANGE；该命令需要选择集，会促使宿主新建默认图。
            // 面板只应在用户显式执行 BLKATTCHANGE 时出现，恢复可见性不值得这个副作用。
            : base(PaletteName, PaletteId)
        {
            Style = PaletteSetStyles.ShowAutoHideButton
                  | PaletteSetStyles.ShowCloseButton
                  | PaletteSetStyles.ShowPropertiesMenu;
            DockEnabled = DockSides.Left | DockSides.Right;
            // 控件需要容纳顶部46+状态26+批量栏272+至少一行表格。
            // 不要再把下限抬到 560/580：768 高屏幕上 CAD 停靠面板实际只有 ~533，
            // 下限高于可视区时 PaletteSet 会把内容顶出窗口，底部按钮被裁。
            MinimumSize = new System.Drawing.Size(420, 420);
            // 停靠状态下 AutoCAD 仍允许把面板拖到不足 420 宽，MinimumSize 会被忽略；
            // 这里在状态变化时兜底拉回可用宽度，避免顶部按钮和表格右侧滚动条被裁掉。
            StateChanged += (s, e) =>
            {
                if (Visible && Size.Width < 420)
                    Size = new System.Drawing.Size(420, Size.Height);
            };
        }

        /// <summary>
        /// 显示面板。首次调用时构建控件与文档事件订阅。
        /// </summary>
        public static void Show(BlockAttributeEditor editor, EditorModel model, Action<string> diag)
        {
            bool firstTime = _instance == null;
            if (firstTime)
            {
                _instance = new BlockPalette();
                var control = new BlockEditorForm(editor, model, diag);
                _instance._control = control;
                Document currentDoc = Application.DocumentManager.MdiActiveDocument;
                control.SetDrawingKey(GetDrawingKey(currentDoc));
                _instance.Add(TabName, control);
                control.RestoreRememberedType();

                var docs = Application.DocumentManager;
                if (!_eventsHooked)
                {
                docs.DocumentBecameCurrent += (s, e) =>
                {
                    // 命令事件只挂在当前图纸上，换图/切回必须重挂，否则撤销监听跟着旧图走。
                    HookCommandEvents(e.Document);
                    if (_instance != null && _instance._control != null)
                    {
                        // 顺序很重要：换图时先清旧图的会话记忆/草稿，再设置新图 key；
                        // 反过来会把未保存旧图的“会话内类型”错误迁移到新图上。
                        if (e.Document != null && _loadedDoc != null && e.Document != _loadedDoc)
                        {
                            diag("检测到图纸切换，清空表格数据");
                            _loadedDoc = e.Document;
                            _instance._control.ClearForDocumentSwitch();
                        }
                        _instance._control.SetDrawingKey(e.Document == null ? null : GetDrawingKey(e.Document));
                    }
                    if (_instance != null) _instance.Visible = e.Document == null ? false : _wasVisible;
                };
                docs.DocumentCreated += (s, e) => { if (_instance != null) _instance.Visible = _wasVisible; };
                docs.DocumentToBeDeactivated += (s, e) => { if (_instance != null) _wasVisible = _instance.Visible; };
                docs.DocumentToBeDestroyed += (s, e) =>
                {
                    if (_commandDoc == e.Document) HookCommandEvents(null);
                    if (_instance != null) _wasVisible = _instance.Visible;
                    if (docs.Count == 1 && _instance != null) _instance.Visible = false;
                };
                // PaletteSet 没有 VisibleChanged；用承载控件的可见性变化等价处理
                control.VisibleChanged += (s, e) =>
                {
                    if (_instance != null && _instance._control != null && !_instance._control.Visible)
                        _instance._control.ClearLocationHighlight();
                };
                _eventsHooked = true;
                }
                _loadedDoc = Application.DocumentManager.MdiActiveDocument;
            }
            else
            {
                // 面板已存在：原地换数据，不销毁/重建 PaletteSet。
                // 之前这里什么都不做，二次 BAE 的新选择被丢弃、表格停留在旧数据。
                diag("二次 BAE：重新载入表格数据");
                Document currentDoc = Application.DocumentManager.MdiActiveDocument;
                if (_instance._control != null)
                {
                    _instance._control.SetDrawingKey(GetDrawingKey(currentDoc));
                    _instance._control.Reload(editor, model, diag);
                }
                _loadedDoc = currentDoc;
            }
            // 面板可见期间监听当前图纸的 CommandEnded；用户 Ctrl+Z/U 后同步表格。
            HookCommandEvents(_loadedDoc);

            // Visible 之后 AutoCAD 会套用记住的尺寸；停靠状态下直接设 Size 会被忽略，
            // 必须先临时解除停靠（Dock=None），设好尺寸再重新停靠——社区验证过的顺序。
            // 记住的状态可能是"浮动全屏"（Dock=None、宽 1900+），此时 Size.Width 很大，
            // 用"< 最小宽度"判断永远不成立。首次显示一律强制设默认尺寸并停靠右侧；
            // 之后同一进程内的重复调用保留用户手动调整。
            _instance.Visible = true;
            if (!_shownOnce)
            {
                _instance.Dock = DockSides.None;
                _instance.Size = new System.Drawing.Size(DefaultPaletteWidth, DefaultPaletteHeight);
                _instance.Dock = DockSides.Right;
                _shownOnce = true;
            }
            _instance.RolledUp = false;
        }

        /// <summary>
        /// 面板“按图纸记住块类型”的键。已保存图纸用完整路径；未保存的新图返回 null，
        /// 由 BlockEditorForm 用会话内变量记住（保存后迁移到路径）。
        /// </summary>
        private static string GetDrawingKey(Document doc)
        {
            if (doc == null) return null;
            try
            {
                string path = doc.Database == null ? null : doc.Database.Filename;
                if (string.IsNullOrEmpty(path)) path = doc.Name;
                if (string.IsNullOrEmpty(path) || !Path.IsPathRooted(path)) return null;
                return Path.GetFullPath(path);
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// 关闭面板。自动化测试在 QUIT 前调用，避免 AutoCAD 记住"可见"状态
        /// 导致下次打开图纸自动弹出面板。
        /// </summary>
        public static new void Close()
        {
            if (_instance != null) _instance.Visible = false;
        }

        /// <summary>
        /// 把撤销/重做监听挂到指定图纸。只挂一个文档，换图时先摘旧钩子，避免重复触发。
        /// </summary>
        private static void HookCommandEvents(Document doc)
        {
            if (ReferenceEquals(_commandDoc, doc)) return;
            if (_commandDoc != null)
            {
                try { _commandDoc.CommandEnded -= OnCommandEnded; }
                catch { /* 文档已销毁时摘钩子失败可忽略 */ }
            }
            _commandDoc = doc;
            if (_commandDoc != null)
            {
                try { _commandDoc.CommandEnded += OnCommandEnded; }
                catch { /* 某些无 UI 文档/只读文档挂不上，不影响主流程 */ }
            }
        }

        /// <summary>
        /// CAD 命令结束：只有撤销/重做才重读表格。其它命令（画线、移动、保存等）不触碰面板，
        /// 避免每敲一个命令就刷新一次，反而打断用户。
        /// </summary>
        private static void OnCommandEnded(object sender, CommandEventArgs e)
        {
            if (_instance == null || !_instance.Visible || _instance._control == null) return;
            string command = e == null ? null : e.GlobalCommandName;
            if (!IsUndoRedoCommand(command)) return;

            try
            {
                var control = _instance._control;
                if (control.IsHandleCreated && control.InvokeRequired)
                    control.BeginInvoke(new Action(control.SyncFromDrawing));
                else
                    control.SyncFromDrawing();
            }
            catch
            {
                // 撤销监听不能反过来把 CAD 命令搞崩；失败由用户手动点“刷新”兜底。
            }
        }

        private static bool IsUndoRedoCommand(string command)
        {
            return string.Equals(command, "U", StringComparison.OrdinalIgnoreCase)
                || string.Equals(command, "UNDO", StringComparison.OrdinalIgnoreCase)
                || string.Equals(command, "REDO", StringComparison.OrdinalIgnoreCase);
        }
    }
}
