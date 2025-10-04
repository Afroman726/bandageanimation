using ProtoBuf;
using System;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

public class HealingAnimationMod : ModSystem
{
    private ICoreClientAPI capi = null!;  // Client API
    private ICoreServerAPI sapi = null!;  // Server API
    private IServerNetworkChannel serverChannel = null!;
    private IClientNetworkChannel clientChannel = null!;
    private static bool behaviorsAttached = false;  // Prevent duplicate attachments
    public HealingConfig Config { get; private set; } = null!;  // Public for access in behaviors

    public override void Start(ICoreAPI api)
    {
        base.Start(api);
        api.Logger.Notification("HealingAnimationMod: Started");

        // Load config first (priority 1)
        try
        {
            Config = api.LoadModConfig<HealingConfig>("healinganimation.json");
            if (Config == null)
            {
                Config = new HealingConfig();
                api.StoreModConfig(Config, "healinganimation.json");
                api.Logger.Notification("HealingAnimationMod: Created default config file.");
            }
            else
            {
                api.Logger.Notification("HealingAnimationMod: Loaded config successfully.");
            }
        }
        catch (Exception ex)
        {
            api.Logger.Error($"HealingAnimationMod: Error loading config: {ex.Message}. Using defaults.");
            Config = new HealingConfig();
        }
    }

    public override void StartClientSide(ICoreClientAPI api)
    {
        base.StartClientSide(api);
        capi = api;
        api.Logger.Notification("HealingAnimationMod: Client-side started");

        clientChannel = api.Network.RegisterChannel("healinganim")
            .RegisterMessageType<HealingAnimPacket>()
            .RegisterMessageType<HealEffectPacket>();

        clientChannel.SetMessageHandler<HealingAnimPacket>(packet => OnClientReceivePacket(packet));
        clientChannel.SetMessageHandler<HealEffectPacket>(packet => OnClientReceiveEffectPacket(packet));

        // Attach behaviors after block textures (and assets) are loaded
        api.Event.BlockTexturesLoaded += () => AttachBehaviors(api);
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        base.StartServerSide(api);
        sapi = api;
        api.Logger.Notification("HealingAnimationMod: Server-side started");

        serverChannel = api.Network.RegisterChannel("healinganim")
            .RegisterMessageType<HealingAnimPacket>()
            .RegisterMessageType<HealEffectPacket>();

        serverChannel.SetMessageHandler<HealingAnimPacket>((player, packet) => OnServerReceivePacket(player, packet));
        serverChannel.SetMessageHandler<HealEffectPacket>((player, packet) => OnServerReceiveEffectPacket(player, packet));
    }

    private void AttachBehaviors(ICoreAPI api)
    {
        if (behaviorsAttached)
        {
            api.Logger.Notification("HealingAnimationMod: Behaviors already attached, skipping.");
            return;
        }

        api.Logger.Notification("HealingAnimationMod: Attaching behaviors...");
        var healingItems = api.World.Collectibles.Where(c => c.Code.Path.Contains("poultice") || c.Code.Path.Contains("bandage")).ToList();
        api.Logger.Notification($"HealingAnimationMod: Found {healingItems.Count} healing items. Samples: {string.Join(", ", healingItems.Take(5).Select(c => c.Code.ToString()))}");
        if (healingItems.Count == 0)
        {
            api.Logger.Error("HealingAnimationMod: No healing items found! Collectibles count: " + api.World.Collectibles.Count);
            var sampleItems = api.World.Collectibles.Take(10).Select(c => c.Code.ToString()).ToList();
            api.Logger.Error("HealingAnimationMod: Sample item codes: " + string.Join(", ", sampleItems));
        }
        foreach (var col in healingItems)
        {
            col.CollectibleBehaviors = (col.CollectibleBehaviors ?? new CollectibleBehavior[0]).Append(new HealingAnimationBehavior(col, this)).ToArray();
            api.Logger.Notification("HealingAnimationMod: Behavior attached to item: " + col.Code.ToString());
        }

        behaviorsAttached = true;
    }

    // Server handler: Broadcast to other clients
    private void OnServerReceivePacket(IServerPlayer fromPlayer, HealingAnimPacket packet)
    {
        try
        {
            if (packet == null || fromPlayer == null)
            {
                sapi.Logger.Error("HealingAnimationMod: Received invalid packet or player is null.");
                return;
            }

            sapi.Logger.Notification($"HealingAnimationMod: Server received packet for entity {packet.EntityId}, anim {packet.AnimationCode}, start: {packet.Start}");
            foreach (var plr in sapi.World.AllOnlinePlayers)
            {
                if (plr.PlayerUID != fromPlayer.PlayerUID)
                {
                    serverChannel.SendPacket(packet, (IServerPlayer)plr);
                }
            }
        }
        catch (Exception ex)
        {
            sapi.Logger.Error($"HealingAnimationMod: Error handling server packet: {ex.Message}");
        }
    }

