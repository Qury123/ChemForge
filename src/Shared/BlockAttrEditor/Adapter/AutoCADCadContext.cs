using System;
using System.Collections.Generic;
using System.Reflection;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using BlockAttrEditor.Core.Abstractions;
using BlockAttrEditor.Core.Models;

namespace BlockAttrEditor.Adapter.AutoCAD
{
    /// <summary>
    /// AutoCAD适配层：唯一认识AutoCAD托管API的地方。
    /// 只操作块参照实例，绝不修改块定义。
    /// </summary>
    public class AutoCADCadContext : ICadContext
    {
        // 读取时记录 handle 到 ObjectId 的映射，写回时直接查表，
        // 避免跨版本句柄字符串转换的不确定性。
        private readonly Dictionary<string, ObjectId> _idByHandle =
            new Dictionary<string, ObjectId>();

        // 读块时观测到的实际打印样式名，供样式目录下拉使用（CTB/STB 通用）
        private readonly HashSet<string> _observedPlotStyles =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // 数据快照所属图纸。handle→ObjectId 映射只在该图纸内有效，
        // 换图后必须阻止定位，否则 ObjectId 会指向新图中的其他实体。
        private Document _readDoc;

        /// <summary>最近一次定位失败的原因，供界面显示具体提示。</summary>
        public string LastLocateError { get; private set; }

        public IList<BlockSnapshot> ReadSelectedBlocks()
        {
            var result = new List<BlockSnapshot>();
            _idByHandle.Clear();

            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return result;
            _readDoc = doc;
            LastLocateError = null;

            Database db = doc.Database;
            Editor ed = doc.Editor;

            // 关键修复：让CAD在框选时只保留块参照(INSERT)，从源头避开直线、
            // 圆、文字、代理对象等非块实体。之前对全部对象逐个打开读取，
            // 一旦碰到特殊对象就会触发原生层 Access Violation 崩溃。
            var filter = new SelectionFilter(new TypedValue[]
            {
                new TypedValue(0, "INSERT")
            });
            // 先选后执行：若用户在输入 BAE 之前已经框选好块，直接沿用该选择集，
            // 不要求重新框选（符合 CAD"先选对象再执行命令"的习惯）。
            // PickFirst 选择集用后必须清空，否则下次 BAE 会再次拿到旧的选中对象。
            ObjectId[] ids = null;
            PromptSelectionResult implied = ed.SelectImplied();
            if (implied.Status == PromptStatus.OK && implied.Value != null)
            {
                ids = implied.Value.GetObjectIds();
                ed.SetImpliedSelection(new ObjectId[0]);
                FileLogger.Log("沿用事先选中的对象数=" + (ids == null ? 0 : ids.Length));
            }

            if (ids == null)
            {
                PromptSelectionResult selResult = ed.GetSelection(filter);
                if (selResult.Status != PromptStatus.OK || selResult.Value == null)
                    return result;
                ids = selResult.Value.GetObjectIds();
            }

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                int index = 0;
                foreach (ObjectId id in ids)
                {
                    if (id.IsNull || id.IsErased) continue;
                    try
                    {
                        Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                        BlockReference br = ent as BlockReference;
                        if (br == null) continue;
                        if (!IsRealBlock(br)) continue;

                        string handle = br.Handle.Value.ToString();
                        _idByHandle[handle] = id;
                        var snap = ReadBlock(br, tr, handle, ++index);
                        ObservePlotStyles(snap);
                        result.Add(snap);
                    }
                    catch (Autodesk.AutoCAD.Runtime.Exception)
                    {
                        continue;
                    }
                }
                tr.Commit();
            }
            FileLogger.Log("读取完成，有效块数=" + result.Count);
            return result;
        }

