using Autodesk.AutoCAD.Runtime;
using BlockAttrEditor.Adapter.AutoCAD;
using BlockAttrEditor.Core.Features;
using ChemForge.Application;
using ChemForge.Commands.Common;
using ChemForge.Utilities;

namespace ChemForge.Commands.Block.BlockAttr
{
    /// <summary>
    /// 批量修改块属性（命令 <c>BLKATTCHANGE</c>）。
    ///
    /// 2026-12-09：整段改为「原样搬运」APP 的块属性批量编辑器。
    /// 面板、表格、core 逻辑、AutoCAD 适配层都是从 D:\Works\APP 直接拷来的
    /// （见 src\Shared\BlockAttrEditor\），这里只保留 ChemForge 的命令入口：
    /// 读预选集/框选 → 交给 BlockPalette 显示。
    /// 原来的自研面板（BatchAttrChangePanel）不再从这个命令进入。
    /// </summary>
    public sealed class BatchAttrChangeCommand
    {
        private const string CommandLabel = "BLKATTCHANGE";

        [CommandMethod(CommandNames.BatchAttrChange, CommandFlags.Modal | CommandFlags.UsePickSet)]
        public void ReplaceAttributes()
        {
            try
            {
                RunEditor();
            }
            catch (System.Exception ex)
            {
                Logger.Error("命令 BLKATTCHANGE 执行失败。", ex);
                CommandHost.ReportFailure(CommandLabel, ex);
            }
        }

        private static void RunEditor()
        {
            Logger.Info("命令 BLKATTCHANGE 被调用（APP 版块属性批量编辑器）。");
            FileLogger.Start("BLKATTCHANGE");

            var cad = new AutoCADCadContext();
            var editor = new BlockAttributeEditor(cad);
            var model = editor.Load();

            if (model.Blocks.Count == 0)
            {
                cad.WriteMessage("未读取到带属性的块。请先选中带属性的块，再执行 BLKATTCHANGE。");
                return;
            }

            BlockPalette.Show(editor, model, FileLogger.Log);
            Logger.Info("BLKATTCHANGE 面板已显示，块数=" + model.Blocks.Count);
        }
    }
}
