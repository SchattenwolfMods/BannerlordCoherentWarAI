using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    /// <summary>
    /// The log's file operations against a real temp folder: the size-cap rotation and the
    /// previous-session handover. <see cref="Writer"/> repeats the flush sequence of WarAiLog
    /// (policy decides, file set acts, failed move keeps appending) with a small cap.
    /// </summary>
    public sealed class LogFileSetTests : IDisposable
    {
        private const string Header = "HEADER session";
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "cw-logfileset-" + Guid.NewGuid().ToString("N"));
        private string LogPath => Path.Combine(_folder, "CoherentWarAI.log");

        public void Dispose()
        {
            if (Directory.Exists(_folder))
            {
                Directory.Delete(_folder, true);
            }
        }

        private sealed class Writer
        {
            public Writer(string path, long cap)
            {
                Files = new LogFileSet(path);
                Policy = new LogRotationPolicy(cap);
                Policy.StartedFile(Files.StartSession(Header + Environment.NewLine));
            }

            public LogFileSet Files { get; }
            public LogRotationPolicy Policy { get; }
            public int Rotations { get; private set; }

            public void Flush(params string[] lines)
            {
                long pending = lines.Sum(l => (long)System.Text.Encoding.UTF8.GetByteCount(l) + Environment.NewLine.Length);
                if (Policy.ShouldRotate(pending))
                {
                    try
                    {
                        Files.MoveToPart();
                        var fresh = new List<string> { "continued", Header };
                        Policy.StartedFile(Files.StartFile(fresh));
                        Rotations++;
                    }
                    catch (IOException)
                    {
                        Policy.RotationFailed();
                    }
                }
                Files.Append(lines);
                Policy.Added(pending);
            }
        }

        private static string[] Lines(string path) => File.ReadAllLines(path);

        [Fact]
        public void PastTheCap_PartHoldsTheOldLines_NewFileStartsWithHeader_NothingLost()
        {
            var writer = new Writer(LogPath, 200);
            var all = new List<string>();
            for (int i = 0; i < 8; i++)
            {
                string line = "line-" + i.ToString("D2") + "-xxxxxxxxxxxxxxxxxxxx";
                all.Add(line);
                writer.Flush(line);
            }

            Assert.Equal(1, writer.Rotations);
            string[] part = Lines(writer.Files.PartPath);
            string[] current = Lines(LogPath);
            Assert.Equal(Header, part[0]);
            Assert.Equal("continued", current[0]);
            Assert.Equal(Header, current[1]);
            string[] joined = part.Skip(1).Concat(current.Skip(2)).ToArray();
            Assert.Equal(all, joined.ToList());
        }

        [Fact]
        public void SecondRotation_KeepsTheNewestTwo()
        {
            var writer = new Writer(LogPath, 150);
            for (int i = 0; i < 40; i++)
            {
                writer.Flush("line-" + i.ToString("D2") + "-xxxxxxxxxxxxxxxxxxxx");
            }

            Assert.True(writer.Rotations >= 2);
            string[] part = Lines(writer.Files.PartPath);
            string[] current = Lines(LogPath);
            Assert.DoesNotContain("line-00-xxxxxxxxxxxxxxxxxxxx", part);
            string newest = current.Last();
            Assert.Equal("line-39-xxxxxxxxxxxxxxxxxxxx", newest);
            // The part file ends right before the current file begins: no gap, no overlap.
            int lastInPart = int.Parse(part.Last().Substring(5, 2));
            int firstInCurrent = int.Parse(current.Skip(2).First().Substring(5, 2));
            Assert.Equal(lastInPart + 1, firstInCurrent);
            Assert.False(File.Exists(writer.Files.PartPath + ".bak"));
            Assert.Equal(2, Directory.GetFiles(_folder).Length);
        }

        [Fact]
        public void NewSession_TurnsPartAndCurrentIntoPrevious_InOrder_AndStartsFresh()
        {
            var writer = new Writer(LogPath, 150);
            for (int i = 0; i < 15; i++)
            {
                writer.Flush("old-" + i.ToString("D2") + "-xxxxxxxxxxxxxxxxxxxx");
            }
            Assert.True(File.Exists(writer.Files.PartPath));
            string[] before = Lines(writer.Files.PartPath).Concat(Lines(LogPath)).ToArray();

            var next = new LogFileSet(LogPath);
            long bytes = next.StartSession("NEW started" + Environment.NewLine);

            // The second file's own BOM stays inside the joined previous log (a stray U+FEFF before "continued").
            Assert.Equal(before, Lines(next.PreviousPath).Select(l => l.TrimStart('\uFEFF')).ToArray());
            Assert.False(File.Exists(next.PartPath));
            Assert.Equal(new[] { "NEW started" }, Lines(LogPath));
            Assert.Equal(new FileInfo(LogPath).Length, bytes);
        }

        [Fact]
        public void NewSession_WithoutPart_CopiesTheCurrentFile()
        {
            var first = new LogFileSet(LogPath);
            first.StartSession("one" + Environment.NewLine);
            first.Append(new[] { "two" });

            var second = new LogFileSet(LogPath);
            second.StartSession("three" + Environment.NewLine);

            Assert.Equal(new[] { "one", "two" }, Lines(second.PreviousPath));
            Assert.Equal(new[] { "three" }, Lines(LogPath));
        }

        [Fact]
        public void NewSession_InAMissingFolder_CreatesItAndLeavesNoPrevious()
        {
            Assert.False(Directory.Exists(_folder));
            var files = new LogFileSet(LogPath);
            files.StartSession("first" + Environment.NewLine);

            Assert.Equal(new[] { "first" }, Lines(LogPath));
            Assert.False(File.Exists(files.PreviousPath));
        }

        [Fact]
        public void NewSession_PartWithoutCurrentFile_PreviousIsThePart()
        {
            Directory.CreateDirectory(_folder);
            var files = new LogFileSet(LogPath);
            File.WriteAllLines(files.PartPath, new[] { "only-part" });

            files.StartSession("fresh" + Environment.NewLine);

            Assert.Equal(new[] { "only-part" }, Lines(files.PreviousPath));
            Assert.False(File.Exists(files.PartPath));
        }

        [Fact]
        public void NewSession_ReplacesAnOlderPrevious()
        {
            Directory.CreateDirectory(_folder);
            var files = new LogFileSet(LogPath);
            File.WriteAllLines(files.PreviousPath, new[] { "ancient", "ancient2", "ancient3" });
            File.WriteAllLines(LogPath, new[] { "last" });

            files.StartSession("fresh" + Environment.NewLine);

            Assert.Equal(new[] { "last" }, Lines(files.PreviousPath));
        }

        [Fact]
        public void HeldOpenWithoutDeleteShare_MoveFails_NextAppendStillLands()
        {
            if (!OperatingSystem.IsWindows())
            {
                return; // other systems let a move succeed on an open file
            }

            var writer = new Writer(LogPath, 150);
            writer.Flush("line-00-xxxxxxxxxxxxxxxxxxxx");
            writer.Flush("line-01-xxxxxxxxxxxxxxxxxxxx");

            using (new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                writer.Flush("line-02-xxxxxxxxxxxxxxxxxxxx");
                writer.Flush("line-03-xxxxxxxxxxxxxxxxxxxx");
                Assert.Equal(0, writer.Rotations);
                Assert.False(File.Exists(writer.Files.PartPath));
                Assert.Contains("line-03-xxxxxxxxxxxxxxxxxxxx", Lines(LogPath));
            }
            Assert.Contains("line-00-xxxxxxxxxxxxxxxxxxxx", Lines(LogPath));
        }

        [Fact]
        public void MoveToPart_WhenTheFileIsHeld_ThrowsAndLeavesBothFilesUntouched()
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }

            var files = new LogFileSet(LogPath);
            files.StartSession("x" + Environment.NewLine);
            File.WriteAllLines(files.PartPath, new[] { "older part" });

            using (new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                Assert.ThrowsAny<IOException>(() => files.MoveToPart());
            }
            Assert.Equal(new[] { "x" }, Lines(LogPath));
            Assert.Equal(new[] { "older part" }, Lines(files.PartPath));
        }
    }
}
