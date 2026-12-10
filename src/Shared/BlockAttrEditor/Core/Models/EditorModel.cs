using System.Collections.Generic;

namespace BlockAttrEditor.Core.Models
{
    /// <summary>
    /// 界面初始化所需的数据：块行 + 属性列。
    /// </summary>
    public class EditorModel
    {
        public EditorModel()
        {
            Blocks = new List<BlockSnapshot>();
            Columns = new List<string>();
        }

        public IList<BlockSnapshot> Blocks { get; set; }
        public IList<string> Columns { get; set; }

        /// <summary>
        /// 原始选中块的总数，用于显示"共选中N个"。
        /// </summary>
        public int SelectedCount { get; set; }

        /// <summary>
        /// 因无属性而被跳过的块数量。
        /// </summary>
        public int SkippedNoAttributes { get; set; }
    }
}
