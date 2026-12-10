using System;
using System.Collections.Generic;
using BlockAttrEditor.Core.Abstractions;
using BlockAttrEditor.Core.Models;

namespace BlockAttrEditor.Core.Features
{
    /// <summary>
    /// 块属性批量编辑的核心业务逻辑。不认识任何具体CAD，只通过ICadContext工作。
    /// </summary>
    public class BlockAttributeEditor
    {
        private readonly ICadContext _cad;

        public BlockAttributeEditor(ICadContext cad)
        {
            if (cad == null) throw new ArgumentNullException("cad");
            _cad = cad;
        }

        /// <summary>
        /// 读取选中的块，并把表格需要的列名（所有出现过的属性标记）整理出来，
        /// 按首次出现顺序排列，方便界面按列显示。
        /// </summary>
        public EditorModel Load()
        {
            return LoadFrom(_cad.ReadSelectedBlocks());
        }

        /// <summary>
        /// 读取当前图纸可用的样式目录，供界面下拉填充。
        /// 透传适配层结果；适配层保证失败时返回空目录而非抛异常。
        /// </summary>
        public DrawingStyleCatalog ReadDrawingStyles()
        {
            return _cad.ReadDrawingStyles() ?? new DrawingStyleCatalog();
        }

        /// <summary>强制重绘图纸显示，让刚写回的属性文字立即出现在屏幕上。</summary>
        public void RegenDrawing()
        {
            _cad.RegenDrawing();
        }

        /// <summary>只刷新视口，不触发全图 REGEN；用于单格/批量写入后的即时上屏。</summary>
        public void UpdateScreen()
        {
            _cad.UpdateScreen();
        }

        /// <summary>当前图纸名，供导出文件默认命名；适配层不可用时返回 null。</summary>
        public string GetDrawingName()
        {
            try { return _cad.GetDrawingName(); }
            catch { return null; }
        }

        /// <summary>
        /// 在图纸中定位并高亮一个块（由表格行点击触发）。
        /// </summary>
        public bool LocateBlock(string blockHandle)
        {
            return _cad.LocateBlock(blockHandle);
        }

        /// <summary>最近一次定位失败的原因，供界面显示具体提示。</summary>
        public string LastLocateError { get { return _cad.LastLocateError; } }

        /// <summary>
        /// 让用户在图纸上点选一个块，返回其有效块名。Core 只做转发，
        /// 块名到界面的分组匹配由 UI 层按现有分组列表完成。
        /// </summary>
        public string PickBlockTypeName()
        {
            return _cad.PickBlockTypeName();
        }

        /// <summary>取消定位高亮（面板关闭时调用）。</summary>
        public void ClearLocationHighlight()
        {
            _cad.ClearLocationHighlight();
        }

        /// <summary>
        /// 从给定的块列表构造界面数据，逻辑与 Load 相同。
        /// 供自动化测试直接传入块，绕开交互选择集。
        /// </summary>
        public EditorModel LoadFrom(IList<BlockSnapshot> raw)
        {
            var kept = new List<BlockSnapshot>();
            var columns = new List<string>();
            int selectedCount = raw == null ? 0 : raw.Count;
            int skipped = 0;

            if (raw != null)
            {
                for (int i = 0; i < raw.Count; i++)
                {
                    BlockSnapshot block = raw[i];
                    if (block == null) continue;

                    // 没有属性的块不纳入：这个工具只处理带属性的块，
                    // 把"切断阀"这类无属性块列进来只会干扰用户。
                    IList<AttributeSnapshot> attrs = block.Attributes;
                    if (attrs == null || attrs.Count == 0) { skipped++; continue; }

                    bool hasTag = false;
                    for (int j = 0; j < attrs.Count; j++)
                    {
                        string tag = attrs[j].Tag;
                        if (string.IsNullOrEmpty(tag)) continue;
                        hasTag = true;
                        if (!columns.Contains(tag)) columns.Add(tag);
                    }
                    // 属性标记全为空的块也无法编辑，跳过
                    if (!hasTag) { skipped++; continue; }

                    block.Index = kept.Count + 1;
                    kept.Add(block);
                }
            }

            return new EditorModel
            {
                Blocks = kept,
                Columns = columns,
                SelectedCount = selectedCount,
                SkippedNoAttributes = skipped
            };
        }

        /// <summary>
        /// 按当前这批块的句柄从图纸重读最新属性，返回新的 model。
        /// 只读，不修改图纸、不进撤销栈；图纸里已删除的块不会出现在新 model 中。
        /// UI 拿到结果后走 Reload 原地换数据，不重新框选、不打断用户。
        /// </summary>
        public RefreshResult RefreshFromDrawing(EditorModel current)
        {
            var handles = new List<string>();
            if (current != null && current.Blocks != null)
                foreach (BlockSnapshot b in current.Blocks)
                    if (b != null && !string.IsNullOrEmpty(b.Handle)) handles.Add(b.Handle);

            IList<BlockSnapshot> fresh = _cad.ReadBlocksByHandles(handles);
            EditorModel model = LoadFrom(fresh);
            int removed = handles.Count - (fresh == null ? 0 : fresh.Count);
            if (removed < 0) removed = 0;
            return new RefreshResult { Model = model, Removed = removed };
        }

