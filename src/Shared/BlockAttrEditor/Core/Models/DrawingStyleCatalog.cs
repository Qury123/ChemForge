using System.Collections.Generic;

namespace BlockAttrEditor.Core.Models
{
    /// <summary>
    /// 当前图纸中可供选择的样式目录：图层、线型、文字样式、打印样式。
    /// 由适配层从 CAD 数据库的符号表读取，UI 下拉据此填充，
    /// 避免用户手打名称导致写回失败或产生脏数据。
    /// </summary>
    public class DrawingStyleCatalog
    {
        public IList<string> Layers { get; set; }
        public IList<string> Linetypes { get; set; }
        public IList<string> TextStyles { get; set; }
        public IList<string> PlotStyles { get; set; }

        public DrawingStyleCatalog()
        {
            Layers = new List<string>();
            Linetypes = new List<string>();
            TextStyles = new List<string>();
            PlotStyles = new List<string>();
        }
    }
}
