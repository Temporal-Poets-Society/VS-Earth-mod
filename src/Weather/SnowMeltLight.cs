using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace EarthMap
{
    /// <summary>
    /// Server, every Earth world (EA-0063): light where snow melts away. Vanilla's snow accumulation
    /// (WeatherSimulationSnowAccum) swaps melting snow through a bulk block accessor made without relighting
    /// (GetBlockAccessorBulkMinimalUpdate); a snow block (snowblock, lightAbsorption left at the default, opaque) that melts
    /// to air or a thin snow layer leaves its cell with the sunlight it had as a solid block, none, and the rock around it
    /// lies pitch-black in daylight. Earth's alpine pass lays snow blocks one or two deep in the nival zone, so where the
    /// game's summer is warmer than the zone the melting shows along every snow line (the Matterhorn's ridges).
    /// A postfix on Block.PerformSnowLevelUpdate (no event says a block melted) notes each snow cell whose light absorption
    /// drops; a tick on the main thread, after vanilla's bulk commit, hands it to the game's own relight
    /// (IBlockAccessor.MarkAbsorptionChanged: sunlight spreads down and out from the cell, and the chunks go to the clients).
    /// That relight runs on the game's relight thread, which is paused from the start of a shutdown, so the cells still
    /// waiting then are relit at once, before the mods are disposed and the world saved (EA-0298).
    /// Patches already dark from before: /earth relight.
    /// </summary>
    public class SnowMeltLight : ModSystem
    {
        const string HarmonyId = "earth.snowmeltlight";

        /// <summary>A melted cell: where, the light absorption it had, and how often it was tried while its chunk was not loaded.</summary>
        internal readonly record struct Melted(BlockPos Pos, int OldAbsorption, int Tries);

        static readonly ConcurrentQueue<Melted> queue = new();
        static volatile bool on;
        /// <summary>/earth snowlight off: the relight paused for a comparison in game (on again with /earth snowlight on).</summary>
        internal static volatile bool Paused;
        /// <summary>The patch is in (it stays for the process; it does nothing while no Earth world runs).</summary>
        static bool patched;
        /// <summary>At most this many cells wait; cells melting beyond it are not noted.</summary>
        const int MaxQueued = 200_000;
        /// <summary>At most this many cells are handed to the game's relight per tick (8,192 a second); the rest wait for the next
        /// ticks, so that a snowfield melting at once does not stall one server tick.</summary>
        internal const int RelightPerTick = 4096;
        /// <summary>At shutdown, the relight stops starting new boxes after this long on the main thread (each box a full relight
        /// of 3 x 3 chunk columns); the cells of the boxes left stay dark until /earth relight.</summary>
        internal const int ShutdownBudgetMs = 2000;
        /// <summary>How often a cell whose chunk is not loaded yet (melted as its chunk loaded) is tried again.</summary>
        internal const int MaxTries = 20;

        ICoreServerAPI sapi;
        /// <summary>Supplied by EarthMapSystem.Start before this system's StartServerSide; null if Earth's host did not start.</summary>
        EarthRoot root;
        System.Func<Harmony, bool> bind;
        long tickId;
        bool failed;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        internal void Wire(EarthRoot root, System.Func<Harmony, bool> bind) { this.root = root; this.bind = bind; }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            // a pause from /earth snowlight off belongs to the world it was given in (ER-22)
            Paused = false;
            // ER-18: on at once when the params are set (the half-second tick stays: it relights the queue)
            if (root != null) root.ParamsReady += _ => Tick();
            api.Event.SaveGameLoaded += () => tickId = api.Event.RegisterGameTickListener(_ => Tick(), 500, 1000);
            // the game's shutdown stage runs before it disposes the mods and saves the world, with the chunks still loaded
            api.Event.ServerRunPhase(EnumServerRunPhase.Shutdown, RelightAtShutdown);
        }

        public override void Dispose()
        {
            if (sapi != null && tickId != 0) sapi.Event.UnregisterGameTickListener(tickId);
            on = false;
            queue.Clear();
            base.Dispose();
        }

        void Tick()
        {
            try
            {
                bool earthWorld = root?.Params is { Enabled: true };
                if (earthWorld && !on && !failed)
                {
                    if (!patched)
                    {
                        if (!(bind?.Invoke(new Harmony(HarmonyId)) ?? false)) { failed = true; return; }
                        patched = true;
                    }
                    on = true;
                }
                else if (!earthWorld) on = false;
                if (on) Relight();
            }
            catch (Exception e)
            {
                failed = true;
                on = false;
                Mod.Logger.Error("Earth Map: relighting melted snow stopped for this session: {0}", e);
            }
        }

        /// <summary>The cells noted since the last tick, through the game's relight (main thread, after vanilla's commit).</summary>
        void Relight()
        {
            var ba = sapi.World.BlockAccessor;
            Drain(queue, RelightPerTick, Loaded, m =>
            {
                int now = Absorption(ba, m.Pos);
                if (now < m.OldAbsorption) ba.MarkAbsorptionChanged(m.OldAbsorption, now, m.Pos);
            });
        }

        /// <summary>The game's shutdown stage: the cells still waiting, relit on this thread (a relight handed to the game now
        /// would wait on its paused relight thread and be lost), so that the save keeps their light.</summary>
        void RelightAtShutdown()
        {
            // vanilla does not catch here, and an exception would skip the rest of the shutdown stage, the save included
            try
            {
                if (!on || queue.IsEmpty) return;
                var ba = sapi.World.BlockAccessor;
                var boxes = ShutdownBoxes(queue, Loaded, m => Absorption(ba, m.Pos) < m.OldAbsorption);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                var (relit, left) = RelightWithin(boxes, (min, max) => sapi.WorldManager.FullRelight(min, max, true), () => clock.ElapsedMilliseconds, ShutdownBudgetMs);
                if (left > 0) Mod?.Logger.Warning("Earth Map: {0} cells where snow melted just before the shutdown stay dark (relit {1} of {2} areas in {3} ms); /earth relight there.",
                    left, relit, boxes.Count, clock.ElapsedMilliseconds);
            }
            catch (Exception e)
            {
                Mod?.Logger.Error("Earth Map: relighting melted snow at shutdown failed: {0}", e);
            }
        }

        bool Loaded(BlockPos pos) => sapi.WorldManager.GetMapChunk(pos.X / GlobalConstants.ChunkSize, pos.Z / GlobalConstants.ChunkSize) != null;

        static int Absorption(IBlockAccessor ba, BlockPos pos) => ba.GetBlock(pos).GetLightAbsorption(ba, pos);

        /// <summary>At most <paramref name="budget"/> cells: each one whose chunk is loaded to <paramref name="relight"/>, the
        /// others back to the end of the queue until <see cref="MaxTries"/>.</summary>
        internal static void Drain(ConcurrentQueue<Melted> cells, int budget, System.Func<BlockPos, bool> loaded, Action<Melted> relight)
        {
            for (int n = Math.Min(cells.Count, budget); n > 0 && cells.TryDequeue(out var m); n--)
            {
                if (!loaded(m.Pos))
                {
                    if (m.Tries < MaxTries) cells.Enqueue(m with { Tries = m.Tries + 1 });
                    continue;
                }
                relight(m);
            }
        }

        /// <summary>One full relight at shutdown: the box handed to the game and the cells it relights.</summary>
        internal readonly record struct ShutdownBox(BlockPos Min, BlockPos Max, int Cells);

        /// <summary>Empties the queue into the boxes to relight. The game's full relight of a box adds 32 blocks on each side,
        /// so a box on one chunk column relights its eight neighbours too: the columns with cells are covered by 3 x 3 squares,
        /// greedily from the lowest X, then Z, one box per square on its centre column, from its lowest cell to its highest.
        /// Cells whose chunk is not loaded, or no darker than before, are dropped.</summary>
        internal static List<ShutdownBox> ShutdownBoxes(ConcurrentQueue<Melted> cells, System.Func<BlockPos, bool> loaded, System.Func<Melted, bool> darker)
        {
            const int size = GlobalConstants.ChunkSize;
            var columns = new Dictionary<(int X, int Z, int Dim), (int MinY, int MaxY, int Cells)>();
            while (cells.TryDequeue(out var m))
            {
                if (!loaded(m.Pos) || !darker(m)) continue;
                var key = (m.Pos.X / size, m.Pos.Z / size, m.Pos.dimension);
                columns[key] = columns.TryGetValue(key, out var c) ? (Math.Min(c.MinY, m.Pos.Y), Math.Max(c.MaxY, m.Pos.Y), c.Cells + 1) : (m.Pos.Y, m.Pos.Y, 1);
            }
            var boxes = new List<ShutdownBox>();
            foreach (var key in columns.Keys.OrderBy(k => k.Dim).ThenBy(k => k.X).ThenBy(k => k.Z).ToList())
            {
                if (!columns.ContainsKey(key)) continue;
                int cx = key.X + 1, cz = key.Z + 1, minY = int.MaxValue, maxY = int.MinValue, n = 0;
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                        if (columns.Remove((cx + dx, cz + dz, key.Dim), out var c)) { minY = Math.Min(minY, c.MinY); maxY = Math.Max(maxY, c.MaxY); n += c.Cells; }
                boxes.Add(new ShutdownBox(new BlockPos(cx * size, minY, cz * size, key.Dim), new BlockPos(cx * size + size - 1, maxY, cz * size + size - 1, key.Dim), n));
            }
            return boxes;
        }

        /// <summary>Relights the boxes in turn until <paramref name="budgetMs"/> has passed (a box already started finishes);
        /// the boxes relit, and the cells of those left.</summary>
        internal static (int Relit, int CellsLeft) RelightWithin(List<ShutdownBox> boxes, System.Action<BlockPos, BlockPos> relight, System.Func<long> elapsedMs, long budgetMs)
        {
            int relit = 0, left = 0;
            foreach (var b in boxes)
            {
                if (elapsedMs() >= budgetMs) { left += b.Cells; continue; }
                relight(b.Min, b.Max);
                relit++;
            }
            return (relit, left);
        }

        /// <summary>Postfix on Block.PerformSnowLevelUpdate (the main thread, or a chunk thread as a column loads): a snow block
        /// giving way to a block that lets more light through is noted.</summary>
        internal static void SnowPostfix(Block __instance, BlockPos pos, Block newBlock)
        {
            if (!on || Paused || newBlock == null || pos == null || __instance.BlockMaterial != EnumBlockMaterial.Snow || newBlock.Id == __instance.Id) return;
            if (newBlock.LightAbsorption >= __instance.LightAbsorption || queue.Count >= MaxQueued) return;
            queue.Enqueue(new Melted(pos.Copy(), __instance.LightAbsorption, 0));
        }

        /// <summary>/earth relight [radius]: the game's full relight of the loaded chunks around a place (patches dark from
        /// snow that melted before this fix, or in another session). Returns the box relit.</summary>
        internal static string FullRelight(ICoreServerAPI api, BlockPos at, int radius)
        {
            radius = Math.Clamp(radius, 1, 128);
            int maxY = api.WorldManager.MapSizeY - 1;
            var min = new BlockPos(at.X - radius, Math.Max(0, at.Y - radius), at.Z - radius);
            var max = new BlockPos(at.X + radius, Math.Min(maxY, at.Y + radius), at.Z + radius);
            api.WorldManager.FullRelight(min, max, true);
            return $"{min.X},{min.Y},{min.Z} to {max.X},{max.Y},{max.Z}";
        }

        /// <summary>Explicit, so that moving a file cannot reorder the systems that shared the default 0.1.</summary>
        public override double ExecuteOrder() => 0.100007;
    }
}
