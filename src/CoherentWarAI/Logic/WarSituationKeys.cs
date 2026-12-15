namespace CoherentWarAI.Logic
{
    /// <summary>
    /// The keys the MCM page offers for the war situation window, as <c>InputKey</c> names
    /// (engine-free: the names are parsed into the engine enum where the key is polled).
    /// Only letters the vanilla campaign map does not bind (checked against the v1.5.7 map
    /// and panel key categories); the first entry opens the window by no key.
    /// </summary>
    public static class WarSituationKeys
    {
        public const string None = "Unbound";
        public const string Default = "H";

        public static readonly string[] Choices = { None, "H", "F", "M", "O", "X", "Y", "Z" };
    }
}
