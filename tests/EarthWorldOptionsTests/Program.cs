using EarthMap;
using EarthMap.Core;
using ProtoBuf;
using System.Text.Json;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Common;

int checks=0;
void Check(bool ok,string message){checks++;if(!ok)throw new Exception(message);}
string root=Path.GetFullPath(args.Length>0?args[0]:".");
// Repository inputs are required even when this machine has no optional data store.
foreach(string file in new[]{Path.Combine(root,"earthdata",StreamHeads.FileName),Path.Combine(root,"tests","EarthWorldOptionsTests","new-world-params.txt")})
    if(!File.Exists(file) && !(file.EndsWith("new-world-params.txt") && Environment.GetEnvironmentVariable("EARTH_PARAMS_GOLDEN")=="write")){
        Console.WriteLine("FAIL required repository input is missing: "+file);return 1;
    }
var cfg=new EarthMapConfig();
// (EA-0089 C) a new world's params from the tab and earth.json, as WorldParamsBuilder makes them
EarthParams Freeze(ITreeAttribute wc,EarthMapConfig c,EarthData d=null,int height=384)=>ParamsBuilderChecks.NewParams(wc,c,d,height);
EarthParams RoundTrip(EarthParams p){using var s=new MemoryStream();Serializer.Serialize(s,p);s.Position=0;return Serializer.Deserialize<EarthParams>(s);}
foreach(string style in new[]{"surviveandbuild","exploration","wildernesssurvival","homosapiens","creativebuilding","earthmap","",null})
    Check(!WorldOptions.CreatesEarth(true,"standard",style,true),"Foreign/missing style must stay vanilla: "+style);
Check(WorldOptions.CreatesEarth(true,"standard","earth",true),"Earth style creates Earth");
Check(!WorldOptions.CreatesEarth(false,"standard","earth",true),"Adding mod to an existing world never creates Earth");
Check(!WorldOptions.CreatesEarth(true,"superflat","earth",true),"Superflat remains vanilla");
Check(!WorldOptions.CreatesEarth(true,"standard","earth",false),"Config kill switch remains");
var wc=new TreeAttribute();
wc.SetString("earthRocks","vanilla");wc.SetString("earthOreDeposits","vanilla");wc.SetString("earthAnimals","vanilla");wc.SetBool("earthIncludeExtinctAnimals",false);
wc.SetString("earthWeather","vanilla");wc.SetString("earthRainFrequency","0.5");wc.SetString("earthStormFrequency","0");
var p=Freeze(wc,cfg);p=RoundTrip(p);
Check(!p.RegionalOres && !p.RegionalGeology,"Vanilla ores also disable regional rock and resource alterations");
Check(p.GroundColumns==0,"Vanilla rocks build no ground columns");
Check(p.CraftingRules==0,"Vanilla rocks and ores keep vanilla's recipes (decision 0077)");
Check(p.DepositDepthRules==EarthParams.DepositDepthRulesVersion,"Vanilla rocks and ores: vanilla's deposits at their depth below the local ground (decision 0097)");
Check(p.VanillaStrataRules==EarthParams.VanillaStrataRulesVersion,"Vanilla rocks: vanilla's rock layers under the local ground (decision 0099)");
// Rocks and ground: ground columns on top of regional geology; the ore choice is its own (the author, 7 November). Off the
// Earth tab in 2.2 (decision 0104): only earth.json's experimental switches give them, so these run with the switches on
foreach(var (choice,columns) in new[]{("groundcolumns",true),("regional",false)})
foreach(var maps in new[]{true,false})
{
    var g=new TreeAttribute();g.SetString("earthRocks",choice);g.SetString("earthOreDeposits",maps?"maps":"vanilla");
    var pg=Freeze(g,new EarthMapConfig {ExperimentalGroundColumns=columns,ExperimentalOreMaps=maps,GroundColumnsPrototype=!columns,RegionalOres=!maps});pg=RoundTrip(pg);
    Check(pg.RegionalGeology && pg.RegionalOres==maps && (pg.OreRulesVersion>0)==maps,choice+" keeps regional geology; ExperimentalOreMaps alone decides the ore maps");
    // (EA-0135) the catalogue's ore rules on regional rock too, not rules v3
    Check(pg.OreRules==(maps?EarthMap.Core.OreBackground.CurrentRules:0),choice+": ore rules "+pg.OreRules);
    Check(pg.GroundColumns==(columns?EarthMap.Core.GroundColumns.RulesVersion:0),choice+": ExperimentalGroundColumns, not GroundColumnsPrototype, decides ground columns");
    Check(pg.DepositSet==EarthMap.Core.EarthDepositSet.Version,choice+": a new world saves Earth's deposit set (D2)");
    Check(pg.VanillaStrataRules==0,choice+": Earth's regional rock lays its own layers, not vanilla's (decision 0099)");
    Check(pg.DepositDepthRules==(maps?0:EarthParams.DepositDepthRulesVersion),choice+(maps?" with the ore maps: vanilla's deposit heights (the maps place their own)":" with vanilla ores: deposits at their depth below the local ground")+" (decision 0097)");
    Check(pg.CraftingRules==(columns||maps?EarthParams.CraftingRulesVersion:0),choice+(maps?" with the ore maps":" with vanilla ores")+": Earth's crafting rules where Earth decides bauxite (decision 0077)");
    // (decision 0119) the bauxite choice is saved wherever it acts (regional rock and ground columns without the ore maps)
    Check(pg.BauxiteRules==(maps?0:EarthMap.Core.RealBauxite.RulesVersion) && !pg.RealBauxite,choice+(maps?" with the ore maps: no bauxite rules (the maps place their own)":" with vanilla's bauxite: bauxite rules 1, vanilla's chosen")+" (decision 0119)");
}
// (decision 0119, EA-0244) Ores with real bauxite: the catalogue's bauxite bodies in regional rock and under ground columns,
// not with the ore maps (they place their own bauxite); vanilla rock keeps vanilla's. Without ground columns the depth curve
// the bodies read is saved (the default)
foreach(var (rocks,columns,maps,real) in new[]{("regional",false,false,true),("vanilla",false,false,false),("regional",true,false,true),("regional",false,true,false),("vanilla",false,true,false)})
{
    var g=new TreeAttribute();g.SetString("earthRocks",rocks);g.SetString("earthOreDeposits","realbauxite");
    var pg=RoundTrip(Freeze(g,new EarthMapConfig {ExperimentalGroundColumns=columns,ExperimentalOreMaps=maps}));
    string name="rocks "+rocks+(columns?" with ground columns":"")+(maps?" with the ore maps":"")+", Ores real bauxite";
    // (EA-0135) no ore maps on vanilla rock
    bool gets=maps && rocks!="vanilla";
    Check(pg.BauxiteRules==(real?EarthMap.Core.RealBauxite.RulesVersion:0) && pg.RealBauxite==real,name+": bauxite rules "+(real?"1, real bauxite":"0"));
    Check(pg.CraftingRules==(real||columns||gets?EarthParams.CraftingRulesVersion:0),name+": Earth's crafting rules "+(real||columns||gets?"on":"off"));
    Check(pg.RegionalGeology==(rocks=="regional") && pg.RegionalOres==gets,name+": the rock and ore choices are as without it");
    // the ore catalogue reads the depth curve as real bauxite does
    Check(pg.GroundDepth==(columns||real||gets?EarthMap.Core.DepthCurve.Default:null),name+": ground depth "+(pg.GroundDepth??"(none)"));
}
// (the author, 26 November 2026: real bauxite the default) only "vanilla" keeps vanilla's bauxite; no key, the old "maps" or
// another value mean the default, as Soil's do (0105)
foreach(var ores in new[]{"vanilla","maps","bad",null})
{
    var g=new TreeAttribute();g.SetString("earthRocks","regional");if(ores!=null)g.SetString("earthOreDeposits",ores);
    var pg=RoundTrip(Freeze(g,new EarthMapConfig()));
    bool real=ores!="vanilla";
    Check(pg.BauxiteRules==EarthMap.Core.RealBauxite.RulesVersion && pg.RealBauxite==real && pg.CraftingRules==(real?EarthParams.CraftingRulesVersion:0),
        "rocks regional, Ores "+(ores??"(no key)")+": "+(real?"real bauxite, the default":"vanilla's bauxite and recipes")+" (decisions 0114, 0119)");
}
{
    var g=new TreeAttribute();g.SetString("earthRocks","vanilla");g.SetString("earthOreDeposits","maps");
    var pg=Freeze(g,new EarthMapConfig {GroundColumnsPrototype=true,ExperimentalGroundColumns=true,ExperimentalOreMaps=true});pg=RoundTrip(pg);
    // (EA-0135, the author, 10 December 2026) the ore maps are not offered on vanilla rock: vanilla's deposits there
    Check(!pg.RegionalGeology && pg.GroundColumns==0 && !pg.RegionalOres && pg.OreRules==0 && pg.OreRulesVersion==0,"Vanilla rocks get no Earth ore maps, even with ExperimentalOreMaps (and no ground columns, even with ExperimentalGroundColumns)");
    Check(pg.CraftingRules==0,"Vanilla rocks with vanilla's deposits keep vanilla's crafting rules");
    Check(pg.DepositDepthRules==EarthParams.DepositDepthRulesVersion,"Vanilla rocks with vanilla's deposits: deposits at their depth below the local ground (decision 0097)");
    Check(pg.VanillaStrataRules==EarthParams.VanillaStrataRulesVersion,"Vanilla rocks: vanilla's rock layers under the local ground (decision 0099)");
}
RealOresChecks.Run(root, Check);
RealOreWorldChecks.Run(root, Check);
// The earlier single "Rocks and ores" key (earthOres) still means the same where the two new keys are missing
foreach(var (legacyChoice,geology,columns,maps) in new[]{("vanilla",false,false,false),("regional",true,false,true),("groundcolumns",true,true,true)})
{
    var g=new TreeAttribute();g.SetString("earthOres",legacyChoice);
    var pg=Freeze(g,new EarthMapConfig {RegionalOres=!maps,RegionalGeology=!geology,GroundColumnsPrototype=!columns,ExperimentalGroundColumns=columns,ExperimentalOreMaps=maps});
    Check(pg.RegionalGeology==geology && (pg.GroundColumns>0)==columns && pg.RegionalOres==maps,"Old Rocks and ores key "+legacyChoice+" keeps its meaning under the experimental switches");
    // (decisions 0104, 0116) without them, its rock choice with ground columns as on the tab, and vanilla's deposits
    var off=Freeze(g,new EarthMapConfig {RegionalOres=true,GroundColumnsPrototype=true});
    Check(off.RegionalGeology==geology && (off.GroundColumns>0)==columns && !off.RegionalOres && off.DepositDepthRules==EarthParams.DepositDepthRulesVersion,
        "Old Rocks and ores key "+legacyChoice+" without the experimental switches: its rock choice (ground columns too, decision 0116), vanilla's deposits (decision 0104)");
}
{
    var g=new TreeAttribute();g.SetString("earthOres","regional");g.SetString("earthRocks","vanilla");g.SetString("earthOreDeposits","vanilla");
    var pg=Freeze(g,new EarthMapConfig());
    Check(!pg.RegionalGeology && !pg.RegionalOres,"The new keys win over the old one");
}
// Ground depth: saved with ground columns only; unknown or missing values take the default, log4000 (the author, 7 November)
foreach (var (value,expect) in new[]{("terrain","terrain"),("linear2000","linear2000"),("bad","log4000"),(null,"log4000")})
{
    var g=new TreeAttribute();g.SetString("earthRocks","groundcolumns");if(value!=null)g.SetString("earthGroundDepth",value);
    var pg=Freeze(g,new EarthMapConfig {ExperimentalGroundColumns=true});
    Check(RoundTrip(pg).GroundDepth==expect,"Ground depth "+(value??"missing")+" saves as "+expect);
}
foreach(var ores in new[]{"vanilla","realbauxite"})
{
    var g=new TreeAttribute();g.SetString("earthRocks","regional");g.SetString("earthGroundDepth","log2000");g.SetString("earthOreDeposits",ores);
    var pg=Freeze(g,new EarthMapConfig());
    // (decision 0119) real bauxite's bodies read the depth curve: without ground columns the default, never the tab's choice
    Check(pg.GroundDepth==(ores=="vanilla"?null:EarthMap.Core.DepthCurve.Default),"Without ground columns, Ores "+ores+": ground depth "+(pg.GroundDepth??"none")+", not the tab's log2000");
}
var noKey=Freeze(new TreeAttribute(),new EarthMapConfig {GroundColumnsPrototype=true});
Check(noKey.GroundColumns==0 && noKey.RegionalGeology,"Without the tab key a stale GroundColumnsPrototype gives no ground columns (decision 0104)");
noKey=Freeze(new TreeAttribute(),new EarthMapConfig {ExperimentalGroundColumns=true});
Check(noKey.GroundColumns==EarthMap.Core.GroundColumns.RulesVersion,"Without the tab key ExperimentalGroundColumns gives them where the rock is regional");
// (EA-0197, decision 0104) Earth's ore maps are off the Earth tab: a world config's "maps" from before, or typed in, gives
// vanilla's deposits, whatever a stale earth.json says; (decision 0116) ground columns are back on the tab: "groundcolumns"
// gives them with its Ground depth, without any switch
foreach(var (rocks,ores) in new[]{("groundcolumns","maps"),("groundcolumns",null),("regional","maps"),("vanilla","maps"),((string)null,(string)null)})
{
    var g=new TreeAttribute();if(rocks!=null)g.SetString("earthRocks",rocks);if(ores!=null)g.SetString("earthOreDeposits",ores);g.SetString("earthGroundDepth","terrain");
    var pg=RoundTrip(Freeze(g,new EarthMapConfig {GroundColumnsPrototype=true,RegionalOres=true}));
    bool columns=rocks=="groundcolumns";
    // (decision 0119) without ground columns real bauxite (the default) saves the default depth curve
    Check(pg.GroundColumns==(columns?EarthMap.Core.GroundColumns.RulesVersion:0) && pg.GroundDepth==(columns?"terrain":rocks!="vanilla"?EarthMap.Core.DepthCurve.Default:null) && !pg.RegionalOres && pg.OreRulesVersion==0
        && pg.DepositDepthRules==EarthParams.DepositDepthRulesVersion && pg.RegionalGeology==(rocks!="vanilla"),
        $"rocks {rocks??"(none)"}, ores {ores??"(none)"} with the switches off: {(columns?"ground columns (decision 0116)":"no ground columns")}, vanilla's deposits (decision 0104)");
}
{
    var g=new TreeAttribute();g.SetString("earthRocks","regional");
    var pg=Freeze(g,new EarthMapConfig {ExperimentalGroundColumns=true,ExperimentalOreMaps=true});
    Check(pg.GroundColumns==EarthMap.Core.GroundColumns.RulesVersion && pg.RegionalOres,"Under the experimental switches the tab's regional rock gets ground columns, and the world the ore maps");
    g.SetString("earthOreDeposits","vanilla");
    pg=Freeze(g,new EarthMapConfig {ExperimentalOreMaps=true});
    Check(pg.GroundColumns==0 && pg.RegionalOres,"Under ExperimentalOreMaps the tab's one Ores value, vanilla, in every new world's config, still gives the ore maps");
    Check(pg.OreRules==EarthMap.Core.OreBackground.CurrentRules && pg.OreLayers==0 && pg.GroundDepth==EarthMap.Core.DepthCurve.Default,
        "EA-0135: the ore maps on regional rock alone take the current ore rules (the catalogue in its host rock), not rules v3, with the default depth curve");
}
Check(!p.RegionalFauna && p.VanillaFaunaRanges==0 && !p.IncludeExtinctAnimals,"Vanilla animals disable both range systems");
Check(!p.Weather && p.RainFrequency==.5 && p.StormFrequency==0,"Weather choices serialize, including zero");
Check(!p.NoRiverRapids,"Rapids stay on when the tab has no rapids key");
var calm=new TreeAttribute();calm.SetString("earthRiverRapids","off");var pc=Freeze(calm,cfg);
Check(RoundTrip(pc).NoRiverRapids,"River rapids off serializes");
Check(!RoundTrip(new EarthParams {Enabled=true}).NoRiverRapids,"Older saves keep rapids reaches");
// EA-0159 (decision 0095): River width, in % of 1:10's widths. A missing or unreadable value is the recommended one for the
// scale; a value is kept within 50-1000 %; one that gives exactly 1:10's floor in blocks (100 % at 1:10, 250 % at 1:25, 500 % at
// 1:50) saves 0
// (2.1's widths, the params as before); older saves read 0; rivers off save 0
foreach(var (value,scale,expect) in new (string,string,double)[]{(null,"10",0),(null,"25",2),(null,"50",3),(null,"100",5),(null,"200",7),(null,"5",0),("500","50",0),
    ("100","10",0),("250","25",0),("200","25",2),("500","100",5),("300","50",3),("700","200",7),("50","100",0.5),("200","100",2),("1000","10",10),
    ("5000","100",0),("5000","200",10),("10","100",0.5),("lots","100",5),("150 %","25",1.5),("100","100",1),("50","10",0.5)})
{
    var rw=new TreeAttribute();if(value!=null)rw.SetString(WorldOptions.RiverWidthKey,value);
    var prw=ParamsBuilderChecks.NewParams(rw,cfg,null,384,scale);
    Check(prw.RiverWidthMultiplier==expect&&RoundTrip(prw).RiverWidthMultiplier==expect,"River width "+(value??"(no key)")+" at 1:"+scale+" saves "+expect+" (got "+prw.RiverWidthMultiplier+")");
}
{var ri=new TreeAttribute();ri.SetInt(WorldOptions.RiverWidthKey,500);Check(ParamsBuilderChecks.NewParams(ri,cfg,null,384,"100").RiverWidthMultiplier==5,"River width as the slider's int (500) saves ×5");}
foreach(var (scale,pct) in new[]{(5.0,100),(10.0,100),(25.0,200),(50.0,300),(100.0,500),(200.0,700),(400.0,1000),(70.0,400),(35.0,250)})
    Check(WorldOptions.RecommendedRiverWidthPercent(scale)==pct,"the recommended River width at 1:"+scale+" is "+pct+" % (got "+WorldOptions.RecommendedRiverWidthPercent(scale)+")");
