using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace BodilyDesires;

/// <summary>
/// Tracks placed stains and removes them after ~1 in-game day
/// (Calendar.HoursPerDay), persisted via SaveGame mod data
/// (wiki: Modding:SaveGame_ModData; IGameCalendar.TotalHours / HoursPerDay).
/// BreakDecor must receive a BlockFacing — null side NREs in Block.OnBrokenAsDecor
/// (observed in server-main.log). NaturesCall uses BreakDecor(pos) for wash.
/// </summary>
internal sealed class StainLifetimeTracker
{
    private const string SaveKey = "bodilydesires-stains";
    private const int TickIntervalMs = 5000;

    private readonly ICoreServerAPI sapi;
    private readonly List<ActiveStain> activeStains = new();
    private long tickListenerId;

    public StainLifetimeTracker(ICoreServerAPI sapi)
    {
        this.sapi = sapi;
        sapi.Event.SaveGameLoaded += OnSaveGameLoaded;
        sapi.Event.GameWorldSave += OnGameWorldSave;
        tickListenerId = sapi.Event.RegisterGameTickListener(OnTick, TickIntervalMs);
    }

    public void Dispose()
    {
        sapi.Event.SaveGameLoaded -= OnSaveGameLoaded;
        sapi.Event.GameWorldSave -= OnGameWorldSave;
        if (tickListenerId != 0)
        {
            sapi.Event.UnregisterGameTickListener(tickListenerId);
            tickListenerId = 0;
        }
    }

    public void Track(BlockPos pos, BlockFacing face)
    {
        double expireAt = sapi.World.Calendar.TotalHours + sapi.World.Calendar.HoursPerDay;
        int faceIndex = face.Index;

        for (int i = activeStains.Count - 1; i >= 0; i--)
        {
            ActiveStain existing = activeStains[i];
            if (existing.Pos.Equals(pos) && existing.FaceIndex == faceIndex)
            {
                activeStains.RemoveAt(i);
            }
        }

        activeStains.Add(new ActiveStain
        {
            Pos = pos.Copy(),
            FaceIndex = faceIndex,
            ExpireAtTotalHours = expireAt
        });
    }

    private void OnTick(float dt)
    {
        if (activeStains.Count == 0) return;

        double now = sapi.World.Calendar.TotalHours;
        for (int i = activeStains.Count - 1; i >= 0; i--)
        {
            ActiveStain stain = activeStains[i];
            if (now < stain.ExpireAtTotalHours) continue;

            RemoveExpiredStain(stain);
            activeStains.RemoveAt(i);
        }
    }

    private void RemoveExpiredStain(ActiveStain stain)
    {
        try
        {
            BlockFacing side = BlockFacing.ALLFACES[GameMath.Mod(stain.FaceIndex, BlockFacing.ALLFACES.Length)];
            // Pass a real face — BreakDecor(pos, null, ...) NREs in OnBrokenAsDecor.
            if (!sapi.World.BlockAccessor.BreakDecor(stain.Pos, side))
            {
                // Fallback clears any remaining decor on the block (NaturesCall wash pattern).
                sapi.World.BlockAccessor.BreakDecor(stain.Pos);
            }
        }
        catch (Exception e)
        {
            sapi.Logger.Warning("BodilyDesires: failed removing expired stain at {0}: {1}", stain.Pos, e.Message);
            try
            {
                sapi.World.BlockAccessor.BreakDecor(stain.Pos);
            }
            catch
            {
                // Already logged; drop the track entry regardless.
            }
        }
    }

    private void OnSaveGameLoaded()
    {
        activeStains.Clear();
        byte[]? data = sapi.WorldManager.SaveGame.GetData(SaveKey);
        if (data == null || data.Length == 0) return;

        var tree = new TreeAttribute();
        tree.FromBytes(data);
        int count = tree.GetInt("count");
        for (int i = 0; i < count; i++)
        {
            if (tree["s" + i] is not ITreeAttribute entry) continue;

            // Migrate older saves that stored "decor" packed index as face.
            int faceIndex = entry.HasAttribute("face") ? entry.GetInt("face") : entry.GetInt("decor");

            activeStains.Add(new ActiveStain
            {
                Pos = new BlockPos(entry.GetInt("x"), entry.GetInt("y"), entry.GetInt("z")),
                FaceIndex = faceIndex,
                ExpireAtTotalHours = entry.GetDouble("expire")
            });
        }

        sapi.Logger.Notification("BodilyDesires: loaded {0} timed stain(s).", activeStains.Count);
    }

    private void OnGameWorldSave()
    {
        var tree = new TreeAttribute();
        tree.SetInt("count", activeStains.Count);
        for (int i = 0; i < activeStains.Count; i++)
        {
            ActiveStain stain = activeStains[i];
            var entry = new TreeAttribute();
            entry.SetInt("x", stain.Pos.X);
            entry.SetInt("y", stain.Pos.Y);
            entry.SetInt("z", stain.Pos.Z);
            entry.SetInt("face", stain.FaceIndex);
            entry.SetDouble("expire", stain.ExpireAtTotalHours);
            tree["s" + i] = entry;
        }

        sapi.WorldManager.SaveGame.StoreData(SaveKey, tree.ToBytes());
    }

    private sealed class ActiveStain
    {
        public BlockPos Pos = null!;
        public int FaceIndex;
        public double ExpireAtTotalHours;
    }
}
