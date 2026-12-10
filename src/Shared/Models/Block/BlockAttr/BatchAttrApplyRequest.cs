using System.Collections.Generic;

namespace ChemForge.Models.Block.BlockAttr
{
    /// <summary>
    /// 面板里「逐格改文字」的一条待写记录：定位到一个块（句柄）上的一个属性（标签）。
    ///
    /// 只存文字内容；样式、图层等批量项走 <see cref="BatchAttrChangeOptions"/>。
    /// 这是 CAD-free 的传输对象，命令层负责把句柄换回 ObjectId。
    /// </summary>
    public sealed class BatchAttrCellValueEdit
    {
        /// <summary>块参照句柄（十六进制字符串）</summary>
        public string Handle { get; set; } = string.Empty;

        /// <summary>属性标签</summary>
        public string Tag { get; set; } = string.Empty;

        /// <summary>新的文字内容（空字符串表示清空）</summary>
        public string Value { get; set; } = string.Empty;
    }

    /// <summary>
    /// 面板点「应用修改」时交给宿主的完整请求。
    ///
    /// 两部分可同时存在：
    /// <list type="bullet">
    ///   <item><description><see cref="CellEdits"/>：表格里逐格改过的文字（只改内容）；</description></item>
    ///   <item><description><see cref="BatchTags"/> + <see cref="Options"/>：批量栏对勾选标签统一套用的一组选项。</description></item>
    /// </list>
    /// 宿主必须在**同一个事务**里依次写入两部分并提交，才能只产生一个 UNDO 记录。
    /// </summary>
    public sealed class BatchAttrApplyRequest
    {
        /// <summary>逐格修改（只改文字内容）</summary>
        public IList<BatchAttrCellValueEdit> CellEdits { get; set; } = new List<BatchAttrCellValueEdit>();

        /// <summary>批量应用的属性标签（面板里勾选的标签）</summary>
        public IList<string> BatchTags { get; set; } = new List<string>();

        /// <summary>
        /// 批量选项；null 表示本次不批量修改。
        /// 调用方应先执行 <see cref="BatchAttrChangeOptions.Normalize"/>，
        /// 返回 false 时把本字段置 null。
        /// </summary>
        public BatchAttrChangeOptions Options { get; set; }

        /// <summary>范围说明（只用于日志与报告标题）</summary>
        public string RangeDescription { get; set; } = string.Empty;

        /// <summary>是否把范围扩展到「全图同名块」。
        /// 面板表格始终只显示本次选中的块；勾上这个开关后由宿主在写入前扩范围，
        /// 这样既不把全图块塞进表格，又保留旧面板的「所有同名块」能力。
        /// </summary>
        public bool IncludeSameNameBlocks { get; set; }

        /// <summary>
        /// 本次面板上的选择状态（勾了哪些标签、批量栏的设置），写入成功后由宿主落盘。
        /// null 表示本次不改记忆（例如程序内部调用）。
        /// </summary>
        public BatchAttrChangeMemory Memory { get; set; }

        /// <summary>是否没有任何需要写入的内容</summary>
        public bool IsEmpty
        {
            get
            {
                return (CellEdits == null || CellEdits.Count == 0)
                    && (Options == null || BatchTags == null || BatchTags.Count == 0);
            }
        }
    }
}
