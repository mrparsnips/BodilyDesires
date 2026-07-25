using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace BodilyDesires;

public class BodilyDesiresModSystem : ModSystem
{
    private const float LookReachBlocks = 10f;

    private const int UriStreamDurationMs = 1600;
    private const int UriStreamTickMs = 80;

    private const int SpoogBurstCount = 3;
    private const int SpoogBurstIntervalMs = 500;
    private const int SpoogStreamDurationMs = 320;
    private const int SpoogStreamTickMs = 80;

    private ICoreServerAPI sapi = null!;
    private StainLifetimeTracker? stainTracker;

    public override void StartServerSide(ICoreServerAPI api)
    {
        this.sapi = api;
        stainTracker = new StainLifetimeTracker(api);

        api.ChatCommands.Create("uri")
            .WithDescription("Initiates the urination bodily function.")
            .RequiresPrivilege(Privilege.chat)
            .HandleWith(OnUriCommand);

        api.ChatCommands.Create("spoog")
            .WithDescription("Initiates the spoog bodily function.")
            .RequiresPrivilege(Privilege.chat)
            .HandleWith(OnSpoogCommand);
    }

    public override void Dispose()
    {
        stainTracker?.Dispose();
        stainTracker = null;
        base.Dispose();
    }

    private TextCommandResult OnUriCommand(TextCommandCallingArgs args)
    {
        IServerPlayer? player = args.Caller.Player as IServerPlayer;
        if (player == null) return TextCommandResult.Error("Only players can use this command.");

        Entity entity = player.Entity;

        // Each pulse re-reads body yaw/position so the stream follows facing while sustained.
        ScheduleStream(
            UriStreamDurationMs,
            UriStreamTickMs,
            tickIndex => SpawnUriStreamPulse(entity),
            onComplete: () =>
            {
                if (TryGetBodyFacingHit(player, out BlockSelection? blockSel) && blockSel != null)
                {
                    PlaceStainDecor(blockSel, "uristain");
                }
            });

        return TextCommandResult.Success("Bodily function activated.");
    }

    private TextCommandResult OnSpoogCommand(TextCommandCallingArgs args)
    {
        IServerPlayer? player = args.Caller.Player as IServerPlayer;
        if (player == null) return TextCommandResult.Error("Only players can use this command.");

        Entity entity = player.Entity;

        for (int burst = 0; burst < SpoogBurstCount; burst++)
        {
            int burstDelayMs = burst * SpoogBurstIntervalMs;
            bool placeStain = burst == SpoogBurstCount - 1;

            sapi.World.RegisterCallback(_ =>
            {
                ScheduleStream(
                    SpoogStreamDurationMs,
                    SpoogStreamTickMs,
                    tickIndex => SpawnSpoogStreamPulse(entity),
                    onComplete: () =>
                    {
                        if (!placeStain) return;
                        if (TryGetBodyFacingHit(player, out BlockSelection? blockSel) && blockSel != null)
                        {
                            PlaceStainDecor(blockSel, "spoogstain");
                        }
                    });
            }, burstDelayMs);
        }

        return TextCommandResult.Success("Bodily function activated.");
    }

    private void ScheduleStream(int durationMs, int tickMs, Action<int> onTick, Action? onComplete = null)
    {
        int tickCount = Math.Max(1, durationMs / tickMs);
        for (int i = 0; i < tickCount; i++)
        {
            int tickIndex = i;
            int delayMs = i * tickMs;
            bool isLast = i == tickCount - 1;

            sapi.World.RegisterCallback(_ =>
            {
                onTick(tickIndex);
                if (isLast) onComplete?.Invoke();
            }, delayMs);
        }
    }

    /// <summary>
    /// Mid-torso origin + horizontal body yaw (EntityPos.Yaw), not head look pitch.
    /// Ahead(pitch, yaw) is the VS EntityPos convention used by GetViewVector / movement.
    /// </summary>
    private static Vec3d GetMidBodyOrigin(Entity entity)
    {
        double midBodyY = entity.LocalEyePos.Y * 0.55;
        return entity.Pos.XYZ.AddCopy(0, midBodyY, 0);
    }

    /// <summary>
    /// Body-facing unit vector with a gentle downward pitch so the stream arcs under gravity.
    /// Character mesh / walk-forward is opposite GetViewVector on XZ: EntityControls.WalkVector
    /// uses (+sin(Yaw), +cos(Yaw)) while GetViewVector/AheadCopy use (-sin, -cos). Flip XZ
    /// (equiv. yaw + PI) so emissions leave the front of the model.
    /// </summary>
    private static Vec3d GetBodyFacingDirection(Entity entity)
    {
        // Positive pitch in GetViewVector aims up (y = sinPitch); slight downward pitch.
        const float streamPitchDown = -0.22f;
        Vec3f look = EntityPos.GetViewVector(streamPitchDown, entity.Pos.Yaw);
        return new Vec3d(-look.X, look.Y, -look.Z).Normalize();
    }

    private bool TryGetBodyFacingHit(IServerPlayer player, out BlockSelection? blockSel)
    {
        Entity entity = player.Entity;
        Vec3d fromPos = GetMidBodyOrigin(entity);
        Vec3d dir = GetBodyFacingDirection(entity);
        Vec3d toPos = fromPos.AddCopy(dir.X * LookReachBlocks, dir.Y * LookReachBlocks, dir.Z * LookReachBlocks);

        blockSel = new BlockSelection();
        EntitySelection? entitySel = new EntitySelection();
        sapi.World.RayTraceForSelection(fromPos, toPos, ref blockSel, ref entitySel);

        if (blockSel != null && blockSel.Position != null)
        {
            return true;
        }

        blockSel = null;
        return false;
    }

