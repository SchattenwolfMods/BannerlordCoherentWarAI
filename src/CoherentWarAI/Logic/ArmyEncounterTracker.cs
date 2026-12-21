using System;
using System.Collections.Generic;

namespace CoherentWarAI.Logic
{
    /// <summary>One army leader at one hourly sample (plain values, no engine types).</summary>
    public sealed class ArmyEncounterSample
    {
        public string Id;
        public string Kingdom;
        public float X;
        public float Y;
        public string ArmyType;
        public string Behavior;
        public int Men;

        /// <summary>Inside a fortification or at sea: vanilla's land scan for a fight does not reach it, so it starts no encounter.</summary>
        public bool Sheltered;
    }

    /// <summary>A finished (or run-end) episode of two hostile armies whose leaders came within the scan radius.</summary>
    public sealed class ArmyEncounter
    {
        public double StartHour;
        public double EndHour;
        public string IdA;
        public string KingdomA;
        public string TypeA;
        public string BehaviorA;
        public int MenA;
        public string IdB;
        public string KingdomB;
        public string TypeB;
        public string BehaviorB;
        public int MenB;
        public float MinDistance;
        public float Radius;
        /// <summary>Hours from start to the last sample inside the end threshold (separation) or to the end sample (army gone, peace, open).</summary>
        public double DurationHours;
        public bool Battle;
        /// <summary>"sep" (apart for the hysteresis time), "gone" (an army vanished), "peace" (no longer at war), "open" (run ended).</summary>
        public string End;
        public bool Open { get { return End == "open"; } }
    }

    /// <summary>
    /// Engine-free episode logic of the army-pass telemetry (T-0632, also for a mod log): an encounter starts when two army leaders of
    /// kingdoms at war come closer than the radius, and ends when they stay farther than 1.25 x radius for
    /// <see cref="HysteresisHours"/> hours, when an army is gone or the war ended, or when the run ends.
    /// </summary>
    public sealed class ArmyEncounterTracker
    {
        public const float EndFactor = 1.25f;
        public const double HysteresisHours = 12.0;

        private sealed class Open
        {
            public ArmyEncounter Ep;
            public double LastNearHour;
        }

        private readonly Dictionary<string, Open> _open = new Dictionary<string, Open>();
        private readonly Func<string, string, bool> _atWar;
        private readonly List<ArmyEncounter> _started = new List<ArmyEncounter>();

        /// <param name="atWar">True when two kingdom ids are at war with each other.</param>
        public ArmyEncounterTracker(Func<string, string, bool> atWar)
        {
            _atWar = atWar;
        }

        public int OpenCount { get { return _open.Count; } }

        /// <summary>Encounters that started in the last <see cref="Update"/> (replaced on every call). They are the live objects: start values, MinDistance = the distance at the start; Battle/End are not final.</summary>
        public IList<ArmyEncounter> Started { get { return _started; } }

        private static string Key(string a, string b)
        {
            return string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;
        }

        /// <summary>Marks a battle between a party of army a and a party of the opposite side of army b (order irrelevant). No effect without an open episode.</summary>
        public void MarkBattle(string idA, string idB)
        {
            Open o;
            if (idA != idB && _open.TryGetValue(Key(idA, idB), out o))
            {
                o.Ep.Battle = true;
            }
        }

        /// <summary>One hourly sample of all army leaders. Returns the episodes that ended at this hour.</summary>
        public List<ArmyEncounter> Update(double hour, IList<ArmyEncounterSample> samples, float radius)
        {
            var finished = new List<ArmyEncounter>();
            _started.Clear();
            var byId = new Dictionary<string, ArmyEncounterSample>();
            foreach (ArmyEncounterSample s in samples)
            {
                byId[s.Id] = s;
            }

            float endRadius = radius * EndFactor;
            for (int i = 0; i < samples.Count; i++)
            {
                for (int j = i + 1; j < samples.Count; j++)
                {
                    ArmyEncounterSample a = samples[i];
                    ArmyEncounterSample b = samples[j];
                    if (a.Id == b.Id || a.Kingdom == b.Kingdom || !_atWar(a.Kingdom, b.Kingdom))
                    {
                        continue;
                    }

                    float dx = a.X - b.X;
                    float dy = a.Y - b.Y;
                    float d = (float)Math.Sqrt(dx * dx + dy * dy);
                    string key = Key(a.Id, b.Id);
                    Open o;
                    if (!_open.TryGetValue(key, out o))
                    {
                        if (d < radius && !a.Sheltered && !b.Sheltered)
                        {
                            bool aFirst = string.CompareOrdinal(a.Id, b.Id) <= 0;
                            ArmyEncounterSample p = aFirst ? a : b;
                            ArmyEncounterSample q = aFirst ? b : a;
                            var started = new Open
                            {
                                LastNearHour = hour,
                                Ep = new ArmyEncounter
                                {
                                    StartHour = hour, EndHour = hour, Radius = radius, MinDistance = d,
                                    IdA = p.Id, KingdomA = p.Kingdom, TypeA = p.ArmyType, BehaviorA = p.Behavior, MenA = p.Men,
                                    IdB = q.Id, KingdomB = q.Kingdom, TypeB = q.ArmyType, BehaviorB = q.Behavior, MenB = q.Men,
                                }
                            };
                            _open[key] = started;
                            _started.Add(started.Ep);
                        }

                        continue;
                    }

                    if (d < o.Ep.MinDistance)
                    {
                        o.Ep.MinDistance = d;
                    }

                    if (d <= endRadius)
                    {
                        o.LastNearHour = hour;
                    }
                }
            }

            var keys = new List<string>(_open.Keys);
            foreach (string key in keys)
            {
                Open o = _open[key];
                ArmyEncounterSample a, b;
                bool alive = byId.TryGetValue(o.Ep.IdA, out a) && byId.TryGetValue(o.Ep.IdB, out b);
                if (!alive)
                {
                    Close(key, o, hour, hour, "gone", finished);
                }
                else if (!_atWar(o.Ep.KingdomA, o.Ep.KingdomB))
                {
                    Close(key, o, hour, hour, "peace", finished);
                }
                else if (hour - o.LastNearHour >= HysteresisHours)
                {
                    Close(key, o, hour, o.LastNearHour, "sep", finished);
                }
            }

            return finished;
        }

        /// <summary>Ends every open episode at the end of the run (End = "open").</summary>
        public List<ArmyEncounter> Flush(double hour)
        {
            var finished = new List<ArmyEncounter>();
            foreach (string key in new List<string>(_open.Keys))
            {
                Close(key, _open[key], hour, hour, "open", finished);
            }

            return finished;
        }

        private void Close(string key, Open o, double hour, double endHour, string end, List<ArmyEncounter> into)
        {
            o.Ep.EndHour = hour;
            o.Ep.DurationHours = endHour - o.Ep.StartHour;
            o.Ep.End = end;
            _open.Remove(key);
            into.Add(o.Ep);
        }
    }
}
