using Godot;
using MegaCrit.Sts2.Core.Entities.Creatures;

namespace MorfisNecrobinderSkin.MorfisNecrobinderSkinCode;

public enum SkinRole
{
    MorfisCombat,
    CarltonOsty,
    MorfisRestSite,
    MorfisMerchant
}

/// <summary>
/// Full SpriteSheet frame-by-frame animation controller driven by SceneTree.ProcessFrame.
/// Supports:
/// - Morfis: Idle (144f), Start (30f), Attack (48f), Skill1, and Form-activated Skill2/Skill3 (Begin -> Idle -> Loop -> End)
/// - Carlton (Osty): HP >= 10 -> Two Carltons spinning; HP < 10 -> One Carlton spinning; Hit/Death cry expressions
/// - RestSite: Morfis Interact sprite with cozy sway
/// </summary>
public sealed class SpriteMotionController
{
    private static readonly List<SpriteMotionController> Active = new();
    private static SceneTree? _hookedTree;
    private static Callable _processCallable;
    private static ulong _lastTickMsec;

    private readonly SkinRole _role;
    private readonly Creature? _entity;
    private readonly Node2D _host;
    private readonly Sprite2D _sprite;
    private readonly List<CanvasItem> _hiddenNodes;
    private readonly float _baseScale;
    private readonly Vector2 _basePosition;
    private readonly float _referenceHeight;

    private LoadedAnimClip? _currentClip;
    private string? _queuedNextClip;
    private bool _queuedNextLoop = true;
    private float _frameCursor;
    private float _staticHoldTimer;

    private float _elapsed;
    private float _lungeTimer;
    private float _lungeDuration;
    private float _hitTimer;
    private float _popTimer;
    private bool _isDead;
    private bool _flipH;

    // Morfis Form state (false = Normal Idle/Attack, true = Empowered Form -> Skill3 Idle & Skill3 Loop Attack)
    private bool _inForm;
    private bool _formVfxActive;
    private float _formGraceTimer;

    // Carlton HP tier: 1 (<10 HP -> 1 Carlton), 2 (10..49 HP -> 2 Carltons), 3 (>=50 HP -> 3 Carltons)
    private int _carltonTier = 1;

    private SpriteMotionController(
        SkinRole role,
        Creature? entity,
        Node2D host,
        Sprite2D sprite,
        List<CanvasItem> hiddenNodes,
        float baseScale,
        Vector2 basePosition,
        bool flipH,
        LoadedAnimClip initialClip,
        float referenceHeight,
        bool playStartAnim = false)
    {
        _role = role;
        _entity = entity;
        _host = host;
        _sprite = sprite;
        _hiddenNodes = hiddenNodes;
        _baseScale = baseScale;
        _basePosition = basePosition;
        _flipH = flipH;
        _referenceHeight = MathF.Max(1f, referenceHeight);

        if (role == SkinRole.MorfisCombat)
        {
            _inForm = ComputeIsInForm();
            if (playStartAnim && !_inForm && SkinAssets.GetClip("morfis_start") != null)
            {
                PlayClipByKey("morfis_start", loopOverride: false, nextClipKey: GetCurrentIdleKey(), nextLoop: true);
            }
            else
            {
                PlayClipByKey(GetCurrentIdleKey(), loopOverride: true);
            }
        }
        else if (role == SkinRole.CarltonOsty)
        {
            _carltonTier = ComputeCarltonTier();
            PlayClipByKey(GetCurrentIdleKey(), loopOverride: true);
            _popTimer = 0.22f;
        }
        else if (role == SkinRole.MorfisRestSite)
        {
            // Play B_Skill_4_Begin once and hold on the final resting frame
            PlayClip(initialClip, loopOverride: false);
        }
        else if (role == SkinRole.MorfisMerchant)
        {
            // Loop B_Skill_1 cheerfully in the Merchant shop
            PlayClip(initialClip, loopOverride: true);
        }
        else
        {
            PlayClip(initialClip, loopOverride: true);
        }
    }

