namespace POE2Radar.Core.Game;

/// <summary>
/// Runtime-selected field layout.
///
/// <para>The ACE-protected CN client (WeGame) is based on a build whose AreaInstance fields from
/// ServerData/LocalPlayers onward sit 0x18 bytes later than the international 1.0 layout. The
/// GameState/InGameState chain, AreaInfo, entity component offsets, terrain layout, UI map offsets
/// and all component internals validated identically; only the AreaInstance block below +0x5C8
/// shifts. Keep the international constants as the default and override just that block for CN.</para>
/// </summary>
public static class GameLayout
{
    /// <summary>Set by ProcessHandle when the attached module is the WeGame/CN client; may be forced by --cn.</summary>
    public static bool IsCn { get; set; }

    // CN AreaInstance offsets observed on 1.0.0.130 live memory:
    //   ServerDataPtr 0x5E0, LocalPlayers 0x5E8, AwakeEntities 0x768, SleepingEntities 0x778,
    //   InstanceSequence 0x8F8, TerrainMetadata 0x958.
    // All are exactly +0x18 from Poe2.AreaInstance's international values.
    public static int AreaServerDataPtr => IsCn ? 0x5E0 : Poe2.AreaInstance.ServerDataPtr;
    public static int AreaLocalPlayers => IsCn ? 0x5E8 : Poe2.AreaInstance.LocalPlayers;
    public static int AreaAwakeEntities => IsCn ? 0x768 : Poe2.AreaInstance.AwakeEntities;
    public static int AreaSleepingEntities => IsCn ? 0x778 : Poe2.AreaInstance.SleepingEntities;
    public static int AreaInstanceSequence => IsCn ? 0x8F8 : Poe2.AreaInstance.InstanceSequence;
    public static int AreaTerrainMetadata => IsCn ? 0x958 : Poe2.AreaInstance.TerrainMetadata;
}
