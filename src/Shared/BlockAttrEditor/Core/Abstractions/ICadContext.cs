using System.Collections.Generic;
using BlockAttrEditor.Core.Models;

namespace BlockAttrEditor.Core.Abstractions
{
    /// <summary>
    /// 核心层与CAD之间的统一契约。适配层负责实现它，核心层只依赖这个接口，
    /// 因此核心逻辑不认识任何具体CAD。
    /// </summary>
    public interface ICadContext
    {
        /// <summary>
        /// 请求用户在CAD中选择块参照，并转成统一的块数据。
        /// 具体适配器负责选择交互与过滤，核心层不依赖CAD选择集类型。
        /// </summary>
        IList<BlockSnapshot> ReadSelectedBlocks();

        /// <summary>
        /// 按给定句柄从当前图纸重新读取块的最新属性快照（用于"从图纸刷新"）。
        /// 只读，不修改图纸、不进撤销栈；句柄已被删除的块不返回。
        /// 返回的索引由适配层重新编号，顺序与传入 handles 一致。
        /// </summary>
        IList<BlockSnapshot> ReadBlocksByHandles(IList<string> handles);

        /// <summary>
        /// 只读检查给定块的块参照自身所在图层是否锁定，返回去重后的图层名。
        /// 块层锁定不阻止写属性文字（属性是独立实体），但界面必须先向用户确认；
        /// 属性自身图层和目标图层的锁定仍由写回校验硬拒绝。
        /// </summary>
        IList<string> GetLockedBlockLayerNames(IList<BlockSnapshot> blocks);

        /// <summary>
        /// 让用户在图纸上点选一个块，返回它的有效块名（用于界面切到该块类型）。
        /// 只读，不修改图纸。用户取消、点到非块、或块名不在当前载入范围内时返回 null。
        /// </summary>
        string PickBlockTypeName();

        /// <summary>
        /// 读取当前图纸中可用的图层、线型、文字样式、打印样式列表。
        /// 供 UI 下拉使用；任何读取失败都返回空列表而不是抛异常，保证主流程不受影响。
        /// </summary>
        DrawingStyleCatalog ReadDrawingStyles();

        /// <summary>
        /// 强制重绘当前图纸显示。属性值写回数据库后，屏幕上的块属性文字不一定会立即重画；
        /// 在写回成功或用户点“刷新”后调用，让图纸显示与表格同步。失败只记日志，不影响写入结果。
        /// 这是全图 REGEN，块很多时很慢；单格/批量写入后优先用 UpdateScreen。
        /// </summary>
        void RegenDrawing();

        /// <summary>
        /// 只刷新当前视口显示，不触发全图 REGEN。属性写回后用于让新值立即上屏，
        /// 避免 9000+ 块时每次回车都跑一次 REGEN。
        /// </summary>
        void UpdateScreen();

        /// <summary>
        /// 当前图纸名（通常含完整路径），用于导出文件默认命名。
        /// 没有活动图纸或读取失败时返回 null，由界面回退到“块属性”。
        /// </summary>
        string GetDrawingName();

        /// <summary>
        /// 把一个块里某个属性的修改写回CAD。只改块参照实例，不动块定义。
        /// 返回 true 表示写回成功；任何失败（图元不存在、图层锁定、值被拒绝等）都返回 false，
        /// 不抛异常给上层，由调用方纳入失败统计。
        /// </summary>
        bool ApplyAttributeChange(string blockHandle, string attributeTag, AttributePatch patch);

        /// <summary>
        /// 整批写回：所有项在一个 CAD 事务内提交，用户一次 UNDO 即可全批撤销。
        /// 单项失败（句柄失效、图层锁定等）跳过、不回滚整批，对应位置返回 false。
        /// 返回数组与 items 一一对应；不抛异常给上层。
        /// </summary>
        IList<BlockWriteResult> ApplyAttributeChangeBatch(IList<BlockWriteItem> items);

        /// <summary>
        /// 在图纸中定位并高亮一个块：把视图移到该块，用户能直接看到它的位置。
        /// 返回 false 表示句柄失效或图元已被删除。
        /// </summary>
        bool LocateBlock(string blockHandle);

        /// <summary>最近一次定位失败的原因；成功或尚未定位时为 null。</summary>
        string LastLocateError { get; }

        /// <summary>
        /// 取消定位高亮。关闭面板或切换图纸时调用，避免图纸留在高亮状态。
        /// </summary>
        void ClearLocationHighlight();

        /// <summary>
        /// 在CAD命令行输出一条提示。
        /// </summary>
        void WriteMessage(string message);
    }
}