    // Server handler for effect tick: Spawn effects on server for sync
    private void OnServerReceiveEffectPacket(IServerPlayer fromPlayer, HealEffectPacket packet)
    {
        try
        {
            if (packet == null || fromPlayer == null)
            {
                sapi.Logger.Error("HealingAnimationMod: Received invalid effect packet or player is null.");
                return;
            }

            var entity = sapi.World.GetEntityById(packet.EntityId) as EntityAgent;
            if (entity == null)
            {
                sapi.Logger.Error($"HealingAnimationMod: Entity {packet.EntityId} not found for effect packet on server");
                return;
            }

            sapi.Logger.VerboseDebug($"HealingAnimationMod: Server received effect tick for entity {packet.EntityId} from player {fromPlayer.PlayerName}");

            // Spawn particles and sounds on server - auto-syncs to nearby clients
            TriggerServerEffects(entity);
        }
        catch (Exception ex)
        {
            sapi.Logger.Error($"HealingAnimationMod: Error handling server effect packet: {ex.Message}");
        }
    }

    private void TriggerServerEffects(EntityAgent entity)
    {
        var rand = entity.World.Rand;

        // Sound: Play random cloth sound on server
        var randomSound = HealingAnimationBehavior.wrapSounds[rand.Next(HealingAnimationBehavior.wrapSounds.Length)];
        entity.World.PlaySoundAt(randomSound, entity, null, true, 16f, Config.SoundVolume);  // Use config volume

        if (!Config.EnableParticles) return;  // Config toggle

        // Particles: Green sparks on server
        var pos = entity.Pos.XYZ.Add(0, entity.LocalEyePos.Y - 0.5, 0);
        var particleProps = new SimpleParticleProperties
        {
            MinPos = pos,
            AddPos = new Vec3d(0.2, 0.2, 0.2),
            MinVelocity = new Vec3f(-0.1f, 0.1f, -0.1f),
            AddVelocity = new Vec3f(0.2f, 0.2f, 0.2f),
            LifeLength = 1f,
            GravityEffect = 0f,
            Color = ColorUtil.ColorFromRgba(0, GameMath.Clamp(200 + rand.Next(55), 0, 255), 0, 128),
            MinSize = 0.1f,
            MaxSize = 0.1f,
            MinQuantity = 3 * Config.ParticleQuantityMultiplier,  // Scaled by config
            AddQuantity = 2f * Config.ParticleQuantityMultiplier
        };
        entity.World.SpawnParticles(particleProps);

        // White cloth flecks on server
        var clothPos = entity.Pos.XYZ.Add(0, entity.LocalEyePos.Y - 0.4, 0);
        var clothProps = new SimpleParticleProperties
        {
            MinPos = clothPos,
            AddPos = new Vec3d(0.15, 0.15, 0.15),
            MinVelocity = new Vec3f(-0.05f, -0.1f, -0.05f),
            AddVelocity = new Vec3f(0.1f, 0.05f, 0.1f),
            LifeLength = 10f,
            GravityEffect = 0.2f,
            Color = ColorUtil.ColorFromRgba(GameMath.Clamp(240 + rand.Next(15), 0, 255), GameMath.Clamp(240 + rand.Next(15), 0, 255), GameMath.Clamp(240 + rand.Next(15), 0, 255), 128),
            MinSize = 0.05f,
            MaxSize = 0.05f,
            MinQuantity = 3 * Config.ParticleQuantityMultiplier,
            AddQuantity = 2f * Config.ParticleQuantityMultiplier  // Reduced for opt, scaled
        };
        entity.World.SpawnParticles(clothProps);
    }

    // Client handler: Apply animation to entity (local or remote)
    private void OnClientReceivePacket(HealingAnimPacket packet)
    {
        try
        {
            if (packet == null)
            {
                capi.Logger.Error("HealingAnimationMod: Received invalid packet on client.");
                return;
            }

            var entity = capi.World.GetEntityById(packet.EntityId) as EntityAgent;
            if (entity == null)
            {
                capi.Logger.Error($"HealingAnimationMod: Entity {packet.EntityId} not found for anim packet");
                return;
            }

            if (packet.Start)
            {
                var meta = new AnimationMetaData
                {
                    Code = packet.AnimationCode,
                    Animation = packet.AnimationCode,
                    AnimationSpeed = Config.AnimationSpeed
                };  // Use config speed
                entity.AnimManager.StartAnimation(meta);
                capi.Logger.Notification($"HealingAnimationMod: Remote anim {packet.AnimationCode} started on entity {packet.EntityId} with speed {Config.AnimationSpeed}");
            }
            else
            {
                entity.AnimManager.StopAnimation(packet.AnimationCode);
                capi.Logger.Notification($"HealingAnimationMod: Remote anim {packet.AnimationCode} stopped on entity {packet.EntityId}");
            }
        }
        catch (Exception ex)
        {
            capi.Logger.Error($"HealingAnimationMod: Error handling client packet: {ex.Message}");
        }
    }

