namespace BlockAttrEditor.Core.Models
{
    /// <summary>
    /// 对某个属性的一次修改。各字段为 null 表示这一项不改。
    /// 字符串字段的空串表示"清空"（目前仅值字段允许为空串）。
    /// 角度字段用"度"，适配层负责与 CAD 的弧度互转。
    /// </summary>
    public class AttributePatch
    {
        // ===== 属性页 =====
        /// <summary>新的属性值；null=不改，空串=清空。</summary>
        public string Value { get; set; }

        /// <summary>新的索引色编号；null=不改。0=ByBlock，256=ByLayer。</summary>
        public int? ColorIndex { get; set; }

        // ===== 文字选项页 =====
        /// <summary>文字样式名；null=不改。</summary>
        public string TextStyleName { get; set; }

        /// <summary>
        /// 对齐方式（CAD AttachmentPoint 枚举名，如 MiddleLeft）；null=不改。
        /// 用枚举名而非数字，避免 Core 依赖 CAD 枚举值。
        /// </summary>
        public string Justify { get; set; }

        /// <summary>反向；null=不改。</summary>
        public bool? IsMirroredInX { get; set; }

        /// <summary>倒置；null=不改。</summary>
        public bool? IsMirroredInY { get; set; }

        /// <summary>新的文字高度；null=不改。</summary>
        public double? Height { get; set; }

        /// <summary>新的文字宽度比例；null=不改。</summary>
        public double? WidthFactor { get; set; }

        /// <summary>旋转角度（度）；null=不改。</summary>
        public double? RotationDegrees { get; set; }

        /// <summary>倾斜角度（度）；null=不改。</summary>
        public double? ObliqueDegrees { get; set; }

        /// <summary>注释性；null=不改。</summary>
        public bool? Annotative { get; set; }

        // ===== 特性页 =====
        /// <summary>图层；null=不改。</summary>
        public string Layer { get; set; }

        /// <summary>线型；null=不改。</summary>
        public string Linetype { get; set; }

        /// <summary>线宽（对应 CAD LineWeight 枚举的整数值）；null=不改。</summary>
        public int? LineWeight { get; set; }

        /// <summary>打印样式名；null=不改。</summary>
        public string PlotStyleName { get; set; }

        /// <summary>这次修改是否真的有内容。</summary>
        public bool HasChange
        {
            get
            {
                return Value != null || ColorIndex.HasValue
                    || TextStyleName != null || Justify != null
                    || IsMirroredInX.HasValue || IsMirroredInY.HasValue
                    || Height.HasValue || WidthFactor.HasValue
                    || RotationDegrees.HasValue || ObliqueDegrees.HasValue || Annotative.HasValue
                    || Layer != null || Linetype != null || LineWeight.HasValue || PlotStyleName != null;
            }
        }
    }
}
