using System;

namespace ChemForge.Models.Block.BlockAttr
{
    /// <summary>
    /// 面板写回的状态机。
    ///
    /// 为什么需要它：写回是异步的（AutoCAD 会切回命令行 / 图纸），而面板在写回过程中
    /// 必须禁用「应用」入口。原实现用 <c>DialogState</c> 包住整个对话框，现在改成
    /// 跨多次面板事件的显式状态机，任何「正在写」期间的重入都被拒绝，且出错必须能回滚。
    /// </summary>
    public enum BatchAttrApplyState
    {
        /// <summary>空闲，可以开始写回</summary>
        Idle = 0,

        /// <summary>写回进行中，拒绝一切重入</summary>
        Applying = 1,

        /// <summary>写回完成（本轮结束，可重新开始下一轮）</summary>
        Applied = 2
    }

    /// <summary>
    /// 写回状态机：只允许 Idle → Applying → Applied/Idle。
    /// 纯逻辑，不依赖 CAD，可直接单元测试。
    /// </summary>
    public sealed class BatchAttrApplyController
    {
        /// <summary>当前状态</summary>
        public BatchAttrApplyState State { get; private set; } = BatchAttrApplyState.Idle;

        /// <summary>是否可以开始一次写回</summary>
        public bool CanApply
        {
            get { return State == BatchAttrApplyState.Idle; }
        }

        /// <summary>
        /// 尝试进入「写回中」。重复点击、写回中被再次触发时返回 false 并给出原因。
        /// </summary>
        /// <param name="reason">被拒绝时的原因（可直接显示给用户）</param>
        /// <returns>是否成功进入写回中</returns>
        public bool TryBeginApply(out string reason)
        {
            if (State == BatchAttrApplyState.Applying)
            {
                reason = "上一次修改还没有结束，请等它完成。";
                return false;
            }

            State = BatchAttrApplyState.Applying;
            reason = null;
            return true;
        }

        /// <summary>写回成功结束，回到可再次写回的空闲态</summary>
        public void CompleteApply()
        {
            State = BatchAttrApplyState.Applied;
        }

        /// <summary>写回失败或被取消，必须回滚到空闲态，避免「永远卡在写回中」</summary>
        public void Rollback()
        {
            State = BatchAttrApplyState.Idle;
        }

        /// <summary>下一轮开始前重置（切换图纸 / 重新采集时调用）</summary>
        public void Reset()
        {
            State = BatchAttrApplyState.Idle;
        }
    }
}