        /// <summary>
        /// 只读检查给定块的块参照图层锁定情况；返回去重后的图层名。
        /// 块层锁定不阻止写属性文字，但 UI 必须先弹确认。
        /// </summary>
        public IList<string> GetLockedBlockLayerNames(IList<BlockSnapshot> blocks)
        {
            return _cad.GetLockedBlockLayerNames(blocks) ?? new List<string>();
        }

        /// <summary>刷新结果：新数据 + 因图纸删除而失效的块数。</summary>
        public class RefreshResult
        {
            public EditorModel Model { get; set; }
            public int Removed { get; set; }
        }

        /// <summary>
        /// 把已加载的块按实际块名分组。分组依据是被合并同类项后的块名，
        /// 每组只保留组内出现过的属性标记作为列，避免展示无关空列。
        /// </summary>
        public IList<BlockGroup> GroupByBlockName(EditorModel model)
        {
            var groups = new List<BlockGroup>();
            if (model == null || model.Blocks == null) return groups;

            for (int i = 0; i < model.Blocks.Count; i++)
            {
                BlockSnapshot block = model.Blocks[i];
                if (block == null) continue;

                string name = string.IsNullOrEmpty(block.EffectiveName) ? "未命名" : block.EffectiveName;
                BlockGroup group = FindGroup(groups, name);
                if (group == null)
                {
                    group = new BlockGroup { Name = name };
                    groups.Add(group);
                }
                group.Blocks.Add(block);
                // 内部读取顺序按“块类型分组内”重新从 1 编号；表格不显示，仅用于诊断/测试。
                // 不再沿用整批选择集的全局顺序。句柄仍是跨图唯一的行身份。
                block.Index = group.Blocks.Count;

                IList<AttributeSnapshot> attrs = block.Attributes;
                if (attrs == null) continue;
                for (int j = 0; j < attrs.Count; j++)
                {
                    string tag = attrs[j].Tag;
                    if (!string.IsNullOrEmpty(tag) && !group.AttributeTags.Contains(tag))
                        group.AttributeTags.Add(tag);
                }
            }
            return groups;
        }

        private static BlockGroup FindGroup(IList<BlockGroup> groups, string name)
        {
            for (int i = 0; i < groups.Count; i++)
                if (string.Equals(groups[i].Name, name, StringComparison.OrdinalIgnoreCase))
                    return groups[i];
            return null;
        }

        /// <summary>
        /// 把一次批量修改应用到指定的若干块上。
        /// 只改非常量属性；常量属性被跳过并返回计数，让界面能提示用户。
        /// </summary>
        /// <returns>实际写入的块数（每块对应一个属性）。</returns>
        public ApplyResult Apply(
            IList<BlockSnapshot> targetBlocks,
            string attributeTag,
            AttributePatch patch)
        {
            var result = new ApplyResult();

            if (targetBlocks == null || string.IsNullOrEmpty(attributeTag)
                || patch == null || !patch.HasChange)
                return result;

            // 整批一次写回：适配层在一个 CAD 事务内提交所有项，用户一次 UNDO 撤销整批。
            // items 与 blocks 一一对应，常量/无效项以 null 占位，保证结果能按序对回。
            var items = new List<BlockWriteItem>();
            var blocks = new List<BlockSnapshot>();
            for (int i = 0; i < targetBlocks.Count; i++)
            {
                BlockSnapshot block = targetBlocks[i];
                if (block == null || string.IsNullOrEmpty(block.Handle))
                {
                    result.SkippedInvalid++;
                    blocks.Add(null);
                    items.Add(null);
                    continue;
                }
                AttributeSnapshot attr = FindAttribute(block, attributeTag);
                if (attr == null)
                {
                    // 结果必须闭合：无此属性的块要单独计数，不能静默变成“没处理”。
                    result.SkippedMissing++;
                    blocks.Add(null);
                    items.Add(null);
                    continue;
                }
                if (attr.IsConstant)
                {
                    result.SkippedConstant++;
                    blocks.Add(null);
                    items.Add(null);
                    continue;
                }
                blocks.Add(block);
                items.Add(new BlockWriteItem
                {
                    BlockHandle = block.Handle, AttributeTag = attributeTag, Patch = patch
                });
            }

            IList<BlockWriteResult> results;
            try
            {
                results = _cad.ApplyAttributeChangeBatch(items);
            }
            catch (System.Exception)
            {
                // 适配层契约是不抛异常；这里再兜一层，防止个别实现漏网。
                results = null;
            }

            for (int i = 0; i < blocks.Count; i++)
            {
                BlockSnapshot block = blocks[i];
                if (block == null) continue;
                bool written = results != null && i < results.Count && results[i] != null && results[i].Success;
                if (!written)
                {
                    result.Failed++;
                    if (!string.IsNullOrEmpty(block.Handle))
                        result.FailedHandles.Add(block.Handle);
                    continue;   // 写回失败时不能改内存快照，否则界面显示新值而图纸没变
                }

                AttributeSnapshot attr = FindAttribute(block, attributeTag);
                if (attr == null) continue;
                ApplyPatchToSnapshot(attr, patch);
                result.Applied++;
            }

            return result;
        }

