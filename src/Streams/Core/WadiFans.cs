using System;
using System.Collections.Generic;
namespace EarthMap.Core
{
    /// <summary>Small dry sediment fans where ephemeral drainage ends in land. Immutable after construction.</summary>
    public sealed class WadiFans
    {
        public sealed class Fan { public double X,Z,Dx,Dz,Length,Width; public int Top; }
        readonly Dictionary<(int,int),List<Fan>> grid=new();
        public readonly List<Fan> Sites=new();
        const int Cell=64;
        // Ends are sorted by 6-degree tiles (60 a row); the lapse is ClimateSampler.LapsePerMetre's (not referenced here).
        const int SortTileDegrees=6,SortTilesPerRow=60;
        const double LapsePerMetre=.0065;
        // Arid river rules 1: a fan 2 half widths wide (6..40), 3 widths long, a block below the river's water, from a last
        // piece of at least .1 block.
        const int FanHalfWidths=2,FanMinWidth=6,FanMaxWidth=40,FanLengthWidths=3,FanTopBelow=1;
        const double MinLastPiece=.1;
        // A fan runs from a length upstream to a quarter beyond the end, widening from .2 to 1 of its width, within 4 blocks
        // of its top; it fades in over the first .2 and out over the last .2; a column over .1 of it is a dry river.
        const double FanAhead=.25,FanSpan=1.25,FanWidthStart=.2,FanWidthGrowth=.8,FanFadeIn=.2,FanFadeOutFrom=.8,FanFadeOut=.2,DryRiverWeight=.1;
        const int FanReach=4;
        public WadiFans(EarthData data, EarthGeometry geo, RiverNetwork rivers, double[] wetSourceFlow, Func<double, int> riverWaterTop)
        {
            if(rivers?.Reaches==null||wetSourceFlow==null)return;
            var ends=new List<int>();
            for(int i=0;i<rivers.Reaches.Count;i++){var r=rivers.Reaches[i];if(r.Next<0&&rivers.Kept(i)&&r.Lat.Length>=2)ends.Add(i);}
            int Tile(int i){var r=rivers.Reaches[i];int last=r.Lat.Length-1;return (int)Math.Floor((90-r.Lat[last])/SortTileDegrees)*SortTilesPerRow+(int)Math.Floor((r.Lon[last]+180)/SortTileDegrees);}
            ends.Sort((a,b)=>{int ta=Tile(a),tb=Tile(b);return ta!=tb?ta.CompareTo(tb):a.CompareTo(b);});
            var climate=new Dictionary<int,EarthData.ClimateSample>(ends.Count);
            foreach(int i in ends){var r=rivers.Reaches[i];int last=r.Lat.Length-1;climate[i]=data.SampleClimate(r.Lat[last],r.Lon[last]);}
            for(int i=0;i<rivers.Reaches.Count;i++)
            {
                var r=rivers.Reaches[i];if(r.Next>=0||!rivers.Kept(i)||r.Lat.Length<2)continue;
                int last=r.Lat.Length-1;var cs=climate[i];
                if(!AridHydrology.Dry(cs.Rain,cs.TWarm-LapsePerMetre*r.Level[last],r.Q,wetSourceFlow[i]))continue;
                var terrain=data.SampleTerrain(r.Lat[last],r.Lon[last]);if(terrain.Lake>0||terrain.Ocean>0)continue;
                geo.FromGeo(r.Lat[last],r.Lon[last],out double x,out double z);
                geo.FromGeo(r.Lat[last-1],r.Lon[last-1],out double px,out double pz);
                double dx=x-px,dz=z-pz,len=Math.Sqrt(dx*dx+dz*dz);if(len<MinLastPiece)continue;
                double width=Math.Clamp(rivers.HalfWidth(r.Q)*FanHalfWidths,FanMinWidth,FanMaxWidth),length=width*FanLengthWidths;
                var fan=new Fan{X=x,Z=z,Dx=dx/len,Dz=dz/len,Length=length,Width=width,Top=riverWaterTop(r.Level[last])-FanTopBelow};
                Add(fan);
            }
        }
        void Add(Fan f)
        {
            Sites.Add(f);
            double radius=f.Length+f.Width;
            for(int rz=(int)Math.Floor((f.Z-radius)/Cell);rz<=(int)Math.Floor((f.Z+radius)/Cell);rz++)
            for(int rx=(int)Math.Floor((f.X-radius)/Cell);rx<=(int)Math.Floor((f.X+radius)/Cell);rx++)
            {if(!grid.TryGetValue((rx,rz),out var list))grid[(rx,rz)]=list=new();list.Add(f);}
        }
        internal void Write(System.IO.BinaryWriter w)
        {
            w.Write(Sites.Count);
            foreach(var f in Sites){w.Write(f.X);w.Write(f.Z);w.Write(f.Dx);w.Write(f.Dz);w.Write(f.Length);w.Write(f.Width);w.Write(f.Top);}
        }
        /// <summary>The fans <see cref="Write"/> wrote.</summary>
        internal WadiFans(System.IO.BinaryReader r)
        {
            for(int n=r.ReadInt32();n>0;n--)
                Add(new Fan{X=r.ReadDouble(),Z=r.ReadDouble(),Dx=r.ReadDouble(),Dz=r.ReadDouble(),Length=r.ReadDouble(),Width=r.ReadDouble(),Top=r.ReadInt32()});
        }
        public void Apply(double x,double z,ref TerrainModel.Column c)
        {
            if(c.Gutter||c.Water!=0||c.IceBottom<=c.Top||!grid.TryGetValue(((int)Math.Floor(x/Cell),(int)Math.Floor(z/Cell)),out var fans))return;
            foreach(var f in fans)
            {
                double dx=x-f.X,dz=z-f.Z,along=dx*f.Dx+dz*f.Dz,across=Math.Abs(dx*f.Dz-dz*f.Dx);
                if(along>f.Length*FanAhead||along< -f.Length)continue;
                double t=(along+f.Length)/(FanSpan*f.Length),width=f.Width*(FanWidthStart+FanWidthGrowth*t);
                if(across>=width||Math.Abs(c.Top-f.Top)>FanReach)continue;
                double weight=(1-Geo.SmoothStep(across/width))*Geo.SmoothStep(t/FanFadeIn)*(1-Geo.SmoothStep((t-FanFadeOutFrom)/FanFadeOut));
                c.Top=(int)Math.Round(c.Top+(Math.Min(c.Top,f.Top)-c.Top)*weight);
                if(weight>DryRiverWeight){c.DryRiver=true;c.Beach=false;}
            }
        }
    }
}
