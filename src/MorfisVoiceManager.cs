using Godot;
using MegaCrit.Sts2.Core.Combat;

namespace MorfisNecrobinderSkin.MorfisNecrobinderSkinCode;

/// <summary>
/// Plays Morfis's voice lines using Godot's native AudioStreamPlayer:
/// - Combat Start: randomly picks one of 行动出发 / 行动开始 / 部署1 (no back-to-back repeats)
/// - Combat Turn (max once per turn): cycles through 作战中1~4 on card play (shuffled 4-line cycle, never interrupts an ongoing voice line)
/// </summary>
public static class MorfisVoiceManager
{
    private const string AudioPrefix = "res://MorfisNecrobinderSkin/audio/";

    private static readonly string[] CombatStartClips =
    {
        "voice_start_1.wav", // 行动出发
        "voice_start_2.wav", // 行动开始
        "voice_start_3.wav"  // 部署1
    };

    private static readonly string[] CombatTurnClips =
    {
        "voice_power_1.wav", // 作战中1
        "voice_power_2.wav", // 作战中2
        "voice_power_3.wav", // 作战中3
        "voice_power_4.wav"  // 作战中4
    };

    private static readonly Dictionary<string, AudioStream?> Cache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Random Rng = new();
    private static readonly Queue<int> CombatTurnBag = new();
    private static AudioStreamPlayer? _player;
    private static int _lastStartIdx = -1;
    private static int _lastTurnIdx = -1;
    private static WeakReference<ICombatState>? _lastCombatRef;
    private static int _lastSpokenRound = -1;

    public static void PlayCombatStart(Node contextNode, ICombatState? combatState = null)
    {
        // Reset per-turn tracking for the new combat
        _lastCombatRef = combatState != null ? new WeakReference<ICombatState>(combatState) : null;
        _lastSpokenRound = -1;

        var cfg = SkinConfig.Current;
        if (!cfg.EnableVoiceLines || !cfg.PlayCombatStartVoice)
            return;

        int idx = PickNonRepeatingIndex(CombatStartClips.Length, ref _lastStartIdx);
        PlayClip(contextNode, CombatStartClips[idx], "CombatStart", interruptCurrent: true);
    }

    /// <summary>
    /// Trigger one of the 4 combat voice lines (作战中1~4) at most once per turn.
    /// Waits if a previous line (such as the combat-start voice) is still playing so lines never cut each other off.
    /// </summary>
    public static void TryPlayCombatTurnVoice(Node contextNode, ICombatState? combatState)
    {
        var cfg = SkinConfig.Current;
        if (!cfg.EnableVoiceLines || (!cfg.PlayCombatTurnVoice && !cfg.PlayPowerCardVoice))
            return;

        if (combatState == null)
            return;

        int round = combatState.RoundNumber;
        bool sameCombat = _lastCombatRef != null &&
                          _lastCombatRef.TryGetTarget(out var prevCombat) &&
                          ReferenceEquals(prevCombat, combatState);

        if (sameCombat && round == _lastSpokenRound)
            return;

        // If CombatStart voice (or another line) is still playing, don't cut it off;
        // let the next card played this turn trigger the turn voice instead.
        if (_player != null && GodotObject.IsInstanceValid(_player) && _player.Playing)
            return;

        _lastCombatRef = new WeakReference<ICombatState>(combatState);
        _lastSpokenRound = round;

        int idx = NextShuffledCycleIndex();
        PlayClip(contextNode, CombatTurnClips[idx], $"CombatTurn(R{round})", interruptCurrent: false);
    }

    public static void StopCurrent()
    {
        try
        {
            if (_player != null && GodotObject.IsInstanceValid(_player) && _player.Playing)
                _player.Stop();
        }
        catch { }
    }

    public static void UpdateLiveVolume()
    {
        try
        {
            if (_player != null && GodotObject.IsInstanceValid(_player))
                _player.VolumeDb = SkinConfig.Current.VoiceVolumeDb;
        }
        catch { }
    }

