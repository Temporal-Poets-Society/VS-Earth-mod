using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using EarthMap.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace EarthMap
{
    /// <summary>
    /// Geology Additions' child deposits in Earth worlds with regional geology: pads each child's grade list as the native
    /// parent generator clamps it, and drops unresolved hosts, which prevents a native crash (at world start and after every
    /// deposit reload). Other worlds keep GA's deposit generators as they are.
    /// </summary>
    static class GeologyAdditionsGrades
    {
        public static void Normalize(ICoreServerAPI api, ILogger log, EarthOres.IVanillaTables vanillaOres, GenDeposits generator = null)
        {
            var provider=api.ModLoader.Mods.FirstOrDefault(m=>m.Info?.ModID=="geoaddons");
            if(provider==null)return;
            generator??=api.ModLoader.GetModSystem<GenDeposits>();
            // vanilla's host and indicator tables through the ore area's adapter (OreVanilla), null when changed
            if(generator?.Deposits==null || !vanillaOres.HostTables || !vanillaOres.IndicatorTables)
            {
                log.Warning("Earth GA child-grade adapter is unavailable on this game version (deposits resolved={0}); Geology Additions {1} runs unmodified.",generator?.Deposits!=null,provider.Info.Version);
                return;
            }
            if(provider.Info.Version!="1.4.8")
                log.Notification("Earth GA child-grade adapter: Geology Additions {0} (reviewed: 1.4.8); applying the same crash-only clamp.",provider.Info.Version);
            int padded=0,omitted=0;
            foreach(var parent in generator.Deposits)
            {
                if(parent?.ChildDeposits==null)continue;
                foreach(var child in parent.ChildDeposits)
                {
                    if(child?.GeneratorInst is not ChildDepositGenerator childGen)continue;
                    if(vanillaOres.HostTable(childGen) is not Dictionary<int,ResolvedDepositBlock> byHost)continue;
                    var bySurface=vanillaOres.IndicatorTable(childGen);
                    int grades=Math.Max(1,childGen.PlaceBlock?.AllowedVariants?.Length??1);
                    foreach(var entry in byHost.ToArray())
                    {
                        var blocks=entry.Value?.Blocks;
                        string host=entry.Key>=0 && entry.Key<api.World.Blocks.Count ? api.World.Blocks[entry.Key]?.Code?.ToString() : entry.Key.ToString(CultureInfo.InvariantCulture);
                        bool missingSurface=childGen.SurfaceBlock!=null && (bySurface==null || !bySurface.TryGetValue(entry.Key,out var indicator)||indicator?.Blocks?.Length is not >0);
                        if(blocks?.Length is not >0 || missingSurface)
                        {
                            byHost.Remove(entry.Key);
                            omitted++;
                            log.Warning("Earth GA child compatibility: omitted unsupported host {0}, child={1}, parent={2}, source={3}; placement variants={4}, missing indicator={5}.",host,child.Code,parent.Code,parent.fromFile,blocks?.Length??0,missingSurface);
                        }
                        else if(blocks.Length<grades)
                        {
                            entry.Value.Blocks=RegionalGeologyCompatibility.PadChildGrades(blocks,grades);
                            padded++;
                            log.Warning("Earth GA child compatibility: clamped {0} global grades to {1} supported grades for host={2}, child={3}, parent={4}, source={5}.",grades,blocks.Length,host,child.Code,parent.Code,parent.fromFile);
                        }
                    }
                }
            }
            log.Notification("Earth GA {0} child compatibility: {1} host grade arrays normalized; {2} unresolved host entries omitted. Native deposit frequency and supported grades retained.",provider.Info.Version,padded,omitted);
        }
    }
}
