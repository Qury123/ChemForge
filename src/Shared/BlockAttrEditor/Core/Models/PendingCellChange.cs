namespace BlockAttrEditor.Core.Models
{
    /// <summary>
    /// 一条待提交的修改：块 + 属性标签 + 补丁。
    /// 单格草稿和批量输入最终都转成这个列表，由 ApplyCells 放进同一个 CAD 事务提交。
    /// </summary>
    public class PendingCellChange
    {
        public BlockSnapshot Block { get; set; }
        public string AttributeTag { get; set; }
        public AttributePatch Patch { get; set; }

        /// <summary>
        /// 待提交项的稳定键（句柄 + 标签）。界面用它把“这次提交了哪些格”映射回草稿字典；
        /// 用 \u0001 分隔，避免标签里出现分隔符时拼错。
        /// </summary>
        public string Key
        {
            get
            {
                return MakeKey(Block == null ? null : Block.Handle, AttributeTag);
            }
        }

        public static string MakeKey(string blockHandle, string attributeTag)
        {
            return (blockHandle ?? "") + "\u0001" + (attributeTag ?? "");
        }
    }
}
