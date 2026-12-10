using System.Collections.Generic;

namespace BlockAttrEditor.UI.Forms
{
    /// <summary>
    /// 下拉框的"显示文字 → 实际值"配对项。
    /// 用于对齐、线宽等"用户界面显示中文、底层存 CAD 枚举名/数值"的字段。
    /// </summary>
    public class ComboItem
    {
        public string Text { get; set; }
        public string Value { get; set; }

        public ComboItem(string text, string value)
        {
            Text = text;
            Value = value;
        }

        public override string ToString() { return Text; }
    }

    /// <summary>
    /// 属性文字对齐方式：界面显示中文，底层写 CAD 的 AttachmentPoint 枚举名。
    /// 主窗体批量栏与单条编辑框共用，避免两处各写一份映射。
    /// </summary>
    public static class JustifyOptions
    {
        // 中文显示 → CAD 枚举名
        public static readonly ComboItem[] Items =
        {
            new ComboItem("", null),   // 留空=不参与修改（与文本框留空语义一致）
            new ComboItem("左下", "BaseLeft"),
            new ComboItem("中下", "BaseCenter"),
            new ComboItem("右下", "BaseRight"),
            new ComboItem("左中", "MiddleLeft"),
            new ComboItem("正中", "MiddleCenter"),
            new ComboItem("右中", "MiddleRight"),
            new ComboItem("左上", "TopLeft"),
            new ComboItem("中上", "TopCenter"),
            new ComboItem("右上", "TopRight")
        };

        /// <summary>按 CAD 枚举名找到对应项；找不到返回留空项（索引0）。</summary>
        public static int IndexOfValue(string value)
        {
            for (int i = 0; i < Items.Length; i++)
                if (string.Equals(Items[i].Value, value, System.StringComparison.OrdinalIgnoreCase))
                    return i;
            return 0;
        }
    }
}
