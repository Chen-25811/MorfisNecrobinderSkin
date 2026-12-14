using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Godot;

namespace MorfisNecrobinderSkin.MorfisNecrobinderSkinCode;

public sealed class SkinConfigData
{
    public float MorfisScale { get; set; } = 0.80f;
    public float MorfisOffsetX { get; set; } = 0.0f;
    public float MorfisOffsetY { get; set; } = 8.0f;
    public bool MorfisFlipH { get; set; } = false;

    public float CarltonScale { get; set; } = 1.0f;
    public float CarltonHeightRatio { get; set; } = 0.22f;
    public bool KeepUniformCarltonSize { get; set; } = true;
    public int CarltonTwoThresholdHp { get; set; } = 10;
    public int CarltonThreeThresholdHp { get; set; } = 50;
    public float CarltonOffsetX { get; set; } = 0.0f;
    public float CarltonOffsetY { get; set; } = 4.0f;
    public bool CarltonFlipH { get; set; } = false;

    public float RestSiteScale { get; set; } = 1.25f;
    public float RestSiteOffsetX { get; set; } = 0.0f;
    public float RestSiteOffsetY { get; set; } = 8.0f;

    public float MerchantScale { get; set; } = 1.05f;
    public float MerchantOffsetX { get; set; } = 0.0f;
    public float MerchantOffsetY { get; set; } = 20.0f;
    public bool MerchantFlipH { get; set; } = false;

    public bool ReplaceCharacterSelectPortrait { get; set; } = true;
    public bool ReplaceCharacterSelectIcon { get; set; } = true;
    public bool ReplaceStarterRelic { get; set; } = true;
    public float PortraitScale { get; set; } = 0.92f;
    public float PortraitOffsetX { get; set; } = 140.0f;
    public float PortraitOffsetY { get; set; } = 40.0f;

    public string SkillCardAnim { get; set; } = "morfis_skill1";
    public string PowerCardAnim { get; set; } = "morfis_skill2_loop";
    public string FormIdleAnim { get; set; } = "morfis_skill3_idle";
    public string FormAttackAnim { get; set; } = "morfis_skill3_loop";
    public string FormSkillCardAnim { get; set; } = "morfis_skill2_loop";
    public float AnimationSpeedMultiplier { get; set; } = 1.0f;
    public bool EnableMotionEffects { get; set; } = true;
    public float AttackLungeDistance { get; set; } = 28.0f;

    public bool EnableVoiceLines { get; set; } = true;
    public bool PlayCombatStartVoice { get; set; } = true;
    public bool PlayPowerCardVoice { get; set; } = true;
    public bool PlayCombatTurnVoice { get; set; } = true;
    public float VoiceVolumeDb { get; set; } = -2.0f;
}

public sealed class AnimClipMeta
{
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("cols")] public int Cols { get; set; } = 1;
    [JsonPropertyName("rows")] public int Rows { get; set; } = 1;
    [JsonPropertyName("frames")] public int Frames { get; set; } = 1;
    [JsonPropertyName("fps")] public float Fps { get; set; } = 30f;
    [JsonPropertyName("frame_w")] public int FrameW { get; set; } = 300;
    [JsonPropertyName("frame_h")] public int FrameH { get; set; } = 300;
    [JsonPropertyName("loop")] public bool Loop { get; set; } = true;
}

public sealed class LoadedAnimClip
{
    public required string Key { get; init; }
    public required Texture2D Texture { get; init; }
    public int Cols { get; init; }
    public int Rows { get; init; }
    public int Frames { get; init; }
    public float Fps { get; init; }
    public int FrameW { get; init; }
    public int FrameH { get; init; }
    public bool Loop { get; init; }
}

public static class SkinConfig
{
    private const string UserVoicePrefsResPath = "user://morfis_necrobinder_voice.json";

    public static SkinConfigData Current { get; private set; } = new();
    public static string ModDirectory { get; private set; } = string.Empty;

    private sealed class VoicePrefsPayload
    {
        public bool EnableVoiceLines { get; set; } = true;
        public bool PlayCombatStartVoice { get; set; } = true;
        public bool PlayCombatTurnVoice { get; set; } = true;
        public float VoiceVolumeDb { get; set; } = -2.0f;
        public bool? KeepUniformCarltonSize { get; set; }
    }