    /// <summary>
    /// Narrow sustained fluid pulse from mid-body along body facing, with a slight loft for arc.
    /// Particle knobs from wiki SimpleParticleProperties + NaturesCall pee particles.
    /// </summary>
    private void SpawnUriStreamPulse(Entity playerEntity)
    {
        Vec3d origin = GetMidBodyOrigin(playerEntity);
        Vec3d facing = GetBodyFacingDirection(playerEntity);

        // Slight loft above the aim vector so gravity draws a visible arc.
        var velocity = new Vec3f(
            (float)(facing.X * 2.2),
            (float)(facing.Y * 2.2) + 0.45f,
            (float)(facing.Z * 2.2));

        // Spawn just in front of the torso so particles don't clip the player model.
        var particlePos = origin.AddCopy(facing.X * 0.35, facing.Y * 0.35, facing.Z * 0.35);
        var spray = new Vec3f(0.06f, 0.04f, 0.06f);

        var particles = new SimpleParticleProperties(
            minQuantity: 5f,
            maxQuantity: 5f,
            color: ColorUtil.ToRgba(140, 255, 235, 40),
            minPos: particlePos,
            maxPos: new Vec3d(),
            minVelocity: velocity.AddCopy(new Vec3f(-spray.X, -spray.Y, -spray.Z)),
            maxVelocity: velocity.AddCopy(spray),
            lifeLength: 1.4f,
            gravityEffect: 1.05f,
            minSize: 0.10f,
            maxSize: 0.28f,
            model: EnumParticleModel.Quad
        )
        {
            AddPos = new Vec3d(0.02, 0.02, 0.02),
            AddQuantity = 4f,
            SizeEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -0.5f),
            OpacityEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -70f),
            ShouldDieInLiquid = true,
            ShouldSwimOnLiquid = true,
            Bounciness = 0,
            WithTerrainCollision = true,
            WindAffected = false
        };

        sapi.World.SpawnParticles(particles, null);
    }

    /// <summary>
    /// Narrow viscous spoog pulse from mid-body along body facing, with a slight loft for arc.
    /// Same aim/origin as /uri; slower and lumpier for viscosity.
    /// </summary>
    private void SpawnSpoogStreamPulse(Entity playerEntity)
    {
        Vec3d origin = GetMidBodyOrigin(playerEntity);
        Vec3d facing = GetBodyFacingDirection(playerEntity);

        var velocity = new Vec3f(
            (float)(facing.X * 1.35),
            (float)(facing.Y * 1.35) + 0.28f,
            (float)(facing.Z * 1.35));

        var particlePos = origin.AddCopy(facing.X * 0.35, facing.Y * 0.35, facing.Z * 0.35);
        var drip = new Vec3f(0.05f, 0.04f, 0.05f);

        var particles = new SimpleParticleProperties(
            minQuantity: 2f,
            maxQuantity: 2f,
            color: ColorUtil.ToRgba(210, 220, 220, 210),
            minPos: particlePos,
            maxPos: new Vec3d(),
            minVelocity: velocity.AddCopy(new Vec3f(-drip.X, -drip.Y, -drip.Z)),
            maxVelocity: velocity.AddCopy(drip),
            lifeLength: 2.0f,
            gravityEffect: 0.28f,
            minSize: 0.55f,
            maxSize: 0.95f,
            model: EnumParticleModel.Quad
        )
        {
            AddPos = new Vec3d(0.02, 0.02, 0.02),
            AddQuantity = 2f,
            SizeEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -0.25f),
            OpacityEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -40f),
            ShouldDieInLiquid = true,
            Bounciness = 0.05f,
            WithTerrainCollision = true,
            WindAffected = false
        };

        sapi.World.SpawnParticles(particles, null);
    }

    /// <summary>
    /// Places a random caveart-style glyph variant (set/col/row). Matches vanilla caveart +
    /// NaturesCall stain placement (wiki SurfaceLayer + CaveArtColsPerRow grid).
    /// </summary>
    private void PlaceStainDecor(BlockSelection blockSel, string stainCode, int? decorIndexOverride = null)
    {
        if (blockSel.Position == null || blockSel.Face == null) return;

        var block = sapi.World.BlockAccessor.GetBlock(blockSel.Position);
        if (block == null || !block.SideSolid[blockSel.Face.Index]) return;

        int col = 1 + sapi.World.Rand.Next(6);
        int row = 1 + sapi.World.Rand.Next(6);
        string variantCode = $"{stainCode}-1-{col}-{row}";

        var stainBlock = sapi.World.GetBlock(new AssetLocation("bodilydesires", variantCode));
        if (stainBlock == null)
        {
            sapi.Logger.Warning("BodilyDesires: Could not find block 'bodilydesires:{0}' to place decor.", variantCode);
            return;
        }

        int decorIndex = decorIndexOverride ?? blockSel.ToDecorIndex();
        sapi.World.BlockAccessor.SetDecor(stainBlock, blockSel.Position, decorIndex);
        stainTracker?.Track(blockSel.Position, blockSel.Face);
    }
}
