using System;
using System.Collections.Generic;

namespace CoherentWarAI.Logic
{
    /// <summary>
    /// Remembers the last value seen per key, so a log line that restates the same
    /// fact every day is written only when the fact changes: the first time a key is
    /// seen, and whenever its value differs from the previous one.
    ///
    /// Engine-free so it is unit-tested; keys and values are plain strings, never
    /// engine objects, so nothing here keeps a finished campaign alive.
    /// </summary>
    public sealed class ChangeGate
    {
        private readonly Dictionary<string, string> _last = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>True on first sight of <paramref name="key"/> or when <paramref name="value"/> differs from the last one.</summary>
        public bool Changed(string key, string value)
        {
            if (_last.TryGetValue(key, out string previous) && string.Equals(previous, value, StringComparison.Ordinal))
            {
                return false;
            }
            _last[key] = value;
            return true;
        }

        /// <summary>Drops one key, so its next value counts as new again.</summary>
        public void Forget(string key)
        {
            _last.Remove(key);
        }

        /// <summary>Drops every key.</summary>
        public void Clear()
        {
            _last.Clear();
        }
    }
}
