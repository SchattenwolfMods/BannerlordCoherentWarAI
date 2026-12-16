using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;

namespace CoherentWarAI.Diagnostics
{
    /// <summary>
    /// Writes a readable trace of what the mod decided and why, so behaviour seen
    /// in a campaign can be traced back to the numbers that produced it. On by
    /// default - the weights ship as conservative starting points, not tuned
    /// values, and tuning them blind is guesswork.
    ///
    /// Buffered: target scoring is called hundreds of times an hour, so nothing touches
    /// the disk until a flush.
    ///
    /// Threads: the campaign AI may score on a background thread, so everything the scoring
    /// path touches (the buffer, the counters and trackers behind <see cref="Gate"/>) is
    /// guarded by that one lock, held only for in-memory work. The file is written outside it,
    /// by one flusher at a time (<c>IoGate</c>); a flush that the buffer threshold triggers does
    /// not wait for a flush that is already running.
    /// </summary>
    public static class WarAiLog
    {
        private const int FlushThreshold = 400;

        /// <summary>The one lock for the buffer and every counter or tracker the scoring path can reach. In-memory work only.</summary>
        internal static readonly object Gate = new object();

        private static readonly object IoGate = new object();
        private static List<string> Buffer = new List<string>();
        private static readonly FactorMeans DayFactors = new FactorMeans();
        private static readonly List<string> DayNotes = new List<string>();
        private static readonly ErrorOnceGate ReportedErrors = new ErrorOnceGate();
        private static readonly ChangeGate ChangeGates = new ChangeGate();
        private static readonly LogDigest WeekDigest = new LogDigest();
        private static readonly DecisionTracker DecisionLog = new DecisionTracker();
        private static readonly DaySummary DayTally = new DaySummary();
        private static readonly LogRotationPolicy Rotation = new LogRotationPolicy();
        private static List<string> _header = new List<string>();
        private static int _continuations;
        private static readonly List<string> InitLines = new List<string>();
        private static string _path;
        private static bool _failed;

        /// <summary>Turn logging off entirely; enabled by default.</summary>
        public static bool Enabled { get; set; } = true;

        /// <summary>
        /// Per-decision detail for target scoring. Off by default even when logging
        /// is on: that path runs hundreds of times per game hour and would bury the
        /// interesting entries.
        /// </summary>
        public static bool VerboseScoring { get; set; }

        /// <summary>
        /// Diagnostics mode, the detailed log: every decision that is new or changed as its own
        /// line, repetitions only counted, a daily summary block and the daily section headings
        /// tools/Check-CommandLog.ps1 and tools/Compare-Ac25a.ps1 parse. On by default until the
        /// public release; off gives the compact log: outcomes, changes, weekly summaries and
        /// errors. May flip mid-campaign, in both directions.
        /// </summary>
        public static bool Diagnostics { get; set; } = true;

        /// <summary>
        /// Remembers the last value per key so a repeating fact is logged only when it
        /// changes. Cleared by <see cref="Start"/>. Use keys prefixed with the category.
        /// </summary>
        public static ChangeGate Changes => ChangeGates;

        /// <summary>
        /// What the compact log summarises weekly. Collect into it only when
        /// <see cref="Summarizing"/>, then <see cref="WriteDigest"/> writes it out.
        /// </summary>
        public static LogDigest Digest => WeekDigest;

        /// <summary>True in compact mode with logging on: the only time the digest collects.</summary>
        public static bool Summarizing => Enabled && !Diagnostics;

        /// <summary>
        /// What the detailed log tells apart: a decision that repeats unchanged is counted, one
        /// that is new or changed gets its line. Callers other than <see cref="IsNews"/> and
        /// <see cref="IsNewDecision"/> (which lock) stay on the main thread.
        /// </summary>
        public static DecisionTracker Decisions => DecisionLog;

        /// <summary>
        /// The counters of the daily summary block (detailed log only). Fed through
        /// <see cref="Count"/> and <see cref="Decided"/>, which cost nothing when the detailed
        /// log is off. Main thread only.
        /// </summary>
        public static DaySummary Day => DayTally;

