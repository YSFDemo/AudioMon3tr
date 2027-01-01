using System;
using System.IO;
using System.Text;

namespace AudioMon3tr
{
    /// <summary>简单的运行日志：写在 exe 旁边的 AudioMon3tr.log，超过 512KB 自动轮换。</summary>
    public static class Log
    {
        private static readonly object _lock = new object();
        private static string _path;

        public static string Path
        {
            get
            {
                if (_path == null)
                {
                    try { _path = System.IO.Path.Combine(MainForm.AppDir, "AudioMon3tr.log"); }
                    catch { _path = ""; }
                }
                return _path;
            }
        }

        public static void Write(string msg)
        {
            if (string.IsNullOrEmpty(Path)) return;
            lock (_lock)
            {
                try
                {
                    var fi = new FileInfo(Path);
                    if (fi.Exists && fi.Length > 512 * 1024)
                    {
                        string old = Path + ".old";
                        try { if (File.Exists(old)) File.Delete(old); } catch { }
                        try { File.Move(Path, old); } catch { }
                    }
                    File.AppendAllText(Path,
                        DateTime.Now.ToString("MM-dd HH:mm:ss.fff") + "  " + msg + "\r\n",
                        new UTF8Encoding(false));
                }
                catch { }
            }
        }
    }
}
