using System;
using System.Collections.Generic;

namespace CoherentWarAI.Diagnostics
{
    /// <summary>
    /// Decides whether a caught exception is the first of its cause, so a fault on
    /// an hourly AI path is reported once instead of hundreds of times an hour.
    ///
    /// A cause is the catch site plus the exception type plus the method that
    /// threw it - the message is left out because it often carries per-call data
    /// (a party or settlement name) that would make every occurrence look new.
    ///
    /// Engine-free so it is unit-tested. Its callers run on the main thread today
    /// (see CoherentGarrisonModel.EstimateActiveThreat); the lock only keeps the
    /// set itself consistent should that change - WarAiLog's buffer is not locked.
    /// </summary>
    public sealed class ErrorOnceGate
    {
        private readonly HashSet<string> _seen = new HashSet<string>(StringComparer.Ordinal);
        private readonly object _lock = new object();

        /// <summary>True the first time this cause is seen, false afterwards.</summary>
        public bool IsFirst(string site, Exception exception)
        {
            string key = CauseKey(site, exception);
            lock (_lock)
            {
                return _seen.Add(key);
            }
        }

        /// <summary>Forgets every cause, e.g. when a new campaign session starts.</summary>
        public void Reset()
        {
            lock (_lock)
            {
                _seen.Clear();
            }
        }

        public static string CauseKey(string site, Exception exception)
        {
            string type = exception?.GetType().FullName ?? "null";
            System.Reflection.MethodBase thrower = exception?.TargetSite;
            string origin = thrower == null
                ? "?"
                : (thrower.DeclaringType?.FullName ?? "?") + "." + thrower.Name;
            return (site ?? string.Empty) + "|" + type + "|" + origin;
        }
    }
}