Check(RoundTrip(new EarthParams {Enabled=true}).RiverWidthMultiplier==0,"Older saves keep 2.1's river widths");
{var rr=new TreeAttribute();rr.SetString(WorldOptions.RiverWidthKey,"200");Check(ParamsBuilderChecks.NewParams(rr,new EarthMapConfig{Rivers=false},null,384,"100").RiverWidthMultiplier==0,"Rivers off: River width saves 0");}
// EA-0179 (decision 0098): Smallest stream, the recommended at each scale; at 1:50 and coarser the tab's value within 20-100.
// EA-0200 (decision 0098): 1 at 1:25 and finer, the streams layer's every stream; the slider runs from 1
foreach(var (scale,q) in new[]{(5.0,1),(10.0,1),(25.0,1),(50.0,40),(70.0,75),(100.0,100),(200.0,100)})
    Check(WorldOptions.RecommendedSmallestStream(scale)==q,"the recommended Smallest stream at 1:"+scale+" is "+q+" (got "+WorldOptions.RecommendedSmallestStream(scale)+")");
// (EA-0222) Road density: percent over 100, the slider's range, 100 % without a value
Check(WorldOptions.RoadDensity("50")==0.5&&WorldOptions.RoadDensity("")==1&&WorldOptions.RoadDensity(null)==1&&WorldOptions.RoadDensity("10")==0.25&&WorldOptions.RoadDensity("200")==1&&WorldOptions.RoadDensity("75 %")==0.75,"Road density: 50 % places twice as far apart, the default 100 % the most (the author: \"Maybe max density should be 1000 blocks\"), held to 25-100 %");
foreach(var (value,scale,expect) in new (string,string,double)[]{(null,"50",40),(null,"100",100),("60","50",60),("5","50",20),("500","50",100),("lots","200",100),("30","100",30),("60","10",20)})
{
    var ss=new TreeAttribute();if(value!=null)ss.SetString(WorldOptions.SmallestStreamKey,value);
    var ps=ParamsBuilderChecks.NewParams(ss,cfg,null,384,scale);
    Check(ps.StreamMinDischarge==expect,"Smallest stream "+(value??"(no key)")+" at 1:"+scale+" saves "+expect+" (got "+ps.StreamMinDischarge+")");
}
// (SU-0025) every play style leaves River width and Small streams to its Earth size (SettingsScreenChecks: they make the worlds they made before)
{
    using var wcDoc=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"worldconfig.json")));
    foreach(var st in wcDoc.RootElement.GetProperty("playStyles").EnumerateArray()){
        var wcs=st.GetProperty("worldConfig");
        Check(wcs.GetProperty(WorldOptions.RiverWidthFitKey).GetInt32()==100 && wcs.GetProperty(WorldOptions.StreamsFitKey).GetString()==WorldOptions.Fits
            && !wcs.TryGetProperty(WorldOptions.RiverWidthKey,out _) && !wcs.TryGetProperty(WorldOptions.SmallestStreamKey,out _),"play style "+st.GetProperty("code").GetString()+": rivers and streams fit the size");
    }
}
Check(noKey.SpringRules==EarthParams.SpringRulesCaves,"Mountain springs default to cave springs only");
// "off" is gone (the author, 8 November: "Instead of 'off' - better placement"): a stray value gets the default
foreach(var (value,expect) in new[]{("caves",EarthParams.SpringRulesCaves),("streams",EarthParams.SpringRulesStreams),("Streams ",EarthParams.SpringRulesStreams),("off",EarthParams.SpringRulesCaves),("vanilla",0),("Vanilla ",0)})
{
    var s=new TreeAttribute();s.SetString("earthMountainSprings",value);var ps=Freeze(s,cfg);
    Check(RoundTrip(ps).SpringRules==expect,"Mountain springs "+value.Trim()+" saves as "+expect);
}
Check(RoundTrip(new EarthParams {Enabled=true}).SpringRules==0,"Older saves keep vanilla's springs and mountain-side streams");
// surface ponds (the author, 8 November: "in Earth setting UI make default off")
Check(noKey.PondRules==EarthParams.PondRulesNone,"Surface ponds default to off");
foreach(var (value,expect) in new[]{("off",EarthParams.PondRulesNone),("wetlands",EarthParams.PondRulesWetlands),("Wetlands ",EarthParams.PondRulesWetlands),("vanilla",0),("stray",EarthParams.PondRulesNone)})
{
    var s=new TreeAttribute();s.SetString("earthSurfacePonds",value);var ps=Freeze(s,cfg);
    Check(RoundTrip(ps).PondRules==expect,"Surface ponds "+value.Trim()+" saves as "+expect);
}
Check(RoundTrip(new EarthParams {Enabled=true}).PondRules==0,"Older saves keep vanilla's surface ponds");
Check(EarthParams.PondRulesWetlands==WetlandGrid.PondRulesVersion,"The wetlands choice is pond rules 1 (0062's)");
// springs rules 2's pure rules (Core.StreamSprings)
Check(StreamSprings.SnapRadius(10)==45 && StreamSprings.SnapRadius(100)==4 && StreamSprings.SnapRadius(1000)==1 && StreamSprings.SnapRadius(1)==StreamSprings.MaxSnapBlocks,
    "Stream heads move up to 450 m at the world's scale, at least a block");
Check(StreamSprings.SeepFace(100,100,new[]{99,100,100,100},new[]{true,true,true,true},out int seepY,out int seepDir) && seepY==100 && seepDir==0,
    "A seep comes out where the table stands above a lower neighbour's ground");
Check(!StreamSprings.SeepFace(100,98,new[]{98,100,100,100},new[]{true,true,true,true},out _,out _) && !StreamSprings.SeepFace(100,100,new[]{99,100,100,100},new[]{false,true,true,true},out _,out _),
    "No seep where the table stays in the ground, or towards water");
Check(StreamSprings.SeepTries(0,12345)==0 && StreamSprings.SeepTries(1,12345)==(int)StreamSprings.SeepTriesFull && StreamSprings.SeepTries(.3,777)==StreamSprings.SeepTries(.3,777),
    "Seep tries: none without a water surplus, all at a full one, the same for the same chunk");
