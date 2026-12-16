using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class LogRotationPolicyTests
    {
        [Fact]
        public void DefaultCap_IsTenMegabytes()
        {
            Assert.Equal(10L * 1024 * 1024, new LogRotationPolicy().CapBytes);
        }

        [Fact]
        public void BelowTheCap_NoRotation()
        {
            var policy = new LogRotationPolicy(1000);
            policy.StartedFile(100);
            policy.Added(500);
            Assert.False(policy.ShouldRotate(400));
        }

        [Fact]
        public void ExactlyAtTheCap_NoRotation_OneByteOver_Rotates()
        {
            var policy = new LogRotationPolicy(1000);
            policy.StartedFile(100);
            policy.Added(500);
            Assert.False(policy.ShouldRotate(400));
            Assert.True(policy.ShouldRotate(401));
        }

        [Fact]
        public void NewFile_StartsAtItsHeaderSize_AndRotatesAgainLater()
        {
            var policy = new LogRotationPolicy(1000);
            policy.StartedFile(100);
            policy.Added(850);
            Assert.True(policy.ShouldRotate(100));

            policy.StartedFile(120);

            Assert.Equal(120, policy.BytesInFile);
            Assert.False(policy.ShouldRotate(100));
            policy.Added(700);
            Assert.True(policy.ShouldRotate(200));
        }

        [Fact]
        public void FileWithOnlyItsHeader_NeverRotates_EvenForAnOversizedWrite()
        {
            var policy = new LogRotationPolicy(1000);
            policy.StartedFile(100);
            Assert.False(policy.ShouldRotate(5000));
        }

        [Fact]
        public void HeaderLargerThanTheCap_DoesNotRotateInALoop()
        {
            var policy = new LogRotationPolicy(50);
            policy.StartedFile(200);
            Assert.False(policy.ShouldRotate(10));
        }

        [Fact]
        public void PartPath_InsertsPart1BeforeTheExtension()
        {
            string part = LogRotationPolicy.PartPath(System.IO.Path.Combine("dir", "CoherentWarAI.log"));
            Assert.Equal(System.IO.Path.Combine("dir", "CoherentWarAI.part1.log"), part);
        }

        [Fact]
        public void PartPath_WithoutDirectory()
        {
            Assert.Equal("CoherentWarAI.part1.log", LogRotationPolicy.PartPath("CoherentWarAI.log"));
        }

        [Fact]
        public void NonPositiveCap_IsRejected()
        {
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new LogRotationPolicy(0));
        }

        [Fact]
        public void AfterAFailedRotation_TriesAgainOnlyAfterMoreBytesWereWritten()
        {
            var policy = new LogRotationPolicy(1000);
            policy.StartedFile(100);
            policy.Added(950);
            Assert.True(policy.ShouldRotate(100));

            policy.RotationFailed();
            Assert.False(policy.ShouldRotate(100));
            policy.Added(LogRotationPolicy.RetryAfterBytes - 1);
            Assert.False(policy.ShouldRotate(100));
            policy.Added(1);
            Assert.True(policy.ShouldRotate(100));
        }

        [Fact]
        public void AfterASuccessfulNewFile_ARetryBackoffIsGone()
        {
            var policy = new LogRotationPolicy(1000);
            policy.StartedFile(100);
            policy.Added(950);
            policy.RotationFailed();

            policy.StartedFile(100);
            policy.Added(950);
            Assert.True(policy.ShouldRotate(100));
        }
    }
}
