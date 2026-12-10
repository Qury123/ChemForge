#if NET48 || NET80
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Geometry;
using ChemForge.Utilities;
using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;

namespace ChemForge.Core.Pipe
{
    /// <summary>
    /// 缺口转 S 型引擎（命令 PIPEBREAK2S）。
    ///
    /// 背景：图已经用 PIPEBREAK 的「缺口(D)」模式打断并保存，此时缺口两侧的保留段还在，
    /// 只是中间被删掉一段。要把它们改成 S 型，**不需要恢复原线再重断**——
    /// 缺口模式与 S 型模式的保留段完全一致，差别只在 S 型多补两条样条
    /// （见 <see cref="PipeBreakEngine"/> 的 CreateSCurveSpline）。
    /// 所以本引擎只做三件事：几何反推已有缺口 → 临时高亮让用户确认 → 批量补 S 型符号。
    ///
    /// 识别完全靠几何：PIPEBREAK 不写 XData / 不建组 / 不加任何标记（已核实），
    /// 因此只能按「同图层 + 同颜色 + 同线型 + 两端点距离 ≈ 用户输入宽度 + 两段朝向相反且共线」
    /// 来配对，具体规则在 <see cref="GapMatcher"/>。
    ///
    /// 用户可再点选一个「穿越线图层」：缺口是以交叉点为中心挖出来的，
    /// 该图层上应该有一条线横穿缺口弦中点，用它做交叉校验可以把设备接口、
    /// 阀门符号两侧的天然断开排除掉。不点选则跳过该校验。
    /// </summary>
    public static class PipeBreakToSEngine
    {
        /// <summary>执行缺口转 S 型主流程（单人单事务写入，Esc/失败可整体回滚）</summary>
        public static void Execute()
        {
            Document doc = AcApp.DocumentManager.MdiActiveDocument;
            if (doc == null)
            {
                Logger.Warning("命令 PIPEBREAK2S 被调用时没有打开的图形（MdiActiveDocument 为 null），已忽略。");
                return;
            }

            Database db = doc.Database;
            Editor ed = doc.Editor;
            var sw = Stopwatch.StartNew();

            // 只读图纸（只读打开 / 被签出）一律拒绝：本命令要写模型空间
            if (doc.IsReadOnly)
            {
                ed.WriteMessage("\n当前图纸为只读（或已被他人签出），无法补 S 型符号。");
                return;
            }

            // 1. 缺口宽度：必输，不给默认值 —— 它是识别的主判据，回错一个值会整批误配/漏配
            var pdo = new PromptDoubleOptions("\n请输入缺口宽度(mm): ");
            pdo.AllowNone = false;
            pdo.AllowNegative = false;
            pdo.AllowZero = false;
            PromptDoubleResult pdr = ed.GetDouble(pdo);
            if (pdr.Status != PromptStatus.OK) return;
            double gapWidth = pdr.Value;
            if (gapWidth <= 1e-9)
            {
                ed.WriteMessage("\n缺口宽度必须大于 0，命令已取消。");
                return;
            }

            // 2. 被打断管线的图层：点选确定；有记忆时可直接回车沿用（与 PIPEBREAK 一致）。
            //    首次使用没有记忆，必须点选，不会拿空图层继续。
            string pipeLayer;
            PipeBreakEngine.LayerPick pick = PipeBreakEngine.PromptLayer(ed, db,
                "\n请点选一条被缺口打断的管线以确定其图层: ",
                PipeBreakSettings.GetLastLayer(), PipeBreakSettings.SetLastLayer, out pipeLayer);
            if (pick == PipeBreakEngine.LayerPick.Cancelled) return;
            if (pick != PipeBreakEngine.LayerPick.Ok)
            {
                ed.WriteMessage("\n未能确定管线图层。");
                return;
            }
            ed.WriteMessage("\n管线图层: " + pipeLayer);

            // 3. 穿越线图层：可跳过（回车），用于交叉校验
            bool cancelled;
            string crossLayer = PromptCrossLayer(ed, db, out cancelled);
            if (cancelled) return;
            bool useCross = !string.IsNullOrEmpty(crossLayer) &&
                            !string.Equals(crossLayer, pipeLayer, StringComparison.OrdinalIgnoreCase);
            if (!useCross && !string.IsNullOrEmpty(crossLayer))
            {
                ed.WriteMessage("\n穿越线图层与管线图层相同，已忽略交叉校验。");
                crossLayer = null;
            }

            // 4. 框选范围（与 PIPEBREAK 相同的拾取方式：过滤器先在拾取阶段挡掉无关对象）
            var filter = BuildFilter(pipeLayer, useCross ? crossLayer : null);
            var pso = new PromptSelectionOptions();
            pso.MessageForAdding = useCross
                ? "框选需要转换的管线范围（含穿越线）"
                : "框选需要转换的管线范围";
            PromptSelectionResult psr = ed.GetSelection(pso, filter);
            if (psr.Status != PromptStatus.OK) return;
            if (psr.Value.Count == 0)
            {
                ed.WriteMessage("\n没有选中任何对象。");
                return;
            }

            // 5. 只读扫描：把端点、属性、穿越线包围盒一次取齐，事务随即关闭（后面还要等用户确认）
            ScanResult scan = Scan(db, psr.Value.GetObjectIds(), pipeLayer, useCross ? crossLayer : null);
            if (scan.PipeIds.Count == 0)
            {
                ed.WriteMessage("\n框选范围内没有管线图层「" + pipeLayer + "」上的 Line/二维 Polyline。");
                return;
            }
            if (scan.Endpoints.Count < 2)
            {
                ed.WriteMessage("\n有效端点不足（垂直线段的 XY 投影退化会被忽略）。");
                return;
            }

            // 6. 几何配对
            var options = new GapMatchOptions { GapWidth = gapWidth };
            GapMatchResult match = GapMatcher.Match(scan.Endpoints, options);

            if (match.Pairs.Count == 0)
            {
                ed.WriteMessage("\n未识别到缺口（宽度 " + gapWidth.ToString("0.###") + "）。");
                ReportDiagnostics(ed, match, gapWidth);
                ed.WriteMessage("\n提示：缺口两端必须同图层、同颜色、同线型，且距离等于输入的宽度；" +
                                "若宽度记错或端点被拖动过，请核对后重试。");
                return;
            }

            // 7. 交叉校验：有穿越线穿过缺口弦中点，才认为是"交叉打断"留下的缺口
            int noCross = 0;
            List<GapPair> accepted = match.Pairs;
            if (useCross)
            {
                accepted = new List<GapPair>(match.Pairs.Count);
                using (Transaction tr = db.TransactionManager.StartTransaction())
                {
                    foreach (GapPair pair in match.Pairs)
                    {
                        GapEndpoint ea = scan.Endpoints[pair.IndexA];
                        GapEndpoint eb = scan.Endpoints[pair.IndexB];
                        Point3d a = new Point3d(ea.X, ea.Y, ea.Z);
                        Point3d b = new Point3d(eb.X, eb.Y, eb.Z);
                        if (CrossesGap(a, b, scan, tr, gapWidth)) accepted.Add(pair);
                        else noCross++;
                    }
                    tr.Commit();
                }

                if (accepted.Count == 0)
                {
                    ed.WriteMessage("\n识别到 " + match.Pairs.Count + " 处候选缺口，但穿越线图层「" +
                                    crossLayer + "」上没有任何线穿过它们的中间，已全部排除。");
                    ed.WriteMessage("\n提示：若这些确实是缺口，请确认穿越线是否在框选范围内；" +
                                    "也可以不指定穿越线图层，直接回车跳过交叉校验。");
                    return;
                }
            }

            // S 曲线的弯曲方向由 A→B 决定（across = ZAxis × u）。配对顺序来自选择集，
            // 不可控；这里统一成「X 增大的方向」优先，保证同一批 S 的朝向一致，
            // 不会出现一条朝上、一条朝下的镜像混排。
            NormalizePairDirection(accepted, scan.Endpoints);

            // 8. 临时高亮：让用户在生成前肉眼确认位置对不对
            foreach (GapPair pair in accepted)
            {
                GapEndpoint ea = scan.Endpoints[pair.IndexA];
                GapEndpoint eb = scan.Endpoints[pair.IndexB];
                ed.DrawVector(new Point3d(ea.X, ea.Y, ea.Z), new Point3d(eb.X, eb.Y, eb.Z), 1, false);
            }
            ed.UpdateScreen();

            // 9. 确认
            ed.WriteMessage("\n识别到 " + accepted.Count + " 处缺口，将生成 " +
                            (accepted.Count * 2) + " 条 S 型符号（S 宽度 = 实测缺口长度）。");
            if (noCross > 0)
                ed.WriteMessage("\n其中 " + noCross + " 处未找到穿越线，已跳过。");
            ReportDiagnostics(ed, match, gapWidth);

            var pko = new PromptKeywordOptions("\n是否继续？[是(Y)/否(N)]: ");
            pko.Keywords.Add("Y");
            pko.Keywords.Add("N");
            pko.Keywords.Default = "Y";
            pko.AllowNone = true;
            PromptResult confirm = ed.GetKeywords(pko);
            if (confirm.Status != PromptStatus.OK && confirm.Status != PromptStatus.None) return;
            if (confirm.Status == PromptStatus.OK && confirm.StringResult == "N")
            {
                ed.WriteMessage("\n已取消，未做任何修改。");
                return;
            }

            // 10. 批量生成（单事务：任一处异常都不提交，用户可 U 整体撤销）
            // 先收集图上已有的 S 曲线拟合点：同一缺口重复执行本命令时跳过，避免叠加符号。
            HashSet<long> existingSFitPoints = CollectExistingSplineFitPoints(db, ed);

            int created = 0;
            int failed = 0;
            int skippedExisting = 0;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                BlockTableRecord modelSpace =
                    (BlockTableRecord)tr.GetObject(bt[BlockTableRecord.ModelSpace], OpenMode.ForWrite);

                foreach (GapPair pair in accepted)
                {
                    GapEndpoint ea = scan.Endpoints[pair.IndexA];
                    GapEndpoint eb = scan.Endpoints[pair.IndexB];
                    ObjectId sourceId = scan.PipeIds[ea.EntityIndex];
                    try
                    {
                        Entity source = tr.GetObject(sourceId, OpenMode.ForRead) as Entity;
                        if (source == null) { failed++; continue; }

                        PipeBreakEngine.EntityProps props = PipeBreakEngine.CaptureProps(source);
                        double z = source is Polyline pl ? pl.Elevation : ea.Z;
                        Point3d a = new Point3d(ea.X, ea.Y, ea.Z);
                        Point3d b = new Point3d(eb.X, eb.Y, eb.Z);

                        // 该缺口两端已各有一条 S 曲线（拟合点落在端点上）→ 已经转过了，跳过
                        if (existingSFitPoints.Contains(PointKey(a)) ||
                            existingSFitPoints.Contains(PointKey(b)))
                        {
                            skippedExisting++;
                            continue;
                        }

                        // S 宽度默认取该缺口的实测长度，与 PIPEBREAK 的 S 模式默认值一致
                        created += PipeBreakEngine.CreateSCurveSpline(a, b, pair.Distance, z, props,
                                                                      modelSpace, tr);
                    }
                    catch (System.Exception ex)
                    {
                        failed++;
                        Logger.Warning("PIPEBREAK2S 生成 S 型符号失败（实体 " + sourceId + "）：" + ex.Message);
                    }
                }

                tr.Commit();
            }

