using ProtoBuf;

[ProtoContract]
public class HealingAnimPacket
{
    [ProtoMember(1)]
    public long EntityId { get; set; }

    [ProtoMember(2)]
    public string? AnimationCode { get; set; }

    [ProtoMember(3)]
    public bool Start { get; set; }  // True for start, false for stop

    // Constructor for required fields (robustness)
    public HealingAnimPacket(long entityId, string animationCode, bool start)
    {
        EntityId = entityId;
        AnimationCode = animationCode;
        Start = start;
    }

    // Parameterless constructor for ProtoBuf deserialization
    public HealingAnimPacket() { }

    // Override for debugging/logging in MP
    public override string ToString()
    {
        return $"HealingAnimPacket: EntityId={EntityId}, AnimationCode={AnimationCode ?? "null"}, Start={Start}";
    }
}

[ProtoContract]
public class HealEffectPacket
{
    [ProtoMember(1)]
    public long EntityId { get; set; }

    public HealEffectPacket(long entityId)
    {
        EntityId = entityId;
    }

    public HealEffectPacket() { }

    public override string ToString()
    {
        return $"HealEffectPacket: EntityId={EntityId}";
    }
}