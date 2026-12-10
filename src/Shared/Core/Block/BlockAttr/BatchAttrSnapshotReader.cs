using System;
using System.Collections.Generic;
using Autodesk.AutoCAD.DatabaseServices;
using ChemForge.Models.Block.BlockAttr;

namespace ChemForge.Core.Block.BlockAttr
{
    /// <summary>
    /// 读取阶段：把一批块引用以及其上的属性，一次性读成纯数据快照，
    /// 供面板显示与逐格编辑使用。
    ///
    /// 与写入端同样的纪律：整个读取过程只开一个事务，读完立即关闭，
    /// 之后面板拿着的是普通对象，任何时候都不持有 CAD 数据库对象或事务。
    ///
    /// 这里刻意与旧的 <see cref="BatchAttrChangeCollector"/> 分开：
    /// 旧采集器服务的是「一个内容覆盖所有属性」的模态窗体，
    /// 新采集器服务的是「每个属性单独编辑」的面板，
    /// 两者在替换期并行存在，命令切换完成后再删旧路径。
    /// </summary>
    public static class BatchAttrSnapshotReader
    {
        /// <summary>一次最多读取的块数；超出部分截断并在界面提示</summary>
        public const int MaxBlocks = 2000;

        /// <summary>
        /// 读取一批块引用的完整快照。
        /// </summary>
        /// <param name="database">当前数据库</param>
        /// <param name="blockIds">要显示的块引用 ObjectId（按传入顺序保留，去重）</param>
        /// <returns>快照集合；database 或 blockIds 为空时返回空集合</returns>
        public static BatchAttrSnapshotSet Read(Database database, IEnumerable<ObjectId> blockIds)
        {
            BatchAttrSnapshotSet set = new BatchAttrSnapshotSet
            {
                CapturedAt = DateTime.Now
            };

            if (database == null || blockIds == null)
            {
                return set;
            }

            List<ObjectId> ids = new List<ObjectId>();
            HashSet<ObjectId> seen = new HashSet<ObjectId>();
            foreach (ObjectId blockId in blockIds)
            {
                if (blockId.IsNull || !seen.Add(blockId))
                {
                    continue;
                }

                ids.Add(blockId);
                if (ids.Count >= MaxBlocks)
                {
                    set.IsTruncated = true;
                    break;
                }
            }

            set.SourceBlockCount = ids.Count;

            using (Transaction transaction = database.TransactionManager.StartTransaction())
            {
                BlockTable blockTable =
                    transaction.GetObject(database.BlockTableId, OpenMode.ForRead, false) as BlockTable;
                if (blockTable == null)
                {
                    return set;
                }

                BlockEffectiveNameResolver resolver = new BlockEffectiveNameResolver(blockTable, transaction);
                HashSet<string> tagSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (ObjectId blockId in ids)
                {
                    BlockReference blockReference =
                        transaction.GetObject(blockId, OpenMode.ForRead, false) as BlockReference;
                    if (blockReference == null || blockReference.IsErased)
                    {
                        continue;
                    }

                    BatchAttrBlockSnapshot block = new BatchAttrBlockSnapshot
                    {
                        Handle = blockReference.Handle.ToString(),
                        BlockName = resolver.GetEffectiveName(blockReference, transaction),
                        IsDynamicBlock = blockReference.IsDynamicBlock,
                        IsXref = ReadIsXref(transaction, blockReference),
                        LayerName = blockReference.Layer ?? string.Empty
                    };

                    foreach (ObjectId attributeId in blockReference.AttributeCollection)
                    {
                        AttributeReference attribute =
                            transaction.GetObject(attributeId, OpenMode.ForRead, false) as AttributeReference;
                        if (attribute == null || attribute.IsErased)
                        {
                            continue;
                        }

                        BatchAttrCellSnapshot cell = ReadCell(attribute);
                        if (cell.Tag.Length == 0)
                        {
                            continue;
                        }

                        block.Cells.Add(cell);
                        tagSet.Add(cell.Tag);
                    }

                    ((List<BatchAttrCellSnapshot>)block.Cells).Sort(
                        delegate (BatchAttrCellSnapshot left, BatchAttrCellSnapshot right)
                        {
                            return string.Compare(left.Tag, right.Tag, StringComparison.Ordinal);
                        });

                    set.Blocks.Add(block);
                }

                List<string> tags = new List<string>(tagSet);
                tags.Sort(StringComparer.Ordinal);
                set.Tags = tags;

                set.StyleNames = BatchAttrChangeCollector.CollectTableNames(
                    transaction, database.TextStyleTableId, true, false);
                set.LayerNames = BatchAttrChangeCollector.CollectTableNames(
                    transaction, database.LayerTableId, false, true);
                set.LinetypeNames = BatchAttrChangeCollector.CollectTableNames(
                    transaction, database.LinetypeTableId, false, false);
                set.PlotStyleNames = CollectPlotStyleNames(transaction, database);

                transaction.Commit();
            }

            set.RangeDescription = "当前选择 " + set.SourceBlockCount + " 个块";
            if (set.IsTruncated)
            {
                set.RangeDescription += "（超过 " + MaxBlocks + " 个，仅显示前 " + MaxBlocks + " 个）";
            }

            return set;
        }

