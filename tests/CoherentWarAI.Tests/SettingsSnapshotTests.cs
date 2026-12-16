using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CoherentWarAI.Logic;
using CoherentWarAI.Settings;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class SettingsSnapshotTests
    {
        private class Choice
        {
            public string SelectedValue { get; set; } = "H";
        }

        private class BasePage
        {
            public string FromBase { get; set; } = "hidden";
        }

        private sealed class Page : BasePage
        {
            public bool EnableThing { get; set; } = true;
            public float Gain { get; set; } = 0.05f;
            public int Count { get; set; } = 7;
            public string Name { get; set; } = "x";
            public Choice Key { get; set; } = new Choice();
            public Action Button { get; set; } = () => { };
            public string ReadOnly => "no";
            public double Wide = 1234.5;
            public readonly int Fixed = 3;
        }

        [Fact]
        public void Capture_ListsEveryDeclaredSettableMember_FieldsFirst_ThenPropertiesInDeclarationOrder()
        {
            List<KeyValuePair<string, string>> pairs = SettingsSnapshot.Capture(new Page());

            Assert.Equal(
                new[] { "Wide=1234.5", "EnableThing=True", "Gain=0.05", "Count=7", "Name=x", "Key=H" },
                SettingsSnapshot.Lines(pairs).ToArray());
        }

        [Fact]
        public void Capture_SkipsButtonsReadOnlyBaseClassAndStaticMembers()
        {
            string all = string.Join(" ", SettingsSnapshot.Lines(SettingsSnapshot.Capture(new Page())));
            Assert.DoesNotContain("Button", all);
            Assert.DoesNotContain("ReadOnly", all);
            Assert.DoesNotContain("FromBase", all);
            Assert.DoesNotContain("Fixed", all);
        }

        [Fact]
        public void Capture_FormatsInvariantEvenUnderAGermanCulture()
        {
            CultureInfo before = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Assert.Contains("Gain=0.05", SettingsSnapshot.Lines(SettingsSnapshot.Capture(new Page())));
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
            }
        }

        [Fact]
        public void Capture_Null_IsEmpty()
        {
            Assert.Empty(SettingsSnapshot.Capture(null));
        }

        [Fact]
        public void Changes_ReportsOnlyWhatDiffers()
        {
            var page = new Page();
            var before = SettingsSnapshot.Capture(page);
            page.Gain = 0.5f;
            page.EnableThing = false;

            List<string> changes = SettingsSnapshot.Changes(before, SettingsSnapshot.Capture(page));

            Assert.Equal(new[] { "EnableThing=False (was True)", "Gain=0.5 (was 0.05)" }, changes.ToArray());
        }

        [Fact]
        public void Changes_NothingChanged_IsEmpty()
        {
            var page = new Page();
            Assert.Empty(SettingsSnapshot.Changes(SettingsSnapshot.Capture(page), SettingsSnapshot.Capture(page)));
        }

        [Fact]
        public void Changes_AMemberMissingBefore_IsMarkedNew()
        {
            var before = new List<KeyValuePair<string, string>>();
            var after = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("Added", "1") };
            Assert.Equal(new[] { "Added=1 (new)" }, SettingsSnapshot.Changes(before, after).ToArray());
        }

        [Fact]
        public void PlainSettingsObject_ExposesEverySettingIncludingTheLogSwitch()
        {
            // The real settings object: a new setting must show up here without any edit.
            var names = SettingsSnapshot.Capture(new CoherentWarAISettings()).Select(pair => pair.Key).ToList();
            Assert.Contains("DetailedDecisionLog", names);
            Assert.Contains("EnableBorderDrill", names);
            Assert.Contains("WarSituationKey", names);
            Assert.True(names.Count > 80, "only " + names.Count + " settings found");
        }
    }
}
