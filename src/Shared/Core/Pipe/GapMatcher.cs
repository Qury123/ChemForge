using System;
using System.Collections.Generic;

namespace ChemForge.Core.Pipe
{
    /// <summary>
    /// 缺口端点候选：描述"某条曲线的一个端点"，只含纯托管数据，不引用 AutoCAD 托管 API。
    /// 由 <see cref="PipeBreakToSEngine"/> 在只读扫描阶段填充，再交给 <see cref="GapMatcher"/> 配对，
    /// 从而让配对规则可以脱离 CAD 环境做单元测试。
    /// </summary>
    public struct GapEndpoint
    {
        /// <summary>端点所属实体在调用方实体列表中的下标（同一实体的两个端点下标相同）</summary>
        public int EntityIndex;

        /// <summary>0 = 起点，1 = 终点（仅用于诊断）</summary>
        public int EndIndex;

        /// <summary>端点坐标</summary>
        public double X, Y, Z;

        /// <summary>指向实体内部的单位向量（XY 平面投影），即"从自由端往线里走"的方向</summary>
        public double InX, InY;

        /// <summary>图层名（过滤器已限定，这里保留用于一致性校验与诊断）</summary>
        public string Layer;

        /// <summary>颜色索引（256 = ByLayer）</summary>
        public int ColorIndex;

        /// <summary>线型名（ByLayer / Continuous / ...）</summary>
        public string Linetype;

        /// <summary>线型比例</summary>
        public double LinetypeScale;
    }

    /// <summary>
    /// 缺口配对参数。默认值来自与用户确认过的判据：
    /// 两端点距离 ≈ 用户输入的缺口宽度（±10%）、朝向相反且共线（横向偏移 ≤ 5% 宽度）、
    /// 图层/颜色/线型/线型比例一致。
    /// </summary>
    public sealed class GapMatchOptions
    {
        /// <summary>用户输入的缺口宽度（命令里必输，程序不猜）</summary>
        public double GapWidth;

        /// <summary>宽度容差（相对值，0.10 = ±10%）</summary>
        public double WidthTolerance = 0.10;

        /// <summary>两端切线夹角上限（度）。缺口是沿管线方向切出来的，两段应共线</summary>
        public double AngleToleranceDeg = 1.0;

        /// <summary>横向偏移上限（相对缺口宽度，0.05 = 5%）</summary>
        public double LateralTolerance = 0.05;

        /// <summary>是否要求两端图层/颜色/线型/线型比例完全一致</summary>
        public bool RequireSameProps = true;
    }

    /// <summary>一处已配对的缺口：两端点在 <see cref="GapMatcher.Match"/> 入参列表中的下标</summary>
    public sealed class GapPair
    {
        /// <summary>端点 A 在入参列表中的下标</summary>
        public int IndexA;

        /// <summary>端点 B 在入参列表中的下标</summary>
        public int IndexB;

        /// <summary>两端点实测距离（即缺口实际长度，S 宽度默认取它）</summary>
        public double Distance;

        /// <summary>横向偏移（端点 B 到 A 处切线延长线的垂距）</summary>
        public double LateralOffset;
    }

    /// <summary>配对结果与诊断计数（每个无序端点对最多计一次，便于命令行解释"为什么没配上"）</summary>
    public sealed class GapMatchResult
    {
        /// <summary>配对成功的缺口</summary>
        public readonly List<GapPair> Pairs = new List<GapPair>();

        /// <summary>未配对的端点数（多数是正常端接/端点相接，不代表图纸有问题）</summary>
        public int Unmatched;

        /// <summary>同一实体的两个端点，跳过</summary>
        public int SkippedSameEntity;

        /// <summary>距离接近缺口宽度但超出容差（多半是缺口宽度输错或端点被手工拖过）</summary>
        public int WidthNearMiss;

        /// <summary>图层/颜色/线型/线型比例不一致</summary>
        public int SkippedProps;

