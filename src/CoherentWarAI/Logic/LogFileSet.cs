using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace CoherentWarAI.Logic
{
    /// <summary>
    /// The files of the session log on disk: the current file, the part file a full log moves
    /// to (<see cref="LogRotationPolicy.PartPath"/>) and the previous session's log. Only the
    /// file operations live here, so they are unit-tested against a temp folder; the writer
    /// (WarAiLog) keeps its locks and decides when to call. Methods throw on I/O faults and
    /// leave the decision what to do about them to the caller.
    /// </summary>
    public sealed class LogFileSet
    {
        public LogFileSet(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                throw new ArgumentException("path required", nameof(path));
            }
            Path = path;
            PartPath = LogRotationPolicy.PartPath(path);
            string directory = System.IO.Path.GetDirectoryName(path);
            string name = System.IO.Path.GetFileNameWithoutExtension(path) + ".previous" + System.IO.Path.GetExtension(path);
            PreviousPath = string.IsNullOrEmpty(directory) ? name : System.IO.Path.Combine(directory, name);
        }

        /// <summary>The current file.</summary>
        public string Path { get; }

        /// <summary>Where a full current file moves to.</summary>
        public string PartPath { get; }

        /// <summary>The log of the session before, kept for one session.</summary>
        public string PreviousPath { get; }

        /// <summary>
        /// A new session: the last session's log (the part file followed by the current file, or
        /// just the current file) becomes the previous log, then a fresh current file is written
        /// with <paramref name="firstText"/>. Creates the folder when it is missing. Returns the
        /// size of the new file in bytes, preamble included.
        /// </summary>
        public long StartSession(string firstText)
        {
            string directory = System.IO.Path.GetDirectoryName(Path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            // A session that outgrew the size cap left its older half in the part file: the
            // previous log is that half followed by the rest.
            if (File.Exists(PartPath))
            {
                File.Copy(PartPath, PreviousPath, overwrite: true);
                File.Delete(PartPath);
                if (File.Exists(Path))
                {
                    using (FileStream target = new FileStream(PreviousPath, FileMode.Append, FileAccess.Write))
                    using (FileStream rest = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        rest.CopyTo(target);
                    }
                }
            }
            else if (File.Exists(Path))
            {
                File.Copy(Path, PreviousPath, overwrite: true);
            }

            File.WriteAllText(Path, firstText, Encoding.UTF8);
            return Encoding.UTF8.GetPreamble().Length + Encoding.UTF8.GetByteCount(firstText);
        }

        /// <summary>
        /// Moves the full current file to the part file, replacing an older part. Throws when it
        /// cannot be moved (held open elsewhere); the current file is then untouched, but the
        /// older part is already deleted (as before this class existed).
        /// </summary>
        public void MoveToPart()
        {
            if (File.Exists(PartPath))
            {
                File.Delete(PartPath);
            }
            File.Move(Path, PartPath);
        }

        /// <summary>Writes a fresh current file holding <paramref name="lines"/>; returns its size in bytes, preamble included.</summary>
        public long StartFile(IList<string> lines)
        {
            File.WriteAllLines(Path, lines, Encoding.UTF8);
            long bytes = Encoding.UTF8.GetPreamble().Length;
            foreach (string line in lines)
            {
                bytes += Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;
            }
            return bytes;
        }

        /// <summary>Appends lines to the current file (created when missing).</summary>
        public void Append(IEnumerable<string> lines)
        {
            File.AppendAllLines(Path, lines, Encoding.UTF8);
        }
    }
}
