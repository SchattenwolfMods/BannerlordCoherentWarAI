using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class PostureDefaultMigrationTests
    {
        [Theory]
        [InlineData("{\r\n  \"EnableLogging\": true,\r\n  \"EnableDefensivePosture\": true,\r\n  \"AggressiveShare\": 0.34\r\n}", true)]
        [InlineData("{\"EnableDefensivePosture\":true}", true)]
        [InlineData("{\"EnableDefensivePosture\": false, \"EnableLogging\": true}", false)]
        [InlineData("{\"EnableDefensivePosture\": true, \"EnableFixedRoles\": false}", false)]
        [InlineData("{\"EnableFixedRoles\": true}", false)]
        [InlineData("{\"EnableLogging\": true}", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void OnlyASavedOnWithoutTheNewKeyIsReset(string json, bool expected)
        {
            Assert.Equal(expected, PostureDefaultMigration.ResetsSavedOn(json));
        }

        [Fact]
        public void MigrateReplacesOnlyTheOldEntryAndOnlyOnce()
        {
            string saved = "{\r\n  \"EnableLogging\": true,\r\n  \"EnableDefensivePosture\": true,\r\n  \"AggressiveShare\": 0.5\r\n}";
            string migrated = PostureDefaultMigration.Migrate(saved);
            Assert.Equal("{\r\n  \"EnableLogging\": true,\r\n  \"EnableFixedRoles\": false,\r\n  \"AggressiveShare\": 0.5\r\n}", migrated);
            Assert.False(PostureDefaultMigration.ResetsSavedOn(migrated));
            Assert.Equal(migrated, PostureDefaultMigration.Migrate(migrated));
        }
    }
}