        /// <summary>朝向不相反、或横向偏移超限（不是沿管线切出来的缺口）</summary>
        public int SkippedDirection;
    }

    /// <summary>
    /// 缺口配对器：把"自由端点"两两配对成缺口。
    ///
    /// 判据（全部满足才配对）：
    ///   1. 不属于同一实体（同一线段的两端即使相距正好一个缺口宽度也不是缺口）；
    ///   2. 距离落在 [w×(1-tol), w×(1+tol)]；
    ///   3. 两端图层/颜色/线型/线型比例一致；
    ///   4. 两端朝向相反且共线：A 的朝内方向与 A→B 反向（dot ≤ -cos(angleTol)），
    ///      B 的朝内方向与 A→B 同向（dot ≥ cos(angleTol)），B 到 A 切线的垂距 ≤ 5% w；
    ///   5. Z 相同（同一平面）。
    ///
    /// 贪心配对：按"距离误差 + 横向偏移"排序后依次取未被占用的端点，避免一个端点被重复匹配。
    /// 用均匀网格把候选对从 O(n²) 降到 O(n·k)，几万端点也能在毫秒级完成。
    /// </summary>
    public static class GapMatcher
    {
        public static GapMatchResult Match(IList<GapEndpoint> endpoints, GapMatchOptions options)
        {
            if (endpoints == null) throw new ArgumentNullException(nameof(endpoints));
            if (options == null) throw new ArgumentNullException(nameof(options));
            if (options.GapWidth <= 0.0)
                throw new ArgumentOutOfRangeException(nameof(options), "缺口宽度必须大于 0。");

            var result = new GapMatchResult();
            int n = endpoints.Count;
            if (n < 2)
            {
                result.Unmatched = n;
                return result;
            }

            double width = options.GapWidth;
            double tol = options.WidthTolerance < 0.0 ? 0.0 : options.WidthTolerance;
            double minDist = width * (1.0 - tol);
            double maxDist = width * (1.0 + tol);
            double cosAngle = Math.Cos(options.AngleToleranceDeg * Math.PI / 180.0);
            double maxLateral = options.LateralTolerance * width;

            // 均匀网格：单元格取最大搜索距离的 1.2 倍，查 3×3 邻域即可覆盖 [minDist, maxDist]
            double cell = Math.Max(maxDist * 1.2, 1e-6);
            var grid = new Dictionary<long, List<int>>();
            for (int i = 0; i < n; i++)
            {
                long key = CellKey(CellIndex(endpoints[i].X, cell), CellIndex(endpoints[i].Y, cell));
                List<int> bucket;
                if (!grid.TryGetValue(key, out bucket))
                {
                    bucket = new List<int>(4);
                    grid[key] = bucket;
                }
                bucket.Add(i);
            }

            var candidates = new List<GapCandidate>();
            for (int i = 0; i < n; i++)
            {
                GapEndpoint a = endpoints[i];
                long cx = CellIndex(a.X, cell);
                long cy = CellIndex(a.Y, cell);
                for (long gx = cx - 1; gx <= cx + 1; gx++)
                {
                    for (long gy = cy - 1; gy <= cy + 1; gy++)
                    {
                        List<int> bucket;
                        if (!grid.TryGetValue(CellKey(gx, gy), out bucket)) continue;
                        for (int k = 0; k < bucket.Count; k++)
                        {
                            int j = bucket[k];
                            if (j <= i) continue;
                            GapEndpoint b = endpoints[j];

                            if (b.EntityIndex == a.EntityIndex)
                            {
                                // 同一实体的两端（线段/多段线首尾）永远不是缺口
                                result.SkippedSameEntity++;
                                continue;
                            }
                            if (Math.Abs(b.Z - a.Z) > 1e-6) continue;

                            double dx = b.X - a.X;
                            double dy = b.Y - a.Y;
                            double dist = Math.Sqrt(dx * dx + dy * dy);
                            if (dist < minDist || dist > maxDist)
                            {
                                // 只统计"差得不多"的，避免把整张图的正常端点都算成宽度不符
                                if (dist >= width * 0.5 && dist <= width * 2.0) result.WidthNearMiss++;
                                continue;
                            }

                            if (options.RequireSameProps && !SameProps(a, b))
                            {
                                result.SkippedProps++;
                                continue;
                            }

                            double lateral;
                            if (!DirectionOk(a, b, dx, dy, dist, cosAngle, out lateral) || lateral > maxLateral)
                            {
                                result.SkippedDirection++;
                                continue;
                            }

                            candidates.Add(new GapCandidate
                            {
                                I = i,
                                J = j,
                                Distance = dist,
                                Lateral = lateral,
                                DistanceError = Math.Abs(dist - width)
                            });
                        }
                    }
                }
            }

            // 先配"最像"的：距离最接近输入宽度，其次横向偏移最小，最后按下标保证结果确定
            candidates.Sort(CompareCandidate);

            var used = new bool[n];
            for (int k = 0; k < candidates.Count; k++)
            {
                GapCandidate c = candidates[k];
                if (used[c.I] || used[c.J]) continue;
                used[c.I] = true;
                used[c.J] = true;
                result.Pairs.Add(new GapPair
                {
                    IndexA = c.I,
                    IndexB = c.J,
                    Distance = c.Distance,
                    LateralOffset = c.Lateral
                });
            }

            result.Unmatched = n - result.Pairs.Count * 2;
            return result;
        }

