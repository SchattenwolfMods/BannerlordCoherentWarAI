using CoherentWarAI.Logic;
using Xunit;

namespace CoherentWarAI.Tests
{
    public class ChangeGateTests
    {
        [Fact]
        public void FirstSight_IsAChange()
        {
            var gate = new ChangeGate();
            Assert.True(gate.Changed("realm", "enemy A"));
        }

        [Fact]
        public void SameValue_IsNotAChange()
        {
            var gate = new ChangeGate();
            gate.Changed("realm", "enemy A");
            Assert.False(gate.Changed("realm", "enemy A"));
            Assert.False(gate.Changed("realm", "enemy A"));
        }

        [Fact]
        public void DifferentValue_IsAChange_AndBecomesTheNewBaseline()
        {
            var gate = new ChangeGate();
            gate.Changed("realm", "enemy A");
            Assert.True(gate.Changed("realm", "enemy B"));
            Assert.False(gate.Changed("realm", "enemy B"));
            Assert.True(gate.Changed("realm", "enemy A"));
        }

        [Fact]
        public void Keys_AreIndependent()
        {
            var gate = new ChangeGate();
            gate.Changed("one", "x");
            Assert.True(gate.Changed("two", "x"));
        }

        [Fact]
        public void Forget_MakesTheNextValueNewAgain_ForThatKeyOnly()
        {
            var gate = new ChangeGate();
            gate.Changed("one", "x");
            gate.Changed("two", "x");
            gate.Forget("one");
            Assert.True(gate.Changed("one", "x"));
            Assert.False(gate.Changed("two", "x"));
        }

        [Fact]
        public void Forget_OfUnknownKey_IsHarmless()
        {
            var gate = new ChangeGate();
            gate.Forget("never seen");
            Assert.True(gate.Changed("never seen", "x"));
        }

        [Fact]
        public void Clear_ForgetsEveryKey()
        {
            var gate = new ChangeGate();
            gate.Changed("one", "x");
            gate.Changed("two", "y");
            gate.Clear();
            Assert.True(gate.Changed("one", "x"));
            Assert.True(gate.Changed("two", "y"));
        }

        [Fact]
        public void Comparison_IsCaseSensitive()
        {
            var gate = new ChangeGate();
            gate.Changed("k", "abc");
            Assert.True(gate.Changed("k", "ABC"));
        }
    }
}