    // Client handler for effect tick: Spawn effects if not local healer (for observers)
    private void OnClientReceiveEffectPacket(HealEffectPacket packet)
    {
        try
        {
            if (packet == null)
            {
                capi.Logger.Error("HealingAnimationMod: Received invalid effect packet on client.");
                return;
            }

            var entity = capi.World.GetEntityById(packet.EntityId) as EntityAgent;
            if (entity == null)
            {
                capi.Logger.Error($"HealingAnimationMod: Entity {packet.EntityId} not found for effect packet on client");
                return;
            }

            // Spawn locally if not the local player (observers see effects)
            if (entity.EntityId != capi.World.Player.Entity.EntityId)
            {
                TriggerClientEffects(entity);
            }
        }
        catch (Exception ex)
        {
            capi.Logger.Error($"HealingAnimationMod: Error handling client effect packet: {ex.Message}");
        }
    }

    private void TriggerClientEffects(EntityAgent entity)
    {
        var rand = entity.World.Rand;

        // Sound: Play random cloth sound locally
        var randomSound = HealingAnimationBehavior.wrapSounds[rand.Next(HealingAnimationBehavior.wrapSounds.Length)];
        entity.World.PlaySoundAt(randomSound, entity, null, true, 16f, Config.SoundVolume);  // Use config

        if (!Config.EnableParticles) return;  // Config toggle

        // Particles: Green sparks locally
        var pos = entity.Pos.XYZ.Add(0, entity.LocalEyePos.Y - 0.5, 0);
        var particleProps = new SimpleParticleProperties
        {
            MinPos = pos,
            AddPos = new Vec3d(0.2, 0.2, 0.2),
            MinVelocity = new Vec3f(-0.1f, 0.1f, -0.1f),
            AddVelocity = new Vec3f(0.2f, 0.2f, 0.2f),
            LifeLength = 1f,
            GravityEffect = 0f,
            Color = ColorUtil.ColorFromRgba(0, GameMath.Clamp(200 + rand.Next(55), 0, 255), 0, 128),
            MinSize = 0.1f,
            MaxSize = 0.1f,
            MinQuantity = 3 * Config.ParticleQuantityMultiplier,
            AddQuantity = 2f * Config.ParticleQuantityMultiplier
        };
        entity.World.SpawnParticles(particleProps);

        // White cloth flecks locally
        var clothPos = entity.Pos.XYZ.Add(0, entity.LocalEyePos.Y - 0.4, 0);
        var clothProps = new SimpleParticleProperties
        {
            MinPos = clothPos,
            AddPos = new Vec3d(0.15, 0.15, 0.15),
            MinVelocity = new Vec3f(-0.05f, -0.1f, -0.05f),
            AddVelocity = new Vec3f(0.1f, 0.05f, 0.1f),
            LifeLength = 10f,
            GravityEffect = 0.2f,
            Color = ColorUtil.ColorFromRgba(GameMath.Clamp(240 + rand.Next(15), 0, 255), GameMath.Clamp(240 + rand.Next(15), 0, 255), GameMath.Clamp(240 + rand.Next(15), 0, 255), 128),
            MinSize = 0.05f,
            MaxSize = 0.05f,
            MinQuantity = 3 * Config.ParticleQuantityMultiplier,
            AddQuantity = 2f * Config.ParticleQuantityMultiplier  // Reduced for opt, scaled
        };
        entity.World.SpawnParticles(clothProps);
    }

    // Method for behaviors to send packets (called from behavior)
    public void SendAnimPacket(long entityId, string animCode, bool start)
    {
        var packet = new HealingAnimPacket { EntityId = entityId, AnimationCode = animCode, Start = start };
        if (capi != null && clientChannel != null)  // Client-side send to server with null check
        {
            clientChannel.SendPacket(packet);
            capi.Logger.Notification($"HealingAnimationMod: Client sent packet for entity {entityId}, anim {animCode}, start: {start}");
        }
        else
        {
            if (capi != null) capi.Logger.Error("HealingAnimationMod: Client channel is null, unable to send packet.");
        }
    }

    // Method to send effect tick packet
    public void SendEffectPacket(long entityId)
    {
        var packet = new HealEffectPacket { EntityId = entityId };
        if (capi != null && clientChannel != null)
        {
            clientChannel.SendPacket(packet);
            capi.Logger.VerboseDebug($"HealingAnimationMod: Client sent effect tick for entity {entityId}");
        }
    }
}