if(File.Exists(Path.Combine(root,"earthdata",StreamHeads.FileName)))
{
    StreamHeads sh;using(var f=File.OpenRead(Path.Combine(root,"earthdata",StreamHeads.FileName)))sh=StreamHeads.Read(f);
    var near=new List<StreamHeads.Head>();
    sh.Find(46.45,46.80,7.55,8.25,near);
    Check(sh.Count>2_000_000 && near.Count>50 && near.All(h=>h.Lat>=46.45 && h.Lat<=46.80 && h.Lon>=7.55 && h.Lon<=8.25 && sh.Discharge(h.Class)>=0.032),
        "Stream heads: the Bernese Oberland has its perennial heads, all inside the box");
    var dry=new List<StreamHeads.Head>();sh.Find(20,28,0,15,dry);
    Check(dry.Count==0,"Stream heads: none in the central Sahara (intermittent heads are left out)");
    var wrapped=new List<StreamHeads.Head>();sh.Find(46.45,46.80,7.55+360,8.25+360,wrapped);
    Check(wrapped.Count==near.Count && wrapped.All(h=>h.Lon>=367.55),"Stream heads: a box past 180 E finds the same heads at its own longitudes");
}
// (decision 0122: every world this build runs froze its choices at creation; earth.json no longer reaches them at a start)
cfg.Weather=true;cfg.RainFrequency=3;cfg.StormFrequency=5;cfg.IncludeExtinctAnimals=true;
Check(!p.Weather && p.RainFrequency==.5 && p.StormFrequency==0 && !p.IncludeExtinctAnimals,"Frozen choices are the tab's");
Check(p.Enabled,"Saved enabled EarthParams stay enabled regardless of current style/config");
var old=RoundTrip(new EarthParams {Enabled=true,DetailScale=.5,LocalAlpineEcology=false,PhysicalRockExposure=true,
    TopY=480,LandH0=200,SeaD0=20,SeaLevel=220,MapHeight=512,MaxDepth=220});
Check(old.DetailScale==.5 && !old.LocalAlpineEcology && old.PhysicalRockExposure && old.LandH0==200,"Hidden legacy/test fields survive protobuf unchanged");
var hidden=new TreeAttribute();hidden.SetString("earthVerticalBudget","legacy");hidden.SetString("earthHeightCurve","legacy");
hidden.SetString("earthTerrainDetail","half");hidden.SetString("earthAlpineEcology","legacy");hidden.SetString("earthRockExposure","physical");
var terrain=WorldOptions.Terrain(hidden);
Check(terrain.Budget=="legacy" && terrain.Curve=="legacy" && terrain.DetailMultiplier==.5 && !terrain.LocalEcology && terrain.PhysicalRock,"Hidden old world options still parse");
var bad=new TreeAttribute();bad.SetString("earthRainFrequency","NaN");bad.SetString("earthStormFrequency","-1");bad.SetString("earthOres","bad");bad.SetString("earthRocks","bad");bad.SetString("earthOreDeposits","bad");
p=Freeze(bad,cfg);
Check(p.RainFrequency==3 && p.StormFrequency==5 && !p.RegionalOres,"Invalid options fall back safely (vanilla's deposits: the ore maps only under ExperimentalOreMaps, decision 0104)");
p=Freeze(null,new EarthMapConfig());
Check(p.RegionalFauna && !p.RegionalOres && p.RegionalGeology && p.Weather && p.RainFrequency==1,"No options use config fallbacks (but no ore maps: they take ExperimentalOreMaps, decision 0104)");
// Decision 0047: plants and animals as around 1318 by default; vanilla means placement by climate alone.
Check(!new EarthMapConfig().IncludeExtinctAnimals,"Animals extinct before 1318 are opt-in");
var nature=new TreeAttribute();nature.SetString("earthNature","1318");nature.SetString("earthAnimals","vanilla");
var n1318=Freeze(nature,new EarthMapConfig());n1318=RoundTrip(n1318);
Check(n1318.PlacementRules==EarthMap.Core.PlacementCatalogue.RulesVersion && n1318.RegionalFauna && n1318.RegionalTrees && !n1318.IncludeExtinctAnimals,
    "1318 saves placement rules and regional fauna; the old Animals key no longer decides");
Check(n1318.FaunaRangeProfile=="1318","Decision 0054: 1318 worlds save the 1318 animal ranges");
Check(!n1318.ChickensByRange && !new EarthParams().ChickensByRange,"Chickens everywhere is on by default and in older saves");
var limited=new TreeAttribute();limited.SetString("earthNature","1318");limited.SetBool(WorldOptions.ChickensEverywhereKey,false);
var nLimited=Freeze(limited,new EarthMapConfig());nLimited=RoundTrip(nLimited);
Check(nLimited.ChickensByRange,"Chickens everywhere turned off is saved");
var cfgCurrent=new EarthMapConfig {FaunaRangeProfile="current"};
var nCurrent=Freeze(nature,cfgCurrent);
Check(nCurrent.FaunaRangeProfile=="current","Decision 0054: earth.json's \"current\" profile still wins in a 1318 world");
nature.SetString("earthNature","vanilla");nature.SetString("earthAnimals","regional");
var nVanilla=Freeze(nature,new EarthMapConfig());
Check(nVanilla.PlacementRules==0 && !nVanilla.RegionalFauna && nVanilla.VanillaFaunaRanges==0 && !nVanilla.RegionalTrees && nVanilla.TreeRulesVersion==0,
    "Vanilla nature: no catalogue, fauna ranges or regional trees");
var oldPreset=new TreeAttribute();oldPreset.SetString("earthAnimals","vanilla");
var nOld=Freeze(oldPreset,new EarthMapConfig());
Check(nOld.PlacementRules==0 && !nOld.RegionalFauna && nOld.RegionalTrees,"Without earthNature the old Animals key decides and trees stay");
Check(RoundTrip(new EarthParams {Enabled=true}).PlacementRules==0,"Older saves (no field) keep vanilla placement");
// EA-0381: plants, animals and the seeds in loot vessels, each a choice of its own
EarthParams Living(string plants,string animals,string vessels){var t=new TreeAttribute();if(plants!=null)t.SetString("earthNature",plants);if(animals!=null)t.SetString("earthAnimalRanges",animals);
    if(vessels!=null)t.SetString("earthVesselSeeds",vessels);return RoundTrip(Freeze(t,new EarthMapConfig()));}
foreach(string plants in new[]{"1318","vanilla"})foreach(string animals in new[]{"1318","vanilla",null})foreach(string vessels in new[]{"1318","vanilla",null})
{
    var l=Living(plants,animals,vessels);bool wild=(animals??plants)=="1318";
    Check((l.PlacementRules>0)==(plants=="1318") && l.RegionalTrees==(plants=="1318"),$"plants {plants}, animals {animals??"not said"}: plants and trees by the plants' choice");
    Check(l.RegionalFauna==wild && (l.VanillaFaunaRanges>0)==wild && (!wild || l.Fauna1318),$"plants {plants}, animals {animals??"not said"}: animals by their own choice, else the plants'");
    Check(l.VanillaVesselSeeds==(vessels=="vanilla"),$"vessels {vessels??"not said"}: the land's seeds unless vanilla is chosen");
}
Check(new EarthParams{PlacementRules=1,FaunaRangeProfile="natural"}.Fauna1318 && !new EarthParams{FaunaRangeProfile="natural"}.Fauna1318 && !new EarthParams().VanillaVesselSeeds,
    "Worlds saved before EA-0381: animals of 1318 with the plants, and the land's seeds");
// EA-0061, decision 0075: Biomes (earth / vanilla), independent of Nature
// Decision 0059 (the author, 15 November 2026): Earth writes Hydrate or Diedrate's aquifer data only with its own rock and
// ground and its own biomes; with vanilla rock and ground or vanilla biomes, HoD's own defaults
foreach(var (rocks,biomes,writes) in new[]{("groundcolumns","earth",true),("regional","earth",true),("vanilla","earth",false),("groundcolumns","vanilla",false),("regional","vanilla",false)})
{
    var g=new TreeAttribute();g.SetString("earthRocks",rocks);g.SetString("earthBiomes",biomes);
    var pg=RoundTrip(Freeze(g,new EarthMapConfig()));
    Check(pg.WaterTableRules>=1 && pg.WritesHodAquifers()==writes,$"rocks {rocks}, biomes {biomes}: Earth {(writes?"writes":"leaves")} Hydrate or Diedrate's aquifer data (water table rules {pg.WaterTableRules})");
}
var oldWorld=new EarthParams{WaterTableRules=0,RegionalGeology=true};
Check(!oldWorld.WritesHodAquifers(),"a world made before the water table writes no aquifer data");
EarthParams Biomes(string nature,string biomes){var t=new TreeAttribute();if(nature!=null)t.SetString("earthNature",nature);if(biomes!=null)t.SetString("earthBiomes",biomes);
    return RoundTrip(Freeze(t,new EarthMapConfig()));}
bool EarthBiomes(EarthParams b)=>b.VanillaBiomes==0 && b.SiteRules==SiteNiche.RulesVersion && b.ZoneRules==ClimateZones.RulesVersion && b.FireRules==FireRegime.RulesVersion
    && b.WetlandRules==WetlandGrid.RulesVersion && b.GroundCoverRules==GroundCover.RulesVersion && b.MoistureRules==0 && b.GrassWinterRules==0
    && b.AlpineSurfaceRules==MountainEcology.SurfaceVersion;
bool VanillaBiomes(EarthParams b)=>b.VanillaBiomes==EarthParams.VanillaBiomesVersion && b.SiteRules==0 && b.ZoneRules==0 && b.FireRules==0 && b.WetlandRules==0 && b.GroundCoverRules==0 && b.MoistureRules==0 && b.GrassWinterRules==0 && b.AlpineSurfaceRules==0;
bool KeepsTheRest(EarthParams b,EarthParams e)=>b.SoilRules==e.SoilRules && b.Topsoil==e.Topsoil && b.AridityRules==e.AridityRules && b.PondRules==e.PondRules && b.ShoreZoneRules==e.ShoreZoneRules && b.ShoreRules==e.ShoreRules && b.SpringRules==e.SpringRules && b.LocalAlpineEcology;
Check(EarthBiomes(Biomes(null,null)) && EarthBiomes(Biomes("1318","earth")) && EarthBiomes(Biomes("1318","bad")),"Earth's biomes by default, and for an unknown value");
foreach(string n in new[]{"1318","vanilla"})
{
    var bv=Biomes(n,"vanilla");
    Check(VanillaBiomes(bv) && KeepsTheRest(bv,Biomes(n,"earth")),"Vanilla biomes zero the biome rules only, with Nature "+n);
    Check((bv.PlacementRules>0)==(n=="1318") && bv.RegionalFauna==(n=="1318"),"Nature still decides placement and animals with vanilla biomes: "+n);
    var be=Biomes(n,"earth");
    Check(EarthBiomes(be) && (be.PlacementRules>0)==(n=="1318"),"Earth's biomes with Nature "+n);
}
Check(RoundTrip(new EarthParams {Enabled=true}).VanillaBiomes==0,"Older saves (no field) keep Earth's biomes");
Check(RoundTrip(new EarthParams {Enabled=true}).SiteRules==0 && RoundTrip(new EarthParams {Enabled=true,SiteRules=1}).SiteRules==1,"Site rules (EA-0054): older saves keep 0, new worlds keep theirs");
// decision 0081 (review of 14 Nov): a packed config asset reads again after the server drops unpatched assets' bytes
{
    byte[] json=System.Text.Encoding.UTF8.GetBytes("{\"a\":1}");
    using var ms=new MemoryStream();
    using(var br=new System.IO.Compression.BrotliStream(ms,System.IO.Compression.CompressionLevel.Optimal,true))br.Write(json,0,json.Length);
    var asset=new EarthMap.PackedAssets.Unpacked(new Vintagestory.API.Common.AssetLocation("earth","config/x.json"),ms.ToArray(),null);
    string first=asset.ToText();
    asset.Data=null;   // AssetManager.UnloadUnpatchedAssets
    Check(first=="{\"a\":1}" && asset.IsLoaded() && asset.ToText()==first,"A packed asset unpacks again after its bytes are dropped (0081)");
}
// Tall worlds: the Earth tab's height slider (the menu stores an int) and the rock floor.
int Height(Action<TreeAttribute> set,out string badHeight){var t=new TreeAttribute();set(t);return WorldOptions.Height(t,out badHeight);}
Check(Height(t=>{},out var hb)==0 && hb==null,"No height key keeps the World generation tab's height");
Check(Height(t=>t.SetInt("earthWorldHeight",0),out hb)==0 && hb==null,"A config's 0 keeps the World generation tab's height");
Check(Height(t=>t.SetInt("earthWorldHeight",1024),out hb)==1024 && hb==null,"Slider int 1024");
Check(Height(t=>t.SetString("earthWorldHeight","768"),out hb)==768 && hb==null,"Server config string 768");
foreach(string badValue in new[]{"128","1000","2048","tall"})
    Check(Height(t=>t.SetString("earthWorldHeight",badValue),out hb)==0 && hb==badValue,"Bad height keeps the tab's and is reported: "+badValue);
