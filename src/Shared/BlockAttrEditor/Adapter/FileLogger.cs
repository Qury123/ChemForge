using System;
using ChemForge.Utilities;

namespace BlockAttrEditor.Adapter.AutoCAD
{
    /// <summary>
    /// 搬运版（APP 块属性批量编辑器）的日志门面。
    ///
    /// 2026-12-09：原实现自建 StreamWriter 写独立的 BlockAttrEditor.log。
    /// 现改为全部转发到 ChemForge 的统一日志（%APPDATA%\ChemForge\ChemForgePlugin.log），
    /// 好处：一处排查；坏处：没有独立文件——按用户要求合并。
    ///
    /// 注意：不要在这里再持有一个写同一文件的 StreamWriter。ChemForge 的 Logger
    /// 每条日志都走 AppendAllText + 锁，两个写入器同时打开同一文件会互相占用，
    /// 后写的那个会被异常吞掉，日志静默丢失。
    /// </summary>
    internal static class FileLogger
    {
        /// <summary>开始一次新运行：在统一日志里打一条分节标记。</summary>
        public static void Start(string title)
        {
            try
            {
                Logger.Info("==== BlockAttr " + title + " ====");
            }
            catch (Exception)
            {
            }
        }

        /// <summary>追加一行日志；统一日志自带时间戳与级别。</summary>
        public static void Log(string message)
        {
            try
            {
                Logger.Info("[BlockAttr] " + message);
            }
            catch (Exception)
            {
            }
        }

        /// <summary>
        /// 历史接口，保留以兼容搬运代码里的调用点。
        /// ChemForge 的 Logger 每条都立即落盘，无需额外刷缓冲。
        /// </summary>
        public static void Flush()
        {
        }

        /// <summary>统一日志文件路径；未初始化时返回空串（不抛异常）。</summary>
        public static string LogFilePath
        {
            get
            {
                try
                {
                    return Logger.LogFilePath ?? string.Empty;
                }
                catch (Exception)
                {
                    return string.Empty;
                }
            }
        }
    }
}
