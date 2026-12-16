using System;
using System.Text;
using CoherentWarAI.Diagnostics;
using CoherentWarAI.Logic;
using TaleWorlds.Library;

namespace CoherentWarAI.Settings
{
    /// <summary>
    /// Runs <see cref="PostureDefaultMigration"/> against the settings file MCM saved. MCM does not
    /// rewrite that file when it loads it, so the old key is still there on the first start.
    /// </summary>
    internal static class PostureDefaultMigrationStep
    {
        private static bool _pending;

        /// <summary>Call before the player can open the options: saving them there removes the old key.</summary>
        public static void Detect()
        {
            try
            {
                _pending = PostureDefaultMigration.ResetsSavedOn(Read());
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("PostureDefaultMigration.Detect", exception);
            }
        }

        /// <summary>
        /// Call once the log is open: writes the line and replaces the old entry in the file. Only
        /// that entry: saving the page through MCM would also store values a test run changed in
        /// memory. If the file cannot be written, the line comes again on the next start.
        /// </summary>
        public static void Report()
        {
            if (!_pending)
            {
                return;
            }

            _pending = false;
            try
            {
                // Switched back on in the options before the first campaign: nothing was reset.
                if (!CoherentWarAISettings.Current.EnableFixedRoles)
                {
                    WarAiLog.Write("Settings", PostureDefaultMigration.LogLine);
                }

                // Read again: the player may have saved the options since Detect.
                string saved = Read();
                if (PostureDefaultMigration.ResetsSavedOn(saved))
                {
                    // As bytes: SaveFileString adds a byte order mark, which MCM cannot parse.
                    SaveResult result = FileHelper.SaveFile(SavedFile(), new UTF8Encoding(false).GetBytes(PostureDefaultMigration.Migrate(saved)));
                    if (result != SaveResult.Success)
                    {
                        WarAiLog.Write("Settings", "the saved settings file could not be updated: " + result);
                    }
                }
            }
            catch (Exception exception)
            {
                WarAiLog.ErrorOnce("PostureDefaultMigration.Report", exception);
            }
        }

        private static string Read()
        {
            PlatformFilePath file = SavedFile();
            return FileHelper.FileExists(file) ? Encoding.UTF8.GetString(FileHelper.GetFileContent(file)) : null;
        }

        private static PlatformFilePath SavedFile()
        {
            return new PlatformFilePath(
                new PlatformDirectoryPath(PlatformFileType.User, "Configs\\ModSettings\\Global\\" + CoherentWarAIMcmSettings.SavedFolder),
                CoherentWarAIMcmSettings.SavedId + ".json");
        }
    }
}
