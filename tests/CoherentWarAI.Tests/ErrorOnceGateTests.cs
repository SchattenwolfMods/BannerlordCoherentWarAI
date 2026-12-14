using System;
using CoherentWarAI.Diagnostics;
using Xunit;

namespace CoherentWarAI.Tests
{
    /// <summary>
    /// The crash guard in the model overrides logs each fault cause once, not on
    /// every one of the hundreds of hourly calls that hit it.
    /// </summary>
    public class ErrorOnceGateTests
    {
        private static Exception Thrown(Action action)
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                return exception;
            }
            throw new InvalidOperationException("nothing thrown");
        }

        private static void FailWith(string message) => throw new NullReferenceException(message);

        private static void FailOtherwise() => throw new NullReferenceException("x");

        [Fact]
        public void SameCauseIsReportedOnce()
        {
            var gate = new ErrorOnceGate();
            Assert.True(gate.IsFirst("Garrison", Thrown(() => FailWith("Qasira"))));
            Assert.False(gate.IsFirst("Garrison", Thrown(() => FailWith("Qasira"))));
        }

        [Fact]
        public void MessageDoesNotMakeANewCause()
        {
            // Messages often name the party or settlement of the call.
            var gate = new ErrorOnceGate();
            Assert.True(gate.IsFirst("Garrison", Thrown(() => FailWith("Qasira"))));
            Assert.False(gate.IsFirst("Garrison", Thrown(() => FailWith("Husn Fulq"))));
        }

        [Fact]
        public void OtherSiteTypeOrThrowerIsANewCause()
        {
            var gate = new ErrorOnceGate();
            Assert.True(gate.IsFirst("Garrison", Thrown(() => FailWith("a"))));
            Assert.True(gate.IsFirst("TargetScore", Thrown(() => FailWith("a"))));
            Assert.True(gate.IsFirst("Garrison", Thrown(() => throw new InvalidOperationException("a"))));
            Assert.True(gate.IsFirst("Garrison", Thrown(FailOtherwise)));
        }

        [Fact]
        public void ResetReportsAgain()
        {
            var gate = new ErrorOnceGate();
            Exception exception = Thrown(() => FailWith("a"));
            Assert.True(gate.IsFirst("Garrison", exception));
            gate.Reset();
            Assert.True(gate.IsFirst("Garrison", exception));
        }

        [Fact]
        public void NullInputsDoNotThrow()
        {
            var gate = new ErrorOnceGate();
            Assert.True(gate.IsFirst(null, null));
            Assert.False(gate.IsFirst(null, null));
        }
    }
}