int Floor(string value,int height){var t=new TreeAttribute();if(value!=null)t.SetString("earthRockFloor",value);
    return RoundTrip(Freeze(t,new EarthMapConfig(),height:height)).RockFloorDepth;}
Check(Floor(null,1024)==160 && Floor("auto",1024)==160 && Floor("auto",512)==0 && Floor("auto",256)==0,"Automatic rock floor: 160 only above 512");
Check(Floor("off",1024)==0 && Floor("192",512)==192 && Floor("96",256)==96,"Chosen rock floors serialize");
Check(Floor("7",1024)==160 && Floor("9999",512)==0,"Invalid rock floor falls back to automatic");
Check(RoundTrip(new EarthParams {Enabled=true,MapHeight=1024}).RockFloorDepth==0,"Older saves (no field) have no rock floor");
// 0053, author 5 November: Automatic mountain heights are linear only in worlds 512 and more blocks high.
string AutoCurve(string size,int slider,int mapHeight){var t=new TreeAttribute();t.SetString("earthHeightCurve","auto");t.SetString("earthWorldSize",size);
    t.SetInt("earthWorldHeight",slider);return WorldOptions.Terrain(t,mapHeight).Curve;}
Check(AutoCurve("5009920",64,0)=="linear" && AutoCurve("2002944",64,0)=="linear","Automatic curve: linear at 1:10 and 1:25 (automatic heights 1024, 512)");
Check(AutoCurve("1002496",64,0)=="log1000" && AutoCurve("500736",64,0)=="log1000" && AutoCurve("125440",64,0)=="log1000","Automatic curve: log 1000 at 1:50 and smaller (automatic height 384)");
// 0068 (2.0.0-rc.5): the size is a scale; a width from before (above) still reads as the same scale
Check(AutoCurve("10",64,0)=="linear" && AutoCurve("25",64,0)=="linear" && AutoCurve("5",64,0)=="linear" && AutoCurve("50",64,0)=="log1000" && AutoCurve("100",64,0)=="log1000" && AutoCurve("400",64,0)=="log1000","Automatic curve by scale: linear at 1:5 to 1:25, log 1000 from 1:50");
TreeAttribute SizeTree(string size){var t=new TreeAttribute();t.SetString("earthWorldSize",size);return t;}
Check(Math.Abs(WorldOptions.MetresPerBlock(SizeTree("10"))-WorldOptions.MetresPerBlock(SizeTree("5009920")))<1e-9 && Math.Abs(WorldOptions.MetresPerBlock(SizeTree("100"))-WorldOptions.MetresPerBlock(SizeTree("500736")))<1e-9,"A scale and the width it had before rc.5 give the same metres per block");
Check(Math.Abs(WorldOptions.MetresPerBlock(SizeTree("5"))-5.0)<0.01 && Math.Abs(WorldOptions.MetresPerBlock(SizeTree("1:10"))-10.0)<0.02,"1:5 is 5 m per block, 1:10 (typed as 1:10) 10 m");
Check(AutoCurve("500736",512,0)=="linear" && AutoCurve("5009920",384,0)=="log1000","Automatic curve follows a height chosen by hand");
Check(AutoCurve("500736",0,512)=="linear" && AutoCurve("5009920",0,384)=="log1000" && AutoCurve("5009920",0,0)=="log1000","Automatic curve follows the map's height when known; the World generation tab's unknown counts as low");
// 0061's quick step: Streams "auto" (the default) draws every stream at 1:25 and finer (rings of the 1:10, 1:25, 1:50 and 1:100 sizes)
// EA-0231: the meadows' fill height (m) and range (blocks, or unlimited) as a world keeps them
Check(WorldOptions.MeadowFill("")==OpenLandRules.FillDefault && WorldOptions.MeadowFill("0")==-1 && WorldOptions.MeadowFill("15")==15 && WorldOptions.MeadowFill("99")==OpenLandRules.FillMax && OpenLandRules.FillSetting(WorldOptions.MeadowFill("0"))==0,"Meadow fill height: 10 m unset, 0 m kept as none, at most 20 m");
Check(WorldOptions.MeadowRange("unlimited")==OpenLandRules.RangeUnlimited && OpenLandRules.RangeSetting(WorldOptions.MeadowRange("unlimited"))==0 && WorldOptions.MeadowRange("160")==160 && WorldOptions.MeadowRange("")==OpenLandRules.RangeDefault && OpenLandRules.RangeSetting(0)==OpenLandRules.RangeDefault,"Meadow range: blocks, unlimited kept as no limit, 80 unset");
Check(WorldOptions.ForestPattern("vanilla")==OpenLandRules.PatternVanilla && WorldOptions.ForestPattern(" Vanilla ")==OpenLandRules.PatternVanilla && WorldOptions.ForestPattern("nature")==OpenLandRules.PatternNature && WorldOptions.ForestPattern("")==OpenLandRules.PatternNature,"Forest pattern: vanilla when chosen, nature otherwise (and unset)");
Check(new EarthMapConfig().Streams=="auto","Streams defaults to auto");
Check(WorldOptions.StreamsFor("auto",4007936)=="all" && WorldOptions.StreamsFor("Auto",1602560)=="all","Automatic streams: all at 1:10 and 1:25");
Check(WorldOptions.StreamsFor("auto",801792)=="ends" && WorldOptions.StreamsFor("auto",400384)=="ends" && WorldOptions.StreamsFor("auto",0)=="ends","Automatic streams: ends at 1:50 and smaller");
Check(WorldOptions.StreamsFor("ends",4007936)=="ends" && WorldOptions.StreamsFor("none",4007936)=="none" && WorldOptions.StreamsFor("all",400384)=="all","A chosen Streams value is kept at any scale");
using var doc=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"worldconfig.json")));
var styleConfig=doc.RootElement.GetProperty("playStyles").EnumerateArray().Single(p=>p.GetProperty("code").GetString()=="earth");
Check(styleConfig.GetProperty("worldType").GetString()=="standard" && doc.RootElement.GetProperty("playStyles").EnumerateArray().All(p=>p.GetProperty("worldType").GetString()=="standard"),"Standard-world play styles (\"earth\" is 1:100)");
using var standard=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"tests/fixtures/standard-survival-1.22.7.json")));
var values=styleConfig.GetProperty("worldConfig");
foreach(var entry in standard.RootElement.EnumerateObject()) Check(values.GetProperty(entry.Name).GetRawText()==entry.Value.GetRawText(),"Standard default differs: "+entry.Name);
using var lang=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"assets/game/lang/worldconfig-en.json")));
string langCode=styleConfig.GetProperty("langCode").GetString();
Check(lang.RootElement.TryGetProperty("playstyle-"+langCode,out _),"Missing play style name");
Check(lang.RootElement.TryGetProperty("playstyle-desc-"+langCode,out _),"Missing play style description (game's actual lang key)");
var gameConfig=Newtonsoft.Json.JsonConvert.DeserializeObject<ModWorldConfiguration>(File.ReadAllText(Path.Combine(root,"worldconfig.json")));
Check(gameConfig.PlayStyles?.Length==WorldOptions.PlayStyleCodes.Length && gameConfig.PlayStyles.All(p=>WorldOptions.IsEarthStyle(p.Code) && p.WorldConfig["gameMode"].AsString()=="survival"),
    "Game API must deserialize a non-null play style and its Standard settings");
foreach(var attr in doc.RootElement.GetProperty("worldConfigAttributes").EnumerateArray())
{
    string code=attr.GetProperty("code").GetString();
    Check(code.StartsWith("earth"),"Only Earth-owned keys");
    Check(!new[]{"earthTerrainDetail","earthAlpineEcology","earthRockExposure"}.Contains(code),"Test option still in menu");
    // (EA-0428) the windmills' wind is read live by the weather, not frozen into the world's params: changeable on a running world
    Check(attr.GetProperty("onlyDuringWorldCreate").GetBoolean()==(code!="earthWindmillWind"),
        code+": creation only, except the windmills' wind, which a running world may change");
    Check(lang.RootElement.TryGetProperty("worldattribute-"+code+"-desc",out _),"Missing option description");
    if(attr.TryGetProperty("values",out var options))foreach(var option in options.EnumerateArray())
        Check(option.GetString()!="legacy" && lang.RootElement.TryGetProperty("worldconfig-"+code+"-"+option.GetString(),out _),"Missing/legacy menu value");
    // (EA-0361) the screen shows a choice by its name, not its value (GuiScreenWorldCustomize: "worldconfig-<code>-<name>")
    if(attr.GetProperty("dataType").GetString()=="dropdown")
    {
        var names=attr.GetProperty("names").EnumerateArray().Select(n=>n.GetString()).ToList();
        Check(names.Count==attr.GetProperty("values").GetArrayLength(),code+": every choice has a name");
        foreach(var name in names)
            Check(lang.RootElement.TryGetProperty("worldconfig-"+code+"-"+name,out var text) && !string.IsNullOrWhiteSpace(text.GetString()),
                "The screen would show worldconfig-"+code+"-"+name+" as raw text");
    }
}
// The menu runs no mod code, so the Start dropdown and its labels repeat WorldOptions.Capitals by hand.
var spawnOption=doc.RootElement.GetProperty("worldConfigAttributes").EnumerateArray().Single(a=>a.GetProperty("code").GetString()==WorldOptions.SpawnKey);
var spawnValues=spawnOption.GetProperty("values").EnumerateArray().Select(v=>v.GetString()).ToList();
Check(spawnValues.SequenceEqual(new[]{WorldOptions.RandomSpawn}.Concat(WorldOptions.Capitals.Select(c=>c.code)).Append(WorldOptions.CustomSpawn)),
    "Start: the dropdown's values are random, the capitals in WorldOptions.Capitals' order, then custom");
