namespace EarthMap
{
    internal interface IBoundTable
    {
        void Apply();
        bool On { get; }
        string StillInPlace();
        void Release();
    }
}
