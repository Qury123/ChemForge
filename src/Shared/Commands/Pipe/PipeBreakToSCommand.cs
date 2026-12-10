#if NET48 || NET80
using System;
using Autodesk.AutoCAD.Runtime;
using ChemForge.Application;
using ChemForge.Commands.Common;
using ChemForge.Core.Pipe;
using ChemForge.Utilities;

namespace ChemForge.Commands.Pipe
{
    /// <summary>
    /// 缺口转 S 型命令（PIPEBREAK2S）
    ///
    /// 用途：图纸已经用 PIPEBREAK 的「缺口(D)」模式打断并保存，事后需要改成 S 型。
    /// 不恢复原线、不重跑打断，直接识别已有缺口并补画 S 型符号，原取消操作可整体撤销。
    ///
    /// 菜单位置：ChemForge → 管线与仪表 → 缺口转S型（紧跟「管线自动打断」）
    /// </summary>
    public sealed class PipeBreakToSCommand : ICommand
    {
        /// <summary>
        /// 命令唯一入口
        /// </summary>
        [CommandMethod(CommandNames.PipeBreakToS)]
        public static void CommandEntry()
        {
            ExecuteCore();
        }

        /// <summary>
        /// 执行缺口转 S 型主流程
        /// </summary>
        public static void ExecuteCore()
        {
            Logger.Info("命令 PIPEBREAK2S 开始执行。");
            try
            {
                PipeBreakToSEngine.Execute();
            }
            catch (System.Exception ex)
            {
                Logger.Error("PIPEBREAK2S 执行失败。", ex);
                CommandHost.ReportFailure(CommandNames.PipeBreakToS, ex);
            }
        }

        /// <inheritdoc />
        public void Execute()
        {
            ExecuteCore();
        }
    }
}
#endif