        /// <summary>
        /// 提交一组待修改格（单格草稿 + 批量输入）。所有格在适配层的一次 CAD 事务内写回，
        /// 用户按一次 Ctrl+Z 撤销整批；成功格更新内存快照，失败格返回键供界面保留草稿。
        /// 与 Apply 的区别：前者按“块×一个属性”计，本方法按“格（块×属性）”计。
        /// </summary>
        public ApplyResult ApplyCells(IList<PendingCellChange> changes)
        {
            var result = new ApplyResult();
            if (changes == null || changes.Count == 0) return result;

            var items = new List<BlockWriteItem>();
            var pending = new List<PendingCellChange>();
            for (int i = 0; i < changes.Count; i++)
            {
                PendingCellChange change = changes[i];
                if (change == null || change.Block == null
                    || string.IsNullOrEmpty(change.Block.Handle)
                    || string.IsNullOrEmpty(change.AttributeTag)
                    || change.Patch == null || !change.Patch.HasChange)
                {
                    result.SkippedInvalidCells++;
                    continue;
                }

                AttributeSnapshot attr = FindAttribute(change.Block, change.AttributeTag);
                if (attr == null)
                {
                    result.SkippedMissingCells++;
                    continue;
                }
                if (attr.IsConstant)
                {
                    result.SkippedConstantCells++;
                    continue;
                }

                items.Add(new BlockWriteItem
                {
                    BlockHandle = change.Block.Handle,
                    AttributeTag = change.AttributeTag,
                    Patch = change.Patch
                });
                pending.Add(change);
            }

            IList<BlockWriteResult> results;
            try
            {
                results = _cad.ApplyAttributeChangeBatch(items);
            }
            catch (System.Exception)
            {
                results = null;
            }

            var appliedBlocks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < pending.Count; i++)
            {
                PendingCellChange change = pending[i];
                bool written = results != null && i < results.Count && results[i] != null && results[i].Success;
                string key = change.Key;
                if (!written)
                {
                    result.FailedCells++;
                    result.FailedCellKeys.Add(key);
                    string reason = results != null && i < results.Count && results[i] != null
                        ? results[i].Message
                        : null;
                    if (string.IsNullOrEmpty(reason))
                        reason = "未取到写回结果，图纸未确认修改。";
                    result.FailedCellMessages[key] = reason;
                    if (!string.IsNullOrEmpty(change.Block.Handle))
                        result.FailedHandles.Add(change.Block.Handle);
                    continue;   // 失败格不改快照，界面保留草稿
                }

                AttributeSnapshot attr = FindAttribute(change.Block, change.AttributeTag);
                if (attr == null) continue;   // 写回成功后属性被删：不更新快照，避免 UI 假数据
                ApplyPatchToSnapshot(attr, change.Patch);
                result.AppliedCells++;
                result.AppliedCellKeys.Add(key);
                appliedBlocks.Add(change.Block.Handle);
            }
            result.Applied = appliedBlocks.Count;
            return result;
        }

        private static void ApplyPatchToSnapshot(AttributeSnapshot attr, AttributePatch patch)
        {
            if (patch.Value != null) attr.Value = patch.Value;
            if (patch.ColorIndex.HasValue) attr.ColorIndex = patch.ColorIndex.Value;
            if (patch.Height.HasValue && patch.Height.Value > 0) attr.Height = patch.Height.Value;
            if (patch.WidthFactor.HasValue && patch.WidthFactor.Value > 0) attr.WidthFactor = patch.WidthFactor.Value;
            if (patch.TextStyleName != null) attr.TextStyleName = patch.TextStyleName;
            if (patch.Justify != null) attr.Justify = patch.Justify;
            if (patch.IsMirroredInX.HasValue) attr.IsMirroredInX = patch.IsMirroredInX.Value;
            if (patch.IsMirroredInY.HasValue) attr.IsMirroredInY = patch.IsMirroredInY.Value;
            if (patch.RotationDegrees.HasValue) attr.RotationDegrees = patch.RotationDegrees.Value;
            if (patch.ObliqueDegrees.HasValue) attr.ObliqueDegrees = patch.ObliqueDegrees.Value;
            if (patch.Annotative.HasValue) attr.Annotative = patch.Annotative.Value;
            if (patch.Layer != null) attr.Layer = patch.Layer;
            if (patch.Linetype != null) attr.Linetype = patch.Linetype;
            if (patch.LineWeight.HasValue) attr.LineWeight = patch.LineWeight.Value;
            if (patch.PlotStyleName != null) attr.PlotStyleName = patch.PlotStyleName;
        }

        private static AttributeSnapshot FindAttribute(BlockSnapshot block, string tag)
        {
            IList<AttributeSnapshot> attrs = block.Attributes;
            if (attrs == null) return null;
            for (int i = 0; i < attrs.Count; i++)
            {
                if (string.Equals(attrs[i].Tag, tag, StringComparison.OrdinalIgnoreCase))
                    return attrs[i];
            }
            return null;
        }
    }
}