        /// <summary>
        /// Whether a line that can repeat is worth writing: only when its value is new or
        /// changed since it was last written. The detailed log counts the repetitions for the
        /// daily summary. Keys are prefixed with the feature ("Focus:...", "Patrol.abort:...").
        /// </summary>
        public static bool IsNews(string key, string value)
        {
            lock (Gate)
            {
                if (!Diagnostics)
                {
                    return ChangeGates.Changed(key, value);
                }
                return DecisionLog.Observe(FeatureOf(key), key, value, null).IsNews;
            }
        }

        /// <summary>Makes the next value for <paramref name="key"/> count as news again (see <see cref="IsNews"/>).</summary>
        public static void Forget(string key)
        {
            lock (Gate)
            {
                ChangeGates.Forget(key);
                DecisionLog.Forget(FeatureOf(key), key);
            }
        }

        /// <summary>
        /// Makes the next decision for <paramref name="subject"/> of <paramref name="feature"/> count as
        /// new again (see <see cref="IsNewDecision"/>): call it when the thing the line was about ended.
        /// </summary>
        public static void ForgetDecision(string feature, string subject)
        {
            lock (Gate)
            {
                DecisionLog.Forget(feature, subject);
            }
        }

        /// <summary>
        /// Detailed log: records one decision of <paramref name="subject"/> and says whether it
        /// is new or changed, i.e. whether the caller should write its line. A repeat returns
        /// false and is only counted. <paramref name="decision"/> and <paramref name="reason"/>
        /// must not carry numbers that merely drift.
        /// </summary>
        public static bool IsNewDecision(string feature, string subject, string decision, string reason, out DecisionObservation seen)
        {
            lock (Gate)
            {
                seen = DecisionLog.Observe(feature, subject, decision, reason);
                return seen.IsNews;
            }
        }

        /// <summary>Adds to a counter of the daily summary; nothing unless the detailed log is on.</summary>
        public static void Count(string feature, string counter, long amount = 1)
        {
            if (Diagnostics && Enabled)
            {
                lock (Gate)
                {
                    DayTally.Add(feature, counter, amount);
                }
            }
        }

        /// <summary>Sets a level of the daily summary (not a tally); nothing unless the detailed log is on.</summary>
        public static void CountLevel(string feature, string counter, long value)
        {
            if (Diagnostics && Enabled)
            {
                lock (Gate)
                {
                    DayTally.Set(feature, counter, value);
                }
            }
        }

        /// <summary>Counts one decision of a feature in the daily summary, and whether it was new or changed.</summary>
        public static void Decided(string feature, bool changed)
        {
            if (Diagnostics && Enabled)
            {
                lock (Gate)
                {
                    DayTally.Decided(feature, changed);
                }
            }
        }

        /// <summary>Takes one more observation of a score factor into the day's means (detailed log only). Callers hold <see cref="Gate"/>.</summary>
        internal static void ObserveFactor(string factor, float value)
        {
            DayFactors.Add(factor, value);
        }

        /// <summary>Adds a ready line (<c>[Day]</c>) to the end of today's summary block. Callers hold <see cref="Gate"/>.</summary>
        internal static void NoteDay(string line)
        {
            DayNotes.Add(line);
        }

        private static string FeatureOf(string key)
        {
            int end = key.IndexOfAny(new[] { '.', ':' });
            return (end > 0 ? key.Substring(0, end) : key).ToLowerInvariant();
        }

        /// <summary>Full path of the log file, once known.</summary>
        public static string FilePath => _path;

        /// <summary>
        /// Readable in-game date. <c>CampaignTime.ToDays</c> counts from the calendar
        /// epoch, not from the campaign start, so it reads as a five-digit number
        /// that means nothing to a player looking at the log.
        /// </summary>
        public static string GameDate()
        {
            TaleWorlds.CampaignSystem.CampaignTime now = TaleWorlds.CampaignSystem.CampaignTime.Now;
            return string.Format("Year {0}, {1} {2}", now.GetYear, now.GetSeasonOfYear, now.GetDayOfSeason + 1);
        }

        /// <summary>
        /// A hero for a log line: the display name plus " [id=&lt;StringId&gt;]". Names are not
        /// unique, the id is what tools/Compare-Ac25a.ps1 links log lines to heroes by.
        /// </summary>
        public static string HeroRef(TaleWorlds.CampaignSystem.Hero hero)
        {
            return string.IsNullOrEmpty(hero.StringId) ? hero.Name.ToString() : hero.Name + " [id=" + hero.StringId + "]";
        }