Check(spawnOption.GetProperty("names").EnumerateArray().Select(v=>v.GetString()).SequenceEqual(spawnValues),"Start: the dropdown's names are its values");
// 2.0.0-rc.6: the game's text field (GuiElementTextInput.RenderInteractiveElements) turns GL clipping off after it draws,
// so in a scrolling option list everything drawn after it ran over the screen's edges on a small window (the author: "on
// smaller resolution in Earth setting GUI if scroll up then text goes over window limit"). No mod code runs on that screen,
// so the field is its tab's last row: nothing is drawn after it. Every tab of Earth's own has a name. From 2.0.3 to SU-0025 (decision
// 0085) Start and Start coordinates were on vanilla's Player spawn and death tab; they are back on the Earth tab, now nine rows (decision 0161).
var vanillaTabs=new HashSet<string>{"gamemode","spawnndeath","survivalchallenges","temporalstability","worldgen","multiplayer"};
var onScreen=doc.RootElement.GetProperty("worldConfigAttributes").EnumerateArray().Where(a=>!a.TryGetProperty("onCustomizeScreen",out var s)||s.GetBoolean()).ToList();
foreach(var tab in onScreen.GroupBy(a=>a.GetProperty("category").GetString()))
{
    Check(vanillaTabs.Contains(tab.Key) || lang.RootElement.TryGetProperty("worldconfig-category-"+tab.Key,out _),"Tab name for "+tab.Key);
    var list=tab.ToList();
    for(int i=0;i<list.Count;i++)
    {
        string type=list[i].GetProperty("dataType").GetString().ToLowerInvariant();
        if(type is "string" or "intinput" or "doubleinput")
            Check(i==list.Count-1 && list.Count<=9,$"text field {list[i].GetProperty("code").GetString()} is the last of a tab of at most nine rows, which does not scroll at 1080p and scale 1.5 ({tab.Key}: {i+1} of {list.Count})");
    }
}
{
    Check(!onScreen.Any(a=>vanillaTabs.Contains(a.GetProperty("category").GetString())),"no option of Earth's stands on a tab of the game (SU-0025)");
    Check(!onScreen.Any(a=>a.GetProperty("category").GetString()=="earthstart") && !lang.RootElement.TryGetProperty("worldconfig-category-earthstart",out _),
        "No Earth start tab any more (2.0.3)");
    foreach(var tabTextKey in new[]{"worldattribute-earthSpawn-desc","playstyle-desc-preset-earth","playstyle-desc-preset-earth-200",
        "playstyle-desc-preset-earth-50","playstyle-desc-preset-earth-25","playstyle-desc-preset-earth-10"})
    {
        string tabText=lang.RootElement.TryGetProperty(tabTextKey,out var tabTextEl)?tabTextEl.GetString()??"":"";
        Check(tabText.Length>0 && !tabText.Contains("Earth start tab") && !tabText.Contains("Spawn & Death"),tabTextKey+" names the tabs as the game does");
    }
}
foreach(var attr in doc.RootElement.GetProperty("worldConfigAttributes").EnumerateArray())
{
    if(attr.GetProperty("code").GetString()=="earthRocks")Check(attr.GetProperty("default").GetString()=="vanilla","the old rocks key defaults to vanilla (the author, 15 November 2026, Earth 2.0.1, decision 0084)");
    Check(attr.GetProperty("code").GetString()!="earthOres","The earliest Rocks and ores key is not declared");
    // (decision 0116, the author, 28 November 2026: "we can put back now") ground columns and their Ground depth are back on the
    // screen, as before decision 0104
    if(attr.GetProperty("code").GetString()=="earthGroundDepth")Check(attr.GetProperty("default").GetString()=="log4000"
        && string.Join(",",attr.GetProperty("values").EnumerateArray().Select(v=>v.GetString()))=="log4000,log2000,linear2000,terrain","Ground depth offers its four curves, log4000 by default (decision 0116)");
    if(attr.GetProperty("code").GetString()=="earthSmallestStream")Check(attr.GetProperty("min").GetInt32()==WorldOptions.SmallestStreamMin && attr.GetProperty("min").GetInt32()==1
        && attr.GetProperty("max").GetInt32()==WorldOptions.SmallestStreamMax && attr.GetProperty("step").GetInt32()==WorldOptions.SmallestStreamStep
        && attr.GetProperty("default").GetString()=="0" && !attr.TryGetProperty("skipValues",out _),"the older Smallest stream takes 1-100, 0 (not chosen) by default, no skipValues (EA-0200; decision 0089)");
    if(attr.GetProperty("code").GetString()=="earthSoil")Check(attr.GetProperty("default").GetString()=="realistic","Soil defaults to Earth soil, realistic tiers (the author, 21 November 2026; decision 0105)");
    if(attr.GetProperty("code").GetString()=="earthOreDeposits")Check(attr.GetProperty("default").GetString()=="realbauxite" && string.Join(",",attr.GetProperty("values").EnumerateArray().Select(v=>v.GetString()))=="realbauxite,vanilla,real",
        "the old ores key takes vanilla deposits plus Earth's gems and ores, with real or vanilla's bauxite, real by default (decisions 0104, 0114; the author, 26 November 2026), and the real distribution (EA-0246)");
    if(attr.GetProperty("code").GetString()=="earthRocks")Check(string.Join(",",attr.GetProperty("values").EnumerateArray().Select(v=>v.GetString()))=="vanilla,groundcolumns,regional","the old rocks key takes vanilla, ground columns and regional (decision 0116)");
}
SummitChecks.Run(root, Check);
string Elev(string v,string size){var t=new TreeAttribute();if(v!=null)t.SetString("earthElevation",v);t.SetString("earthWorldSize",size);return WorldOptions.Elevation(t,null);}
Check(new[]{"125440","500736","5009920"}.All(size=>Elev(null,size)=="glo90" && Elev("auto",size)=="glo90") && Elev("builtin","125440")=="builtin" && Elev("glo90coarse","500736")=="glo90coarse",
    "GLO-90 only: Automatic (and no key) is full GLO-90 at every Earth size; a chosen value stays");
string Dl(string v){var t=new TreeAttribute();if(v!=null)t.SetString("earthGlo90Download",v);return WorldOptions.Glo90Download(t);}
Check(Dl(null)==null && Dl("needed")==null && Dl("release")=="release" && Dl("copernicus")=="copernicus" && Dl("bogus")==null,
    "GLO-90 land heights: download all only when the Earth tab asks, from the release or Copernicus");
bool First(string v){var t=new TreeAttribute();if(v!=null)t.SetString("earthGlo90Download",v);return WorldOptions.Glo90DownloadFirst(t);}
Check(Dl("first")=="release" && First("first") && !First("release") && !First(null) && !First("copernicus"),
    "EA-0133: \"before the world starts\" downloads from the release, and only it waits");
Check(Attr0("earthGlo90Download").GetProperty("values").EnumerateArray().Select(v=>v.GetString()).SequenceEqual(new[]{"release","first","needed","copernicus"}),
    "EA-0133: the Earth tab offers download all before the world starts beside the other three");
JsonElement Attr0(string code)=>doc.RootElement.GetProperty("worldConfigAttributes").EnumerateArray().Single(a=>a.GetProperty("code").GetString()==code);
Check(doc.RootElement.GetProperty("worldConfigAttributes").EnumerateArray().Single(a=>a.GetProperty("code").GetString()=="earthGlo90Download").GetProperty("default").GetString()=="release"
    && doc.RootElement.GetProperty("playStyles").EnumerateArray().Single(p=>p.GetProperty("code").GetString()=="earth").GetProperty("worldConfig").GetProperty("earthGlo90Download").GetString()=="release",
    "GLO-90 land heights: new Earth worlds download all from Earth's data release by default (an older world without the key does not)");
Check(!doc.RootElement.GetProperty("worldConfigAttributes").EnumerateArray().Single(a=>a.GetProperty("code").GetString()=="earthGlo90Download").TryGetProperty("onCustomizeScreen",out _),
    "GLO-90 land heights is on the Earth tab");
foreach(var offTab in new[]{"earthElevation","earthRainFrequency","earthStormFrequency","earthRocks","earthOreDeposits","earthWorldHeight","earthRiverWidth","earthSmallestStream","earthRiverRapids","earthRoads","earthRoadDensity","earthBiomes","earthVesselSeeds"})
    Check(doc.RootElement.GetProperty("worldConfigAttributes").EnumerateArray().Single(a=>a.GetProperty("code").GetString()==offTab).TryGetProperty("onCustomizeScreen",out var shown) && !shown.GetBoolean(),
        offTab+" is kept for configs but not on the Earth tab");
// 2.0.1 (the author, 15 November 2026; decision 0084): every play style takes vanilla rocks, as the row's default does;
// decision 0128: by Rocks and ores, and never by the old keys
foreach(var style in doc.RootElement.GetProperty("playStyles").EnumerateArray())
{
    Check(style.GetProperty("worldConfig").GetProperty("earthRocksAndOres").GetString()=="vanilla" && !style.GetProperty("worldConfig").TryGetProperty("earthRocks",out _)
        && !style.GetProperty("worldConfig").TryGetProperty("earthOreDeposits",out _),style.GetProperty("code").GetString()+" takes vanilla rock and the game's ores by Rocks and ores alone (decision 0128)");
    Check(style.GetProperty("worldConfig").GetProperty("earthSoil").GetString()=="realistic",style.GetProperty("code").GetString()+" takes Earth soil, realistic tiers (decision 0105)");
    Check(!style.GetProperty("worldConfig").TryGetProperty("earthGroundDepth",out _),style.GetProperty("code").GetString()+" sets no Ground depth (the attribute's default, decision 0116)");
}
// 2.0.1: rain and storm frequency off the screen, kept for admins. The game writes every attribute's default into a new world
// (WorldConfig.allDefaultValues), so their default is empty and no play style sets them: earth.json decides, unless a
// world config sets a value
foreach(var freqKey in new[]{"earthRainFrequency","earthStormFrequency"})
{
    Check(Attr(freqKey).GetProperty("default").GetString()=="" && Attr(freqKey).GetProperty("dataType").GetString()=="string",freqKey+": an empty string by default (earth.json decides)");
    Check(doc.RootElement.GetProperty("playStyles").EnumerateArray().All(ps=>!ps.GetProperty("worldConfig").TryGetProperty(freqKey,out _)),freqKey+": no play style sets it");
}
{
    var admin=new EarthMapConfig{RainFrequency=2,StormFrequency=4};
    var none=new TreeAttribute();none.SetString("earthRainFrequency","");none.SetString("earthStormFrequency","");
    var tabNone=WorldOptions.ReadTab(none,admin,null,384);
    Check(tabNone.RainFrequency==2 && tabNone.StormFrequency==4,"an empty world-config value takes earth.json's rain and storm frequency");
    var set=new TreeAttribute();set.SetString("earthRainFrequency","0.5");set.SetString("earthStormFrequency","0");
    var tabSet=WorldOptions.ReadTab(set,admin,null,384);
    Check(tabSet.RainFrequency==0.5 && tabSet.StormFrequency==0,"a world config's own rain and storm frequency win over earth.json's");
    var plain=WorldOptions.ReadTab(none,new EarthMapConfig(),null,384);
    Check(plain.RainFrequency==1 && plain.StormFrequency==1,"without either, the real climate's (1)");
}
// 2.0.1 (the author: "panama and Suez can be one setting"): one canals switch, off by default as both were. The two keys
// before it stay declared but off the screen (Fable's re-review of ee0110f, F1: the game copies only declared options into
// a new world, and its Modify world screen writes a missing option's default into an older one), and are read whenever the
// new switch is off
{
    var canals=Attr("earthCanals");
    Check(canals.GetProperty("dataType").GetString()=="bool" && canals.GetProperty("default").GetString()=="false" && canals.GetProperty("category").GetString()=="earthland"
        && !canals.TryGetProperty("onCustomizeScreen",out _),"Suez and Panama canals: one switch on Earth: land and water, off by default");
    foreach(var oldKey in new[]{"earthSuezCanal","earthPanamaCanal"})
        Check(Attr(oldKey).GetProperty("dataType").GetString()=="bool" && Attr(oldKey).GetProperty("default").GetString()=="false"
            && Attr(oldKey).TryGetProperty("onCustomizeScreen",out var shownOld) && !shownOld.GetBoolean(),oldKey+": still declared (a server's configuration reaches a new world), off the screen, off by default");
    Check(doc.RootElement.GetProperty("playStyles").EnumerateArray().All(ps=>ps.GetProperty("worldConfig").TryGetProperty("earthCanals",out var c) && !c.GetBoolean()
        && !ps.GetProperty("worldConfig").TryGetProperty("earthSuezCanal",out _) && !ps.GetProperty("worldConfig").TryGetProperty("earthPanamaCanal",out _)),
        "every play style: canals off by the new key alone");
    string Canals(bool? both,bool? suez,bool? panama){var t=new TreeAttribute();if(both is bool b)t.SetBool("earthCanals",b);if(suez is bool s)t.SetBool("earthSuezCanal",s);if(panama is bool p)t.SetBool("earthPanamaCanal",p);return WorldOptions.CanalCodes(t);}
    Check(Canals(true,null,null)=="suez,panama" && Canals(true,false,false)=="suez,panama" && Canals(false,false,false)=="" && Canals(false,null,null)=="",
        "a new world: the canals switch on gives both; off with the old keys off (their defaults), none");
    Check(Canals(false,true,null)=="suez" && Canals(false,null,true)=="panama" && Canals(false,true,true)=="suez,panama",
        "the switch off: a server configuration's old keys, each on its own; and an older world edited on the Modify world screen (canals off written in) keeps its own");
    Check(Canals(null,true,true)=="suez,panama" && Canals(null,true,null)=="suez" && Canals(null,null,true)=="panama" && Canals(null,false,false)=="" && Canals(null,null,null)==""
        && WorldOptions.CanalCodes(null)=="","a world configuration from before 2.0.1 (no canals key): Suez and Panama each as before");
}
CoordinateChecks.Run(Check);
MenuReadableChecks.Run(Check);
VanillaStyleNoticeChecks.Run(root, Check);
EarthWorldBoxChecks.Run(root, System.Reflection.CustomAttributeExtensions.GetCustomAttributes<System.Reflection.AssemblyMetadataAttribute>(typeof(EarthWorldBoxChecks).Assembly)
    .First(a => a.Key == "VintageStoryPath").Value, Check);
