using System;
using System.Collections.Generic;

namespace ChemForge.Models.Block.BlockAttr
{
    /// <summary>
    /// 一个属性的**只读快照**（面板表格里的一格）。
    ///
    /// 快照只存面板显示与回写所需的字段，不持有任何 AutoCAD 对象，
    /// 因此 UI 层可以完全脱离 CAD 编译与测试。
    /// 角度统一存「度」，线宽存 DXF 370 原值，颜色存 DXF 62 原值。
    /// </summary>
    public sealed class BatchAttrCellSnapshot
    {
        /// <summary>属性标签</summary>
        public string Tag { get; set; } = string.Empty;

        /// <summary>当前文字内容</summary>
        public string Value { get; set; } = string.Empty;

        /// <summary>文字样式名</summary>
        public string TextStyleName { get; set; } = string.Empty;

        /// <summary>字高</summary>
        public double Height { get; set; }

        /// <summary>宽度因子</summary>
        public double WidthFactor { get; set; } = 1.0;

        /// <summary>旋转角（度）</summary>
        public double Rotation { get; set; }

        /// <summary>倾斜角（度）</summary>
        public double Oblique { get; set; }

        /// <summary>水平对正（DXF 72 原值）</summary>
        public int Justify { get; set; }

        /// <summary>反向（DXF 71 的 bit 2）</summary>
        public bool Backwards { get; set; }

        /// <summary>倒置（DXF 71 的 bit 4）</summary>
        public bool UpsideDown { get; set; }

        /// <summary>颜色号（DXF 62）</summary>
        public int ColorIndex { get; set; } = 256;

        /// <summary>图层名</summary>
        public string LayerName { get; set; } = string.Empty;

        /// <summary>线型名</summary>
        public string LinetypeName { get; set; } = string.Empty;

        /// <summary>线宽（DXF 370）</summary>
        public int LineWeight { get; set; } = -1;

        /// <summary>是否注释性</summary>
        public bool Annotative { get; set; }

        /// <summary>打印样式名</summary>
        public string PlotStyleName { get; set; } = string.Empty;

        /// <summary>是否常量属性（常量属性的值不能改，只能改其它字段）</summary>
        public bool IsConstant { get; set; }
    }

    /// <summary>
    /// 一个块（块参照）的只读快照：块名 + 该块上所有属性的当前值。
    /// </summary>
    public sealed class BatchAttrBlockSnapshot
    {
        /// <summary>块参照句柄（十六进制字符串，用于回写定位）</summary>
        public string Handle { get; set; } = string.Empty;

        /// <summary>块名（动态块取有效名）</summary>
        public string BlockName { get; set; } = string.Empty;

        /// <summary>是否动态块</summary>
        public bool IsDynamicBlock { get; set; }

        /// <summary>是否外部参照</summary>
        public bool IsXref { get; set; }

        /// <summary>块参照所在图层</summary>
        public string LayerName { get; set; } = string.Empty;

        /// <summary>该块上的属性快照（按标签排序）</summary>
        public IList<BatchAttrCellSnapshot> Cells { get; set; } = new List<BatchAttrCellSnapshot>();

        /// <summary>按标签查一格（找不到返回 null，调用方自己判空）</summary>
        /// <param name="tag">属性标签</param>
        /// <returns>单元格快照或 null</returns>
        public BatchAttrCellSnapshot FindCell(string tag)
        {
            if (string.IsNullOrEmpty(tag))
            {
                return null;
            }

            foreach (BatchAttrCellSnapshot cell in Cells)
            {
                if (string.Equals(cell.Tag, tag, StringComparison.OrdinalIgnoreCase))
                {
                    return cell;
                }
            }

            return null;
        }

        /// <summary>块显示文本（块名 + 句柄，便于用户分辨同名块）</summary>
        public string DisplayName
        {
            get { return BlockName + "  [" + Handle + "]"; }
        }
    }

    /// <summary>
    /// 一次「采集」的完整结果：参与面板显示的块快照 + 候选表。
    ///
    /// 只读、纯数据，可直接在离线 harness 里构造。
    /// </summary>
    public sealed class BatchAttrSnapshotSet
    {
        /// <summary>参与本次修改的块快照（顺序即面板表格顺序）</summary>
        public IList<BatchAttrBlockSnapshot> Blocks { get; set; } = new List<BatchAttrBlockSnapshot>();

        /// <summary>所有块上出现过的属性标签（去重、排序）</summary>
        public IList<string> Tags { get; set; } = new List<string>();

        /// <summary>图纸里可用的文字样式名</summary>
        public IList<string> StyleNames { get; set; } = new List<string>();

        /// <summary>图纸里可用的图层名</summary>
        public IList<string> LayerNames { get; set; } = new List<string>();

        /// <summary>图纸里可用的线型名</summary>
        public IList<string> LinetypeNames { get; set; } = new List<string>();

        /// <summary>图纸里可用的打印样式名</summary>
        public IList<string> PlotStyleNames { get; set; } = new List<string>();

        /// <summary>用户实际选中的块数（展开同名块之前）</summary>
        public int SourceBlockCount { get; set; }

        /// <summary>范围说明文本，显示在面板顶部（例如「当前选择 2 个块」）</summary>
        public string RangeDescription { get; set; } = string.Empty;

        /// <summary>是否因为数量上限而只采集了前 N 个块</summary>
        public bool IsTruncated { get; set; }

        /// <summary>采集时间（本地时间），面板用于提示数据新鲜度</summary>
        public DateTime CapturedAt { get; set; } = DateTime.Now;
    }
}
