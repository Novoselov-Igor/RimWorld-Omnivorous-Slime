using System.IO;
using System.Text;

namespace OmnivorousSlime;

// A local, bounded two-file log. No persistent handles on save data or game files.
internal sealed class TraceFile(string path, long limit = 4 * 1024 * 1024) : IDisposable
{
    private StreamWriter writer;
    private long size;
    private long flushed;
    private readonly string session = DateTime.UtcNow.ToString("yyyyMMddTHHmmssZ");
    private readonly object gate = new();

    internal void Write(string line, bool flush = false)
    {
        lock (gate)
        {
            line = line.Replace('\r', ' ').Replace('\n', ' ');
            if (line.Length > 3000) line = line[..3000];
            string row = session + " " + line;
            long bytes = Encoding.UTF8.GetByteCount(row) + Environment.NewLine.Length;
            if (writer == null) size = File.Exists(path) ? new FileInfo(path).Length : 0;
            if (size + bytes > limit)
            {
                Dispose();
                if (File.Exists(path)) File.Move(path, path + ".1", true);
                size = 0;
            }
            writer ??= new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
                                         new UTF8Encoding(false));
            writer.WriteLine(row);
            size += bytes;
            if (flush || Environment.TickCount64 - flushed >= 1000)
            {
                writer.Flush();
                flushed = Environment.TickCount64;
            }
        }
    }

    public void Dispose()
    {
        lock (gate) { writer?.Dispose(); writer = null; }
    }
}