        /// <summary>Starts a fresh log for this session.</summary>
        public static void Start()
        {
            // A previous campaign in this process must not leak its state into this log. Lines
            // that were written before the header (the main menu has no log yet) must not
            // reach the new file ahead of it either.
            lock (Gate)
            {
                ChangeGates.Clear();
                WeekDigest.Clear();
                DecisionLog.Clear();
                DayTally.Clear();
                DayFactors.Clear();
                DayNotes.Clear();
                Buffer = new List<string>();
                _header = new List<string>();
                _continuations = 0;
                InitLines.Clear();
            }

            if (!Enabled)
            {
                return;
            }

            // A failure in a previous session should not disable logging for the
            // rest of the process - whatever locked the file may well be gone.
            _failed = false;
            // Each session's log reports each fault cause once on its own.
            lock (Gate)
            {
                ReportedErrors.Reset();
            }

            try
            {
                string directory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "Mount and Blade II Bannerlord",
                    "CoherentWarAI");
                Directory.CreateDirectory(directory);

                _path = Path.Combine(directory, "CoherentWarAI.log");

                // Keep one previous run around; a fresh file per session keeps the
                // trace readable instead of growing without bound. A session that
                // outgrew the size cap left its older half in the part file: the previous
                // log is that half followed by the rest.
                string previous = Path.Combine(directory, "CoherentWarAI.previous.log");
                string part = LogRotationPolicy.PartPath(_path);
                if (File.Exists(part))
                {
                    File.Copy(part, previous, overwrite: true);
                    File.Delete(part);
                    if (File.Exists(_path))
                    {
                        using (FileStream target = new FileStream(previous, FileMode.Append, FileAccess.Write))
                        using (FileStream rest = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                        {
                            rest.CopyTo(target);
                        }
                    }
                }
                else if (File.Exists(_path))
                {
                    File.Copy(_path, previous, overwrite: true);
                }

                string first = "CoherentWarAI log - started " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + Environment.NewLine;
                File.WriteAllText(_path, first, Encoding.UTF8);
                Rotation.StartedFile(Encoding.UTF8.GetPreamble().Length + Encoding.UTF8.GetByteCount(first));
            }
            catch (Exception)
            {
                // Logging must never take the game down with it.
                _failed = true;
                _path = null;
            }
        }

        /// <summary>Records one line under a short category tag.</summary>
        public static void Write(string category, string message)
        {
            if (!Enabled || _failed || _path == null)
            {
                return;
            }

            string line = "[" + category + "] " + message;
            bool full;
            lock (Gate)
            {
                Buffer.Add(line);
                if (category == "Init")
                {
                    // Kept for a later log file: the check tools read the configuration from these lines.
                    InitLines.Add(line);
                    if (InitLines.Count > 6)
                    {
                        InitLines.RemoveAt(0);
                    }
                }
                full = Buffer.Count >= FlushThreshold;
            }

            // Growth is bounded here: the buffer is written out as soon as it reaches the
            // threshold (a flush already running takes it with the next write), and a failed
            // write disables logging outright rather than letting lines accumulate.
            if (full)
            {
                FlushCore(false);
            }
        }

        /// <summary>A line only the detailed (diagnostics) log carries.</summary>
        public static void WriteDetail(string category, string message)
        {
            if (Diagnostics)
            {
                Write(category, message);
            }
        }

        /// <summary>
        /// A line both logs carry, but about something that happens at any time of day. The
        /// compact log has no daily headings to date it, so it gets the date as a prefix;
        /// the detailed log is unchanged.
        /// </summary>
        public static void WriteEvent(string category, string message)
        {
            if (!Enabled || _failed || _path == null)
            {
                return;
            }
            Write(category, Diagnostics ? message : GameDate() + ": " + message);
        }

        /// <summary>
        /// Writes the weekly summary collected in <see cref="Digest"/> under a
        /// "week in review" heading and clears it. Nothing is written in diagnostics mode
        /// (the detailed lines carry it all) or when nothing was collected.
        /// </summary>
        public static void WriteDigest()
        {
            if (Diagnostics || !Enabled || WeekDigest.IsEmpty)
            {
                // Entries left over from before a switch to diagnostics are stale by now.
                WeekDigest.Clear();
                return;
            }

            string date;
            try
            {
                date = GameDate();
            }
            catch (Exception)
            {
                // At the end of a session the campaign may already be gone.
                date = "end of session";
            }

            Section(date + " - week in review");
            foreach (string line in WeekDigest.Lines())
            {
                Write("Week", line);
            }
            WeekDigest.Clear();
        }