        private static long CellIndex(double value, double cell)
        {
            // 坐标可能上万甚至上百万，转 long 避免 int 溢出；负数向下取整保证同一格
            return (long)Math.Floor(value / cell);
        }

        private static long CellKey(long cx, long cy)
        {
            return (cx << 32) ^ (uint)cy;
        }

        /// <summary>
        /// 方向/共线判据。v = (dx,dy)/dist 指向 B：
        ///   A 的朝内方向应与 v 相反（A 是从缺口往线里走），
        ///   B 的朝内方向应与 v 同向（B 也是从缺口往线里走）。
        /// 同时两方向都近似与 v 共线，故 B 到 A 切线的垂距 = |A_in × v| × dist。
        /// </summary>
        private static bool DirectionOk(GapEndpoint a, GapEndpoint b,
                                        double dx, double dy, double dist,
                                        double cosAngle, out double lateral)
        {
            lateral = double.MaxValue;
            double vx = dx / dist;
            double vy = dy / dist;

            double dotA = a.InX * vx + a.InY * vy;   // 应为 -1 附近
            double dotB = b.InX * vx + b.InY * vy;   // 应为 +1 附近
            if (dotA > -cosAngle) return false;
            if (dotB < cosAngle) return false;

            double cross = Math.Abs(a.InX * vy - a.InY * vx);
            lateral = cross * dist;
            return true;
        }

        private static bool SameProps(GapEndpoint a, GapEndpoint b)
        {
            if (a.ColorIndex != b.ColorIndex) return false;
            if (!string.Equals(a.Layer, b.Layer, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.Equals(a.Linetype, b.Linetype, StringComparison.OrdinalIgnoreCase)) return false;
            return Math.Abs(a.LinetypeScale - b.LinetypeScale) <= 1e-6;
        }

        private static int CompareCandidate(GapCandidate p, GapCandidate q)
        {
            int c = p.DistanceError.CompareTo(q.DistanceError);
            if (c != 0) return c;
            c = p.Lateral.CompareTo(q.Lateral);
            if (c != 0) return c;
            c = p.I.CompareTo(q.I);
            return c != 0 ? c : p.J.CompareTo(q.J);
        }

        private struct GapCandidate
        {
            public int I;
            public int J;
            public double Distance;
            public double Lateral;
            public double DistanceError;
        }
    }
}