OlderWorldChecks.Run(root, Check);
HostNoticesChecks.Run(Check);
SupportFloorChecks.Run(root, Check);
SpawnTimeChecks.Run(Check);
HotSpringChecks.Run(Check);
// Scale presets (5 November): one Earth play style per scale; its world height and mountains fit the size (SU-0025); no 1:400
JsonElement Attr(string code)=>doc.RootElement.GetProperty("worldConfigAttributes").EnumerateArray().Single(a=>a.GetProperty("code").GetString()==code);
var styles=doc.RootElement.GetProperty("playStyles").EnumerateArray().ToList();
var want=new (string code,string size,int height,string curve)[]{("earth-200","200",384,"log1000"),("earth","100",384,"log1000"),
    ("earth-50","50",384,"log1000"),("earth-25","25",512,"linear"),("earth-10","10",1024,"linear")};
Check(styles.Count==want.Length && want.All(w=>styles.Any(p=>p.GetProperty("code").GetString()==w.code)),"one Earth play style per scale");
foreach(var w in want){
    var c=styles.Single(p=>p.GetProperty("code").GetString()==w.code).GetProperty("worldConfig");
    var fits=new TreeAttribute();fits.SetString("earthWorldSize",w.size);foreach(string key in new[]{WorldOptions.HeightFitKey,"earthHeightCurve"})fits.SetString(key,c.GetProperty(key).GetString());
    Check(c.GetProperty("earthWorldSize").GetString()==w.size && WorldOptions.Height(fits,out _)==w.height && WorldOptions.Terrain(fits,w.height).Curve==w.curve
        && c.GetProperty(WorldOptions.HeightFitKey).GetString()=="fit" && c.GetProperty("earthHeightCurve").GetString()=="fit",w.code+": its size, and the world height and mountains that fit it");
    Check(WorldOptions.IsEarthStyle(w.code) && WorldOptions.CreatesEarth(true,"standard",w.code,true),w.code+" creates Earth");
    Check(Attr("earthWorldSize").GetProperty("values").EnumerateArray().Any(v=>v.GetString()==w.size),w.code+"'s size is on the Earth size row");
    Check(Attr("earthHeightCurve").GetProperty("values").EnumerateArray().Any(v=>v.GetString()==w.curve),w.code+"'s curve is on the Mountain heights row");
}
// 0072: each play style shows its scale's equator-to-pole distance (10,000 km over the scale); a new world gets its exact one
foreach(var w in want)
    Check(styles.Single(p=>p.GetProperty("code").GetString()==w.code).GetProperty("worldConfig").GetProperty("polarEquatorDistance").GetString()==(10_000_000/int.Parse(w.size)).ToString(),
        w.code+": polarEquatorDistance is 10,000 km over its scale");
{
    // the world's own distance: Cylinder World's pole distance (half the length less its 48-block walls) over 90° of latitude
    double Bpd(int scale){EarthMap.Core.SpawnSearch.SizeFor(scale.ToString(),out _,out int length,out _);return (length/2.0-48)/90;}
    foreach(int scale in new[]{200,100,50,25,10,5})
    {
        int d=WorldOptions.PolarEquatorDistance(Bpd(scale));
        Check(Math.Abs(d-10_000_000.0/scale)<=0.005*10_000_000/scale,$"1:{scale}: polarEquatorDistance {d} is 10,000 km over the scale to 0.5%");
    }
    Check(WorldOptions.PolarEquatorDistance(Bpd(100))==100_048 && WorldOptions.PolarEquatorDistance(Bpd(10))==1_001_936 && WorldOptions.PolarEquatorDistance(Bpd(200))==50_128,
        "polarEquatorDistance at 1:100, 1:10 and 1:200 (the numbers decision 0072 names)");
    Check(WorldOptions.PolarEquatorDistance(0)==0 && WorldOptions.PolarEquatorDistance(double.NaN)==0 && WorldOptions.PolarEquatorDistance(-5)==0,
        "no polarEquatorDistance from an unusable geometry");
    var t=new TreeAttribute();t.SetString("polarEquatorDistance","100000");
    string line=WorldOptions.ApplyPolarEquatorDistance(t,Bpd(10));
    Check(t.GetAsString("polarEquatorDistance")=="1001936" && line!=null && line.Contains("was 100000"),"a new 1:10 world's polarEquatorDistance replaces the play style's");
    var u=new TreeAttribute();u.SetString("polarEquatorDistance","42");
    Check(WorldOptions.ApplyPolarEquatorDistance(u,double.NaN)==null && u.GetAsString("polarEquatorDistance")=="42","an unusable geometry leaves polarEquatorDistance as it is");
    var v=new TreeAttribute();
    Check(WorldOptions.ApplyPolarEquatorDistance(v,Bpd(100))!=null && v.GetAsString("polarEquatorDistance")=="100048","polarEquatorDistance is written where it was not set");
}
string Rest(JsonElement p){var d=new SortedDictionary<string,string>();foreach(var kv in p.GetProperty("worldConfig").EnumerateObject())
    if(kv.Name!="earthWorldSize"&&kv.Name!="polarEquatorDistance")d[kv.Name]=kv.Value.ToString();
    return string.Join(";",d.Select(kv=>kv.Key+"="+kv.Value))+"|"+string.Join(",",p.GetProperty("mods").EnumerateArray().Select(m=>m.GetString()))+"|"+p.GetProperty("worldType").GetString();}
Check(styles.Select(Rest).Distinct().Count()==1,"the Earth play styles differ only in size and polarEquatorDistance (SU-0025: the rest fits the size)");
Check(!Attr("earthWorldSize").GetProperty("values").EnumerateArray().Any(v=>v.GetString()=="125440"||v.GetString()=="400"),"1:400 is not offered");
Check(Attr("earthWorldSize").GetProperty("values").EnumerateArray().Any(v=>v.GetString()=="5") && Attr("earthWorldSize").GetProperty("default").GetString()=="100","1:5 is offered (the author: \"as extreme 1:5 scale\"); 1:100 is the default");
Check(!Attr("earthHeightCurve").GetProperty("values").EnumerateArray().Any(v=>v.GetString()=="auto") && !Attr("earthHeightCurve").TryGetProperty("onCustomizeScreen",out _),
    "Mountains is on the Earth tab, without the older Automatic");
Check(Attr("earthWorldHeight").GetProperty("default").GetString()==WorldOptions.AutoHeight.ToString() && Attr("earthWorldHeight").GetProperty("min").GetInt32()==WorldOptions.MinHeight
    && Attr("earthWorldHeight").GetProperty("max").GetInt32()==WorldOptions.MaxHeight && Attr("earthWorldHeight").GetProperty("step").GetInt32()==64
    && !Attr("earthWorldHeight").TryGetProperty("values",out _),"the older World height: 256 to 1024 in steps of 64, every value one Height() accepts (2.1.2, decision 0089); 64, its default, fits the size");
for(int hv=WorldOptions.MinHeight;hv<=WorldOptions.MaxHeight;hv+=64)
    if(Height(t=>t.SetInt("earthWorldHeight",hv),out hb)!=hv || hb!=null) Check(false,"the World height slider's "+hv+" is a height Height() takes");
