namespace VolcanoTests
{
    /// <summary>
    /// (SU-0013 Vo, target.md 16.4, 16.6) The values Vo is held to, recorded from the base's compiled-in arrays and code
    /// (Earth 2baaa2dc, baseline/su-0013-6) by <c>VolcanoTests --record</c>. Protected (tests/VolcanoTests/**): a change is a
    /// signed commit of its own, with the old and new values and the reason. The catalogues' rows, one per line, are in
    /// pinned/catalogue-rows.txt.
    /// </summary>
    static class Pinned
    {
        public const string BaseCommit = "2baaa2dc";
        public const int PeaksRows = 712;
        public const string PeaksSha = "919bd33ff1afaae30e2b45e9df48b2693dc7987a6010ffb0b945e95f8210f203";
        public const int LakesRows = 8;
        public const string LakesSha = "94cac944b7735cac2b617c93c5b60f919d1f12530a1e6edeabb982441a23bbd9";
        public const string PlansSha = "c64efb6f07bc33ceea29b8f3f5ecb9e59eaf7a1c7dc0dc5a4734e6a15e96625d";
        public const long PlansValues = 38888599;
    }
}