            // 11. 汇总
            ed.WriteMessage("\n完成：识别 " + accepted.Count + " 处缺口，生成 " + created +
                            " 条 S 型符号" +
                            (skippedExisting > 0 ? "，跳过已转换 " + skippedExisting + " 处" : "") +
                            (failed > 0 ? "，失败 " + failed + " 处" : "") +
                            "，耗时 " + sw.ElapsedMilliseconds + " ms。");
            Logger.Info("PIPEBREAK2S 完成：缺口宽度=" + gapWidth + "，图层=" + pipeLayer +
                        "，穿越线图层=" + (useCross ? crossLayer : "(未指定)") +
                        "，识别=" + accepted.Count + "，生成=" + created +
                        "，跳过已转换=" + skippedExisting + "，失败=" + failed);
        }

        // ==================== 交互 ====================

        /// <summary>
        /// 点选穿越线图层；回车跳过。取消时 <paramref name="cancelled"/> 为 true。
        /// </summary>
        private static string PromptCrossLayer(Editor ed, Database db, out bool cancelled)
        {
            cancelled = false;
            var peo = new PromptEntityOptions(
                "\n请点选一条穿过缺口的线以确定穿越线图层（回车跳过交叉校验）: ");
            peo.AllowNone = true;
            peo.SetRejectMessage("请选择 Line 或二维 Polyline。");
            peo.AddAllowedClass(typeof(Line), true);
            peo.AddAllowedClass(typeof(Polyline), true);
            PromptEntityResult per = ed.GetEntity(peo);
            if (per.Status == PromptStatus.Cancel)
            {
                cancelled = true;
                return null;
            }
            if (per.Status != PromptStatus.OK) return null; // None = 跳过

            string layer = null;
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                Entity e = tr.GetObject(per.ObjectId, OpenMode.ForRead) as Entity;
                if (e != null) layer = e.Layer;
                tr.Commit();
            }
            if (!string.IsNullOrEmpty(layer))
                ed.WriteMessage("\n穿越线图层: " + layer);
            return layer;
        }

        private static SelectionFilter BuildFilter(string pipeLayer, string crossLayer)
        {
            if (string.IsNullOrEmpty(crossLayer))
            {
                return new SelectionFilter(new[]
                {
                    new TypedValue(0, "LINE,LWPOLYLINE"),
                    new TypedValue(8, pipeLayer)
                });
            }

            return new SelectionFilter(new[]
            {
                new TypedValue(0, "LINE,LWPOLYLINE"),
                new TypedValue(-4, "<OR"),
                new TypedValue(8, pipeLayer),
                new TypedValue(8, crossLayer),
                new TypedValue(-4, "OR>")
            });
        }

        // ==================== 扫描 ====================

        /// <summary>只读扫描的结果：缺口端点候选 + 实体 Id + 穿越线包围盒</summary>
        private sealed class ScanResult
        {
            public readonly List<GapEndpoint> Endpoints = new List<GapEndpoint>();
            public readonly List<ObjectId> PipeIds = new List<ObjectId>();
            public readonly List<ObjectId> CrossIds = new List<ObjectId>();
            public readonly List<Extents3d> CrossExtents = new List<Extents3d>();
            public int SkipType, SkipLayer, SkipLocked, SkipSpace;
        }

        private static ScanResult Scan(Database db, ObjectId[] ids, string pipeLayer, string crossLayer)
        {
            var scan = new ScanResult();
            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                BlockTable bt = (BlockTable)tr.GetObject(db.BlockTableId, OpenMode.ForRead);
                ObjectId msId = bt[BlockTableRecord.ModelSpace];
                var layerOk = new Dictionary<ObjectId, bool>();

                foreach (ObjectId id in ids)
                {
                    Entity ent = tr.GetObject(id, OpenMode.ForRead) as Entity;
                    if (ent == null) { scan.SkipType++; continue; }
                    if (!(ent is Line) && !(ent is Polyline)) { scan.SkipType++; continue; }

                    bool isPipe = string.Equals(ent.Layer, pipeLayer, StringComparison.OrdinalIgnoreCase);
                    bool isCross = crossLayer != null &&
                                   string.Equals(ent.Layer, crossLayer, StringComparison.OrdinalIgnoreCase);
                    if (!isPipe && !isCross) { scan.SkipLayer++; continue; }

                    bool bad;
                    if (!layerOk.TryGetValue(ent.LayerId, out bad))
                    {
                        bad = false;
                        LayerTableRecord ltr = tr.GetObject(ent.LayerId, OpenMode.ForRead) as LayerTableRecord;
                        if (ltr != null && (ltr.IsFrozen || ltr.IsLocked)) bad = true;
                        layerOk[ent.LayerId] = bad;
                    }
                    if (bad) { scan.SkipLocked++; continue; }
                    if (ent.OwnerId != msId) { scan.SkipSpace++; continue; }

                    if (isCross)
                    {
                        scan.CrossIds.Add(id);
                        try { scan.CrossExtents.Add(ent.GeometricExtents); }
                        catch { scan.CrossExtents.Add(default(Extents3d)); }
                        continue;
                    }

                    Curve cv = ent as Curve;
                    if (cv == null) { scan.SkipType++; continue; }

                    int entityIndex = scan.PipeIds.Count;
                    scan.PipeIds.Add(id);
                    AddEndpoints(scan, cv, ent, entityIndex);
                }

                tr.Commit();
            }

            if (scan.SkipType + scan.SkipLayer + scan.SkipLocked + scan.SkipSpace > 0)
            {
                Logger.Info("PIPEBREAK2S 扫描过滤：类型不符 " + scan.SkipType +
                            "，图层不符 " + scan.SkipLayer + "，图层冻结/锁定 " + scan.SkipLocked +
                            "，非模型空间 " + scan.SkipSpace);
            }
            return scan;
        }

        private static void AddEndpoints(ScanResult scan, Curve cv, Entity source, int entityIndex)
        {
            try
            {
                AddEndpoint(scan, cv, source, entityIndex, true);
                AddEndpoint(scan, cv, source, entityIndex, false);
            }
            catch (System.Exception ex)
            {
                Logger.Warning("PIPEBREAK2S 读取端点失败：" + ex.Message);
            }
        }

        private static void AddEndpoint(ScanResult scan, Curve cv, Entity source, int entityIndex, bool isStart)
        {
            Point3d p = isStart ? cv.StartPoint : cv.EndPoint;
            Vector3d tangent = cv.GetFirstDerivative(isStart ? cv.StartParam : cv.EndParam);
            if (!isStart) tangent = -tangent; // 统一成"指向实体内部"

            double len = Math.Sqrt(tangent.X * tangent.X + tangent.Y * tangent.Y);
            if (len < 1e-9) return; // 垂直线段：XY 投影退化，不参与平面缺口匹配

            scan.Endpoints.Add(new GapEndpoint
            {
                EntityIndex = entityIndex,
                EndIndex = isStart ? 0 : 1,
                X = p.X,
                Y = p.Y,
                Z = p.Z,
                InX = tangent.X / len,
                InY = tangent.Y / len,
                Layer = source.Layer,
                ColorIndex = source.ColorIndex,
                Linetype = source.Linetype,
                LinetypeScale = source.LinetypeScale
            });
        }

        // ==================== 生成辅助 ====================

        /// <summary>
        /// 统一每个缺口的 A→B 方向：优先 +X，几乎竖直时 +Y。
        /// S 曲线的弯曲方向由 A→B 决定，不统一的话同一批会出现镜像混排。
        /// </summary>
        private static void NormalizePairDirection(List<GapPair> pairs, List<GapEndpoint> endpoints)
        {
            foreach (GapPair pair in pairs)
            {
                GapEndpoint a = endpoints[pair.IndexA];
                GapEndpoint b = endpoints[pair.IndexB];
                double dx = b.X - a.X;
                double dy = b.Y - a.Y;
                if (dx < -1e-9 || (Math.Abs(dx) <= 1e-9 && dy < 0))
                {
                    int t = pair.IndexA;
                    pair.IndexA = pair.IndexB;
                    pair.IndexB = t;
                }
            }
        }

        /// <summary>
        /// 收集当前空间已有 Spline 的全部拟合点（量化键）。
        /// 本命令生成的 S 曲线每条都有一个拟合点正好落在缺口端点上，
        /// 用它判断"这个缺口是不是已经转过了"，重复执行时跳过而不是叠加。
        /// </summary>
        private static HashSet<long> CollectExistingSplineFitPoints(Database db, Editor ed)
        {
            var keys = new HashSet<long>();
            PromptSelectionResult psr;
            try
            {
                psr = ed.SelectAll(new SelectionFilter(new[] { new TypedValue(0, "SPLINE") }));
            }
            catch
            {
                return keys;
            }
            if (psr.Status != PromptStatus.OK) return keys;

            using (Transaction tr = db.TransactionManager.StartTransaction())
            {
                foreach (ObjectId id in psr.Value.GetObjectIds())
                {
                    Spline sp = tr.GetObject(id, OpenMode.ForRead) as Spline;
                    if (sp == null) continue;
                    try
                    {
                        // Spline 没有 FitPoints 集合属性，按索引取（控制点样条 NumFitPoints 为 0）
                        int count = sp.NumFitPoints;
                        for (int i = 0; i < count; i++)
                        {
                            keys.Add(PointKey(sp.GetFitPointAt(i)));
                        }
                    }
                    catch
                    {
                        // 个别样条没有拟合点（控制点样条），跳过即可
                    }
                }
                tr.Commit();
            }
            return keys;
        }

        /// <summary>按 1e-6 精度量化坐标，避免浮点尾差导致漏判</summary>
        private static long PointKey(Point3d p)
        {
            long qx = (long)Math.Round(p.X * 1e6);
            long qy = (long)Math.Round(p.Y * 1e6);
            long qz = (long)Math.Round(p.Z * 1e6);
            return (qx * 73856093L) ^ (qy * 19349663L) ^ (qz * 83492791L);
        }

        // ==================== 交叉校验 ====================

        /// <summary>
        /// 缺口弦中点附近是否有穿越线经过。缺口是沿被打断管线、以交叉点为中心挖出来的，
        /// 所以弦中点理论上就是交叉点；取宽度的 10% 作容差，容纳图形精度误差。
        /// </summary>
        private static bool CrossesGap(Point3d a, Point3d b, ScanResult scan, Transaction tr, double gapWidth)
        {
            double midX = (a.X + b.X) * 0.5;
            double midY = (a.Y + b.Y) * 0.5;
            double tol = Math.Max(gapWidth * 0.10, Tolerance.Global.EqualPoint * 10.0);
            Point3d mid = new Point3d(midX, midY, a.Z);

            for (int i = 0; i < scan.CrossIds.Count; i++)
            {
                Extents3d ext = scan.CrossExtents[i];
                if (midX < ext.MinPoint.X - tol || midX > ext.MaxPoint.X + tol ||
                    midY < ext.MinPoint.Y - tol || midY > ext.MaxPoint.Y + tol)
                {
                    continue;
                }

                try
                {
                    Curve c = tr.GetObject(scan.CrossIds[i], OpenMode.ForRead) as Curve;
                    if (c == null) continue;
                    Point3d closest = c.GetClosestPointTo(mid, false);
                    double dx = closest.X - mid.X;
                    double dy = closest.Y - mid.Y;
                    if (Math.Sqrt(dx * dx + dy * dy) <= tol) return true;
                }
                catch
                {
                    // 单条穿越线求距失败（退化几何等）不影响其余候选
                }
            }
            return false;
        }

        // ==================== 诊断输出 ====================

        private static void ReportDiagnostics(Editor ed, GapMatchResult match, double gapWidth)
        {
            if (match.SkippedProps > 0)
                ed.WriteMessage("\n[跳过] 端点颜色/线型不一致 " + match.SkippedProps + " 对。");
            if (match.SkippedDirection > 0)
                ed.WriteMessage("\n[跳过] 朝向不相反或横向偏移过大 " + match.SkippedDirection +
                                " 对（不是沿管线方向切出来的缺口）。");
            if (match.WidthNearMiss > 0)
                ed.WriteMessage("\n[提示] " + match.WidthNearMiss + " 对端点距离接近 " +
                                gapWidth.ToString("0.###") + " 但超出 ±10% 容差，未处理；" +
                                "如确为缺口，请核对宽度或端点是否被拖动过。");
            if (match.Unmatched > 0)
                ed.WriteMessage("\n[信息] 未配对端点 " + match.Unmatched +
                                " 个（多数是正常端接/端点相接，不代表图纸有问题）。");
        }
    }
}
#endif
