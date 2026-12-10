namespace BlockAttrEditor.Core.Models
{
    /// <summary>
    /// 一个属性（对应属性编辑器里的一条）的当前状态，对应表格里的一个格子。
    /// 角度用"度"，适配层负责从 CAD 的弧度转换。
    /// </summary>
    public class AttributeSnapshot
    {
        /// <summary>属性标记（Tag），例如"型号""位号"。作为表格的列名。</summary>
        public string Tag { get; set; }

        /// <summary>属性当前的值。</summary>
        public string Value { get; set; }

        /// <summary>属性文字的索引色编号。适配层负责转成CAD的颜色对象。</summary>
        public int ColorIndex { get; set; }

        /// <summary>属性文字高度（CAD 图形单位）。0 表示未取到，界面按空处理。</summary>
        public double Height { get; set; }

        /// <summary>属性文字宽度比例。0 表示未取到，界面按空处理。</summary>
        public double WidthFactor { get; set; }

        /// <summary>是否为常量属性。常量属性的值只能在块定义里改，界面上要置灰。</summary>
        public bool IsConstant { get; set; }

        // ===== 文字选项 =====
        /// <summary>文字样式名。</summary>
        public string TextStyleName { get; set; }

        /// <summary>对齐方式（CAD AttachmentPoint 枚举名）。</summary>
        public string Justify { get; set; }

        /// <summary>反向。</summary>
        public bool IsMirroredInX { get; set; }

        /// <summary>倒置。</summary>
        public bool IsMirroredInY { get; set; }

        /// <summary>旋转角度（度）。</summary>
        public double RotationDegrees { get; set; }

        /// <summary>倾斜角度（度）。</summary>
        public double ObliqueDegrees { get; set; }

        /// <summary>注释性。</summary>
        public bool Annotative { get; set; }

        // ===== 特性 =====
        /// <summary>图层。</summary>
        public string Layer { get; set; }

        /// <summary>线型。</summary>
        public string Linetype { get; set; }

        /// <summary>线宽（CAD LineWeight 枚举整数值）。</summary>
        public int LineWeight { get; set; }

        /// <summary>打印样式名。</summary>
        public string PlotStyleName { get; set; }
    }
}