using(var langDoc=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"assets","game","lang","worldconfig-en.json")))){
    var tabLang=langDoc.RootElement;
    foreach(var w in want){
        string lc=styles.Single(p=>p.GetProperty("code").GetString()==w.code).GetProperty("langCode").GetString();
        Check(tabLang.TryGetProperty("playstyle-"+lc,out _) && tabLang.TryGetProperty("playstyle-desc-"+lc,out _),w.code+" has a name and description");
        string label=tabLang.GetProperty("worldconfig-earthWorldSize-"+w.size).GetString();
        Check(label.StartsWith("1:"+w.size+", one block is "+w.size+" m"),w.code+"'s size label gives its scale and what a block is: "+label);
    }
}
Check(Attr("earthBiomes").GetProperty("default").GetString()=="earth","Biomes defaults to Earth's");
TabFitChecks.Run(root,Environment.GetEnvironmentVariable("VINTAGE_STORY") is {Length:>0} game?game:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Vintagestory"),Check);
// ER-05, ER-24 (code review 14 November 2026): the saved rules against this build's newest, and EarthParams' field table
{
    var fields=typeof(EarthParams).GetFields().Select(f=>(Field:f,Tag:f.GetCustomAttributes(typeof(ProtoBuf.ProtoMemberAttribute),false).Cast<ProtoBuf.ProtoMemberAttribute>().FirstOrDefault()?.Tag))
        .Where(t=>t.Tag!=null).OrderBy(t=>t.Tag).ToList();
    string Table()=>string.Join("\n",fields.Select(t=>t.Tag+" "+t.Field.Name+" "+t.Field.FieldType.Name));
    // (S-R2 of the Fable pass: the one check of this, moved here from PlaytestReviewTests) a number names one field
    Check(fields.Select(t=>t.Tag).Distinct().Count()==fields.Count,"EarthParams' protobuf numbers are unique");
    if(Environment.GetEnvironmentVariable("PRINT_PARAMS_TABLE")=="1")Console.WriteLine(Table());
    // append only: a number keeps its name and type for good (a removed field's number stays burnt, listed in the header)
    Check(Table()==PinnedParamsTable.Replace("\r",""),"EarthParams' protobuf numbers, names and types are as pinned (append new fields at the end of PinnedParamsTable)");
    var rules=new EarthParams().RulesAgainstBuild().Select(r=>r.Name).ToList();
    Check(rules.Distinct().Count()==rules.Count,"each rules field once in RulesAgainstBuild");
    foreach(var (f,_) in fields.Where(t=>t.Field.FieldType==typeof(int)))
        Check(rules.Contains(f.Name)^EarthParams.PlainNumbers.Contains(f.Name),"EarthParams."+f.Name+" is a rules field in RulesAgainstBuild or a plain number, not both");
    // new worlds of every tab choice are never newer than this build
    foreach(var (rocks,ores,nat,biomes,springs,ponds) in new[]{("groundcolumns","maps","1318","earth","streams","wetlands"),("vanilla","vanilla","vanilla","vanilla","vanilla","vanilla"),("regional","maps","1318","earth","caves","off")}){
        var t=new TreeAttribute();t.SetString("earthRocks",rocks);t.SetString("earthOreDeposits",ores);t.SetString("earthNature",nat);t.SetString("earthBiomes",biomes);
        t.SetString("earthMountainSprings",springs);t.SetString("earthSurfacePonds",ponds);
        var np=Freeze(t,new EarthMapConfig());
        Check(np.RulesNewerThanBuild().Count==0,"a new world ("+rocks+", "+ores+", "+nat+") is not newer than this build: "+string.Join(", ",np.RulesNewerThanBuild()));
    }
    // (S-L5 of the Fable pass) and with the data a server has: the GLO-90 rules a new world freezes from it (the included
    // heights, the rivers on GLO-90), against this build's newest. The data store: EARTH_STORE, else the player's or the
    // AgentBridge bench's ModData\earth; without one this part is skipped, said.
    string store=Environment.GetEnvironmentVariable("EARTH_STORE");
    string appData=Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    store=new[]{store,Path.Combine(appData,"VintagestoryData","ModData","earth"),Path.Combine(appData,"VintagestoryData-agentbridge","ModData","earth")}
        .FirstOrDefault(s=>!string.IsNullOrEmpty(s)&&Directory.Exists(Path.Combine(s,"data")));
    if(store==null)Program.Skip(38,"S-L5 new-world rules checks need an Earth data store (EARTH_STORE)");
    else{
        // (as the server loads it: with the terrain, whose load reads the rivers' GLO-90 snap and arms overlays)
        var data=EarthData.Load(name=>{string a=Path.Combine(root,"earthdata",name),b=Path.Combine(store,"data",name);return File.Exists(a)?File.OpenRead(a):File.Exists(b)?File.OpenRead(b):null;},true);
        int Newest(string field)=>new EarthParams().RulesAgainstBuild().First(r=>r.Name==field).Newest;
        foreach(string elevation in new[]{"glo90","glo90coarse","auto"}){
            var t=new TreeAttribute();t.SetString(WorldOptions.ElevationKey,elevation);
            var np=Freeze(t,new EarthMapConfig(),data);
            Check(np.RulesNewerThanBuild().Count==0&&np.RiverCourses==Newest("RiverCourses")&&np.CoarseElevation==Newest("CoarseElevation")
                    &&np.FineElevation==(elevation=="glo90coarse"?0:Newest("FineElevation")),
                "S-L5: a new world on "+elevation+", frozen with the data store's data, gets this build's newest GLO-90 rules (river courses "+np.RiverCourses+
                ", included heights "+np.CoarseElevation+", GLO-90 "+np.FineElevation+") and none newer: "+string.Join(", ",np.RulesNewerThanBuild()));
        }
        // (EA-0084, ER-10: one list of each rule's newest for the builder and the refusal) a new world with every choice on gets
        // the newest of every rule, as RulesAgainstBuild names it: a constant in WorldParamsBuilder left behind a rules bump fails
        // here, not only one above it (EA-0089 C: the builder sets every field offline, so only two are named)
        {
            var t=new TreeAttribute();t.SetString(WorldOptions.ElevationKey,"glo90");
            foreach(var (k,v) in new[]{("earthRocks","groundcolumns"),("earthOreDeposits","maps"),("earthNature","1318"),("earthBiomes","earth"),("earthMountainSprings","streams"),("earthSurfacePonds","off"),("earthSoil","realistic")})t.SetString(k,v);
            var full=Freeze(t,new EarthMapConfig {ExperimentalGroundColumns=true,ExperimentalOreMaps=true},data);
            // GroundData is the ground download's, set at the world's first start (EarthGeology); VanillaBiomes 1 is the "vanilla" choice;
            // StreamRules only at 1:25 and finer (EA-0131, checked below at 1:10)
            // DepositDepthRules belongs to vanilla ores, not the ore maps chosen here (decision 0097; checked per choice above)
            // VanillaStrataRules belongs to vanilla rocks, not the ground columns chosen here (decision 0099)
            // SoilRules 4 and Topsoil belong to worlds whose soil vanilla's block layers lay, not the ground columns chosen here
            // (decision 0105; checked per choice below)
            // RockSet is the rock map's download, decided at the world's first start like GroundData (EarthGeology, decision 0106)
            // RoadRules only with the road file in the store (decision 0110; checked below)
            // BauxiteRules belongs to regional rock and ground columns without the ore maps, which place their own bauxite
            // (decision 0119; checked per choice above)
            // RealOres belongs to the real distribution, which the ore maps chosen here rule out (EA-0246; RealOresChecks)
            // DesertRules only with earthDeserts = real, and not on ground columns, which lay their own ground (EA-0251; checked below)
            // SiteSoilRules only where the world has a topsoil of its own; ground columns know their soil themselves (EA-0472; checked below)
            // SoilEdgeRules likewise only with the topsoil's own map (EA-0469; checked below)
            // MoistureRules and GrassWinterRules are retired (decision 0129): worlds made before hold 1, new ones 0
            var notFreezes=new HashSet<string>{"MoistureRules","GrassWinterRules","GroundData","RockSet","VanillaBiomes","StreamRules","DepositDepthRules","VanillaStrataRules","SoilRules","Topsoil","RoadRules","BauxiteRules","RealOres","DesertRules","SiteSoilRules","SoilEdgeRules"};
            var behind=full.RulesAgainstBuild().Where(r=>!notFreezes.Contains(r.Name)&&r.Saved!=r.Newest).Select(r=>r.Name+" "+r.Saved+" (newest "+r.Newest+")").ToList();
            Check(behind.Count==0,"EA-0084: a new world with every choice on gets the newest of every rule, as RulesAgainstBuild names it: "+string.Join(", ",behind));
            foreach(var (deserts,soil,desertRules) in new[]{("real","realistic",DesertGround.RulesVersion),(null,"realistic",0),("real","climate",0)})
            {
                var d=new TreeAttribute();d.SetString("earthSoil",soil);if(deserts!=null)d.SetString("earthDeserts",deserts);
                int got=Freeze(d,new EarthMapConfig(),data).DesertRules;
                Check(got==desertRules,"EA-0251: earthDeserts "+(deserts??"not said")+" with soil "+soil+" freezes desert rules "+desertRules+" ("+got+")");
            }
            {   // the game keeps only declared world settings (WorldConfig.loadWorldConfigValues): undeclared, a play style's "real" is dropped
                using var wcd=System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"worldconfig.json"))); var a=wcd.RootElement.GetProperty("worldConfigAttributes").EnumerateArray().Where(x=>x.GetProperty("code").GetString()=="earthDeserts").ToList();
                Check(a.Count==1&&a[0].GetProperty("default").GetString()=="off"&&!a[0].GetProperty("onCustomizeScreen").GetBoolean()&&a[0].GetProperty("onlyDuringWorldCreate").GetBoolean(),
                    "EA-0251: worldconfig.json declares earthDeserts (default off, not on the tab, new worlds only), or the game drops it");
            }
            foreach(var (soil,flood) in new[]{("realistic",TerrainModel.FloodGreenRulesVersion),("vanilla",TerrainModel.FloodGreenRulesVersion),("climate",0)})
            {
                var d=new TreeAttribute();d.SetString("earthSoil",soil);
                int got=Freeze(d,new EarthMapConfig(),data).FloodGreenRules;
                Check(got==flood,"EA-0188: soil "+soil+" freezes flood green rules "+flood+" ("+got+")");
                int border=Freeze(d,new EarthMapConfig(),data).DesertEdgeRules;
                Check(border==(flood>0?DesertEdge.RulesVersion:0),"EA-0482: soil "+soil+" freezes desert edge rules ("+border+")");
                int site=Freeze(d,new EarthMapConfig(),data).SiteSoilRules, edges=Freeze(d,new EarthMapConfig(),data).SoilEdgeRules;
                Check(edges==(flood>0?Topsoil.EdgeRulesVersion:0),"EA-0469: soil "+soil+" freezes soil edge rules ("+edges+")");
                Check(site==(flood>0?SiteNiche.SoilRulesVersion:0),"EA-0472: soil "+soil+" freezes site soil rules ("+site+")");
            }
            foreach(var (coasts,cuts) in new[]{(true,1),(false,0)})
            {
                var d=new TreeAttribute();d.SetString(WorldOptions.ElevationKey,"glo90");
                int got=Freeze(d,new EarthMapConfig{Coasts=coasts},data).CanalCutRules;
                Check(got==cuts,"EA-0123: coast outlines "+(coasts?"on":"off")+" freeze canal cut rules "+cuts+" ("+got+")");
            }
            t.SetString("earthDeserts","real");
            Check(Freeze(t,new EarthMapConfig {ExperimentalGroundColumns=true,ExperimentalOreMaps=true},data).DesertRules==0,"EA-0251: a ground-column world keeps its own desert ground");
            Check(full.Topsoil==Topsoil.ClimateOnly&&full.SoilRules==SoilFertility.RulesVersion,"Decision 0105: a ground-column world keeps its own soil whatever the Soil choice (Topsoil "+full.Topsoil+", soil rules "+full.SoilRules+")");
            // (decision 0105) the Soil choice in worlds whose soil vanilla's layers lay: Earth soil saves soil rules 4 and its tier set;
            // climate only keeps soil rules 3 and no Topsoil, as every world before. Realistic tiers is the tab's default from rc.13
            // (the author, 21 November 2026), and a world config without the key or with another value gets it too
            foreach(var (rocks,soil,wantSoil) in new[]{("regional","realistic",Topsoil.RealisticTiers),("vanilla","vanilla",Topsoil.VanillaTiers),("vanilla","climate",Topsoil.ClimateOnly),("regional",null,Topsoil.RealisticTiers),("vanilla","bad",Topsoil.RealisticTiers)})
            {
                var s=new TreeAttribute();s.SetString(WorldOptions.ElevationKey,"glo90");s.SetString("earthRocks",rocks);if(soil!=null)s.SetString("earthSoil",soil);
                var sp=Freeze(s,new EarthMapConfig(),data);
                Check(sp.Topsoil==wantSoil&&sp.SoilRules==(wantSoil==Topsoil.ClimateOnly?SoilFertility.RulesVersion:Topsoil.RulesVersion)&&sp.RulesNewerThanBuild().Count==0,
                    "Decision 0105: rocks "+rocks+", soil "+(soil??"(no key)")+" saves Topsoil "+wantSoil+" (got "+sp.Topsoil+", soil rules "+sp.SoilRules+")");
            }
            // (decision 0110) roads: with the Earth tab's Roads of 1318 on (the default, the author, 28 November 2026: "GUI shall
            // have option to opt out of roads") and the newest road file in the store, which the world keeps
            {
                var tr=new TreeAttribute();tr.SetString(WorldOptions.ElevationKey,"glo90");
                var off=new TreeAttribute();off.SetString(WorldOptions.ElevationKey,"glo90");off.SetBool(WorldOptions.RoadsKey,false);
                var noFile=ParamsBuilderChecks.NewParams(tr,new EarthMapConfig(),data,384,"100");
                var optedOut=ParamsBuilderChecks.NewParams(off,new EarthMapConfig(),data,384,"100",roadFile:RoadData.Newest.Name);
                var roads=ParamsBuilderChecks.NewParams(tr,new EarthMapConfig(),data,384,"100",roadFile:RoadData.Newest.Name);
                Check(noFile.RoadRules==0&&noFile.RoadFile==null&&optedOut.RoadRules==0&&optedOut.RoadFile==null&&optedOut.RoadDensity==0,
                    "Decision 0110: no roads without the road file, or with Roads of 1318 off on the Earth tab");
                Check(roads.RoadRules==Newest("RoadRules")&&roads.RoadFile==RoadData.Newest.Name&&RoundTrip(roads).RoadFile==RoadData.Newest.Name,
                    "Decision 0110: Roads of 1318 on (the default) with the road file in the store saves the newest roads rules and the file's name ("+roads.RoadRules+", "+roads.RoadFile+")");
            }            // EA-0131 (decision 0061): the streams layer in a new world at 1:25 and finer on full GLO-90 whose streams are "all", not at 1:100,
            // not on the included heights, not with earth.json's StreamsLayer false or its streams "ends"
            Check(full.StreamRules==0,"EA-0131: no streams layer at 1:100 (StreamRules "+full.StreamRules+")");
            // EA-0200 (decision 0098): Smallest stream at 1:25 and finer is the streams layer's smallest: 0 (every stream, as
            // before) at the play styles' 1, less or no number; up to the courses' 20; at 1:50 and coarser no layer, nothing saved
            foreach(var (value,sc,expect) in new (string,string,double)[]{(null,"10",0),("1","10",0),("0","10",0),("lots","10",0),("5","10",5),("12","25",12),("20","10",20),("60","10",20),("5","50",0),("60","100",0)})
            {
                var ts=new TreeAttribute();ts.SetString(WorldOptions.ElevationKey,"glo90");if(value!=null)ts.SetString(WorldOptions.SmallestStreamKey,value);
                var pl=RoundTrip(ParamsBuilderChecks.NewParams(ts,new EarthMapConfig(),data,sc=="10"||sc=="25"?1024:384,sc));
                Check(pl.StreamLayerMinDischarge==expect&&(sc is "50" or "100" || pl.StreamMinDischarge==20),
                    "EA-0200: Smallest stream "+(value??"(no key)")+" at 1:"+sc+" saves the streams layer's smallest "+expect+" (got "+pl.StreamLayerMinDischarge+"), the courses' streams from 20");
            }
            {
                var ti=new TreeAttribute();ti.SetString(WorldOptions.ElevationKey,"glo90");ti.SetInt(WorldOptions.SmallestStreamKey,8);
                Check(ParamsBuilderChecks.NewParams(ti,new EarthMapConfig(),data,1024,"10").StreamLayerMinDischarge==8,"EA-0200: Smallest stream as the slider's int (8) saves 8 at 1:10");
            }
            var ten=ParamsBuilderChecks.NewParams(t,new EarthMapConfig(),data,1024,"10");
            Check(ten.StreamRules==Newest("StreamRules")&&ten.StreamMode=="all","EA-0131: a new 1:10 world on GLO-90 gets the streams layer (StreamRules "+ten.StreamRules+", streams "+ten.StreamMode+")");
            var t25=ParamsBuilderChecks.NewParams(t,new EarthMapConfig(),data,1024,"25");
            Check(t25.StreamRules==Newest("StreamRules"),"EA-0131: a new 1:25 world on GLO-90 gets the streams layer (StreamRules "+t25.StreamRules+")");
            var tc=new TreeAttribute();tc.SetString(WorldOptions.ElevationKey,"glo90coarse");
            // EA-0179 (decision 0098): coarse river rules in new worlds at 1:50 and coarser, not at 1:25 or 1:10: "all" streams
            // from the play style's Smallest stream (one block wide), rivers from 100 m³/s
            foreach(var (sc,wantRules,wantMode,wantQ) in new[]{("10",0,"all",20.0),("25",0,"all",20.0),("50",Newest("CoarseRiverRules"),"all",40.0),("100",Newest("CoarseRiverRules"),"all",100.0),("200",Newest("CoarseRiverRules"),"all",100.0)}){
                var tp=ParamsBuilderChecks.NewParams(t,new EarthMapConfig(),data,384,sc);
                Check(tp.CoarseRiverRules==wantRules&&tp.StreamMode==wantMode&&tp.StreamMinDischarge==wantQ&&tp.RiverMinDischarge==100,
                    "EA-0179: at 1:"+sc+" coarse river rules "+tp.CoarseRiverRules+" ("+wantRules+"), streams "+tp.StreamMode+" from "+tp.StreamMinDischarge+" ("+wantQ+")");
            }
            Check(ParamsBuilderChecks.NewParams(tc,new EarthMapConfig(),data,384,"100").CoarseRiverRules==Newest("CoarseRiverRules"),"EA-0179: the coarse river rules on the included heights too");
            Check(ParamsBuilderChecks.NewParams(t,new EarthMapConfig{Streams="none"},data,384,"100").CoarseRiverRules==0,"EA-0179: earth.json's Streams none keeps the old rules");
            Check(RiverNetwork.CoarseRulesVersion==2&&Newest("CoarseRiverRules")==2,
                "EA-0179: new worlds record coarse river rules 2 (rivers to their end, head streams, the steep streams' lag)");
            Check(ParamsBuilderChecks.NewParams(t,new EarthMapConfig(),data,1024,"10").RiverDeltas==3&&ParamsBuilderChecks.NewParams(t,new EarthMapConfig(),data,384,"100").RiverDeltas==3,
                "EA-0179: new worlds at every scale get delta rules 3 (the Atchafalaya, the Damietta branch)");
            Check(ParamsBuilderChecks.NewParams(tc,new EarthMapConfig(),data,1024,"10").StreamRules==0,"EA-0131: no streams layer on the included heights");
            Check(ParamsBuilderChecks.NewParams(t,new EarthMapConfig{StreamsLayer=false},data,1024,"10").StreamRules==0,"EA-0131: earth.json's StreamsLayer false leaves it out");
            Check(ParamsBuilderChecks.NewParams(t,new EarthMapConfig{Streams="ends"},data,1024,"10").StreamRules==0,"EA-0131: streams \"ends\" leaves it out");
        }
    }
    // a world at this build's newest everywhere passes; one step above in any field is named
    var newest=new EarthParams();
    void Set(EarthParams q,string name,int v)=>typeof(EarthParams).GetField(name).SetValue(q,v);
    foreach(var r in newest.RulesAgainstBuild().ToList())Set(newest,r.Name,r.Newest);
    Check(newest.RulesNewerThanBuild().Count==0,"a world at this build's newest rules is not refused");
    foreach(var r in new EarthParams().RulesAgainstBuild().ToList()){
        var q=RoundTrip(newest);Set(q,r.Name,r.Newest+1);
        Check(q.RulesNewerThanBuild().Count==1 && q.RulesNewerThanBuild()[0].StartsWith(r.Name+" "),"a world saved with "+r.Name+" above this build's is refused");
    }
    var rec=RoundTrip(new EarthParams {Enabled=true,CreatedWith="2.0.0-rc.13",LastSavedWith="2.0.0"});
    Check(rec.CreatedWith=="2.0.0-rc.13" && rec.LastSavedWith=="2.0.0" && RoundTrip(new EarthParams()).CreatedWith==null,"CreatedWith and LastSavedWith are saved; older worlds have none");
    // FP-04: a field of a newer Earth (here 300, a varint 1) is seen, and kept when the params are saved again
    var withNew=new EarthParams {Enabled=true,GenFixRules=4};
    byte[] bytes;
    using(var ms=new MemoryStream()){ProtoBuf.Serializer.Serialize(ms,withNew);ms.Write(new byte[]{0xE0,0x12,0x01});bytes=ms.ToArray();}
    var read=ProtoBuf.Serializer.Deserialize<EarthParams>(new MemoryStream(bytes));
    Check(read.HasUnknownFields && read.GenFixRules==4 && !RoundTrip(withNew).HasUnknownFields,"FP-04: a field this build doesn't know is seen; a record of known fields has none");
    byte[] again;
    using(var ms=new MemoryStream()){ProtoBuf.Serializer.Serialize(ms,read);again=ms.ToArray();}
    Check(again.Length==bytes.Length && ProtoBuf.Serializer.Deserialize<EarthParams>(new MemoryStream(again)).HasUnknownFields,"FP-04: saved again, the unknown field is kept ("+again.Length+" of "+bytes.Length+" bytes)");
}
PackageChecks.Run(root, Check);
Climate1318Checks.Run(root, Check);
ModDbChecks.Run(root, Check);
ConfigStoreChecks.Run(Check);
ConfigCompatChecks.Run(root, Check);
WorldUpgradeChecks.Run(Check);
ParamsBuilderChecks.Run(root, Check);
SettingsScreenChecks.Run(root, Check);
RocksAndOresChecks.Run(root, Check);
ForPlayersChecks.Run(Check);
Console.WriteLine($"Earth world options: {checks} checks passed.");
return Program.SkippedChecks > 0 ? 3 : 0;