        /// <summary>
        /// 按句柄重读当前图纸中这批块的最新属性（"从图纸刷新"用）。
        /// 只读事务，不修改图纸、不进撤销栈。句柄失效（块被删）的跳过。
        /// 只重读传入的这批，不重新框选，保持用户原来的选择范围。
        /// </summary>
        public IList<BlockSnapshot> ReadBlocksByHandles(IList<string> handles)
        {
            var result = new List<BlockSnapshot>();
            if (handles == null || handles.Count == 0) return result;

            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return result;
            _readDoc = doc;   // 重读仍针对同一张图纸
            LastLocateError = null;
            Database db = doc.Database;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                int index = 0;
                for (int i = 0; i < handles.Count; i++)
                {
                    string handle = handles[i];
                    if (string.IsNullOrEmpty(handle)) continue;
                    ObjectId id;
                    if (!_idByHandle.TryGetValue(handle, out id) || id.IsNull || id.IsErased) continue;
                    try
                    {
                        BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                        if (br == null || !IsRealBlock(br)) continue;
                        var snap = ReadBlock(br, tr, handle, ++index);
                        ObservePlotStyles(snap);
                        result.Add(snap);
                    }
                    catch (Autodesk.AutoCAD.Runtime.Exception)
                    {
                        // 块被删或图元状态异常：跳过，上层按缺失句柄移除该行
                        continue;
                    }
                }
                tr.Commit();
            }
            return result;
        }

        /// <summary>
        /// 让用户在图纸上点选一个块，返回有效块名（动态块取动态块名）。
        /// 只读；取消或非块返回 null。面板按钮触发时 AutoCAD 处于无命令状态，
        /// GetEntity 可直接使用；不锁文档（只读不写）。
        /// </summary>
        public string PickBlockTypeName()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return null;
            Editor ed = doc.Editor;
            // 用两参数重载（三参数带 filter 的重载在部分版本签名不同），
            // 是否块由下面打开对象后判断，效果等价。
            PromptEntityResult res = ed.GetEntity("请点选一个块：");
            if (res.Status != PromptStatus.OK || res.ObjectId.IsNull) return null;

            Database db = doc.Database;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                try
                {
                    BlockReference br = tr.GetObject(res.ObjectId, OpenMode.ForRead) as BlockReference;
                    if (br == null || !IsRealBlock(br)) return null;
                    string name = GetEffectiveName(br, tr);
                    tr.Commit();
                    return name;
                }
                catch (Autodesk.AutoCAD.Runtime.Exception ex)
                {
                    FileLogger.Log("拾取块失败：" + ex.GetType().Name + " - " + ex.Message);
                    return null;
                }
            }
        }

        /// <summary>
        /// 诊断用：只做框选并统计块参照数量，不打开任何对象，用来定位崩溃点。
        /// </summary>
        public int CountSelectedBlocks()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return 0;
            Editor ed = doc.Editor;
            var filter = new SelectionFilter(new TypedValue[] { new TypedValue(0, "INSERT") });
            PromptSelectionResult sel = ed.GetSelection(filter);
            if (sel.Status != PromptStatus.OK || sel.Value == null) return 0;
            return sel.Value.Count;
        }

        /// <summary>单块写回（单条原地编辑用）：包装成一项批量写回，复用同一套事务与校验逻辑。</summary>
        public bool ApplyAttributeChange(string blockHandle, string attributeTag, AttributePatch patch)
        {
            var items = new List<BlockWriteItem>();
            items.Add(new BlockWriteItem
            {
                BlockHandle = blockHandle, AttributeTag = attributeTag, Patch = patch
            });
            IList<BlockWriteResult> results = ApplyAttributeChangeBatch(items);
            return results.Count > 0 && results[0].Success;
        }

        /// <summary>
        /// 整批写回：一个文档锁 + 一个写事务完成所有项，用户一次 UNDO 即可撤销整批。
        /// 单项失败（句柄失效、图层锁定、样式不存在等）跳过不改、其余照常提交，
        /// 对应位置返回 false 供 Core 计入 Failed。校验在同事务内读回，不另开事务。
        /// </summary>
        public IList<BlockWriteResult> ApplyAttributeChangeBatch(IList<BlockWriteItem> items)
        {
            var results = new List<BlockWriteResult>();
            if (items == null) return results;
            for (int i = 0; i < items.Count; i++) results.Add(new BlockWriteResult { Success = false });

            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return results;

            // 面板是模型无窗口：没有活动命令时文档默认不加锁，直接改会抛 eLockViolation。
            DocumentLock docLock = TryLockDocument(doc);
            bool committed = false;
            try
            {
                Database db = doc.Database;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        BlockWriteItem item = items[i];
                        if (item == null || item.Patch == null)
                        {
                            results[i].Message = "修改项无效。";
                            continue;
                        }
                        ObjectId id;
                        if (!_idByHandle.TryGetValue(item.BlockHandle, out id)
                            || id.IsNull || id.IsErased)
                        {
                            results[i].Message = "块句柄无效或块已被删除。";
                            continue;
                        }
                        try
                        {
                            string reason;
                            if (ApplyOneInTransaction(tr, db, id, item.AttributeTag, item.Patch, out reason))
                                results[i].Success = true;
                            else
                                results[i].Message = reason;
                        }
                        catch (Autodesk.AutoCAD.Runtime.Exception ex)
                        {
                            results[i].Message = "CAD 写回异常：" + ex.Message;
                            FileLogger.Log("写回失败 " + item.BlockHandle + "/" + item.AttributeTag + "："
                                           + ex.GetType().Name + " - " + ex.Message);
                        }
                    }
                    tr.Commit();
                    committed = true;
                }
            }
            catch (System.Exception ex)
            {
                FileLogger.Log("批量写回异常：" + ex.GetType().Name + " - " + ex.Message);
            }
            finally
            {
                if (docLock != null) docLock.Dispose();
            }
            if (!committed)
            {
                // 事务没提交：之前读到 Success=true 的项也实际没落图，必须全部改回失败。
                for (int i = 0; i < results.Count; i++)
                {
                    results[i].Success = false;
                    results[i].Message = "批量提交失败，整批未写入。";
                }
                FileLogger.Log("批量写回未提交，所有项按失败处理。");
            }
            return results;
        }

        /// <summary>
        /// 只读检查块参照自身图层是否锁定，返回去重后的图层名。
        /// 块层锁定不阻止写属性文字，但界面必须先向用户确认。
        /// </summary>
        public IList<string> GetLockedBlockLayerNames(IList<BlockSnapshot> blocks)
        {
            var names = new List<string>();
            if (blocks == null || blocks.Count == 0) return names;

            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return names;

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                for (int i = 0; i < blocks.Count; i++)
                {
                    BlockSnapshot block = blocks[i];
                    if (block == null || string.IsNullOrEmpty(block.Handle)) continue;
                    ObjectId id;
                    if (!_idByHandle.TryGetValue(block.Handle, out id) || id.IsNull || id.IsErased)
                        continue;
                    try
                    {
                        BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                        if (br == null) continue;
                        LayerTableRecord layer = tr.GetObject(br.LayerId, OpenMode.ForRead) as LayerTableRecord;
                        if (layer != null && layer.IsLocked && seen.Add(layer.Name))
                            names.Add(layer.Name);
                    }
                    catch (Autodesk.AutoCAD.Runtime.Exception)
                    {
                        // 块已删除/图元异常：跳过，写回时按 invalid 统计。
                    }
                }
                tr.Commit();
            }
            return names;
        }

        /// <summary>
        /// 在给定事务内写一个块的一个属性；写后同事务读回校验。不 Commit，由批量方法统一提交。
        /// 返回 false 表示这一项失败，不影响同批其它项。
        /// </summary>
        private static bool ApplyOneInTransaction(Transaction tr, Database db, ObjectId id,
                                                  string attributeTag, AttributePatch patch,
                                                  out string failureReason)
        {
            failureReason = "";
            BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
            if (br == null || br.AttributeCollection == null)
            {
                failureReason = "无法读取块引用或属性集合，块可能已被删除。";
                return false;
            }

            // 块参照图层锁定不再硬拦：属性文字是独立实体，可能位于未锁图层；
            // UI 会在写前单独弹“锁定图层确认”，确认后才允许写。
            // 属性自身图层、目标图层的锁定仍在 ValidatePatch 中硬拒绝。
            foreach (ObjectId attId in br.AttributeCollection)
            {
                AttributeReference att = tr.GetObject(attId, OpenMode.ForRead) as AttributeReference;
                if (att == null) continue;
                if (!string.Equals(att.Tag, attributeTag, StringComparison.OrdinalIgnoreCase)) continue;

                // 先校验再改：样式/图层/线型/对齐/镜像/注释性不成立时，
                // 必须在任何属性被写入之前返回 false，不能把半截修改留给事务提交。
                ObjectId styleId;
                AttachmentPoint targetJustify;
                if (!ValidatePatch(db, tr, att, patch, out styleId, out targetJustify, out failureReason))
                    return false;

                AttributeBackup backup;
                try
                {
                    backup = CaptureAttribute(att);
                    att.UpgradeOpen();
                }
                catch (System.Exception ex)
                {
                    failureReason = "无法打开属性进行写入：" + ex.Message;
                    FileLogger.Log("写前准备失败 " + attributeTag + " @ " + br.Handle + "："
                                   + ex.GetType().Name + " - " + ex.Message);
                    return false;
                }

                try
                {
                    if (patch.Value != null) att.TextString = patch.Value;
                    if (patch.ColorIndex.HasValue) att.ColorIndex = (short)patch.ColorIndex.Value;
                    if (patch.Height.HasValue && patch.Height.Value > 0) att.Height = patch.Height.Value;
                    if (patch.WidthFactor.HasValue && patch.WidthFactor.Value > 0)
                        att.WidthFactor = patch.WidthFactor.Value;

                    // 对齐：改 Justify 会改变文字锚点，设置后恢复原位置，避免位置漂移
                    if (patch.Justify != null) att.Justify = targetJustify;
                    if (patch.TextStyleName != null) att.TextStyleId = styleId;
                    if (patch.IsMirroredInX.HasValue)
                        AttributeCompat.SetMirroredX(att, patch.IsMirroredInX.Value);
                    if (patch.IsMirroredInY.HasValue)
                        AttributeCompat.SetMirroredY(att, patch.IsMirroredInY.Value);
                    if (patch.RotationDegrees.HasValue) att.Rotation = DegToRad(patch.RotationDegrees.Value);
                    if (patch.ObliqueDegrees.HasValue) att.Oblique = DegToRad(patch.ObliqueDegrees.Value);
                    if (patch.Annotative.HasValue)
                        AttributeCompat.SetAnnotative(att, patch.Annotative.Value);
                    if (patch.Layer != null) att.Layer = patch.Layer;
                    if (patch.Linetype != null) att.Linetype = patch.Linetype;
                    if (patch.LineWeight.HasValue) att.LineWeight = (LineWeight)patch.LineWeight.Value;
                    if (patch.PlotStyleName != null) att.PlotStyleName = patch.PlotStyleName;

                    if (patch.Justify != null)
                    {
                        att.Position = backup.Position;
                        att.AlignmentPoint = backup.AlignmentPoint;
                    }

                    if (!VerifyWritten(db, tr, id, attributeTag, patch))
                    {
                        // 读回不一致：把这一项恢复原样，事务提交时就不会留下半截修改。
                        RestoreAttribute(att, backup, attributeTag + " @ " + br.Handle);
                        failureReason = "写入后校验不一致，已恢复原值。";
                        return false;
                    }

                    // 标记实体图形已修改，提交后配合 Editor.UpdateScreen 只刷新视口；
                    // 不再对 9000+ 块的全图做 REGEN。
                    att.RecordGraphicsModified(true);
                    br.RecordGraphicsModified(true);
                    return true;
                }
                catch (System.Exception ex)
                {
                    FileLogger.Log("写回异常，回滚 " + attributeTag + " @ " + br.Handle + "："
                                   + ex.GetType().Name + " - " + ex.Message);
                    RestoreAttribute(att, backup, attributeTag + " @ " + br.Handle);
                    failureReason = "CAD 拒绝写入：" + ex.Message + "（已尝试恢复原值）";
                    return false;
                }
            }
            failureReason = "属性「" + attributeTag + "」已被删除或更名。";
            return false;   // 属性被删或更名，不能再报成功
        }

        /// <summary>
        /// 读取图层锁定状态。null 表示未锁，非 null 是可直接展示给用户的失败原因。
        /// 只读，不修改图纸。
        /// </summary>
        private static string LockedLayerReason(Transaction tr, ObjectId layerId, string what)
        {
            if (layerId.IsNull) return null;
            try
            {
                LayerTableRecord layer = tr.GetObject(layerId, OpenMode.ForRead) as LayerTableRecord;
                if (layer != null && layer.IsLocked)
                    return what + "「" + layer.Name + "」已锁定，请解锁后再试。";
            }
            catch (Autodesk.AutoCAD.Runtime.Exception)
            {
                return "无法读取" + what + "，请检查图层状态。";
            }
            return null;
        }

        /// <summary>
        /// 写入前的可行性校验。只读，不修改任何属性；返回 false 时调用方必须零写入。
        /// 这样样式/图层/线型等“晚失败”会在第一次赋值之前被拦住。
        /// </summary>
        private static bool ValidatePatch(Database db, Transaction tr, AttributeReference att,
                                          AttributePatch patch, out ObjectId styleId,
                                          out AttachmentPoint justify, out string reason)
        {
            styleId = ObjectId.Null;
            justify = att.Justify;
            reason = "";

            if (att.IsConstant && patch.Value != null)
            {
                reason = "该属性是常量，不能修改值。";
                return false;
            }

            // 当前属性所在图层锁定：写任何字段都会失败，提前拒绝，避免改一半。
            string attrLayerReason = LockedLayerReason(tr, att.LayerId, "属性所在图层");
            if (attrLayerReason != null)
            {
                reason = attrLayerReason;
                return false;
            }

            if (patch.Justify != null && !TryParseAttachmentPoint(patch.Justify, out justify))
            {
                reason = "无法识别对齐方式「" + patch.Justify + "」。";
                return false;
            }

            if (patch.TextStyleName != null)
            {
                styleId = FindTextStyleId(db, tr, patch.TextStyleName);
                if (styleId.IsNull)
                {
                    reason = "当前图纸没有文字样式「" + patch.TextStyleName + "」，请重新选择样式。";
                    return false;
                }
            }

            if (patch.IsMirroredInX.HasValue && AttributeCompat.GetMirroredX(att) == null)
            {
                reason = "该属性不支持反向设置。";
                return false;
            }
            if (patch.IsMirroredInY.HasValue && AttributeCompat.GetMirroredY(att) == null)
            {
                reason = "该属性不支持倒置设置。";
                return false;
            }
            if (patch.Annotative.HasValue && AttributeCompat.GetAnnotative(att) == null)
            {
                reason = "该属性不支持注释性设置。";
                return false;
            }

            if (patch.Layer != null)
            {
                LayerTable layers = tr.GetObject(db.LayerTableId, OpenMode.ForRead) as LayerTable;
                if (layers == null || !layers.Has(patch.Layer))
                {
                    reason = "目标图层「" + patch.Layer + "」不存在，请重新选择。";
                    return false;
                }
                LayerTableRecord targetLayer =
                    tr.GetObject(layers[patch.Layer], OpenMode.ForRead) as LayerTableRecord;
                if (targetLayer == null)
                {
                    reason = "目标图层「" + patch.Layer + "」不可读，请重新选择。";
                    return false;
                }
                if (targetLayer.IsLocked)
                {
                    reason = "目标图层「" + patch.Layer + "」已锁定，请解锁后再试。";
                    return false;
                }
            }

            if (patch.Linetype != null)
            {
                LinetypeTable linetypes =
                    tr.GetObject(db.LinetypeTableId, OpenMode.ForRead) as LinetypeTable;
                if (linetypes == null || !linetypes.Has(patch.Linetype))
                {
                    reason = "当前图纸没有线型「" + patch.Linetype + "」，请重新选择。";
                    return false;
                }
            }

            return true;
        }

        /// <summary>写前快照：只存会被本方法改到的字段，用于失败时逐项恢复。</summary>
        private sealed class AttributeBackup
        {
            public string TextString;
            public int ColorIndex;
            public double Height;
            public double WidthFactor;
            public ObjectId TextStyleId;
            public AttachmentPoint Justify;
            public bool? MirroredX;
            public bool? MirroredY;
            public double Rotation;
            public double Oblique;
            public bool? Annotative;
            public string Layer;
            public string Linetype;
            public LineWeight LineWeightValue;
            public string PlotStyleName;
            public Autodesk.AutoCAD.Geometry.Point3d Position;
            public Autodesk.AutoCAD.Geometry.Point3d AlignmentPoint;
        }

        private static AttributeBackup CaptureAttribute(AttributeReference att)
        {
            return new AttributeBackup
            {
                TextString = att.TextString,
                ColorIndex = att.ColorIndex,
                Height = att.Height,
                WidthFactor = att.WidthFactor,
                TextStyleId = att.TextStyleId,
                Justify = att.Justify,
                MirroredX = AttributeCompat.GetMirroredX(att),
                MirroredY = AttributeCompat.GetMirroredY(att),
                Rotation = att.Rotation,
                Oblique = att.Oblique,
                Annotative = AttributeCompat.GetAnnotative(att),
                Layer = att.Layer,
                Linetype = att.Linetype,
                LineWeightValue = att.LineWeight,
                PlotStyleName = att.PlotStyleName,
                Position = att.Position,
                AlignmentPoint = att.AlignmentPoint
            };
        }

        /// <summary>
        /// 把属性恢复到写前快照。恢复失败只记日志，不抛出：
        /// 调用方已经要返回失败，不能再让异常打断整批事务。
        /// </summary>
        private static bool RestoreAttribute(AttributeReference att, AttributeBackup backup, string context)
        {
            try
            {
                att.TextString = backup.TextString;
                att.ColorIndex = (short)backup.ColorIndex;
                att.Height = backup.Height;
                att.WidthFactor = backup.WidthFactor;
                att.TextStyleId = backup.TextStyleId;
                att.Justify = backup.Justify;
                if (backup.MirroredX.HasValue)
                    AttributeCompat.SetMirroredX(att, backup.MirroredX.Value);
                if (backup.MirroredY.HasValue)
                    AttributeCompat.SetMirroredY(att, backup.MirroredY.Value);
                att.Rotation = backup.Rotation;
                att.Oblique = backup.Oblique;
                if (backup.Annotative.HasValue)
                    AttributeCompat.SetAnnotative(att, backup.Annotative.Value);
                att.Layer = backup.Layer;
                att.Linetype = backup.Linetype;
                att.LineWeight = backup.LineWeightValue;
                att.PlotStyleName = backup.PlotStyleName;
                att.Position = backup.Position;
                att.AlignmentPoint = backup.AlignmentPoint;
                return true;
            }
            catch (System.Exception ex)
            {
                FileLogger.Log("回滚失败 " + context + "：" + ex.GetType().Name + " - " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 给文档加写锁；若当前命令上下文已持有锁（例如命令行命令执行期间点面板），
        /// 再加锁会抛 eLockViolation，此时直接复用已有锁。
        /// </summary>
        private static DocumentLock TryLockDocument(Document doc)
        {
            try
            {
                return doc.LockDocument();
            }
            catch (Autodesk.AutoCAD.Runtime.Exception ex)
            {
                if (ex.ErrorStatus == Autodesk.AutoCAD.Runtime.ErrorStatus.LockViolation)
                    return null;
                throw;
            }
        }

        /// <summary>
        /// 写回后读回校验：只比对本批次实际修改过的字段，全部一致才算成功。
        /// 在传入的同一事务内读回，这样批量提交前就能校验，且不必另开事务。
        /// </summary>
        private static bool VerifyWritten(Database db, Transaction tr, ObjectId blockId, string tag, AttributePatch patch)
        {
            BlockReference br = tr.GetObject(blockId, OpenMode.ForRead) as BlockReference;
            if (br == null) return false;
                foreach (ObjectId attId in br.AttributeCollection)
                {
                    AttributeReference att = tr.GetObject(attId, OpenMode.ForRead) as AttributeReference;
                    if (att == null || !string.Equals(att.Tag, tag, StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (patch.Value != null && !string.Equals(att.TextString ?? "", patch.Value, StringComparison.Ordinal))
                        return false;
                    if (patch.ColorIndex.HasValue && att.ColorIndex != (short)patch.ColorIndex.Value)
                        return false;
                    if (patch.Height.HasValue && patch.Height.Value > 0 && Math.Abs(att.Height - patch.Height.Value) > 1e-6)
                        return false;
                    if (patch.WidthFactor.HasValue && patch.WidthFactor.Value > 0
                        && Math.Abs(att.WidthFactor - patch.WidthFactor.Value) > 1e-6)
                        return false;
                    if (patch.Justify != null
                        && !string.Equals(att.Justify.ToString(), patch.Justify, StringComparison.OrdinalIgnoreCase))
                        return false;
                    if (patch.TextStyleName != null)
                    {
                        ObjectId styleId = FindTextStyleId(db, tr, patch.TextStyleName);
                        if (styleId.IsNull || att.TextStyleId != styleId) return false;
                    }
                    if (patch.IsMirroredInX.HasValue)
                    {
                        bool? actual = AttributeCompat.GetMirroredX(att);
                        if (actual == null || actual.Value != patch.IsMirroredInX.Value) return false;
                    }
                    if (patch.IsMirroredInY.HasValue)
                    {
                        bool? actual = AttributeCompat.GetMirroredY(att);
                        if (actual == null || actual.Value != patch.IsMirroredInY.Value) return false;
                    }
                    if (patch.RotationDegrees.HasValue
                        && Math.Abs(att.Rotation * 180.0 / Math.PI - patch.RotationDegrees.Value) > 1e-4)
                        return false;
                    if (patch.ObliqueDegrees.HasValue
                        && Math.Abs(att.Oblique * 180.0 / Math.PI - patch.ObliqueDegrees.Value) > 1e-4)
                        return false;
                    if (patch.Annotative.HasValue)
                    {
                        bool? actual = AttributeCompat.GetAnnotative(att);
                        if (actual == null || actual.Value != patch.Annotative.Value) return false;
                    }
                    if (patch.Layer != null && !string.Equals(att.Layer, patch.Layer, StringComparison.OrdinalIgnoreCase))
                        return false;
                    if (patch.Linetype != null && !string.Equals(att.Linetype, patch.Linetype, StringComparison.OrdinalIgnoreCase))
                        return false;
                    if (patch.LineWeight.HasValue && att.LineWeight != (LineWeight)patch.LineWeight.Value)
                        return false;
                    if (patch.PlotStyleName != null
                        && !string.Equals(att.PlotStyleName, patch.PlotStyleName, StringComparison.OrdinalIgnoreCase))
                        return false;
                    return true;
                }
            return false;
        }

        // 上一次定位高亮的块；切换行或关闭面板时取消高亮，避免图纸留在高亮状态
        private ObjectId _highlightedId = ObjectId.Null;

        /// <summary>
        /// 在图纸中定位并高亮一个块。视图变换采用 AutoCAD 社区通用的 WorldToEye 做法
        /// （Gilles Chanteau），把 WCS 范围转成当前视图坐标后调 SetCurrentView；
        /// 高亮采用 Entity.Highlight()/Unhighlight()（Kean Walmsley 的标准做法）。
        /// </summary>
        public bool LocateBlock(string blockHandle)
        {
            LastLocateError = null;
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null)
                {
                    LastLocateError = "没有活动图纸。";
                    return false;
                }
                // 第一道校验：当前图纸必须是读取时的图纸。
                // ObjectId 绑定数据库实例，跨图使用会定位到错误实体或直接失效。
                if (_readDoc == null || doc != _readDoc)
                {
                    LastLocateError = "当前图纸与读取数据时的图纸不同，请重新执行 BLKATTCHANGE 选择块。";
                    return false;
                }

                ObjectId id;
                if (!_idByHandle.TryGetValue(blockHandle, out id) || id.IsNull || id.IsErased)
                {
                    LastLocateError = "该块已不在当前图纸中，请重新执行 BLKATTCHANGE 选择块。";
                    return false;
                }

                Database db = doc.Database;
                Extents3d ext;
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent == null) return false;
                    ext = ent.GeometricExtents;

                    // 取消上一个高亮，再高亮当前块
                    ClearHighlight(tr);
                    ent.Highlight();
                    _highlightedId = id;
                    tr.Commit();
                }

                // 固定策略：不论目标是否已在视图内，一律把块放到视图正中，
                // 视图高度=块高度×FocusSpanRatio（块约占视图1/6，四周留足上下文）。
                // 每次点击效果一致，避免"视图内不缩放/视图外才缩放"造成的忽大忽小。
                using (ViewTableRecord view = doc.Editor.GetCurrentView())
                {
                    Extents3d eyeExt = ext;
                    eyeExt.TransformBy(WorldToEye(view));
                    double w = Math.Max(eyeExt.MaxPoint.X - eyeExt.MinPoint.X, MinViewSpan);
                    double h = Math.Max(eyeExt.MaxPoint.Y - eyeExt.MinPoint.Y, MinViewSpan);
                    view.Width = w * FocusSpanRatio;
                    view.Height = h * FocusSpanRatio;
                    view.CenterPoint = new Autodesk.AutoCAD.Geometry.Point2d(
                        (eyeExt.MinPoint.X + eyeExt.MaxPoint.X) / 2.0,
                        (eyeExt.MinPoint.Y + eyeExt.MaxPoint.Y) / 2.0);
                    doc.Editor.SetCurrentView(view);
                }
                FileLogger.Log("定位成功 handle=" + blockHandle);
                return true;
            }
            catch (System.Exception ex)
            {
                LastLocateError = "定位失败：" + ex.Message;
                FileLogger.Log("定位失败 " + blockHandle + "：" + ex.GetType().Name + " - " + ex.Message);
                return false;
            }
        }

        /// <summary>取消上一次定位留下高亮。由切换行、关闭面板时调用。</summary>
        public void ClearLocationHighlight()
        {
            if (_highlightedId.IsNull) return;
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null) return;
                using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
                {
                    ClearHighlight(tr);
                    tr.Commit();
                }
            }
            catch (System.Exception ex)
            {
                FileLogger.Log("取消高亮失败：" + ex.GetType().Name + " - " + ex.Message);
            }
        }

        private void ClearHighlight(Transaction tr)
        {
            if (_highlightedId.IsNull) return;
            try
            {
                Entity prev = tr.GetObject(_highlightedId, OpenMode.ForRead) as Entity;
                if (prev != null) prev.Unhighlight();
            }
            catch (Autodesk.AutoCAD.Runtime.Exception) { }   // 图元已删除，忽略
            _highlightedId = ObjectId.Null;
        }

        // 定位视图参数：集中在这里，不在业务代码里写魔法数字
        // 视图跨度=块跨度×倍数；倍数越大，块占比越小、四周显示的图纸内容越多。
        // 3.5 时块占约 1/3，用户反馈太近；改为 6.0（块约占 1/6），上下文更充足。
        private const double FocusSpanRatio = 6.0;
        private const double MinViewSpan = 1.0;      // 范围过小时的最小跨度，避免退化

        /// <summary>
        /// 当前视图的 WCS→DCS 变换矩阵（AutoCAD 社区通用做法）。
        /// </summary>
        private static Autodesk.AutoCAD.Geometry.Matrix3d WorldToEye(ViewTableRecord view)
        {
            return Autodesk.AutoCAD.Geometry.Matrix3d.WorldToPlane(view.ViewDirection)
                 * Autodesk.AutoCAD.Geometry.Matrix3d.Displacement(view.Target.GetAsVector().Negate())
                 * Autodesk.AutoCAD.Geometry.Matrix3d.Rotation(view.ViewTwist, view.ViewDirection, view.Target);
        }

        public void WriteMessage(string message)
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc != null) doc.Editor.WriteMessage("\n" + message);
        }

        /// <summary>
        /// 诊断用：读取模型空间所有带属性的块为完整快照，不依赖交互选择集。
        /// 供 BAETEST 命令自动打开界面做真机渲染验证。
        /// </summary>
        public IList<BlockSnapshot> ReadAllBlocksForTest()
        {
            var result = new List<BlockSnapshot>();
            _idByHandle.Clear();
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return result;
            // 与 ReadSelectedBlocks 保持一致：记录快照所属图纸，否则 BAETEST 打开后
            // 点"定位到图纸"会被一致性校验判成"图纸不同"（测试入口的老问题）。
            _readDoc = doc;
            LastLocateError = null;
            Database db = doc.Database;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = tr.GetObject(db.BlockTableId, OpenMode.ForRead) as BlockTable;
                if (bt == null) return result;
                BlockTableRecord model = tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead) as BlockTableRecord;
                if (model == null) return result;

                int index = 0;
                foreach (ObjectId id in model)
                {
                    if (id.IsNull || id.IsErased) continue;
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null || !IsRealBlock(br)) continue;
                    if (br.AttributeCollection == null || br.AttributeCollection.Count == 0) continue;
                    string handle = br.Handle.Value.ToString();
                    _idByHandle[handle] = id;
                    var snap = ReadBlock(br, tr, handle, ++index);
                        ObservePlotStyles(snap);
                        result.Add(snap);
                }
                tr.Commit();
            }
            return result;
        }

        /// <summary>
        /// 诊断用：读取模型空间里所有带属性的块，不依赖交互选择集。
        /// 供accoreconsole无人值守验证使用，正式功能不调用它。
        /// </summary>
        public IList<string> DiagnoseBlocks()
        {
            var lines = new List<string>();
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return lines;
            Database db = doc.Database;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = tr.GetObject(db.BlockTableId, OpenMode.ForRead) as BlockTable;
                if (bt == null) return lines;
                BlockTableRecord model = tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForRead) as BlockTableRecord;
                if (model == null) return lines;

                foreach (ObjectId id in model)
                {
                    BlockReference br = tr.GetObject(id, OpenMode.ForRead) as BlockReference;
                    if (br == null || !IsRealBlock(br)) continue;
                    int attrCount = br.AttributeCollection == null ? 0 : br.AttributeCollection.Count;
                    if (attrCount == 0) continue;
                    lines.Add(GetEffectiveName(br, tr) + " | 属性数=" + attrCount);
                }
                tr.Commit();
            }
            return lines;
        }

        /// <summary>收集一个块里出现的打印样式名，供样式目录下拉使用。</summary>
        private void ObservePlotStyles(BlockSnapshot block)
        {
            if (block == null || block.Attributes == null) return;
            foreach (AttributeSnapshot att in block.Attributes)
                if (!string.IsNullOrEmpty(att.PlotStyleName))
                    _observedPlotStyles.Add(att.PlotStyleName);
        }

        private static BlockSnapshot ReadBlock(BlockReference br, Transaction tr, string handle, int index)
        {
            string name = GetEffectiveName(br, tr);
            var block = new BlockSnapshot
            {
                Handle = handle,
                Index = index,
                EffectiveName = name
            };

            if (br.AttributeCollection == null) return block;

            foreach (ObjectId attId in br.AttributeCollection)
            {
                if (attId.IsNull || attId.IsErased) continue;
                try
                {
                    AttributeReference att = tr.GetObject(attId, OpenMode.ForRead) as AttributeReference;
                    if (att == null) continue;
                    block.Attributes.Add(new AttributeSnapshot
                    {
                        Tag = att.Tag,
                        Value = att.TextString,
                        ColorIndex = att.ColorIndex,
                        Height = att.Height,
                        WidthFactor = att.WidthFactor,
                        IsConstant = att.IsConstant,
                        TextStyleName = att.TextStyleName,
                        Justify = att.Justify.ToString(),
                        IsMirroredInX = AttributeCompat.GetMirroredX(att) ?? false,
                        IsMirroredInY = AttributeCompat.GetMirroredY(att) ?? false,
                        RotationDegrees = RadToDeg(att.Rotation),
                        ObliqueDegrees = RadToDeg(att.Oblique),
                        Annotative = AttributeCompat.GetAnnotative(att) ?? false,
                        Layer = att.Layer,
                        Linetype = att.Linetype,
                        LineWeight = (int)att.LineWeight,
                        PlotStyleName = att.PlotStyleName
                    });
                }
                catch (Autodesk.AutoCAD.Runtime.Exception)
                {
                    continue;
                }
            }
            return block;
        }

        /// <summary>
        /// 取实际块名：动态块的Name是*D开头的匿名块，要从DynamicBlockTableRecord
        /// 找到原始定义拿到真名。
        /// </summary>
        private static string GetEffectiveName(BlockReference br, Transaction tr)
        {
            try
            {
                if (br.IsDynamicBlock)
                {
                    BlockTableRecord realBtr =
                        tr.GetObject(br.DynamicBlockTableRecord, OpenMode.ForRead) as BlockTableRecord;
                    if (realBtr != null && !string.IsNullOrEmpty(realBtr.Name))
                        return StripAnonymousPrefix(realBtr.Name);
                }
            }
            catch (System.Exception)
            {
                // 动态块信息异常时退回普通块名
            }
            return StripAnonymousPrefix(br.Name);
        }

        private static string StripAnonymousPrefix(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            return name.StartsWith("*") ? name.TrimStart('*') : name;
        }

        private static bool IsRealBlock(BlockReference br)
        {
            string name = br.Name;
            if (string.IsNullOrEmpty(name)) return false;
            if (name.StartsWith("*Model_Space") || name.StartsWith("*Paper_Space")) return false;
            return true;
        }

        /// <summary>
        /// 解析文字对齐枚举。Enum.TryParse&lt;T&gt; 是 .NET 4.0 引入的，
        /// net35 档（CAD 2007-2012）编译不过，这里用 Enum.Parse 包一层，三档通用。
        /// </summary>
        private static bool TryParseAttachmentPoint(string text, out AttachmentPoint value)
        {
            value = default(AttachmentPoint);
            if (string.IsNullOrEmpty(text)) return false;
            try
            {
                value = (AttachmentPoint)Enum.Parse(typeof(AttachmentPoint), text, true);
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private static double RadToDeg(double rad) { return rad * 180.0 / Math.PI; }
        private static double DegToRad(double deg) { return deg * Math.PI / 180.0; }

        /// <summary>
        /// 读取当前图纸可用的图层/线型/文字样式/打印样式列表。
        /// 各表独立 try-catch——某个表读失败只让该字段为空，不影响其它字段和主流程。
        /// </summary>
        public DrawingStyleCatalog ReadDrawingStyles()
        {
            var catalog = new DrawingStyleCatalog();
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return catalog;
            Database db = doc.Database;
            if (db == null) return catalog;

            try
            {
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    ReadSymbolTable(db.LayerTableId, tr, catalog.Layers,
                        id => { var r = tr.GetObject(id, OpenMode.ForRead) as LayerTableRecord; return r == null ? null : r.Name; });
                    ReadSymbolTable(db.LinetypeTableId, tr, catalog.Linetypes,
                        id => { var r = tr.GetObject(id, OpenMode.ForRead) as LinetypeTableRecord; return r == null ? null : r.Name; });
                    ReadSymbolTable(db.TextStyleTableId, tr, catalog.TextStyles,
                        id => { var r = tr.GetObject(id, OpenMode.ForRead) as TextStyleTableRecord; return r == null ? null : r.Name; });
                    ReadPlotStyles(db, catalog.PlotStyles);
                    tr.Commit();
                }
            }
            catch (System.Exception)
            {
                // 读样式目录失败不应影响主编辑流程，返回已读到的部分（可能为空）
            }
            SortDistinct(catalog.Layers);
            SortDistinct(catalog.Linetypes);
            SortDistinct(catalog.TextStyles);
            SortDistinct(catalog.PlotStyles);
            return catalog;
        }

        /// <summary>
        /// 强制重绘当前图纸。属性写回数据库后 AutoCAD 不保证立即重画屏幕，
        /// 尤其块属性文字会停在旧显示；这里主动 Regen，失败只记日志。
        /// </summary>
        public void RegenDrawing()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try
            {
                doc.Editor.Regen();
            }
            catch (System.Exception ex)
            {
                FileLogger.Log("刷新图纸显示失败：" + ex.GetType().Name + " - " + ex.Message);
            }
        }

        /// <summary>
        /// 只刷新当前视口，不跑全图 REGEN。写入属性值后调用，几千个块时回车不会卡。
        /// </summary>
        public void UpdateScreen()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            if (doc == null) return;
            try
            {
                doc.Editor.UpdateScreen();
            }
            catch (System.Exception ex)
            {
                FileLogger.Log("刷新视口失败：" + ex.GetType().Name + " - " + ex.Message);
            }
        }

        /// <summary>当前图纸名（含路径）；供导出对话框默认文件名使用。</summary>
        public string GetDrawingName()
        {
            try
            {
                Document doc = Application.DocumentManager.MdiActiveDocument;
                if (doc == null) return null;
                string name = doc.Name;
                if (string.IsNullOrEmpty(name) && doc.Database != null)
                    name = doc.Database.Filename;
                return name;
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        /// <summary>通用符号表枚举：把每条记录的名字取名器提取出来。</summary>
        private static void ReadSymbolTable(ObjectId tableId, Transaction tr,
            IList<string> target, Func<ObjectId, string> nameOf)
        {
            try
            {
                SymbolTable table = tr.GetObject(tableId, OpenMode.ForRead) as SymbolTable;
                if (table == null) return;
                foreach (ObjectId id in table)
                {
                    if (id.IsNull || id.IsErased) continue;
                    try
                    {
                        string name = nameOf(id);
                        if (!string.IsNullOrEmpty(name) && !name.StartsWith("*"))
                            target.Add(name);
                    }
                    catch (Autodesk.AutoCAD.Runtime.Exception) { }
                }
            }
            catch (System.Exception) { }
        }

        /// <summary>
        /// 打印样式：AutoCAD 托管 API 未直接暴露 CTB/STB 样式表的枚举入口，
        /// 故以通用项（ByLayer/ByBlock/Normal）+ 读块时观测到的实际样式名作为候选项。
        /// 观测值来自当前图纸真实数据，确保用户能选到图中已存在的值。
        /// </summary>
        private void ReadPlotStyles(Database db, IList<string> target)
        {
            target.Add("ByLayer");
            target.Add("ByBlock");
            target.Add("Normal");
            foreach (string s in _observedPlotStyles) target.Add(s);
        }

        private static void SortDistinct(IList<string> list)
        {
            var sorted = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string s in list)
                if (!string.IsNullOrEmpty(s) && seen.Add(s)) sorted.Add(s);
            sorted.Sort(StringComparer.OrdinalIgnoreCase);
            list.Clear();
            foreach (string s in sorted) list.Add(s);
        }

        /// <summary>按名字在文体样式表里查 ObjectId；找不到返回 Null。</summary>
        private static ObjectId FindTextStyleId(Database db, Transaction tr, string styleName)
        {
            if (string.IsNullOrEmpty(styleName)) return ObjectId.Null;
            try
            {
                TextStyleTable table = tr.GetObject(db.TextStyleTableId, OpenMode.ForRead) as TextStyleTable;
                if (table == null) return ObjectId.Null;
                if (table.Has(styleName)) return table[styleName];
            }
            catch (Autodesk.AutoCAD.Runtime.Exception) { }
            return ObjectId.Null;
        }
    }

    /// <summary>
    /// 2008 才引入的三个属性（注释性、X/Y 分别镜像）的兼容访问器。
    ///
    /// CAD 2007 的 AttributeReference 没有这些成员，直接调用会在运行时抛
    /// MissingMethodException。AutoCAD 托管程序集没有强名称，同一份 net35
    /// 二进制要覆盖 2007-2012，无法靠条件编译区分，只能在运行时探测：
    /// 反射取不到属性时，读返回 null、写返回 false，调用方据此降级。
    /// </summary>
    internal static class AttributeCompat
    {
        private static readonly PropertyInfo AnnotativeProp =
            typeof(AttributeReference).GetProperty("Annotative");
        private static readonly PropertyInfo MirroredXProp =
            typeof(AttributeReference).GetProperty("IsMirroredInX");
        private static readonly PropertyInfo MirroredYProp =
            typeof(AttributeReference).GetProperty("IsMirroredInY");

        /// <summary>读注释性；CAD 2007 返回 null 表示该版本不支持。</summary>
        public static bool? GetAnnotative(AttributeReference att)
        {
            return GetBool(AnnotativeProp, att);
        }

        /// <summary>写注释性；CAD 2007 返回 false 表示该版本不支持。</summary>
        public static bool SetAnnotative(AttributeReference att, bool value)
        {
            if (AnnotativeProp == null) return false;
            object enumValue = Enum.Parse(AnnotativeProp.PropertyType, value ? "True" : "False", true);
            AnnotativeProp.SetValue(att, enumValue, null);
            return true;
        }

        public static bool? GetMirroredX(AttributeReference att)
        {
            return GetBool(MirroredXProp, att);
        }

        public static bool SetMirroredX(AttributeReference att, bool value)
        {
            return SetBool(MirroredXProp, att, value);
        }

        public static bool? GetMirroredY(AttributeReference att)
        {
            return GetBool(MirroredYProp, att);
        }

        public static bool SetMirroredY(AttributeReference att, bool value)
        {
            return SetBool(MirroredYProp, att, value);
        }

        private static bool? GetBool(PropertyInfo prop, AttributeReference att)
        {
            if (prop == null) return null;
            object v = prop.GetValue(att, null);
            if (v == null) return null;
            if (v is bool) return (bool)v;
            // Annotative 返回 AnnotativeStates 枚举，按名字判断
            return string.Equals(v.ToString(), "True", StringComparison.OrdinalIgnoreCase);
        }

        private static bool SetBool(PropertyInfo prop, AttributeReference att, bool value)
        {
            if (prop == null) return false;
            prop.SetValue(att, value, null);
            return true;
        }
    }
}
