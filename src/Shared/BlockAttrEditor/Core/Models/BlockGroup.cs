using System.Collections.Generic;

namespace BlockAttrEditor.Core.Models
{
    /// <summary>
    /// 按块名归类后的一组块。界面按块名切换分组，并显示这一组的块。
    /// </summary>
    public class BlockGroup
    {
        public BlockGroup()
        {
            Blocks = new List<BlockSnapshot>();
            AttributeTags = new List<string>();
        }

        /// <summary>
        /// 块名（实际名，非匿名）。
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// 这一组里所有的块实例。
        /// </summary>
        public IList<BlockSnapshot> Blocks { get; set; }

        /// <summary>
        /// 这一组块共有的属性标记，作为右侧表格的列。
        /// 只保留组内至少有一个块拥有的属性，避免空列。
        /// </summary>
        public IList<string> AttributeTags { get; set; }
    }
}