    public static void PlayPreview(Node contextNode)
    {
        if (!SkinConfig.Current.EnableVoiceLines)
            return;

        int idx = PickNonRepeatingIndex(CombatStartClips.Length, ref _lastStartIdx);
        PlayClip(contextNode, CombatStartClips[idx], "SettingsPreview", interruptCurrent: true);
    }

    private static int NextShuffledCycleIndex()
    {
        if (CombatTurnBag.Count == 0)
        {
            var pool = Enumerable.Range(0, CombatTurnClips.Length).ToList();
            for (int i = pool.Count - 1; i > 0; i--)
            {
                int j = Rng.Next(i + 1);
                (pool[i], pool[j]) = (pool[j], pool[i]);
            }

            // Avoid repeating the last clip from the previous cycle back-to-back
            if (pool.Count > 1 && pool[0] == _lastTurnIdx)
            {
                int swapIdx = Rng.Next(1, pool.Count);
                (pool[0], pool[swapIdx]) = (pool[swapIdx], pool[0]);
            }

            foreach (int item in pool)
                CombatTurnBag.Enqueue(item);
        }

        _lastTurnIdx = CombatTurnBag.Dequeue();
        return _lastTurnIdx;
    }

    private static int PickNonRepeatingIndex(int count, ref int lastIndex)
    {
        if (count <= 1)
            return 0;

        int idx;
        if (lastIndex >= 0 && lastIndex < count)
        {
            idx = Rng.Next(count - 1);
            if (idx >= lastIndex)
                idx++;
        }
        else
        {
            idx = Rng.Next(count);
        }

        lastIndex = idx;
        return idx;
    }

    private static void PlayClip(Node contextNode, string fileName, string tag, bool interruptCurrent)
    {
        try
        {
            var stream = LoadAudio(fileName);
            if (stream == null)
                return;

            var player = EnsurePlayer(contextNode);
            if (player == null)
                return;

            if (player.Playing)
            {
                if (!interruptCurrent)
                    return;
                player.Stop();
            }

            player.Stream = stream;
            player.VolumeDb = SkinConfig.Current.VoiceVolumeDb;
            player.Play();

            MainFile.Logger.Info($"Playing Morfis {tag} voice: {fileName} (VolumeDb={player.VolumeDb:F1})");
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"MorfisVoiceManager.PlayClip({fileName}) failed: {ex.Message}");
        }
    }

    private static AudioStream? LoadAudio(string fileName)
    {
        if (Cache.TryGetValue(fileName, out var cached) && cached != null && GodotObject.IsInstanceValid(cached))
            return cached;

        var resPath = AudioPrefix + fileName;
        if (!ResourceLoader.Exists(resPath))
        {
            MainFile.Logger.Error($"Audio resource not found in .pck: {resPath}");
            Cache[fileName] = null;
            return null;
        }

        var stream = ResourceLoader.Load<AudioStream>(resPath);
        if (stream is AudioStreamWav wav)
            wav.LoopMode = AudioStreamWav.LoopModeEnum.Disabled;

        Cache[fileName] = stream;
        return stream;
    }

    private static AudioStreamPlayer? EnsurePlayer(Node contextNode)
    {
        if (_player != null && GodotObject.IsInstanceValid(_player) && _player.IsInsideTree())
            return _player;

        var tree = contextNode?.GetTree();
        var root = tree?.Root;
        if (root == null)
            return null;

        var existing = root.GetNodeOrNull<AudioStreamPlayer>("MorfisVoicePlayer");
        if (existing != null && GodotObject.IsInstanceValid(existing))
        {
            _player = existing;
            return _player;
        }

        _player = new AudioStreamPlayer
        {
            Name = "MorfisVoicePlayer",
            Bus = "Master",
            VolumeDb = SkinConfig.Current.VoiceVolumeDb
        };
        root.AddChild(_player);
        return _player;
    }
}
