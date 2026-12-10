using System;

namespace BlockAttrEditor.Core.Features
{
    /// <summary>
    /// 列宽的纯计算规则：表头最小宽、拖动后的宽度钳制。
    /// 放在 Core 是为了不启动 AutoCAD、不用 WinForms 也能自测；
    /// 窗体只负责量文字像素，然后把这些数交给这里算。
    /// </summary>
    public static class ColumnWidthRule
    {
        /// <summary>
        /// 一列的最小宽度：列名文字宽 + 排序箭头预留 + 筛选三角预留 + 左右留白，
        /// 但不得低于通用下限。保证表头文字和两个图标永远画得下。
        /// </summary>
        public static int MinWidth(float headerTextWidth, int sortArrowSpace, int filterArrowSpace, int colPad, int minColWidth)
        {
            int wanted = (int)Math.Ceiling(headerTextWidth) + sortArrowSpace + filterArrowSpace + colPad;
            return Math.Max(minColWidth, wanted);
        }

        /// <summary>
        /// 拖动分隔线后的列宽：起始宽 + 鼠标位移；小于表头最小宽时钳在最小宽。
        /// 不设上限，超过表格可视宽由水平滚动条处理。
        /// </summary>
        public static int DragWidth(int startWidth, int deltaX, int minWidth)
        {
            return Math.Max(minWidth, startWidth + deltaX);
        }
    }
}