        /// <summary>
        /// Writes the session header (version, commit, game version, every setting) right
        /// after <see cref="Start"/> and keeps it: a part that follows a rotation starts with
        /// the same header. <paramref name="lines"/> are complete log lines.
        /// </summary>
        public static void WriteSessionHeader(IList<string> lines)
        {
            if (!Enabled || _failed || _path == null)
            {
                return;
            }
            lock (Gate)
            {
                _header = new List<string>(lines);
                Buffer.AddRange(_header);
            }
        }

        /// <summary>Replaces the header a later part starts with, after a setting changed. Writes nothing itself.</summary>
        public static void UpdateSessionHeader(IList<string> lines)
        {
            if (Enabled && !_failed && _path != null)
            {
                lock (Gate)
                {
                    _header = new List<string>(lines);
                }
            }
        }

        /// <summary>
        /// One <c>[UI]</c> line for something the player did in the mod's windows or its options
        /// page: opening, closing (with the way), a click or a toggle. Detailed log only; never throws.
        /// </summary>
        public static void Ui(string window, string what)
        {
            if (!Diagnostics || !Enabled || _failed || _path == null)
            {
                return;
            }

            string date;
            try
            {
                date = GameDate();
            }
            catch (Exception)
            {
                // Outside a running campaign (the options page from the main menu) there is no date.
                date = "no campaign";
            }
            Write("UI", date + ": " + window + ": " + what);
        }

        /// <summary>
        /// Opens today's summary section; the counters follow in <see cref="EndDaySummary"/>.
        /// Detailed log only. <paramref name="partial"/> marks the block written when the game
        /// ends, which covers only the part of the day since the last full one.
        /// </summary>
        public static void BeginDaySummary(bool partial = false)
        {
            if (Diagnostics)
            {
                string date;
                try
                {
                    date = GameDate();
                }
                catch (Exception)
                {
                    // At the end of a session the campaign may already be gone.
                    date = "end of session";
                }
                Section(date + " - day summary" + (partial ? " (partial, the game ended)" : string.Empty));
            }
        }

        /// <summary>
        /// Writes one line per switched-on feature (decisions, how many were new or changed, the
        /// most telling results; "0 today" when it did nothing), the means of the score factors
        /// and the per-realm baselines, and starts the next day's counters. Without the detailed
        /// log it only drops what was collected.
        /// </summary>
        public static void EndDaySummary()
        {
            List<string> lines = null;
            lock (Gate)
            {
                List<DecisionTally> tallies = DecisionLog.TakeDayTally();
                if (Diagnostics && Enabled && !_failed && _path != null)
                {
                    CoherentWarAISettings settings = CoherentWarAISettings.Current;
                    lines = DayTally.Lines(DayFeatures.All, feature => DayFeatures.IsOn(settings, feature), tallies);
                    lines.Add(DayFactors.Line());
                    lines.AddRange(DayNotes);
                }
                DayTally.Clear();
                DayFactors.Clear();
                DayNotes.Clear();
            }

            if (lines != null)
            {
                foreach (string line in lines)
                {
                    Write("Day", line);
                }
            }
        }

        /// <summary>
        /// Records a caught exception as one <c>[Error]</c> line, once per cause and
        /// session (see <see cref="ErrorOnceGate"/>), and writes it out at once so it
        /// survives a crash that follows. Used where the mod falls back to the
        /// previous model's answer instead of letting an exception reach the game.
        /// With logging switched off the line goes to the game's own log instead, so a
        /// feature silently falling back is never invisible.
        /// </summary>
        public static void ErrorOnce(string site, Exception exception)
        {
            bool first;
            lock (Gate)
            {
                first = ReportedErrors.IsFirst(site, exception);
            }
            if (!first)
            {
                return;
            }

            // One line: the stack frames are joined so the log stays grep-able by tag.
            string detail = exception == null
                ? "(no exception)"
                : exception.ToString().Replace("\r\n", " | ").Replace("\n", " | ");
            string message = site + " failed; using the previous model's result. " + detail;
            if (!Enabled || _failed || _path == null)
            {
                TaleWorlds.Library.Debug.Print("[CoherentWarAI] [Error] " + message);
                return;
            }
            Write("Error", message);
            Flush();
        }

