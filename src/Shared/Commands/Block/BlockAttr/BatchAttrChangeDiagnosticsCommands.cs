using Autodesk.AutoCAD.Runtime;
using BlockAttrEditor.Adapter.AutoCAD;
using BlockAttrEditor.Core.Features;
using ChemForge.Application;
using ChemForge.Commands.Common;
using ChemForge.Utilities;

namespace ChemForge.Commands.Block.BlockAttr
{
    /// <summary>
    /// 搬运版块属性编辑器的两个诊断命令，对应 APP 原版的 BAETEST / BAECLOSE。
    ///
    /// 为什么只补这两个：验收和排障时最需要「不选块也能开面板」和「脚本收尾能关面板」；
    /// 原版的 BAEPING / BAESEL / BAEDIAG 在 ChemForge 里已有日志、菜单和自检覆盖，
    /// 再搬一份只会多一套要维护的入口。
    /// </summary>
    public sealed class BatchAttrChangeDiagnosticsCommands
    {
        /// <summary>
        /// 不依赖选择集：读取模型空间全部带属性块并打开面板。
        /// 用于「面板到底能不能起来」的快速验收。
        /// </summary>
        [CommandMethod(CommandNames.BatchAttrTest, CommandFlags.Modal)]
        public void OpenForTest()
        {
            try
            {
                var cad = new AutoCADCadContext();
                var editor = new BlockAttributeEditor(cad);
                var blocks = cad.ReadAllBlocksForTest();
                var model = editor.LoadFrom(blocks);

                if (model.Blocks.Count == 0)
                {
                    cad.WriteMessage("图纸里没有带属性的块。");
                    return;
                }

                FileLogger.Start(CommandNames.BatchAttrTest);
                BlockPalette.Show(editor, model, FileLogger.Log);
                Logger.Info("BLKATTTEST 面板已显示，块数=" + model.Blocks.Count);
            }
            catch (System.Exception ex)
            {
                Logger.Error("命令 BLKATTTEST 执行失败。", ex);
                CommandHost.ReportFailure(CommandNames.BatchAttrTest, ex);
            }
        }

        /// <summary>关闭块属性面板；面板未打开时静默返回。</summary>
        [CommandMethod(CommandNames.BatchAttrClose, CommandFlags.Modal)]
        public void ClosePalette()
        {
            try
            {
                BlockPalette.Close();
            }
            catch (System.Exception ex)
            {
                Logger.Error("命令 BLKATTCLOSE 执行失败。", ex);
                CommandHost.ReportFailure(CommandNames.BatchAttrClose, ex);
            }
        }
    }
}
