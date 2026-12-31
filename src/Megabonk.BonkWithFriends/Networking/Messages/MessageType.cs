using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Megabonk.BonkWithFriends.Networking.Messages;


internal enum MessageType : ushort {
    None = 0,

    // Server -> client
    ServerBase = 1,
    ServerHello,
    HostWelcome,
    TimeSyncResponse,
    PlayerJoined,
    PlayerLeft,
    SeedSync,
    LoadStage,
    GameStarted,
    GameOver,
    EnemySpawned,
    EnemyStatBatch,
    EnemyStateBatch,
    TimelineEvent,
    WaveCue,
    WaveFinalCue,
    BossSpawnSync, // not used anymore, but keep the number. Boss parts use normal enemy spawns.
    BossDied,
    ReservedWavesStopped,
    SpawnedObjectBatch,
    PlayerRevived,
    ReviveShrineSpawn,
    EnemySpecialAttack,
    EnemyRetargetBatch,
    ServerReadyForSpawnSync,
    AllPlayersReadyForSpawn,
    PickupSpawned,
    PickupFollowingPlayer,
    PickupDespawned,
    SpawnedObjectDespawned,
    TumbleWeedState,
    DesertStormState,
    BossPortalUnlocked,
    EnemyDespawned,
    LoadFinalStage,
    FinalBossState,
    PickupValueUpdated,
    BossLampState,
    EnemyMaxHpUpdated,
    EnemyExplosion,
    TornadoState,
    ChargeShrineCompleted,
    EnemyLifecycleBatch,
    PartyPing,
    CoffinKeyReady,
    BossRally,

    // Client -> server
    ClientBase = 1 << 14, // 16384
    ClientHello,
    ClientIntroduce,
    TimeSyncRequest,
    Ready,
    // PlayerMovement and PlayerState are also sent client -> server.
    ReservedPlayerDamaged,
    ReservedPlayerHealed,
    PlayerDied,
    PlayerReviveRequest,
    LevelUp,
    PrefabReady,
    PlayerReadyForSpawn,
    WantToStartFollowingPickup,
    FinalBossStateRequest,
    PlayerUnlocks,
    // So are weapon messages and AnimationState.

    // Shared, either side can send these
    SharedBase = 1 << 15, // 32768
    Acknowledge,
    ReliableBatch,
    ReservedUnreliableBatch,
    KeepAlive,
    PlayerDamagedRelay,
    PlayerHealedRelay,
    PlayerDiedRelay,
    PickupCollected,
    WeaponAdded,
    WeaponProjectileSpawned,
    ReservedWeaponProjectileHit,
    ReservedProjectileSpawned,
    EnemyDamaged,
    EnemyDied,
    PlayerState,
    XpGained,
    InteractableUsed,
    StartChargingShrine,
    StopChargingShrine,
    Chat,
    AnimationState,
    PlayerMovement,
    WeaponAttackStarted,

    FinalBossOrbSpawned,
    FinalBossOrbsUpdate,
    FinalBossOrbDestroyed,

    BossLampCharge,
    BossPylonCharge,

    ReviveAll,

    Voice,

    DungeonTimerStarted,
    PauseState,
    GoldGained,
    BossWeaponVisual,
    EnemyDamageBatch,
    ChallengeShrineCompleted,
    EggCompleted,
    PlayerLoadout,
    CoffinKeyTaken,
    PickupBatch,
    TeamPing,
    PlayerRunStats,
    ContentManifest,
}
