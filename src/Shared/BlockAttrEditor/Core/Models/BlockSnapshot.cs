using System.Collections.Generic;

namespace BlockAttrEditor.Core.Models
{
    /// <summary>
    /// 一个块参照的统一快照，对应表格里的一行。
    /// </summary>
    public class BlockSnapshot
    {
        public BlockSnapshot()
        {
            Attributes = new List<AttributeSnapshot>();
        }

        /// <summary>
        /// 块参照的句柄，CAD内部唯一标识，用来定位并写回这一个具体实例。
        /// </summary>
        public string Handle { get; set; }

        /// <summary>
        /// 内部读取顺序（从 1 起）；表格不显示，仅用于诊断/测试。
        /// </summary>
        public int Index { get; set; }

        /// <summary>
        /// 实际块名（非匿名）。动态块会解析出原始定义名。
        /// </summary>
        public string EffectiveName { get; set; }

        /// <summary>
        /// 界面上是否被勾选。放在数据模型里，切换块类型分组时勾选状态不丢失。
        /// </summary>
        public bool IsSelected { get; set; }

        /// <summary>
        /// 该块上所有属性的当前状态。
        /// </summary>
        public IList<AttributeSnapshot> Attributes { get; set; }
    }
}
