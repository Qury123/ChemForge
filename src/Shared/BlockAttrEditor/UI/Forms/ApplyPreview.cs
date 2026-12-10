using System.Collections.Generic;

namespace BlockAttrEditor.UI.Forms
{
    /// <summary>
    /// 修改前的纯数据摘要，由主窗体整理后交给 ApplyConfirmDialog 渲染。
    /// 只描述"将要做什么"，不含任何控件或 CAD 依赖。
    /// </summary>
    public class ApplyPreview
    {
        /// <summary>当前块类型名。</summary>
        public string BlockTypeName { get; set; }

        /// <summary>本次提交涉及的块数（草稿可能在其它分组，按句柄去重）。</summary>
        public int TotalBlocks { get; set; }

        /// <summary>本次提交涉及的修改格数（单格草稿 + 批量目标格）。</summary>
        public int TotalCells { get; set; }

        /// <summary>单格草稿格数。</summary>
        public int PendingCellCount { get; set; }

        /// <summary>批量输入产生的目标格数（已扣除被草稿优先覆盖的格）。</summary>
        public int BatchCellCount { get; set; }

        /// <summary>同一格既有草稿又有批量值、批量值不覆盖的格数。</summary>
        public int ConflictCellCount { get; set; }

        /// <summary>本次将写为空串的格数。</summary>
        public int ClearCellCount { get; set; }

        /// <summary>单格草稿按属性标签汇总，每项一行，例如“PARTNO × 3 格（含 1 格清空）”。</summary>
        public IList<string> PendingLines { get; set; }

        /// <summary>当前分组被勾选、即将修改的行数。</summary>
        public int CurrentGroupSelected { get; set; }

        /// <summary>其它分组仍处于勾选状态、但本次不会被修改的行数。</summary>
        public int OtherGroupsSelected { get; set; }

        /// <summary>要修改的属性标记（Tag）。</summary>
        public string AttributeTag { get; set; }

        /// <summary>勾选块中没有该属性、将被跳过的数量。</summary>
        public int MissingAttributeCount { get; set; }

        /// <summary>勾选块中该属性为常量、将被跳过的数量。</summary>
        public int ConstantAttributeCount { get; set; }

        /// <summary>将要修改的项及新值，每项一行，例如"值 → R20101-02"、"字高 → 3.5"。</summary>
        public IList<string> ChangeLines { get; set; }

        /// <summary>本次涉及块的块参照图层中已锁定的图层名（属性文字可能仍在未锁层）。</summary>
        public IList<string> LockedBlockLayerNames { get; set; }

        public ApplyPreview()
        {
            ChangeLines = new List<string>();
            PendingLines = new List<string>();
            LockedBlockLayerNames = new List<string>();
        }
    }
}
