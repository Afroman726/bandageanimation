using System;

[Serializable]
public class HealingConfig
{
    public bool EnableParticles { get; set; } = true;
    public float ParticleQuantityMultiplier { get; set; } = 1.0f;  // 1.0 = default, 0.5 = half, etc.
    public float SoundVolume { get; set; } = 0.6f;  // Default volume
    public float AnimationSpeed { get; set; } = 1.0f;  // Multiplier for anim speed
}