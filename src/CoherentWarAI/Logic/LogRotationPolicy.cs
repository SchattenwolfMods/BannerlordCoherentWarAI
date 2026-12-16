using System;
using System.IO;

namespace CoherentWarAI.Logic
{
    /// <summary>
    /// Decides when the session log has reached its size cap and must move aside, and
    /// names the file it moves to. Holds no file handle and never touches the disk, so the
    /// decision is unit-tested without the game; the log writer reports every write to it
    /// and acts on <see cref="ShouldRotate"/>.
    ///
    /// The scheme: the current file grows to the cap, then becomes the single "part1" file
    /// (replacing an older one) and logging continues in a fresh current file that starts
    /// with the repeated session header. The newest one to two caps' worth of lines
    /// therefore survive, never more than <c>2 x cap</c> on disk.
    /// </summary>
    public sealed class LogRotationPolicy
    {
        /// <summary>10 MB per file, so at most about 20 MB per session.</summary>
        public const long DefaultCapBytes = 10L * 1024 * 1024;

        /// <summary>How much more may be appended after a failed rotation before the next try.</summary>
        public const long RetryAfterBytes = 1024 * 1024;

        private long _headerBytes;
        private long _retryAtBytes;

        public LogRotationPolicy(long capBytes = DefaultCapBytes)
        {
            if (capBytes < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(capBytes), "cap must be positive");
            }
            CapBytes = capBytes;
        }

        public long CapBytes { get; }

        /// <summary>Bytes in the current file, header included.</summary>
        public long BytesInFile { get; private set; }

        /// <summary>
        /// Whether writing <paramref name="pendingBytes"/> more would push the current file
        /// past the cap. Never true for a file that holds nothing but its header, so a
        /// single oversized write cannot make the log rotate forever.
        /// </summary>
        public bool ShouldRotate(long pendingBytes)
        {
            return BytesInFile > _headerBytes && BytesInFile + pendingBytes > CapBytes && BytesInFile >= _retryAtBytes;
        }

        /// <summary>
        /// The move to the part file failed (the file is held open elsewhere): keep appending to
        /// the current file and say <see cref="ShouldRotate"/> again only after
        /// <see cref="RetryAfterBytes"/> more were written, not on every flush.
        /// </summary>
        public void RotationFailed()
        {
            _retryAtBytes = BytesInFile + RetryAfterBytes;
        }

        /// <summary>Records that <paramref name="bytes"/> were appended to the current file.</summary>
        public void Added(long bytes)
        {
            BytesInFile += bytes;
        }

        /// <summary>A new current file was started and already holds <paramref name="headerBytes"/> of header.</summary>
        public void StartedFile(long headerBytes)
        {
            _headerBytes = headerBytes;
            BytesInFile = headerBytes;
            _retryAtBytes = 0;
        }

        /// <summary>The file a full log moves to: <c>CoherentWarAI.log</c> becomes <c>CoherentWarAI.part1.log</c>.</summary>
        public static string PartPath(string logPath)
        {
            string directory = Path.GetDirectoryName(logPath);
            string name = Path.GetFileNameWithoutExtension(logPath) + ".part1" + Path.GetExtension(logPath);
            return string.IsNullOrEmpty(directory) ? name : Path.Combine(directory, name);
        }
    }
}
