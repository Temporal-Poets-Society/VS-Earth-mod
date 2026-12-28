using System;
using System.Linq;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>The data sets a world's rock and ground read from Earth's data release, fetched before the first chunk: rules
    /// 4's 30″ rock set and ground columns' 30″ ground sets. Each world decides once, at its creation, and keeps that.</summary>
    static class GeologyDownloads
    {
        /// <summary>
        /// (EA-0198, decision 0106) The 30″ rock set of a geology rules 4 world, fetched into ModData/earth/ground before the
        /// first chunk. A new world (RockSet 0) whose source lacks the set (none set, or not there) is saved with rules 3 for
        /// good, so its rock never mixes the two maps; any other failure stops the start (nothing is saved, the next start
        /// tries again). A rules 4 world whose set went missing or damaged fetches it again, and stops if it can't.
        /// <paramref name="stop"/>: the server is stopping; geology stays off.
        /// </summary>
        public static RockMap RockSet(ICoreServerAPI api,ILogger log,EarthRoot core,EarthParams p,ref int version,out bool stop)
        {
            stop=false;
            string folder=EarthGround.DataFolder,repo=core.Config?.GroundRepo;
            var sets=GroundDownloader.RockSets;
            GroundDownloader.Result got;
            string error=null;
            try
            {
                got=GroundDownloader.Missing(folder,true,sets).Count==0?GroundDownloader.Result.Here
                    :GroundDownloader.Get(folder,repo,s=>log.Notification("Earth rock map: {0}",s),core?.Stopping??default,sets,(s,p)=>core?.Screen?.Invoke("Earth rock map: "+s,p));
            }
            catch(Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or OperationCanceledException or System.Net.Http.HttpRequestException or AggregateException)
            {
                error=e.Message;
                got=GroundDownloader.Result.Failed;
                if(e is OperationCanceledException && core?.Stopping.IsCancellationRequested==true){stop=true;return null;}
            }
            string where=System.IO.Path.Combine(folder,GroundDownloader.Subfolder);
            if(p.RockSet==0 && got==GroundDownloader.Result.Lacking)
            {
                log.Warning("Earth geology: the 30\" rock map can't be had ({0}); this new world uses geology rules v3 (GLiM's 0.5-degree map) for good. New worlds try again.",
                    string.IsNullOrWhiteSpace(repo)?"GroundRepo in earth.json is empty":"the source doesn't have it, see above");
                p.GeologyRulesVersion=version=RegionalGeologyCatalog.GridRulesVersion;
                core.SaveParams();
                return null;
            }
            if(got!=GroundDownloader.Result.Here)
            {
                log.Error("Earth geology: {0}; the server stops before the game runs (nothing is saved).",p.RockSet==0
                    ?"the 30\" rock map could not be fetched into "+where+" ("+(error??"see above")+"). Start again once the server reaches "+(string.IsNullOrWhiteSpace(repo)?GroundDownloader.Release:repo)+", or put "+sets[0].Name+" from "+GroundDownloader.Release+" there"
                    :"this world was made with the 30\" rock map, but "+sets[0].Name+" is missing from "+where+" and could not be had ("+(error??"see above")+"); put it there from "+GroundDownloader.Release+", or let Earth fetch it (GroundRepo in earth.json), and start again");
                api.Server.ShutDown();
                stop=true;
                return null;
            }
            var map=new RockMap(sets[0].Name,GroundTile.ReadAllFromFile(GroundDownloader.PathOf(folder,sets[0])));
            if(p.RockSet==0)
            {
                p.RockSet=GroundDownloader.RockSetVersion;
                core.SaveParams();
                log.Notification("Earth geology: this new world reads the 30\" rock map {0} ({1} tiles) in {2}.",sets[0].Name,map.Count,where);
            }
            return map;
        }

        /// <summary>
        /// Whether this ground-columns world reads the 30″ ground sets (EarthParams.GroundData; global-design section 9). A new
        /// world decides once, before its first chunk: missing sets are fetched from GroundRepo (the server waits; 172 MB from
        /// Earth's data release), and a world whose source lacks them (none set, or not there) keeps the ground pack's 2′ sets
        /// for good, so its cover never mixes the two; a fetch that fails otherwise stops the server (review A3). A 30″ world
        /// whose sets went missing fetches them again, and stops if it can't. Worlds made before this read whatever sets the
        /// machine has, as they did. "New" is the world Earth created in this start (EarthRoot.CreatedThisStart), not
        /// SaveGame.IsNew: a new world whose first start stopped (its data could not be had) is created on its second start,
        /// when the game no longer calls it new (adversarial review A1).
        /// </summary>
        public static bool GroundSets(ICoreServerAPI api,ILogger log,EarthRoot core,EarthParams p)
        {
            string folder=EarthGround.DataFolder,repo=core.Config?.GroundRepo;
            if(p.GroundData==0 && !core.CreatedThisStart)
            {
                // (EA-0116 D-L9) checked by their SHA-256 too, as a 30" world's are: a set that is here but damaged failed at its
                // first column read (the chunk noted, the server stopped: late); it is fetched again before the game runs, and
                // the server stops if it can't be. A set that isn't here stays away, as these worlds always had it.
                var damaged=GroundDownloader.Missing(folder,true).Where(s=>System.IO.File.Exists(GroundDownloader.PathOf(folder,s))).ToList();
                if(damaged.Count>0)
                {
                    string names=string.Join(", ",damaged.Select(s=>s.Name));
                    GroundDownloader.Result again;
                    try{again=GroundDownloader.Get(folder,repo,s=>log.Notification("Earth ground sets: "+s),core?.Stopping??default,damaged);}
                    catch(Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or OperationCanceledException or System.Net.Http.HttpRequestException or AggregateException)
                    {
                        log.Warning("Earth ground sets: {0}",e.Message);
                        again=GroundDownloader.Result.Failed;
                    }
                    if(again!=GroundDownloader.Result.Here)
                    {
                        log.Error("Earth ground columns: the 30\" ground set(s) {0} in {1} are damaged and could not be fetched again. The server stops before the game runs (nothing is saved); put the files from {2} there, or let Earth fetch them (GroundRepo in earth.json), and start again.",
                            names,System.IO.Path.Combine(folder,GroundDownloader.Subfolder),GroundDownloader.Release);
                        api.Server.ShutDown();
                        return false;
                    }
                    log.Notification("Earth ground columns: the damaged 30\" ground set(s) {0} were fetched again.",names);
                }
                bool here=GroundDownloader.Missing(folder,false).Count==0;
                log.Notification("Earth ground columns: this world was made before Earth recorded its ground sets; it reads the 30\" sets {0}.",here?"on this machine":"that are here (not all of them are)");
                return true;
            }
            if(p.GroundData==GroundDownloader.TwoMinuteOnly)
            {
                log.Notification("Earth ground columns: this world was made with the ground pack's 2' sets and keeps them; the 30\" sets are not read.");
                return false;
            }
            GroundDownloader.Result got;
            string error=null;
            // checked against their SHA-256, also for a saved 30″ world: a damaged file of the same size would change its ground
            try{got=GroundDownloader.Missing(folder,true).Count==0?GroundDownloader.Result.Here:GroundDownloader.Get(folder,repo,s=>log.Notification("Earth ground sets: {0}",s),core?.Stopping??default,null,(s,p)=>core?.Screen?.Invoke("Earth ground sets: "+s,p));}
            catch(Exception e) when (e is System.IO.IOException or UnauthorizedAccessException or OperationCanceledException or System.Net.Http.HttpRequestException or AggregateException)
            {
                if(e is OperationCanceledException && core?.Stopping.IsCancellationRequested==true)
                {
                    log.Notification("Earth ground sets: the download stopped with the server; it resumes at the next start (nothing is saved).");
                    return false;
                }
                error=e.Message;
                log.Warning("Earth ground sets: {0}",e.Message);
                got=GroundDownloader.Result.Failed;
            }
            string sets=System.IO.Path.Combine(folder,GroundDownloader.Subfolder);
            // review A3: only the source's answer that it can't have them (none set, or it doesn't have a set) decides a new
            // world's ground for good; a failure that may pass stops the server before the game runs (nothing is saved, the
            // world is created again at the next start), and a 30" world never goes on with the 2' sets
            if(p.GroundData==0 && got!=GroundDownloader.Result.Failed)
            {
                bool ok=got==GroundDownloader.Result.Here;
                p.GroundData=ok?GroundDownloader.SetsVersion:GroundDownloader.TwoMinuteOnly;
                core.SaveParams();
                if(ok)log.Notification("Earth ground columns: this new world reads the 30\" ground sets (release egts-v1) in {0}.",sets);
                else log.Warning("Earth ground columns: the 30\" ground sets can't be had ({0}); this new world uses the ground pack's 2' sets for good, so its cover stays one kind. New worlds try again.",
                    string.IsNullOrWhiteSpace(repo)?"GroundRepo in earth.json is empty":"the source doesn't have them, see above");
                return ok;
            }
            if(got==GroundDownloader.Result.Here)return true;
            log.Error("{0}",p.GroundData==0
                ?"Earth ground columns: the 30\" ground sets could not be fetched into "+sets+" ("+(error??"see above")+"). The server stops, so that a failure that may pass doesn't leave this new world with the 2' sets for good; nothing is saved, start again once the server reaches "+(string.IsNullOrWhiteSpace(repo)?GroundDownloader.Release:repo)+", or put the three files from "+GroundDownloader.Release+" there."
                :"Earth ground columns: this world was made with the 30\" ground sets, but they are missing from "+sets+" and could not be had ("+(error??"see above")+"). The server stops, so that no chunk of this world gets the 2' sets; put the three files from "+GroundDownloader.Release+" there, or let Earth fetch them (GroundRepo in earth.json), and start again.");
            api.Server.ShutDown();
            return false;
        }
    }
}
