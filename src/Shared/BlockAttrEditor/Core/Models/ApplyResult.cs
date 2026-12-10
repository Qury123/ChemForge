using System.Collections.Generic;

namespace BlockAttrEditor.Core.Models
{
    /// <summary>
    /// 一次批量修改的结果统计。
    /// </summary>
    public class ApplyResult
    {
        /// <summary>
        /// 写回失败的块句柄（按写回顺序）。用于应用后保留失败行的勾选并支持逐行定位；
        /// 只存句柄，不持有 UI 快照，Core 仍与界面解耦。
        /// </summary>
        public IList<string> FailedHandles { get; } = new List<string>();

        /// <summary>
        /// 成功写入的格键（句柄 + 标签）。ApplyCells 用来从草稿字典里移除已落图的格，
        /// 失败格则继续留在待提交状态，用户可修完再重试。
        /// </summary>
        public IList<string> AppliedCellKeys { get; } = new List<string>();

        /// <summary>写回失败的格键；与 FailedCellKeys 对应，界面保留这些格的草稿。</summary>
        public IList<string> FailedCellKeys { get; } = new List<string>();

        /// <summary>
        /// 失败格键 → 用户可读原因（图层锁定、样式不存在、校验不一致等）。
        /// 界面据此直接提示，而不是统一说“图纸未确认修改”。
        /// </summary>
        public IDictionary<string, string> FailedCellMessages { get; } =
            new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);

        /// <summary>成功写入的格数（一块多属性时按格计）。</summary>
        public int AppliedCells { get; set; }

        /// <summary>写回失败的格数。</summary>
        public int FailedCells { get; set; }

        /// <summary>目标块没有该属性而跳过的格数。</summary>
        public int SkippedMissingCells { get; set; }

        /// <summary>常量属性而跳过的格数。</summary>
        public int SkippedConstantCells { get; set; }

        /// <summary>块本身无效（空块或空句柄）而跳过的格数。</summary>
        public int SkippedInvalidCells { get; set; }

        /// <summary>
        /// 成功写入的块数（每块对应一个属性）。
        /// </summary>
        public int Applied { get; set; }

        /// <summary>
        /// 写回失败的数量（CAD 拒绝、图元被删、图层锁定等）。
        /// 与 Applied 分开计数，避免界面把失败当成成功报告。
        /// </summary>
        public int Failed { get; set; }

        /// <summary>
        /// 因为是常量属性而跳过的数量。
        /// </summary>
        public int SkippedConstant { get; set; }

        /// <summary>
        /// 目标块上没有该属性而跳过的数量（比如同名块的部分实例缺属性）。
        /// </summary>
        public int SkippedMissing { get; set; }

        /// <summary>
        /// 目标块本身无效（空块或空句柄）而跳过的数量。
        /// </summary>
        public int SkippedInvalid { get; set; }
    }
}
