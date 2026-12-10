using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace BlockAttrEditor.Core.Export
{
    /// <summary>
    /// 极简 XLSX 写出器：不依赖 Office / 第三方库，只用 BCL 的 ZipArchive 拼 OpenXML。
    /// 只支持一个工作表、全部按文本写入（保留属性值的前导零/空格），表头冻结、列宽按内容估算。
    /// 这是给“导出当前表格”用的单向输出，不承担样式、公式、多工作表等能力。
    /// </summary>
    public static class XlsxTableWriter
    {
        private const string MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string PackageRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";

        public static void Write(string path, IList<string> headers, IList<IList<string>> rows)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("导出路径为空", "path");
            if (headers == null) headers = new List<string>();
            if (rows == null) rows = new List<IList<string>>();

            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                AddText(zip, "[Content_Types].xml", ContentTypes());
                AddText(zip, "_rels/.rels", RootRels());
                AddText(zip, "xl/workbook.xml", Workbook());
                AddText(zip, "xl/_rels/workbook.xml.rels", WorkbookRels());
                AddText(zip, "xl/worksheets/sheet1.xml", Sheet(headers, rows));
            }
        }

        private static void AddText(ZipArchive zip, string name, string content)
        {
            ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (Stream stream = entry.Open())
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(content);
            }
        }

        private static string ContentTypes()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                 + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                 + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
                 + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                 + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>"
                 + "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>"
                 + "</Types>";
        }

        private static string RootRels()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                 + "<Relationships xmlns=\"" + PackageRelNs + "\">"
                 + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>"
                 + "</Relationships>";
        }

        private static string Workbook()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                 + "<workbook xmlns=\"" + MainNs + "\" xmlns:r=\"" + RelNs + "\">"
                 + "<sheets><sheet name=\"块属性\" sheetId=\"1\" r:id=\"rId1\"/></sheets>"
                 + "</workbook>";
        }

        private static string WorkbookRels()
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
                 + "<Relationships xmlns=\"" + PackageRelNs + "\">"
                 + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>"
                 + "</Relationships>";
        }

        private static string Sheet(IList<string> headers, IList<IList<string>> rows)
        {
            int columnCount = headers.Count;
            for (int r = 0; r < rows.Count; r++)
            {
                IList<string> row = rows[r];
                if (row != null && row.Count > columnCount) columnCount = row.Count;
            }

            var xml = new StringBuilder();
            xml.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
            xml.Append("<worksheet xmlns=\"").Append(MainNs).Append("\">");
            xml.Append("<dimension ref=\"A1:").Append(CellRef(rows.Count + 1, Math.Max(1, columnCount))).Append("\"/>");
            xml.Append("<sheetViews><sheetView workbookViewId=\"0\">"
                     + "<pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/>"
                     + "</sheetView></sheetViews>");

            if (columnCount > 0)
            {
                xml.Append("<cols>");
                for (int c = 0; c < columnCount; c++)
                {
                    int max = DisplayWidth(c < headers.Count ? headers[c] : null);
                    for (int r = 0; r < rows.Count; r++)
                    {
                        IList<string> row = rows[r];
                        if (row != null && c < row.Count)
                            max = Math.Max(max, DisplayWidth(row[c]));
                    }
                    double width = Math.Min(60.0, Math.Max(8.0, max * 1.1 + 2.0));
                    xml.Append("<col min=\"").Append(c + 1).Append("\" max=\"").Append(c + 1)
                       .Append("\" width=\"").Append(width.ToString("0.0", CultureInfo.InvariantCulture))
                       .Append("\" customWidth=\"1\"/>");
                }
                xml.Append("</cols>");
            }

            xml.Append("<sheetData>");
            AppendRow(xml, 1, headers);
            for (int r = 0; r < rows.Count; r++)
                AppendRow(xml, r + 2, rows[r]);
            xml.Append("</sheetData></worksheet>");
            return xml.ToString();
        }

        private static void AppendRow(StringBuilder xml, int rowNumber, IList<string> values)
        {
            xml.Append("<row r=\"").Append(rowNumber).Append("\">");
            if (values != null)
            {
                for (int c = 0; c < values.Count; c++)
                {
                    string text = values[c] ?? string.Empty;
                    xml.Append("<c r=\"").Append(CellRef(rowNumber, c + 1))
                       .Append("\" t=\"inlineStr\"><is><t xml:space=\"preserve\">")
                       .Append(Escape(text))
                       .Append("</t></is></c>");
                }
            }
            xml.Append("</row>");
        }

        private static string CellRef(int row, int column)
        {
            return ColumnName(column) + row.ToString(CultureInfo.InvariantCulture);
        }

        private static string ColumnName(int column)
        {
            var chars = new StringBuilder();
            int n = column;
            while (n > 0)
            {
                int rem = (n - 1) % 26;
                chars.Insert(0, (char)('A' + rem));
                n = (n - 1) / 26;
            }
            return chars.ToString();
        }

        private static string Escape(string text)
        {
            return SecurityElement.Escape(text) ?? string.Empty;
        }

        /// <summary>估算显示宽度：CJK 按 2 个字符宽，其他按 1；只用于列宽。</summary>
        private static int DisplayWidth(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            int width = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch >= 0x2E80 && ch <= 0x9FFF) width += 2;
                else if (ch == '\t') width += 4;
                else width += 1;
            }
            return width;
        }
    }
}