        /// <summary>Writes a blank-line separated heading, e.g. for a new day.</summary>
        public static void Section(string heading)
        {
            if (!Enabled || _failed || _path == null)
            {
                return;
            }
            lock (Gate)
            {
                Buffer.Add(string.Empty);
                Buffer.Add("=== " + heading + " ===");
            }
        }

        /// <summary>A heading only the detailed (diagnostics) log carries.</summary>
        public static void SectionDetail(string heading)
        {
            if (Diagnostics)
            {
                Section(heading);
            }
        }

        /// <summary>
        /// Pushes buffered lines to disk. When they would take the file past the size cap, the
        /// file first becomes the part file and a new one starts with the session header; when
        /// that move fails (a tail tool holds the file open) the lines are appended to the
        /// current file and the move is tried again after a megabyte more.
        /// </summary>
        public static void Flush()
        {
            FlushCore(true);
        }

        private static void FlushCore(bool wait)
        {
            if (_failed || _path == null)
            {
                return;
            }

            if (wait)
            {
                Monitor.Enter(IoGate);
            }
            else if (!Monitor.TryEnter(IoGate))
            {
                return;
            }

            try
            {
                // Swapped, not copied: scoring threads go on adding to a fresh list while this one is written.
                List<string> lines;
                lock (Gate)
                {
                    if (Buffer.Count == 0)
                    {
                        return;
                    }
                    lines = Buffer;
                    Buffer = new List<string>();
                }

                try
                {
                    long pending = 0;
                    foreach (string line in lines)
                    {
                        pending += Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;
                    }

                    if (Rotation.ShouldRotate(pending))
                    {
                        try
                        {
                            Rotate();
                        }
                        catch (Exception exception)
                        {
                            // Keep appending to the current file: the log must not go silent for the rest of the session.
                            Rotation.RotationFailed();
                            ReportRotationFailure(exception);
                        }
                    }

                    File.AppendAllLines(_path, lines, Encoding.UTF8);
                    Rotation.Added(pending);
                }
                catch (Exception)
                {
                    _failed = true;
                }
            }
            finally
            {
                Monitor.Exit(IoGate);
            }
        }

        private static void ReportRotationFailure(Exception exception)
        {
            try
            {
                TaleWorlds.Library.Debug.Print("[CoherentWarAI] log rotation failed, appending to the current file and trying again later: " + exception.Message);
            }
            catch (Exception)
            {
                // Reporting the failure must not become one.
            }
        }

        /// <summary>
        /// Moves the full file to the part file (replacing an older part, so the newest one to
        /// two caps' worth of lines survive) and starts a fresh file with the session header.
        /// Every repeating decision is announced once more, so each file reads on its own.
        /// Throws when the full file cannot be moved; nothing is changed then.
        /// </summary>
        private static void Rotate()
        {
            string part = LogRotationPolicy.PartPath(_path);
            List<string> header;
            List<string> init;
            int fileNumber;
            lock (Gate)
            {
                header = new List<string>(_header);
                init = new List<string>(InitLines);
                fileNumber = _continuations + 2;
            }

            if (File.Exists(part))
            {
                File.Delete(part);
            }
            File.Move(_path, part);

            lock (Gate)
            {
                _continuations++;
                DecisionLog.ForgetAll();
            }

            List<string> lines = new List<string>
            {
                "CoherentWarAI log - continued " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                "[Session] log file " + fileNumber + ": the size cap of " + (Rotation.CapBytes / (1024 * 1024))
                    + " MB was reached, the file before this one is " + Path.GetFileName(part) + " (older ones are gone)"
            };
            lines.AddRange(header);
            lines.AddRange(init);

            long bytes = 0;
            try
            {
                File.WriteAllLines(_path, lines, Encoding.UTF8);
                bytes = Encoding.UTF8.GetPreamble().Length;
                foreach (string line in lines)
                {
                    bytes += Encoding.UTF8.GetByteCount(line) + Environment.NewLine.Length;
                }
            }
            catch (Exception exception)
            {
                // The append that follows creates the file; it then lacks the header only.
                ReportRotationFailure(exception);
            }
            Rotation.StartedFile(bytes);
        }
    }
}