        /// <summary>把一个属性读成一格快照；所有读取异常都退化成默认值，绝不让整次采集失败</summary>
        private static BatchAttrCellSnapshot ReadCell(AttributeReference attribute)
        {
            BatchAttrCellSnapshot cell = new BatchAttrCellSnapshot
            {
                Tag = attribute.Tag ?? string.Empty,
                Value = attribute.TextString ?? string.Empty,
                TextStyleName = attribute.TextStyleName ?? string.Empty,
                Height = attribute.Height,
                WidthFactor = attribute.WidthFactor,
                Rotation = RadiansToDegrees(attribute.Rotation),
                Oblique = RadiansToDegrees(attribute.Oblique),
                Justify = ReadJustify(attribute),
                Backwards = ReadMirroredInX(attribute),
                UpsideDown = ReadMirroredInY(attribute),
                ColorIndex = attribute.ColorIndex,
                LayerName = attribute.Layer ?? string.Empty,
                LinetypeName = attribute.Linetype ?? string.Empty,
                LineWeight = (int)attribute.LineWeight,
                Annotative = ReadAnnotative(attribute),
                PlotStyleName = ReadPlotStyleName(attribute),
                IsConstant = attribute.IsConstant
            };

            return cell;
        }

        /// <summary>弧度转度（面板显示、选项存度，写回时再乘回 π/180）</summary>
        private static double RadiansToDegrees(double radians)
        {
            return radians * 180.0 / Math.PI;
        }

        /// <summary>
        /// 读水平对正（DXF 72 语义）。
        ///
        /// <c>AttributeReference.Justify</c> 是 <c>AttachmentPoint</c>（九宫格），
        /// 与 DXF 72 的 0-5 不是一套编号；这里读 <c>HorizontalMode</c>，
        /// 与写入端 <c>HorizontalMode = (TextHorizontalMode)value</c> 严格对应，
        /// 保证「读出来显示什么、写回去就是什么」。
        /// </summary>
        private static int ReadJustify(AttributeReference attribute)
        {
            try
            {
                return (int)attribute.HorizontalMode;
            }
            catch (System.Exception)
            {
                return 0;
            }
        }

        /// <summary>反向（DXF 71 bit2），对应托管 API 的 IsMirroredInX</summary>
        private static bool ReadMirroredInX(AttributeReference attribute)
        {
            try
            {
                return attribute.IsMirroredInX;
            }
            catch (System.Exception)
            {
                return false;
            }
        }

        /// <summary>倒置（DXF 71 bit4），对应托管 API 的 IsMirroredInY</summary>
        private static bool ReadMirroredInY(AttributeReference attribute)
        {
            try
            {
                return attribute.IsMirroredInY;
            }
            catch (System.Exception)
            {
                return false;
            }
        }

        /// <summary>注释性：两代 SDK 类型不同（bool / AnnotativeStates），沿用写入端的反射兼容</summary>
        private static bool ReadAnnotative(AttributeReference attribute)
        {
            try
            {
                System.Reflection.PropertyInfo property =
                    typeof(AttributeReference).GetProperty("Annotative");
                if (property == null)
                {
                    return false;
                }

                object value = property.GetValue(attribute, null);
                if (value == null)
                {
                    return false;
                }

                if (value is bool)
                {
                    return (bool)value;
                }

                return string.Equals(value.ToString(), "True", StringComparison.OrdinalIgnoreCase);
            }
            catch (System.Exception)
            {
                return false;
            }
        }

        /// <summary>打印样式名；没有指定或读取受限时返回空串（面板显示「未指定」）</summary>
        private static string ReadPlotStyleName(AttributeReference attribute)
        {
            try
            {
                string name = attribute.PlotStyleName;
                return name ?? string.Empty;
            }
            catch (System.Exception)
            {
                return string.Empty;
            }
        }

        /// <summary>块参照是否外部参照（从块表记录上读，BlockReference 本身不直接暴露）</summary>
        private static bool ReadIsXref(Transaction transaction, BlockReference blockReference)
        {
            try
            {
                BlockTableRecord record =
                    transaction.GetObject(blockReference.BlockTableRecord, OpenMode.ForRead, false)
                    as BlockTableRecord;
                if (record == null)
                {
                    return false;
                }

                return record.IsFromExternalReference;
            }
            catch (System.Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// 打印样式名候选：图纸的打印样式名字典 + 三个固定项。
        /// 颜色相关打印样式（CTB）下字典只有 Normal/ByLayer/ByBlock，
        /// 面板仍然允许写名字，由宿主决定是否接受。
        /// </summary>
        private static IList<string> CollectPlotStyleNames(Transaction transaction, Database database)
        {
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "ByLayer",
                "ByBlock",
                "Normal"
            };

            try
            {
                DBDictionary dictionary =
                    transaction.GetObject(database.PlotStyleNameDictionaryId, OpenMode.ForRead, false)
                    as DBDictionary;
                if (dictionary != null)
                {
                    foreach (DBDictionaryEntry entry in dictionary)
                    {
                        string key = entry.Key;
                        if (!string.IsNullOrEmpty(key))
                        {
                            set.Add(key);
                        }
                    }
                }
            }
            catch (System.Exception)
            {
                // 字典读不到就只给三个固定项；不影响其它采集结果
            }

            List<string> list = new List<string>(set);
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }
    }
}
