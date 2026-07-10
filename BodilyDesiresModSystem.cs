using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace BodilyDesires;

public class BodilyDesiresModSystem : ModSystem
{
    private ICoreServerAPI sapi = null!;

    public override void StartServerSide(ICoreServerAPI api)
    {
        this.sapi = api;
        
        // Register the /uri command
        api.ChatCommands.Create("uri")
            .WithDescription("Initiates the urination bodily function.")
            .RequiresPrivilege(Privilege.chat)
            .HandleWith(OnUriCommand);
    }

    private TextCommandResult OnUriCommand(TextCommandCallingArgs args)
    {
        IServerPlayer? player = args.Caller.Player as IServerPlayer;
        if (player == null) return TextCommandResult.Error("Only players can use this command.");

        var fromPos = player.Entity.Pos.XYZ.AddCopy(player.Entity.LocalEyePos);
        var viewVector = player.Entity.Pos.GetViewVector().Normalize();
        var toPos = fromPos.AddCopy(viewVector.X * 10.0, viewVector.Y * 10.0, viewVector.Z * 10.0); // 10 blocks reach

        BlockSelection? blockSel = new BlockSelection();
        EntitySelection? entitySel = new EntitySelection();
        
        sapi.World.RayTraceForSelection(fromPos, toPos, ref blockSel, ref entitySel);

        // Calculate a target position even if we don't hit anything directly for the particles to fly towards
        Vec3d targetPos = (blockSel != null && blockSel.Position != null) ? blockSel.Position.ToVec3d().AddCopy(blockSel.HitPosition) : toPos;

        SpawnLiquidParticles(player.Entity, targetPos);

        if (blockSel != null && blockSel.Position != null)
        {
            PlaceStainDecor(blockSel);
        }

        return TextCommandResult.Success("Bodily function activated.");
    }

    private void SpawnLiquidParticles(Entity playerEntity, Vec3d targetPos)
    {
        var entityPos = playerEntity.Pos.XYZ.AddCopy(playerEntity.LocalEyePos.SubCopy(0, 0.2, 0));
        var dist = (targetPos - entityPos);
        
        // Add a slight vertical curve for a natural gravity arc
        var distNoY = new Vec3d(dist.X, 0, dist.Z);
        var addVertical = new Vec3f(0, (float)(0.5f * Math.Sqrt(distNoY.LengthSq())), 0);
        var velocity = 2.5f * dist.ToVec3f().AddCopy(addVertical).Normalize();
        
        var particlePos = entityPos.AddCopy(0.5 * dist.Normalize());
        var one = new Vec3f(1, 1, 1);

        var particles = new SimpleParticleProperties(
            1f, 1f, ColorUtil.ToRgba(160, 255, 255, 0), particlePos, new Vec3d(),
            velocity.AddCopy(0.2f * one), velocity.AddCopy(-0.2f * one),
            minSize: 0.33f, maxSize: 0.75f, model: EnumParticleModel.Quad
        )
        {
            AddPos = new Vec3d(),
            SizeEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -1f),
            AddQuantity = 15f,
            GravityEffect = 0.8f, // Simulate liquid gravity
            ShouldDieInLiquid = true,
            Bounciness = 0,
            LifeLength = 1.5f,
            WithTerrainCollision = true,
            WindAffected = true
        };

        // Pass 'null' for byPlayer so the particles are sent to ALL clients, including the person who typed the command!
        sapi.World.SpawnParticles(particles, null);
    }

    private void PlaceStainDecor(BlockSelection blockSel)
    {
        var block = sapi.World.BlockAccessor.GetBlock(blockSel.Position);
        
        // Check if the side is solid before trying to place decor on it
        if (block != null && block.SideSolid[blockSel.Face.Index])
        {
            var stainBlock = sapi.World.GetBlock(new AssetLocation("bodilydesires", "stain"));
            if (stainBlock != null)
            {
                sapi.World.BlockAccessor.SetDecor(stainBlock, blockSel.Position, blockSel.ToDecorIndex());
            }
            else
            {
                sapi.Logger.Warning("BodilyDesires: Could not find block 'bodilydesires:stain' to place decor.");
            }
        }
    }
}