    public static SpriteMotionController? Attach(
        Node parent,
        SkinRole role,
        Creature? entity,
        IEnumerable<CanvasItem> nodesToHide,
        float baseScale,
        Vector2 baseOffset,
        bool flipH,
        bool playStartAnim = false)
    {
        var refKey = role switch
        {
            SkinRole.MorfisCombat => "morfis_idle",
            SkinRole.CarltonOsty => "carlton_spin_1",
            SkinRole.MorfisRestSite => "morfis_rest_site",
            SkinRole.MorfisMerchant => "morfis_shop",
            _ => "morfis_idle"
        };

        var refClip = SkinAssets.GetClip(refKey);
        if (refClip == null)
            return null;

        var existing = parent.GetNodeOrNull<Node2D>("MorfisVisualHost");
        if (existing != null)
            existing.QueueFree();

        var hiddenList = new List<CanvasItem>();
        foreach (var item in nodesToHide)
        {
            if (item != null && GodotObject.IsInstanceValid(item))
            {
                item.Modulate = new Color(1f, 1f, 1f, 0f);
                hiddenList.Add(item);
            }
        }

        var host = new Node2D
        {
            Name = "MorfisVisualHost",
            Position = baseOffset,
            ZIndex = 0
        };

        var sprite = new Sprite2D
        {
            Name = "MorfisSprite",
            Centered = true,
            FlipH = flipH,
            TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps
        };

        host.AddChild(sprite);
        parent.AddChild(host);

        // Place right at the original Spine body's child index so draw order matches vanilla
        // (behind cards, targeting arrows, front VFX, HP bars, and UI overlays).
        var anchorBody = hiddenList.FirstOrDefault(n => n.GetParent() == parent);
        if (anchorBody != null)
            parent.MoveChild(host, anchorBody.GetIndex());

        var ctrl = new SpriteMotionController(
            role,
            entity,
            host,
            sprite,
            hiddenList,
            baseScale,
            baseOffset,
            flipH,
            refClip,
            refClip.FrameH,
            playStartAnim);

        Register(ctrl, parent.GetTree());
        return ctrl;
    }

    public void SetFlipH(bool flipH)
    {
        _flipH = flipH;
        if (GodotObject.IsInstanceValid(_sprite))
            _sprite.FlipH = flipH;
    }

    public void ToggleFlipH() => SetFlipH(!_flipH);

    public void OnFormVfxChanged(bool active)
    {
        if (_role != SkinRole.MorfisCombat)
            return;
        _formVfxActive = active;
        RefreshFormState();
    }

    public void RefreshFormState()
    {
        if (_role != SkinRole.MorfisCombat || _isDead || !GodotObject.IsInstanceValid(_sprite))
            return;

        bool nowInForm = ComputeIsInForm();
        if (nowInForm == _inForm)
            return;

        _inForm = nowInForm;
        MainFile.Logger.Info($"Morfis Form state changed: {(_inForm ? "ENTERED FORM (Skill3)" : "EXITED FORM (Normal)")}");

        if (_inForm)
        {
            _popTimer = 0.28f;
            PlayClipByKey("morfis_skill3_begin", loopOverride: false, nextClipKey: GetCurrentIdleKey(), nextLoop: true);
        }
        else
        {
            PlayClipByKey("morfis_skill3_end", loopOverride: false, nextClipKey: GetCurrentIdleKey(), nextLoop: true);
        }
    }

