using System.Collections.Generic;
using ChemForge.Core.Pipe;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ChemForge.Tests.Core.Pipe
{
    /// <summary>
    /// 缺口配对器单元测试。
    ///
    /// 判据本身来自图纸事实：PIPEBREAK 的缺口模式沿管线方向、以交叉点为中心挖掉一段，
    /// 所以缺口两侧应满足"朝向相反、共线、间距等于输入宽度、图层/颜色/线型一致"。
    /// 这些用例把每条判据都钉住，避免以后调参把误配放进来。
    /// </summary>
    [TestClass]
    public sealed class GapMatcherTests
    {
        private const double Width = 100.0;

        private static GapEndpoint End(int entityIndex, double x, double y,
                                       double inX, double inY,
                                       int color = 256,
                                       string layer = "PIPE",
                                       string linetype = "Continuous",
                                       double linetypeScale = 1.0,
                                       double z = 0.0)
        {
            return new GapEndpoint
            {
                EntityIndex = entityIndex,
                EndIndex = 0,
                X = x,
                Y = y,
                Z = z,
                InX = inX,
                InY = inY,
                Layer = layer,
                ColorIndex = color,
                Linetype = linetype,
                LinetypeScale = linetypeScale
            };
        }

        private static GapMatchResult Match(params GapEndpoint[] endpoints)
        {
            return GapMatcher.Match(endpoints, new GapMatchOptions { GapWidth = Width });
        }

        [TestMethod]
        public void Match_OppositeFacingEndpointsAtGapWidth_ReturnsOnePair()
        {
            var result = Match(
                End(0, 0, 0, -1, 0),      // 左段端点，管线向左延伸
                End(1, 100, 0, 1, 0));    // 右段端点，管线向右延伸

            Assert.AreEqual(1, result.Pairs.Count);
            Assert.AreEqual(100.0, result.Pairs[0].Distance, 1e-9);
            Assert.AreEqual(0, result.Unmatched);
        }

        [TestMethod]
        public void Match_WidthWithinTolerance_StillPairs()
        {
            // 端点被轻微拖动，实测 108（仍在 ±10% 内）应继续配对
            var result = Match(
                End(0, 0, 0, -1, 0),
                End(1, 108, 0, 1, 0));

            Assert.AreEqual(1, result.Pairs.Count);
            Assert.AreEqual(108.0, result.Pairs[0].Distance, 1e-9);
        }

        [TestMethod]
        public void Match_WidthOutsideTolerance_ReportsNearMiss()
        {
            var result = Match(
                End(0, 0, 0, -1, 0),
                End(1, 130, 0, 1, 0));

            Assert.AreEqual(0, result.Pairs.Count);
            Assert.IsTrue(result.WidthNearMiss > 0, "超出容差但仍在 0.5w~2w 内，应计入 WidthNearMiss 供命令行提示。");
        }

        [TestMethod]
        public void Match_DifferentColor_DoesNotPair()
        {
            var result = Match(
                End(0, 0, 0, -1, 0, color: 1),
                End(1, 100, 0, 1, 0, color: 3));

            Assert.AreEqual(0, result.Pairs.Count);
            Assert.IsTrue(result.SkippedProps > 0);
        }

        [TestMethod]
        public void Match_DifferentLayer_DoesNotPair()
        {
            var result = Match(
                End(0, 0, 0, -1, 0, layer: "PIPE-A"),
                End(1, 100, 0, 1, 0, layer: "PIPE-B"));

            Assert.AreEqual(0, result.Pairs.Count);
            Assert.IsTrue(result.SkippedProps > 0);
        }

        [TestMethod]
        public void Match_SameEntityEndpoints_AreNeverAGap()
        {
            // 一条 100 长的线段首尾两端，距离正好等于缺口宽度，但不能配成缺口
            var result = Match(
                End(7, 0, 0, -1, 0),
                End(7, 100, 0, 1, 0));

            Assert.AreEqual(0, result.Pairs.Count);
            Assert.IsTrue(result.SkippedSameEntity > 0);
        }

        [TestMethod]
        public void Match_SameFacingEndpoints_DoesNotPair()
        {
            // 两端都朝右：不是被挖掉一段的两侧，而是两个同向端点
            var result = Match(
                End(0, 0, 0, 1, 0),
                End(1, 100, 0, 1, 0));

            Assert.AreEqual(0, result.Pairs.Count);
            Assert.IsTrue(result.SkippedDirection > 0);
        }

        [TestMethod]
        public void Match_NotCollinear_DoesNotPair()
        {
            // 端点连线有明显夹角（约 8°），不属于沿管线方向切出的缺口
            var result = Match(
                End(0, 0, 0, -1, 0),
                End(1, 100, 15, 1, 0));

            Assert.AreEqual(0, result.Pairs.Count);
            Assert.IsTrue(result.SkippedDirection > 0);
        }

        [TestMethod]
        public void Match_DifferentElevation_DoesNotPair()
        {
            var result = Match(
                End(0, 0, 0, -1, 0, z: 0),
                End(1, 100, 0, 1, 0, z: 5));

            Assert.AreEqual(0, result.Pairs.Count);
        }

        [TestMethod]
        public void Match_MultipleGaps_PairsEachEndpointOnce()
        {
            var result = Match(
                End(0, 0, 0, -1, 0),
                End(1, 100, 0, 1, 0),
                End(2, 0, 500, -1, 0),
                End(3, 100, 500, 1, 0));

            Assert.AreEqual(2, result.Pairs.Count);
            Assert.AreEqual(0, result.Unmatched);
        }

        [TestMethod]
        public void Match_ThreeAdjacentEndpoints_EndpointIsNotReused()
        {
            // 间距 100 的链式三端点，中间端点只能被用一次，贪心后应只剩 1 对
            var result = Match(
                End(0, 0, 0, -1, 0),
                End(1, 100, 0, 1, 0),
                End(2, 200, 0, -1, 0));

            Assert.AreEqual(1, result.Pairs.Count);
            Assert.AreEqual(1, result.Unmatched);
        }

        [TestMethod]
        public void Match_EmptyOrSingleEndpoint_ReturnsZeroUnmatched()
        {
            Assert.AreEqual(0, GapMatcher.Match(new List<GapEndpoint>(), new GapMatchOptions { GapWidth = Width }).Pairs.Count);

            var single = Match(End(0, 0, 0, -1, 0));
            Assert.AreEqual(0, single.Pairs.Count);
            Assert.AreEqual(1, single.Unmatched);
        }
    }
}
