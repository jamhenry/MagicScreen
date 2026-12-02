// ============================================================================
//  Log —— 轻量日志（只在异常/关键路径写入，256KB 自动轮转）
// ============================================================================

using System;
using System.IO;
using System.Text;

public static class Log
{
    public static readonly object Sync = new object();
    public static string Path = System.IO.Path.Combine(Config.DirPath, "MagicScreen.log");
    const long MaxBytes = 256 * 1024;

    public static void Write(string message)
    {
        try
        {
            lock (Sync)
            {
                if (File.Exists(Path) && new FileInfo(Path).Length > MaxBytes)
                {
                    string old = Path + ".1";
                    try { if (File.Exists(old)) File.Delete(old); } catch { }
                    try { File.Move(Path, old); } catch { }
                }
                File.AppendAllText(Path,
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + message + "\r\n",
                    new UTF8Encoding(true));
            }
        }
        catch { }
    }
}
