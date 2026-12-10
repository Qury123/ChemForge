using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;

namespace BlockAttrEditor.UI.Services
{
    /// <summary>
    /// 按图纸记住用户上次选择的块类型。
    ///
    /// 只存"图纸完整路径 → 块类型名"的对应关系，不写 DWG、不写注册表；
    /// 文件放在当前用户的 LocalApplicationData 下。另存为/改名会被视为新图，
    /// 不继承旧图记忆；未保存的新图没有稳定路径，只在当前面板实例里按会话记忆。
    /// </summary>
    internal sealed class DrawingTypeMemory
    {
        private const int MaxEntries = 200;
        private const string RootName = "BlockTypeMemory";
        private const string ItemName = "Drawing";

        private sealed class Entry
        {
            public string TypeName;
            public DateTime LastUsedUtc;
        }

        private readonly string _filePath;
        private readonly Dictionary<string, Entry> _entries =
            new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        private bool _loaded;

        public DrawingTypeMemory()
            : this(DefaultFilePath())
        {
        }

        internal DrawingTypeMemory(string filePath)
        {
            _filePath = filePath;
        }

        public static string DefaultFilePath()
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ChemForge",
                "BlockAttrEditor");
            return Path.Combine(dir, "type-memory.xml");
        }

        /// <summary>取某张图上次的类型；没有记录或路径为空时返回 null。</summary>
        public string Get(string drawingPath)
        {
            string key = Normalize(drawingPath);
            if (key == null) return null;
            EnsureLoaded();
            Entry entry;
            return _entries.TryGetValue(key, out entry) ? entry.TypeName : null;
        }

        /// <summary>记住某张图的类型；立即落盘，关闭面板/闪退也不会丢。</summary>
        public void Set(string drawingPath, string typeName)
        {
            string key = Normalize(drawingPath);
            if (key == null || string.IsNullOrEmpty(typeName)) return;
            EnsureLoaded();
            _entries[key] = new Entry
            {
                TypeName = typeName,
                LastUsedUtc = DateTime.UtcNow
            };
            Save();
        }

        private void EnsureLoaded()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(_filePath)) return;
                var doc = new XmlDocument();
                doc.Load(_filePath);
                XmlNode root = doc.DocumentElement;
                if (root == null) return;
                foreach (XmlNode node in root.ChildNodes)
                {
                    if (node == null || node.NodeType != XmlNodeType.Element
                        || !string.Equals(node.Name, ItemName, StringComparison.Ordinal))
                        continue;
                    string path = node.Attributes == null ? null : GetAttr(node, "path");
                    string type = node.Attributes == null ? null : GetAttr(node, "type");
                    string used = node.Attributes == null ? null : GetAttr(node, "used");
                    string key = Normalize(path);
                    if (key == null || string.IsNullOrEmpty(type)) continue;
                    DateTime lastUsed;
                    if (!DateTime.TryParse(used, CultureInfo.InvariantCulture,
                            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
                            out lastUsed))
                        lastUsed = DateTime.UtcNow;
                    _entries[key] = new Entry { TypeName = type, LastUsedUtc = lastUsed };
                }
            }
            catch
            {
                // 记忆文件损坏/无权限时静默忽略，不能影响面板主流程。
                _entries.Clear();
            }
        }

        private static string GetAttr(XmlNode node, string name)
        {
            XmlAttribute attr = node.Attributes[name];
            return attr == null ? null : attr.Value;
        }

        private void Save()
        {
            try
            {
                string dir = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                // 只保留最近使用的若干张图，避免长期使用后文件无限增长。
                var list = new List<KeyValuePair<string, Entry>>(_entries);
                list.Sort((a, b) => b.Value.LastUsedUtc.CompareTo(a.Value.LastUsedUtc));
                if (list.Count > MaxEntries) list.RemoveRange(MaxEntries, list.Count - MaxEntries);

                var doc = new XmlDocument();
                XmlElement root = doc.CreateElement(RootName);
                root.SetAttribute("version", "1");
                doc.AppendChild(root);
                foreach (var pair in list)
                {
                    XmlElement item = doc.CreateElement(ItemName);
                    item.SetAttribute("path", pair.Key);
                    item.SetAttribute("type", pair.Value.TypeName);
                    item.SetAttribute("used", pair.Value.LastUsedUtc.ToString("o", CultureInfo.InvariantCulture));
                    root.AppendChild(item);
                }

                string tmp = _filePath + ".tmp";
                doc.Save(tmp);
                if (File.Exists(_filePath)) File.Delete(_filePath);
                File.Move(tmp, _filePath);
            }
            catch
            {
                // 记忆失败不能影响用户修改图纸；下次选择会再尝试。
            }
        }

        private static string Normalize(string drawingPath)
        {
            if (string.IsNullOrEmpty(drawingPath)) return null;
            try
            {
                string full = Path.GetFullPath(drawingPath.Trim());
                return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return null;
            }
        }
    }
}