    private bool ComputeIsInForm()
    {
        if (_formVfxActive || _formGraceTimer > 0f)
            return true;

        if (_entity?.Powers != null)
        {
            foreach (var p in _entity.Powers)
            {
                if (p == null)
                    continue;
                var typeName = p.GetType().Name;
                var entry = p.Id?.Entry ?? "";
                // Match real Form powers (ReaperFormPower, DemonFormPower, WraithFormPower, EchoFormPower, VoidFormPower, etc.)
                // while excluding unrelated relics/powers like SelfFormingClayPower.
                if (typeName.EndsWith("FormPower", StringComparison.OrdinalIgnoreCase) ||
                    entry.EndsWith("_FORM_POWER", StringComparison.OrdinalIgnoreCase) ||
                    entry.EndsWith("_FORM", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private int ComputeCarltonTier()
    {
        if (_entity == null)
            return 1;
        var cfg = SkinConfig.Current;
        if (_entity.CurrentHp >= cfg.CarltonThreeThresholdHp)
            return 3;
        if (_entity.CurrentHp >= cfg.CarltonTwoThresholdHp)
            return 2;
        return 1;
    }

    private string GetCurrentIdleKey()
    {
        var cfg = SkinConfig.Current;
        return _role switch
        {
            SkinRole.MorfisCombat => _inForm
                ? (string.IsNullOrWhiteSpace(cfg.FormIdleAnim) ? "morfis_skill3_idle" : cfg.FormIdleAnim)
                : "morfis_idle",
            SkinRole.CarltonOsty => _carltonTier switch
            {
                3 => "carlton_spin_3",
                2 => "carlton_spin_2",
                _ => "carlton_spin_1"
            },
            SkinRole.MorfisRestSite => "morfis_rest_site",
            SkinRole.MorfisMerchant => "morfis_shop",
            _ => "morfis_idle"
        };
    }

    public void OnCardPlayed(MegaCrit.Sts2.Core.Entities.Cards.CardType cardType, bool isFormCard = false)
    {
        if (_role != SkinRole.MorfisCombat || _isDead || !GodotObject.IsInstanceValid(_sprite))
            return;

        RefreshFormState();

        // Form cards themselves trigger the clean Skill3_Begin -> Skill3_Idle transition immediately
        if (isFormCard)
        {
            _formGraceTimer = 1.5f;
            if (!_inForm)
            {
                _inForm = true;
                _popTimer = 0.28f;
                PlayClipByKey("morfis_skill3_begin", loopOverride: false, nextClipKey: GetCurrentIdleKey(), nextLoop: true);
            }
            return;
        }

        var cfg = SkinConfig.Current;

        if (cardType == MegaCrit.Sts2.Core.Entities.Cards.CardType.Attack)
        {
            _lungeDuration = 0.34f;
            _lungeTimer = _lungeDuration;
            string atkKey = _inForm
                ? (string.IsNullOrWhiteSpace(cfg.FormAttackAnim) ? "morfis_skill3_loop" : cfg.FormAttackAnim)
                : "morfis_attack";
            PlayClipByKey(atkKey, loopOverride: false, nextClipKey: GetCurrentIdleKey(), nextLoop: true);
        }
        else if (cardType == MegaCrit.Sts2.Core.Entities.Cards.CardType.Skill)
        {
            _popTimer = 0.22f;
            var animKey = _inForm
                ? (string.IsNullOrWhiteSpace(cfg.FormSkillCardAnim) ? "morfis_skill2_loop" : cfg.FormSkillCardAnim)
                : (string.IsNullOrWhiteSpace(cfg.SkillCardAnim) ? "morfis_skill1" : cfg.SkillCardAnim);
            PlayClipByKey(animKey, loopOverride: false, nextClipKey: GetCurrentIdleKey(), nextLoop: true);
        }
        else if (cardType == MegaCrit.Sts2.Core.Entities.Cards.CardType.Power)
        {
            _popTimer = 0.26f;
            var animKey = _inForm
                ? (string.IsNullOrWhiteSpace(cfg.FormAttackAnim) ? "morfis_skill3_loop" : cfg.FormAttackAnim)
                : (string.IsNullOrWhiteSpace(cfg.PowerCardAnim) ? "morfis_skill2_loop" : cfg.PowerCardAnim);
            PlayClipByKey(animKey, loopOverride: false, nextClipKey: GetCurrentIdleKey(), nextLoop: true);
        }
    }

    public void OnTrigger(string? trigger)
    {
        if (string.IsNullOrWhiteSpace(trigger) || !GodotObject.IsInstanceValid(_sprite))
            return;

        var t = trigger.Trim();
        var cfg = SkinConfig.Current;

        if (_role == SkinRole.MorfisCombat)
        {
            RefreshFormState();

            if (t.Contains("Dead", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Die", StringComparison.OrdinalIgnoreCase))
            {
                OnDeath();
                return;
            }

            if (t.Contains("Revive", StringComparison.OrdinalIgnoreCase))
            {
                OnRevive();
                return;
            }

            if (t.Contains("Hit", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Hurt", StringComparison.OrdinalIgnoreCase))
            {
                _hitTimer = 0.28f;
                return;
            }

            if (t.Contains("Attack", StringComparison.OrdinalIgnoreCase))
            {
                _isDead = false;
                _lungeDuration = 0.34f;
                _lungeTimer = _lungeDuration;

                string atkKey = _inForm
                    ? (string.IsNullOrWhiteSpace(cfg.FormAttackAnim) ? "morfis_skill3_loop" : cfg.FormAttackAnim)
                    : "morfis_attack";
                PlayClipByKey(atkKey, loopOverride: false, nextClipKey: GetCurrentIdleKey(), nextLoop: true);
                return;
            }

            if (t.Contains("Power", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Summon", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Cast", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Skill", StringComparison.OrdinalIgnoreCase))
            {
                _isDead = false;
                _popTimer = 0.25f;

                // Don't interrupt the Form Begin transition if we just transformed
                if (_currentClip != null &&
                    _currentClip.Key.Equals("morfis_skill3_begin", StringComparison.OrdinalIgnoreCase) &&
                    !_currentClip.Loop)
                {
                    return;
                }

                if (_inForm)
                {
                    string key = t.Contains("Power", StringComparison.OrdinalIgnoreCase)
                        ? (string.IsNullOrWhiteSpace(cfg.FormAttackAnim) ? "morfis_skill3_loop" : cfg.FormAttackAnim)
                        : (string.IsNullOrWhiteSpace(cfg.FormSkillCardAnim) ? "morfis_skill2_loop" : cfg.FormSkillCardAnim);
                    PlayClipByKey(key, loopOverride: false, nextClipKey: GetCurrentIdleKey(), nextLoop: true);
                }
                else
                {
                    var animKey = string.IsNullOrWhiteSpace(cfg.SkillCardAnim) ? "morfis_skill1" : cfg.SkillCardAnim;
                    if (t.Contains("Power", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(cfg.PowerCardAnim))
                        animKey = cfg.PowerCardAnim;
                    PlayClipByKey(animKey, loopOverride: false, nextClipKey: GetCurrentIdleKey(), nextLoop: true);
                }
                return;
            }

            if (t.Contains("Idle", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Relax", StringComparison.OrdinalIgnoreCase))
            {
                // Don't interrupt an active non-looping attack/begin clip prematurely
                if (!_isDead && (_currentClip == null || _currentClip.Loop))
                    PlayClipByKey(GetCurrentIdleKey(), loopOverride: true);
                return;
            }
        }
        else if (_role == SkinRole.CarltonOsty)
        {
            if (t.Contains("Dead", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Die", StringComparison.OrdinalIgnoreCase))
            {
                OnDeath();
                return;
            }

            if (t.Contains("Revive", StringComparison.OrdinalIgnoreCase))
            {
                OnRevive();
                return;
            }

            if (t.Contains("Hit", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("Hurt", StringComparison.OrdinalIgnoreCase))
            {
                _hitTimer = 0.32f;
                if (!_isDead)
                {
                    PlayClipByKey("carlton_cry_left", loopOverride: false, nextClipKey: GetCurrentIdleKey(), nextLoop: true, staticHoldSec: 0.65f);
                }
                return;
            }

            if (t.Contains("attack", StringComparison.OrdinalIgnoreCase) ||
                t.Contains("poke", StringComparison.OrdinalIgnoreCase))
            {
                _isDead = false;
                _lungeDuration = 0.34f;
                _lungeTimer = _lungeDuration;
                _popTimer = 0.24f;
                return;
            }
        }
    }

    public void OnDeath()
    {
        if (!GodotObject.IsInstanceValid(_sprite))
            return;

        _isDead = true;
        _lungeTimer = 0f;
        _queuedNextClip = null;

        if (_role == SkinRole.MorfisCombat)
            PlayClipByKey("morfis_die", loopOverride: false);
        else if (_role == SkinRole.CarltonOsty)
            PlayClipByKey("carlton_cry_up", loopOverride: false);
    }

    public void OnRevive()
    {
        if (!GodotObject.IsInstanceValid(_sprite))
            return;

        _isDead = false;
        _popTimer = 0.28f;
        if (_role == SkinRole.CarltonOsty)
            _carltonTier = ComputeCarltonTier();
        else if (_role == SkinRole.MorfisCombat)
            _inForm = ComputeIsInForm();

        PlayClipByKey(GetCurrentIdleKey(), loopOverride: true);
    }

    public void OnIdle()
    {
        if (!GodotObject.IsInstanceValid(_sprite) || _isDead)
            return;

        // Do not cut off the combat-start entrance or Form transformation clip prematurely
        if (_currentClip != null && !_currentClip.Loop &&
            (_currentClip.Key.Equals("morfis_start", StringComparison.OrdinalIgnoreCase) ||
             _currentClip.Key.Equals("morfis_skill3_begin", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        PlayClipByKey(GetCurrentIdleKey(), loopOverride: true);
    }

    private void PlayClipByKey(
        string key,
        bool? loopOverride = null,
        string? nextClipKey = null,
        bool nextLoop = true,
        float staticHoldSec = 0f)
    {
        var clip = SkinAssets.GetClip(key);
        if (clip == null)
            return;
        PlayClip(clip, loopOverride, nextClipKey, nextLoop, staticHoldSec);
    }

    private void PlayClip(
        LoadedAnimClip clip,
        bool? loopOverride = null,
        string? nextClipKey = null,
        bool nextLoop = true,
        float staticHoldSec = 0f)
    {
        bool shouldLoop = loopOverride ?? clip.Loop;

        // Avoid restarting the exact same looping clip from frame 0,
        // or restarting the exact same action clip that just started a few frames ago (e.g. CardPlay + Cast trigger).
        if (_currentClip != null &&
            _currentClip.Key.Equals(clip.Key, StringComparison.OrdinalIgnoreCase))
        {
            if (shouldLoop && _queuedNextClip == null)
                return;
            if (!shouldLoop && _frameCursor < 8f)
                return;
        }

        _currentClip = new LoadedAnimClip
        {
            Key = clip.Key,
            Texture = clip.Texture,
            Cols = clip.Cols,
            Rows = clip.Rows,
            Frames = clip.Frames,
            Fps = clip.Fps,
            FrameW = clip.FrameW,
            FrameH = clip.FrameH,
            Loop = shouldLoop
        };
        _queuedNextClip = nextClipKey;
        _queuedNextLoop = nextLoop;
        _frameCursor = 0f;
        _staticHoldTimer = clip.Frames <= 1 ? staticHoldSec : 0f;

        _sprite.Texture = clip.Texture;
        _sprite.Hframes = clip.Cols;
        _sprite.Vframes = clip.Rows;
        _sprite.Frame = 0;
        // Anchor pivot at feet (bottom-center of single frame)
        _sprite.Offset = new Vector2(0f, -clip.FrameH * 0.5f);
    }

    private bool Tick(float dt)
    {
        if (!GodotObject.IsInstanceValid(_host) || !GodotObject.IsInstanceValid(_sprite))
            return false;

        // Keep original Spine nodes visually hidden while staying active in SceneTree
        for (int i = _hiddenNodes.Count - 1; i >= 0; i--)
        {
            var node = _hiddenNodes[i];
            if (!GodotObject.IsInstanceValid(node))
            {
                _hiddenNodes.RemoveAt(i);
                continue;
            }
            if (node.Modulate.A > 0.001f)
                node.Modulate = new Color(1f, 1f, 1f, 0f);
        }

        _elapsed += dt;
        var cfg = SkinConfig.Current;

        // Dynamic checks: Morfis Form powers & Carlton 10-HP threshold
        if (_role == SkinRole.MorfisCombat && !_isDead)
        {
            if (_formGraceTimer > 0f)
                _formGraceTimer = MathF.Max(0f, _formGraceTimer - dt);
            RefreshFormState();
        }
        else if (_role == SkinRole.CarltonOsty && !_isDead && _entity != null)
        {
            if (_entity.CurrentHp <= 0 || _entity.IsDead)
            {
                OnDeath();
            }
            else
            {
                int tier = ComputeCarltonTier();
                if (tier != _carltonTier)
                {
                    _carltonTier = tier;
                    _popTimer = 0.25f;
                    // Switch immediately if currently playing spin idle (not mid hit-cry)
                    if (_currentClip == null || _currentClip.Key.StartsWith("carlton_spin", StringComparison.OrdinalIgnoreCase))
                        PlayClipByKey(GetCurrentIdleKey(), loopOverride: true);
                }
            }
        }

        // Advance SpriteSheet frame animation
        if (_currentClip != null)
        {
            if (_currentClip.Frames > 1)
            {
                float speedMul = MathF.Max(0.1f, cfg.AnimationSpeedMultiplier);
                _frameCursor += dt * _currentClip.Fps * speedMul;

                if (_currentClip.Loop)
                {
                    int idx = ((int)_frameCursor) % _currentClip.Frames;
                    if (_sprite.Frame != idx)
                        _sprite.Frame = idx;
                }
                else
                {
                    if (_frameCursor >= _currentClip.Frames)
                    {
                        if (!string.IsNullOrEmpty(_queuedNextClip))
                        {
                            var nextKey = _queuedNextClip;
                            var nextLoop = _queuedNextLoop;
                            _queuedNextClip = null;
                            if (nextLoop)
                                nextKey = GetCurrentIdleKey();
                            PlayClipByKey(nextKey, loopOverride: nextLoop);
                        }
                        else if (_sprite.Frame != _currentClip.Frames - 1)
                        {
                            _sprite.Frame = _currentClip.Frames - 1;
                        }
                    }
                    else
                    {
                        int idx = Math.Clamp((int)_frameCursor, 0, _currentClip.Frames - 1);
                        if (_sprite.Frame != idx)
                            _sprite.Frame = idx;
                    }
                }
            }
            else if (_staticHoldTimer > 0f)
            {
                _staticHoldTimer -= dt;
                if (_staticHoldTimer <= 0f && !string.IsNullOrEmpty(_queuedNextClip) && !_isDead)
                {
                    var nextLoop = _queuedNextLoop;
                    var nextKey = nextLoop ? GetCurrentIdleKey() : _queuedNextClip;
                    _queuedNextClip = null;
                    PlayClipByKey(nextKey, loopOverride: nextLoop);
                }
            }
        }

        // Compute normalized scale so all clips maintain consistent visual size
        float normScale;
        if (_role == SkinRole.CarltonOsty)
        {
            // Morfis visible body height inside her 592x380 frame is 294px.
            // Target height of ONE Carlton ghost = 2/5 (0.40) of Morfis's on-screen height.
            const float morfisVisibleBodyPx = 294f;
            float targetGhostPx = morfisVisibleBodyPx * cfg.MorfisScale * cfg.CarltonHeightRatio * cfg.CarltonScale;

            // Measured visible single-ghost pixel height in each Carlton clip so 1-ghost, 2-ghost,
            // hit-cry, and dead-cry all keep the EXACT same per-ghost size!
            string clipKey = _currentClip?.Key ?? "carlton_spin_1";
            float singleGhostSourcePx = clipKey.ToLowerInvariant() switch
            {
                "carlton_spin_1" => 144f,
                "carlton_spin_2" => 139f, // each individual ghost inside the 2-ghost orbit is ~139px
                "carlton_spin_3" => 124f, // each individual ghost inside the 3-ghost orbit (290x316) is ~124px
                "carlton_cry_left" => 235f,
                "carlton_cry_up" => 253f,
                "carlton_shy_right" => 216f,
                _ => _currentClip != null ? MathF.Max(1f, _currentClip.FrameH) : _referenceHeight
            };

            normScale = targetGhostPx / singleGhostSourcePx;

            // Always neutralize parent Osty scale first so all Carlton states (1-ghost, 2-ghost, cry) stay consistent
            if (_host.GetParent() is Node2D parentNode2D)
            {
                float parentScaleY = MathF.Abs(parentNode2D.Scale.Y);
                if (parentNode2D.GetParent() is Control grandCtrl)
                    parentScaleY *= MathF.Abs(grandCtrl.Scale.Y);
                else if (parentNode2D.GetParent() is Node2D grandNode2D)
                    parentScaleY *= MathF.Abs(grandNode2D.Scale.Y);

                parentScaleY = Math.Clamp(parentScaleY, 0.20f, 4.0f);
                normScale /= parentScaleY;
            }

            // Optional HP-based growth (toggled in Settings -> General: "卡尔顿随血量变大")
            // Smoothly scales Carlton from ~0.87x at 1 HP -> ~1.03x at 10 HP -> ~1.75x at 50 HP -> max 3.0x at 120+ HP
            if (!cfg.KeepUniformCarltonSize && _entity != null)
            {
                int hpRef = Math.Max(1, Math.Max(_entity.MaxHp, _entity.CurrentHp));
                float hpGrowth = Math.Clamp(0.85f + hpRef * 0.018f, 0.85f, 3.0f);
                normScale *= hpGrowth;
            }
        }
        else
        {
            float frameH = _currentClip != null ? MathF.Max(1f, _currentClip.FrameH) : _referenceHeight;
            normScale = _baseScale * (_referenceHeight / frameH);
        }

        float scaleX = normScale;
        float scaleY = normScale;
        Vector2 pos = _basePosition;
        float rot = 0f;
        Color mod = Colors.White;

        if (cfg.EnableMotionEffects)
        {
            // Only apply breathing sway if RestSite fell back to a 1-frame static image
            if (_role == SkinRole.MorfisRestSite && !_isDead && (_currentClip == null || _currentClip.Frames <= 1))
            {
                float w = MathF.Sin(_elapsed * 1.8f);
                scaleY *= 1f + w * 0.022f;
                scaleX *= 1f - w * 0.008f;
            }

            if (_popTimer > 0f)
            {
                _popTimer = MathF.Max(0f, _popTimer - dt);
                float p = MathF.Sin((_popTimer / 0.28f) * MathF.PI);
                scaleX *= 1f + p * 0.07f;
                scaleY *= 1f + p * 0.09f;
                pos.Y -= p * 9f;
            }

            if (_lungeTimer > 0f && _lungeDuration > 0f)
            {
                _lungeTimer = MathF.Max(0f, _lungeTimer - dt);
                float progress = 1f - (_lungeTimer / _lungeDuration);
                float curve = MathF.Sin(progress * MathF.PI);
                float dir = _flipH ? -1f : 1f;
                pos.X += dir * cfg.AttackLungeDistance * curve;
                if (_role == SkinRole.CarltonOsty)
                    rot += dir * 0.16f * curve;
            }

            if (_hitTimer > 0f)
            {
                _hitTimer = MathF.Max(0f, _hitTimer - dt);
                float ratio = _hitTimer / 0.30f;
                pos.X += MathF.Sin(_elapsed * 65f) * 11f * ratio;
                mod = new Color(1.35f, 0.72f, 0.72f, 1f);
            }
        }

        _host.Position = pos;
        _sprite.Scale = new Vector2(scaleX, scaleY);
        _sprite.Rotation = rot;
        _sprite.Modulate = mod;
        return true;
    }

    private static void Register(SpriteMotionController ctrl, SceneTree? tree)
    {
        Active.Add(ctrl);

        if (tree != null && _hookedTree != tree)
        {
            if (_hookedTree != null &&
                GodotObject.IsInstanceValid(_hookedTree) &&
                _hookedTree.IsConnected(SceneTree.SignalName.ProcessFrame, _processCallable))
            {
                _hookedTree.Disconnect(SceneTree.SignalName.ProcessFrame, _processCallable);
            }

            _hookedTree = tree;
            _processCallable = Callable.From(OnProcessFrame);
            _lastTickMsec = Time.GetTicksMsec();
            _hookedTree.Connect(SceneTree.SignalName.ProcessFrame, _processCallable);
        }
    }

    private static void OnProcessFrame()
    {
        ulong now = Time.GetTicksMsec();
        float dt = _lastTickMsec == 0 ? 0.016f : MathF.Min(0.1f, (now - _lastTickMsec) / 1000f);
        _lastTickMsec = now;

        for (int i = Active.Count - 1; i >= 0; i--)
        {
            try
            {
                if (!Active[i].Tick(dt))
                    Active.RemoveAt(i);
            }
            catch (Exception ex)
            {
                MainFile.Logger.Error($"SpriteMotionController tick error: {ex.Message}");
                Active.RemoveAt(i);
            }
        }
    }
}
