using System;

namespace BlockAttrEditor.Core.Support
{
    /// <summary>
    /// 跨框架兼容的字符串工具。
    ///
    /// 插件要同时编译 net35（CAD 2007-2012）、net48（2013-2024）、net8（2025+）。
    /// string.IsNullOrWhiteSpace 是 .NET 4.0 才引入的，net35 下编译不过；
    /// 这里给出语义等价、三档通用的实现，调用方不再直接用框架 API。
    /// </summary>
    public static class TextUtil
    {
        /// <summary>等价于 .NET 4.0 的 string.IsNullOrWhiteSpace。</summary>
        public static bool IsNullOrWhiteSpace(string value)
        {
            if (value == null) return true;
            for (int i = 0; i < value.Length; i++)
            {
                if (!char.IsWhiteSpace(value[i])) return false;
            }
            return true;
        }
    }
}
