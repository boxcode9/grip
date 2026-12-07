// Octo - queued log. Write() never touches the disk, so it is safe from the mouse hook.
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;

static class Log
{
    static readonly BlockingCollection<string> queue = new BlockingCollection<string>(8192);
    static string path;
    static int started;

    public static void Init(string dir)
    {
        path = Path.Combine(dir, "log.txt");
        if (Interlocked.Exchange(ref started, 1) == 1) return;
        var t = new Thread(Run);
        t.IsBackground = true;
        t.Name = "log";
        t.Start();
    }

    /// The folder log.txt lives in (next to Octo.exe), for small state files; null before Init.
    public static string Folder { get { return path == null ? null : Path.GetDirectoryName(path); } }

    /// O(1), never blocks: drops the line if the queue is somehow full.
    public static void Write(string tag, string msg)
    {
        queue.TryAdd(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " [" + tag + "] " + msg);
    }

    static void Run()
    {
        foreach (string line in queue.GetConsumingEnumerable())
        {
            try
            {
                var fi = new FileInfo(path);
                if (fi.Exists && fi.Length > 1024 * 1024)
                {
                    string old = Path.Combine(fi.DirectoryName, "log.old.txt");
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                }
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch (Exception) { }   // the log itself failed (locked, disk full): nowhere to report; this line is dropped
        }
    }

    /// Give the writer a moment to drain (used on exit).
    public static void Flush(int ms)
    {
        int end = Environment.TickCount + ms;
        while (queue.Count > 0 && Environment.TickCount - end < 0) Thread.Sleep(20);
        Thread.Sleep(60);
    }
}