    public static void Load(Assembly assembly)
    {
        try
        {
            ModDirectory = Path.GetDirectoryName(assembly.Location) ?? string.Empty;
            if (!string.IsNullOrEmpty(ModDirectory))
            {
                var configPath = Path.Combine(ModDirectory, "skin_config.json");
                if (File.Exists(configPath))
                {
                    var json = File.ReadAllText(configPath);
                    var parsed = JsonSerializer.Deserialize<SkinConfigData>(json, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true,
                        ReadCommentHandling = JsonCommentHandling.Skip,
                        AllowTrailingCommas = true
                    });

                    if (parsed != null)
                        Current = parsed;
                }
                else
                {
                    MainFile.Logger.Info($"skin_config.json not found at {configPath}; using default settings.");
                }
            }

            // Overlay persistent in-game voice preferences (survives Steam Workshop updates)
            var userPrefsPath = GetUserVoicePrefsPath();
            if (!string.IsNullOrEmpty(userPrefsPath) && File.Exists(userPrefsPath))
            {
                var uJson = File.ReadAllText(userPrefsPath);
                var uParsed = JsonSerializer.Deserialize<VoicePrefsPayload>(uJson, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });
                if (uParsed != null)
                {
                    Current.EnableVoiceLines = uParsed.EnableVoiceLines;
                    Current.PlayCombatStartVoice = uParsed.PlayCombatStartVoice;
                    Current.PlayCombatTurnVoice = uParsed.PlayCombatTurnVoice;
                    Current.PlayPowerCardVoice = uParsed.PlayCombatTurnVoice;
                    Current.VoiceVolumeDb = uParsed.VoiceVolumeDb;
                    if (uParsed.KeepUniformCarltonSize.HasValue)
                        Current.KeepUniformCarltonSize = uParsed.KeepUniformCarltonSize.Value;
                }
            }

            MainFile.Logger.Info(
                $"Loaded config (MorfisScale={Current.MorfisScale}, Voice={Current.EnableVoiceLines}, VolDb={Current.VoiceVolumeDb:F1}).");
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"Failed to load skin_config.json, falling back to defaults: {ex.Message}");
        }
    }

    public static void SaveVoiceSettings()
    {
        var opts = new JsonSerializerOptions { WriteIndented = true };

        // 1. Save to Godot user:// persistent file (always writable, survives Workshop updates)
        try
        {
            var userPrefsPath = GetUserVoicePrefsPath();
            if (!string.IsNullOrEmpty(userPrefsPath))
            {
                var dir = Path.GetDirectoryName(userPrefsPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);

                var payload = new VoicePrefsPayload
                {
                    EnableVoiceLines = Current.EnableVoiceLines,
                    PlayCombatStartVoice = Current.PlayCombatStartVoice,
                    PlayCombatTurnVoice = Current.PlayCombatTurnVoice,
                    VoiceVolumeDb = Current.VoiceVolumeDb,
                    KeepUniformCarltonSize = Current.KeepUniformCarltonSize
                };
                File.WriteAllText(userPrefsPath, JsonSerializer.Serialize(payload, opts));
            }
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"Failed saving user voice settings: {ex.Message}");
        }

        // 2. Also mirror back to mod folder skin_config.json if writable
        try
        {
            if (!string.IsNullOrEmpty(ModDirectory))
            {
                var configPath = Path.Combine(ModDirectory, "skin_config.json");
                File.WriteAllText(configPath, JsonSerializer.Serialize(Current, opts));
            }
        }
        catch (Exception ex)
        {
            MainFile.Logger.Info($"Skipped writing skin_config.json (read-only or locked): {ex.Message}");
        }
    }

    private static string GetUserVoicePrefsPath()
    {
        try
        {
            return ProjectSettings.GlobalizePath(UserVoicePrefsResPath);
        }
        catch
        {
            return string.Empty;
        }
    }
}

public static class SkinAssets
{
    private const string ResPrefix = "res://MorfisNecrobinderSkin/images/";
    private static readonly Dictionary<string, Texture2D?> TexCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, LoadedAnimClip?> ClipCache = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<string, AnimClipMeta>? _manifest;
    private static bool _manifestLoaded;

