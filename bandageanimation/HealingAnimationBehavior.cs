using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

public class HealingAnimationBehavior : CollectibleBehavior
{
    private bool introStarted = false;
    private bool loopStarted = false;
    private bool isIntroActive = false;  // Debounce for MP
    private bool isLoopActive = false;   // Debounce for MP
    private const float introDuration = 1.17f;  // Matches 35 frames at ~30 FPS
    private float loopTimer = 0f;  // For periodic effects
    private const float loopEffectInterval = 0.7f;  // Sound/particle every ~loop cycle
    private HealingAnimationMod modSystem;  // Reference to mod for packet sending and config
    private float lastSecondsUsed = 0f;  // For calculating delta time from secondsUsed
    private string loopVariant = null;  // Track which loop variant is active
    public static readonly AssetLocation[] wrapSounds = new[]
    {
        new AssetLocation("sounds/effect/clothrip"),
        new AssetLocation("sounds/effect/clothtear"),
        new AssetLocation("sounds/effect/clothrustle")
    };  // Array for sound variety (made public for access in mod system)

    public HealingAnimationBehavior(CollectibleObject collObj, HealingAnimationMod mod) : base(collObj)
    {
        modSystem = mod;
    }

    public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handHandling, ref EnumHandling handling)
    {
        base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handHandling, ref handling);
        byEntity.Api.Logger.Notification("HealingAnimationMod: Interact start called for item " + slot.Itemstack.Collectible.Code.ToString());
        introStarted = false;
        loopStarted = false;
        isIntroActive = false;
        isLoopActive = false;
        loopTimer = 0f;
        lastSecondsUsed = 0f;
        loopVariant = null;  // Reset variant
    }

    public override bool OnHeldInteractStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, ref EnumHandling handling)
    {
        base.OnHeldInteractStep(secondsUsed, slot, byEntity, blockSel, entitySel, ref handling);

        if (!introStarted && secondsUsed > 0.05f)  // Start intro after slight delay
        {
            introStarted = true;
            StartAnim("bandageintro", byEntity, true);  // true for local+sync
        }

        if (introStarted && !loopStarted && secondsUsed > introDuration + 0.5f)  // Switch to loop with buffer
        {
            loopStarted = true;
            StopAnim("bandageintro", byEntity, true);
            StartAnim("bandageloop", byEntity, true);
        }

        if (loopStarted)
        {
            float delta = secondsUsed - lastSecondsUsed;
            if (lastSecondsUsed == 0f) delta = 0f;  // First call, no delta
            loopTimer += delta;
            lastSecondsUsed = secondsUsed;

            while (loopTimer >= loopEffectInterval)  // Handle multiple triggers if delta is large
            {
                TriggerEffects(byEntity);
                loopTimer -= loopEffectInterval;
            }
        }

        return true;  // Continue hold
    }

    public override void OnHeldInteractStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, ref EnumHandling handling)
    {
        base.OnHeldInteractStop(secondsUsed, slot, byEntity, blockSel, entitySel, ref handling);
        byEntity.Api.Logger.Notification("HealingAnimationMod: Interact stopped after " + secondsUsed + "s");
        StopAnimation(byEntity, true);
        introStarted = false;
        loopStarted = false;
        isIntroActive = false;
        isLoopActive = false;
        loopTimer = 0f;
        lastSecondsUsed = 0f;
        loopVariant = null;  // Reset variant
    }

    public override bool OnHeldInteractCancel(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, EnumItemUseCancelReason cancelReason, ref EnumHandling handling)
    {
        base.OnHeldInteractCancel(secondsUsed, slot, byEntity, blockSel, entitySel, cancelReason, ref handling);
        byEntity.Api.Logger.Notification("HealingAnimationMod: Interact canceled after " + secondsUsed + "s, reason: " + cancelReason);
        StopAnimation(byEntity, true);
        introStarted = false;
        loopStarted = false;
        isIntroActive = false;
        isLoopActive = false;
        loopTimer = 0f;
        lastSecondsUsed = 0f;
        loopVariant = null;  // Reset variant
        return false;  // Let base game handle
    }

    private void StopAnimation(EntityAgent byEntity, bool sync)
    {
        StopAnim("bandageintro", byEntity, sync);
        if (isLoopActive)
        {
            StopAnim(loopVariant ?? "bandageloop", byEntity, sync);
            StopAnim("bandageloop-alternative", byEntity, sync);  // Safety for any case
        }
    }

    private void StartAnim(string code, EntityAgent byEntity, bool sync)
    {
        bool isStarting = code == "bandageintro" ? !isIntroActive : !isLoopActive;
        if (!isStarting) return;  // Debounce: Don't resend if already active

        string actualCode = code;
        if (code == "bandageloop")
        {
            var rand = byEntity.Api.World.Rand;
            // if (rand.Next(4) != 0)  // 75% chance for alternative (commented for testing—always use alternative now)
            actualCode = "bandageloop-alternative";
            loopVariant = actualCode;  // Track active variant
        }

        var meta = new AnimationMetaData
        {
            Code = actualCode,
            Animation = actualCode,
            AnimationSpeed = modSystem.Config.AnimationSpeed
        };
        bool started = byEntity.AnimManager.StartAnimation(meta);
        if (started)
        {
            byEntity.Api.Logger.Notification($"HealingAnimationMod: Animation {actualCode} started for entity {byEntity.EntityId} with speed {modSystem.Config.AnimationSpeed}");
            if (code == "bandageintro") isIntroActive = true;
            if (code == "bandageloop") isLoopActive = true;
            if (sync && byEntity.Api.Side == EnumAppSide.Client && byEntity.Api.World is IClientWorldAccessor)  // Sync if client and MP
            {
                modSystem.SendAnimPacket(byEntity.EntityId, actualCode, true);
            }
        }
        else
        {
            byEntity.Api.Logger.Error($"HealingAnimationMod: Animation failed - '{actualCode}' not found or invalid");
        }
    }

    private void StopAnim(string code, EntityAgent byEntity, bool sync)
    {
        bool isStopping = code == "bandageintro" ? isIntroActive : isLoopActive;
        if (!isStopping) return;  // Debounce: Don't resend if already stopped

        byEntity.AnimManager.StopAnimation(code);
        byEntity.Api.Logger.Notification($"HealingAnimationMod: Animation {code} stopped for entity {byEntity.EntityId}");
        if (code == "bandageintro") isIntroActive = false;
        if (code.Contains("bandageloop")) isLoopActive = false;
        if (sync && byEntity.Api.Side == EnumAppSide.Client && byEntity.Api.World is IClientWorldAccessor)
        {
            modSystem.SendAnimPacket(byEntity.EntityId, code, false);
        }
    }

    private void TriggerEffects(EntityAgent byEntity)
    {
        var rand = byEntity.Api.World.Rand;  // For random variation

        // Sound: Play random cloth wrapping sound at player position
        var randomSound = wrapSounds[rand.Next(wrapSounds.Length)];
        byEntity.Api.World.PlaySoundAt(randomSound, byEntity, null, true, 16f, modSystem.Config.SoundVolume);  // Use config volume

        if (!modSystem.Config.EnableParticles) return;  // Skip if disabled in config

        // Particles: Subtle green healing sparks
        if (byEntity.Api.Side == EnumAppSide.Client)
        {
            var pos = byEntity.Pos.XYZ.Add(0, byEntity.LocalEyePos.Y - 0.5, 0);  // Around torso
            var particleProps = new SimpleParticleProperties
            {
                MinPos = pos,
                AddPos = new Vec3d(0.2, 0.2, 0.2),
                MinVelocity = new Vec3f(-0.1f, 0.1f, -0.1f),
                AddVelocity = new Vec3f(0.2f, 0.2f, 0.2f),
                LifeLength = 1f,
                GravityEffect = 0f,
                Color = ColorUtil.ColorFromRgba(0, GameMath.Clamp(200 + rand.Next(55), 0, 255), 0, 128),  // Subtle green variation
                MinSize = 0.1f,
                MaxSize = 0.1f,
                MinQuantity = 3 * modSystem.Config.ParticleQuantityMultiplier,  // Scaled by config
                AddQuantity = 2f * modSystem.Config.ParticleQuantityMultiplier
            };
            byEntity.Api.World.SpawnParticles(particleProps);

            // Advanced: White cloth-like flecks for realism
            var clothPos = byEntity.Pos.XYZ.Add(0, byEntity.LocalEyePos.Y - 0.4, 0);  // Slightly higher for mixing
            var clothProps = new SimpleParticleProperties
            {
                MinPos = clothPos,
                AddPos = new Vec3d(0.15, 0.15, 0.15),
                MinVelocity = new Vec3f(-0.05f, -0.1f, -0.05f),  // Slight downward for falling flecks
                AddVelocity = new Vec3f(0.1f, 0.05f, 0.1f),
                LifeLength = 10f,
                GravityEffect = 0.2f,  // Gentle fall
                Color = ColorUtil.ColorFromRgba(GameMath.Clamp(240 + rand.Next(15), 0, 255), GameMath.Clamp(240 + rand.Next(15), 0, 255), GameMath.Clamp(240 + rand.Next(15), 0, 255), 128),  // Subtle off-white variation
                MinSize = 0.05f,
                MaxSize = 0.05f,
                MinQuantity = 3 * modSystem.Config.ParticleQuantityMultiplier,
                AddQuantity = 2f * modSystem.Config.ParticleQuantityMultiplier  // Reduced for opt, scaled
            };
            byEntity.Api.World.SpawnParticles(clothProps);
        }

        // Send effect tick packet for MP sync
        if (byEntity.Api.Side == EnumAppSide.Client && byEntity.Api.World is IClientWorldAccessor)
        {
            modSystem.SendEffectPacket(byEntity.EntityId);
        }
    }
}