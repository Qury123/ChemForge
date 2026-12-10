namespace BlockAttrEditor.Core.Models
{
    /// <summary>
    /// 批量写回的一项：一个块的某个属性 + 要应用的修改。
    /// 供 ICadContext.ApplyAttributeChangeBatch 一次提交整批使用。
    /// </summary>
    public class BlockWriteItem
    {
        public string BlockHandle { get; set; }
        public string AttributeTag { get; set; }
        public AttributePatch Patch { get; set; }
    }

    /// <summary>单个块写回的结果。成功/失败分开，不抛异常给上层。</summary>
    public class BlockWriteResult
    {
        public bool Success { get; set; }

        /// <summary>失败原因（用户可读），成功时为空。用于界面直接告诉用户为什么没写成。</summary>
        public string Message { get; set; }
    }
}
