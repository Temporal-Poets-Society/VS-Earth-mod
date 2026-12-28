// Mountain ecology's sourced Holocene stratovolcano catalogue, embedded from data/holocene-cones-1.tsv; it never changes summit heights.
namespace EarthMap.Core
{
    public static class HoloceneCones
    {
        static int Row(double lat)=>System.Math.Clamp((int)System.Math.Floor(lat+90),0,179);
        public static Nearby Near(double lat)
        {
            int row=Row(lat);
            return new Nearby(System.Math.Max(0,row-1),System.Math.Min(179,row+1));
        }
        public readonly struct Nearby
        {
            readonly int first,last;
            internal Nearby(int first,int last){this.first=first;this.last=last;}
            public Enumerator GetEnumerator()=>new(first,last);
            public struct Enumerator
            {
                int row,index;readonly int last;
                internal Enumerator(int first,int last){row=first;this.last=last;index=0;Current=null;}
                public KnownSummits.Peak Current {get;private set;}
                public bool MoveNext()
                {
                    while(row<=last)
                    {if(index<rows[row].Length){Current=rows[row][index++];return true;}row++;index=0;}
                    return false;
                }
            }
        }
        static KnownSummits.Peak[][] BuildRows()
        {
            var lists=new System.Collections.Generic.List<KnownSummits.Peak>[180];
            for(int i=0;i<180;i++)lists[i]=new();
            foreach(var p in Peaks)lists[Row(p.Lat)].Add(p);
            var result=new KnownSummits.Peak[180][];for(int i=0;i<180;i++)result[i]=lists[i].ToArray();return result;
        }
        static KnownSummits.Peak[] ReadPeaks()
        {
            var table=TsvTable.Open("holocene-cones-1.tsv","name\tlat\tlon\theight");
            return table.Rows(f=>new KnownSummits.Peak(table.Name(f[0]),table.Number(f[1]),table.Number(f[2]),table.Number(f[3])));
        }
        public static readonly KnownSummits.Peak[] Peaks = ReadPeaks();
        static readonly KnownSummits.Peak[][] rows=BuildRows();
    }
}