    private static void EnsureManifestLoaded()
    {
        if (_manifestLoaded)
            return;

        _manifestLoaded = true;
        string? json = null;

        const string packedManifest = ResPrefix + "anim_manifest.json";
        if (Godot.FileAccess.FileExists(packedManifest))
        {
            json = Godot.FileAccess.GetFileAsString(packedManifest);
        }
        else if (!string.IsNullOrEmpty(SkinConfig.ModDirectory))
        {
            var diskPath = Path.Combine(SkinConfig.ModDirectory, "anim_manifest.json");
            if (File.Exists(diskPath))
                json = File.ReadAllText(diskPath);
        }

        if (string.IsNullOrWhiteSpace(json))
        {
            MainFile.Logger.Error("anim_manifest.json not found in .pck or mod folder!");
            _manifest = new Dictionary<string, AnimClipMeta>(StringComparer.OrdinalIgnoreCase);
            return;
        }

        try
        {
            var raw = JsonSerializer.Deserialize<Dictionary<string, AnimClipMeta>>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
            _manifest = raw != null
                ? new Dictionary<string, AnimClipMeta>(raw, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, AnimClipMeta>(StringComparer.OrdinalIgnoreCase);
            MainFile.Logger.Info($"Loaded anim_manifest.json with {_manifest.Count} animation clips.");
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"Failed parsing anim_manifest.json: {ex.Message}");
            _manifest = new Dictionary<string, AnimClipMeta>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static LoadedAnimClip? GetClip(string key)
    {
        EnsureManifestLoaded();

        if (ClipCache.TryGetValue(key, out var cached) && cached != null && GodotObject.IsInstanceValid(cached.Texture))
            return cached;

        if (_manifest != null && _manifest.TryGetValue(key, out var meta))
        {
            var tex = LoadByFileName(meta.File);
            if (tex != null)
            {
                var clip = new LoadedAnimClip
                {
                    Key = key,
                    Texture = tex,
                    Cols = Math.Max(1, meta.Cols),
                    Rows = Math.Max(1, meta.Rows),
                    Frames = Math.Max(1, meta.Frames),
                    Fps = MathF.Max(1f, meta.Fps),
                    FrameW = meta.FrameW > 0 ? meta.FrameW : tex.GetWidth() / Math.Max(1, meta.Cols),
                    FrameH = meta.FrameH > 0 ? meta.FrameH : tex.GetHeight() / Math.Max(1, meta.Rows),
                    Loop = meta.Loop
                };
                ClipCache[key] = clip;
                return clip;
            }
        }

        // Fallback: load single-frame PNG directly (e.g. carlton_cry_left, morfis_interact)
        var staticTex = Get(key);
        if (staticTex == null)
            return null;

        var single = new LoadedAnimClip
        {
            Key = key,
            Texture = staticTex,
            Cols = 1,
            Rows = 1,
            Frames = 1,
            Fps = 1f,
            FrameW = staticTex.GetWidth(),
            FrameH = staticTex.GetHeight(),
            Loop = false
        };
        ClipCache[key] = single;
        return single;
    }

    public static Texture2D? Get(string key)
    {
        if (TexCache.TryGetValue(key, out var cached) && cached != null && GodotObject.IsInstanceValid(cached))
            return cached;

        Texture2D? tex = TryLoadOverride(key + ".png") ?? LoadByFileName(key + ".png");
        TexCache[key] = tex;
        return tex;
    }

    public static CompressedTexture2D? GetCompressed(string key)
    {
        var tex = Get(key);
        if (tex is CompressedTexture2D ct)
            return ct;

        var path = ResPrefix + key + ".png";
        if (ResourceLoader.Exists(path))
            return ResourceLoader.Load<CompressedTexture2D>(path);
        return null;
    }

    public static Texture2D? GetModIcon()
    {
        const string cacheKey = "__mod_image__";
        if (TexCache.TryGetValue(cacheKey, out var cached) && cached != null && GodotObject.IsInstanceValid(cached))
            return cached;

        Texture2D? tex = TryLoadOverride("mod_image.png");
        if (tex == null)
        {
            const string iconPath = "res://MorfisNecrobinderSkin/mod_image.png";
            if (ResourceLoader.Exists(iconPath))
                tex = ResourceLoader.Load<Texture2D>(iconPath);
        }

        TexCache[cacheKey] = tex;
        return tex;
    }

    private static Texture2D? LoadByFileName(string fileName)
    {
        var ov = TryLoadOverride(fileName);
        if (ov != null)
            return ov;

        var path = ResPrefix + fileName;
        if (!ResourceLoader.Exists(path))
        {
            MainFile.Logger.Error($"Packed texture not found: {path}");
            return null;
        }

        return ResourceLoader.Load<Texture2D>(path);
    }

    private static Texture2D? TryLoadOverride(string fileName)
    {
        if (string.IsNullOrEmpty(SkinConfig.ModDirectory))
            return null;

        var overridePath = Path.Combine(SkinConfig.ModDirectory, "override", fileName);
        if (!File.Exists(overridePath))
            return null;

        try
        {
            var img = Image.LoadFromFile(overridePath);
            if (img == null || img.IsEmpty())
                return null;

            return ImageTexture.CreateFromImage(img);
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"Failed loading override texture {overridePath}: {ex.Message}");
            return null;
        }
    }
}
