using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace TLPlus.Core;

internal interface IRecordingStore
{
    long Save(byte[] header, List<byte[]> rows, DateTimeOffset now, RecordingOptions options);
}

internal sealed partial class RecordingStore(string folder) : IRecordingStore
{
    [GeneratedRegex(@"^tlplus_[0-9]{6}_[0-9a-f]{32}\.jsonl\.gz(\.tmp)?$")]
    private static partial Regex OwnedFile();

    public long Save(byte[] header, List<byte[]> rows, DateTimeOffset now, RecordingOptions options)
    {
        var root = Directory.CreateDirectory(folder);
        CheckDirectory(root);
        var day = root.CreateSubdirectory(now.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        CheckDirectory(day);
        var existing = Files(root, now, options).OrderBy(file => file.LastWriteTimeUtc).ToList();
        long total = existing.Sum(file => file.Length);
        long written = 0;
        int oldest = 0;
        // Compress complete lines before touching the destination. A split file gets its own header.
        void Publish(int start, int count)
        {
            using var buffer = new MemoryStream();
            using (var gzip = new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
            {
                gzip.Write(header);
                gzip.WriteByte(10);
                for (int i = start; i < start + count; i++)
                {
                    gzip.Write(rows[i]);
                    gzip.WriteByte(10);
                }
            }
            if (buffer.Length > Math.Min(options.FileLimit, options.StorageLimit))
            {
                if (count == 1) throw new InvalidDataException();
                Publish(start, count / 2);
                Publish(start + count / 2, count - count / 2);
                return;
            }
            while (total + buffer.Length > options.StorageLimit && oldest < existing.Count)
            {
                var file = existing[oldest++];
                total -= file.Length;
                file.Delete();
            }
            if (total + buffer.Length > options.StorageLimit) throw new InvalidDataException();
            string path = Path.Combine(day.FullName, $"tlplus_{now.UtcDateTime:HHmmss}_{Guid.NewGuid():N}.jsonl.gz");
            string temporary = path + ".tmp";
            bool created = false;
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    buffer.WriteTo(stream);
                }
                File.Move(temporary, path);
            }
            catch
            {
                if (created) File.Delete(temporary);
                throw;
            }
            total += buffer.Length;
            written += buffer.Length;
        }
        Publish(0, rows.Count);
        return written;
    }

    private static void CheckDirectory(DirectoryInfo dir)
    {
        if (dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new UnauthorizedAccessException();
    }

    // Never delete unrelated files, traverse links, or remove another writer's active temporary file.
    private static IEnumerable<FileInfo> Files(DirectoryInfo root, DateTimeOffset now, RecordingOptions options)
    {
        foreach (var day in root.EnumerateDirectories())
        {
            if (day.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                !DateOnly.TryParseExact(day.Name, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out _)) continue;
            foreach (var file in day.EnumerateFiles("tlplus_*"))
            {
                if (!OwnedFile().IsMatch(file.Name) || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                var age = now.UtcDateTime - file.LastWriteTimeUtc;
                if (file.Extension == ".tmp")
                {
                    if (age > TimeSpan.FromHours(1)) file.Delete();
                }
                else if (age >= options.Retention) file.Delete();
                else yield return file;
            }
        }
    }
}