partial class Program
{
    internal static int SkippedChecks;
    internal static void Skip(int count, string what)
    {
        SkippedChecks += count;
        Console.WriteLine($"SKIPPED {count}: {what}");
    }

    /// <summary>EarthParams' fields by protobuf number: number, name, type (ER-24). Append only.</summary>
    const string PinnedParamsTable = @"1 Version Int32
2 Enabled Boolean
3 RingStart Double
4 RingLength Double
5 Wraps Boolean
6 Gutter Double
7 EquatorZ Double
8 BlocksPerDegreeZ Double
9 SeamLon0 Double
10 Cylinder Boolean
11 MapHeight Int32
12 SeaLevel Int32
13 TopY Double
14 LandH0 Double
15 MaxDepth Double
16 SeaD0 Double
17 GutterSeabedY Int32
18 NoiseSeed Int64
19 DetailScale Double
20 Zones List`1
21 SpawnLat Double
22 SpawnLon Double
23 SpawnX Int32
24 SpawnZ Int32
25 StoryPlaced Boolean
26 ExtendTemperature Boolean
27 RealSeasons Boolean
28 Rivers Boolean
29 RiverMinDischarge Double
30 RiverWidthScale Double
31 RiverRelief Double
32 StreamMode String
33 StreamMinDischarge Double
34 RiverStraighten Double
35 RiverSmoothWidths Double
36 RegionalTrees Boolean
37 TreeRulesVersion Int32
38 RegionalGeology Boolean
39 GeologyRulesVersion Int32
40 GeologyProviderSignature String
41 RegionalFauna Boolean
42 FaunaRulesVersion Int32
43 IncludeExtinctAnimals Boolean
44 RegionalOres Boolean
45 OreRulesVersion Int32
46 OreSettingsJson String
47 OreDataSignature String
48 GeologyTransitionBlocks Double
49 TerrainPlanSignature String
50 GutterBridges Boolean
51 RiverFalls Int32
52 RiverChannels Int32
53 Canals String
55 Islands Int32
56 MinIslandBlocks Double
57 RiverEnds Int32
58 ClimateRules Int32
59 MinSeaDepth Int32
60 LakeShores Int32
61 Coasts Int32
62 RiverDeltas Int32
63 RiverWidths Int32
64 GutterSeabed Int32
65 Weather Boolean
66 WeatherPace Double
67 RainFrequency Double
68 StormFrequency Double
69 WeatherRules Int32
70 ClimateData Int32
71 WeatherDataSignature String
72 WeatherLocalSun Boolean
73 RiverPoolLayout Int32
74 LinearLand Boolean
75 LocalAlpineEcology Boolean
76 PhysicalRockExposure Boolean
77 TerrainProfile String
78 VanillaFaunaRanges Int32
79 FineRain Int32
80 Summits Int32
81 Glaciers Int32
82 AlpineSurfaceRules Int32
83 PeakCatalogSignature String
84 AridRiverRules Int32
85 StraitRules Int32
86 ReservoirRules Int32
87 CreationOptionsVersion Int32
88 FaunaRangeProfile String
89 SummitMinElevation Int32
90 NoRiverRapids Boolean
91 PlacementRules Int32
92 SoilRules Int32
93 RockFloorDepth Int32
95 FineElevation Int32
96 CoarseElevation Int32
97 RiverCourses Int32
98 DetailRules Int32
99 ChickensByRange Boolean
100 LakeOutlets Int32
101 SeaReferee Int32
102 LakeOutlines Int32
103 RiverOutlines Int32
104 GeothermalRules Int32
105 DamRules Int32
106 Works1318 Int32
107 DepositSet Int32
108 TemperatureRangeFrozen Int32
109 WeatherDataMade String
120 GroundCoverRules Int32
121 ZoneRules Int32
122 MoistureRules Int32
123 GrassWinterRules Int32
124 FireRules Int32
125 WetlandRules Int32
126 PondRules Int32
127 ChannelRules Int32
128 AridityRules Int32
129 SpringRules Int32
190 GroundColumns Int32
191 GroundDepth String
192 GroundData Int32
193 OreLayers Int32
194 WaterTableRules Int32
195 OreRules Int32
196 PerennialRules Int32
197 FlowRules Int32
198 ShoreZoneRules Int32
199 ShoreRules Int32
200 GenFixRules Int32
201 WeatherModelRules Int32
202 VanillaBiomes Int32
203 CraftingRules Int32
204 SiteRules Int32
205 CreatedWith String
206 LastSavedWith String
209 WeatherGroundSignature String
210 SeasonRules Int32
212 Climate1318 Int32
215 StreamRules Int32
216 CoarseRiverRules Int32
217 RiverWidthMultiplier Double
218 DepositDepthRules Int32
219 VanillaStrataRules Int32
220 LakeRules Int32
221 Topsoil Int32
222 StreamLayerMinDischarge Double
223 RockSet Int32
224 RoadRules Int32
225 RoadFile String
226 RoadDensity Double
227 ForestRules Int32
229 BranchRaise Int32
231 RiverMeadows Int32
232 GrazedMeadows Int32
233 ForestFires Int32
234 BauxiteRules Int32
235 DeepOceanRules Int32
236 RoadMeadows Int32
237 RealBauxite Boolean
238 MeadowFill Int32
239 MeadowRange Int32
240 ForestPattern Int32
241 VanillaVesselSeeds Boolean
242 RealOres Int32
243 RealOreSettings String
244 GridLakeRules Int32
245 DesertRules Int32
250 SaltLakeRules Int32
265 FloodGreenRules Int32
266 CanalCutRules Int32
267 DesertTreeRules Int32
268 WildFruitRules Int32
269 SoilEdgeRules Int32
278 SiteSoilRules Int32
279 ModernReservoirRules Int32
280 PlantLimitRules Int32
281 LakeBeltRules Int32
282 DesertEdgeRules Int32
283 RiverBendRules Int32";
}
