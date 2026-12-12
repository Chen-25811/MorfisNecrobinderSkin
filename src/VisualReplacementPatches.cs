using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.RestSite;
using MegaCrit.Sts2.Core.Nodes.Screens.CharacterSelect;
using MegaCrit.Sts2.Core.Nodes.Screens.Shops;
using MegaCrit.Sts2.Core.Nodes.Vfx;

namespace MorfisNecrobinderSkin.MorfisNecrobinderSkinCode;

internal static class NodeSearchHelper
{
    public static List<CanvasItem> FindSpineNodes(Node root)
    {
        var result = new List<CanvasItem>();
        Collect(root, result);
        return result;
    }

    private static void Collect(Node node, List<CanvasItem> output)
    {
        if (node is CanvasItem ci &&
            node.GetClass().Contains("Spine", StringComparison.OrdinalIgnoreCase))
        {
            output.Add(ci);
            return;
        }

        foreach (var child in node.GetChildren())
            Collect(child, output);
    }
}

[HarmonyPatch(typeof(NCreature))]
internal static class CombatCreaturePatches
{
    internal static readonly ConditionalWeakTable<NCreature, SpriteMotionController> Controllers = new();
    internal static readonly ConditionalWeakTable<NCreatureVisuals, SpriteMotionController> VisualsToController = new();

    [HarmonyPatch(nameof(NCreature._Ready))]
    [HarmonyPostfix]
    private static void ReadyPostfix(NCreature __instance)
    {
        try
        {
            var entity = __instance.Entity;
            if (entity == null || __instance.Visuals == null)
                return;

            bool isNecro = entity.Player?.Character is Necrobinder;
            bool isOsty = entity.Monster is Osty;
            if (!isNecro && !isOsty)
                return;

            var cfg = SkinConfig.Current;
            var toHide = new List<CanvasItem>();
            if (__instance.Body is CanvasItem bodyCi)
                toHide.Add(bodyCi);
            if (__instance.Visuals._body is CanvasItem visBodyCi && !toHide.Contains(visBodyCi))
                toHide.Add(visBodyCi);
            if (__instance.Visuals._phobiaModeBody is CanvasItem phobiaCi && !toHide.Contains(phobiaCi))
                toHide.Add(phobiaCi);
            foreach (var sp in NodeSearchHelper.FindSpineNodes(__instance.Visuals))
                if (!toHide.Contains(sp))
                    toHide.Add(sp);
            DisableVanillaParticles(__instance.Visuals, toHide);

            if (isNecro)
            {
                var ctrl = SpriteMotionController.Attach(
                    __instance.Visuals,
                    SkinRole.MorfisCombat,
                    entity,
                    toHide,
                    cfg.MorfisScale,
                    new Vector2(cfg.MorfisOffsetX, cfg.MorfisOffsetY),
                    cfg.MorfisFlipH,
                    playStartAnim: !__instance._isInBestiary);

                if (ctrl != null)
                {
                    Controllers.AddOrUpdate(__instance, ctrl);
                    VisualsToController.AddOrUpdate(__instance.Visuals, ctrl);
                    MainFile.Logger.Info("Attached animated Morfis combat skin to Necrobinder.");

                    // Play a random combat-start voice line (行动出发 / 行动开始 / 部署1), skipping Bestiary previews
                    if (!__instance._isInBestiary)
                        MorfisVoiceManager.PlayCombatStart(__instance, entity.CombatState);
                }
            }
            else if (isOsty)
            {
                var ctrl = SpriteMotionController.Attach(
                    __instance.Visuals,
                    SkinRole.CarltonOsty,
                    entity,
                    toHide,
                    cfg.CarltonScale,
                    new Vector2(cfg.CarltonOffsetX, cfg.CarltonOffsetY),
                    cfg.CarltonFlipH);

                if (ctrl != null)
                {
                    Controllers.AddOrUpdate(__instance, ctrl);
                    VisualsToController.AddOrUpdate(__instance.Visuals, ctrl);
                    MainFile.Logger.Info($"Attached animated Carlton combat skin to Osty (HP={entity.CurrentHp}).");
                }
            }
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"CombatCreaturePatches.ReadyPostfix failed: {ex}");
        }
    }

    private static void DisableVanillaParticles(Node root, List<CanvasItem> toHide)
    {
        foreach (var child in root.GetChildren())
        {
            if (child.Name == "MorfisVisualHost")
                continue;

            if (child is GpuParticles2D gpuP)
            {
                gpuP.Emitting = false;
                if (!toHide.Contains(gpuP))
                    toHide.Add(gpuP);
            }
            else if (child is CpuParticles2D cpuP)
            {
                cpuP.Emitting = false;
                if (!toHide.Contains(cpuP))
                    toHide.Add(cpuP);
            }

            DisableVanillaParticles(child, toHide);
        }
    }

    [HarmonyPatch(nameof(NCreature.SetAnimationTrigger))]
    [HarmonyPostfix]
    private static void SetAnimationTriggerPostfix(NCreature __instance, string trigger)
    {
        try
        {
            if (Controllers.TryGetValue(__instance, out var ctrl))
                ctrl.OnTrigger(trigger);
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"SetAnimationTriggerPostfix failed: {ex.Message}");
        }
    }

    [HarmonyPatch(nameof(NCreature.OnPowerApplied))]
    [HarmonyPostfix]
    private static void OnPowerAppliedPostfix(NCreature __instance, PowerModel power)
    {
        try
        {
            if (Controllers.TryGetValue(__instance, out var ctrl))
                ctrl.RefreshFormState();
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"OnPowerAppliedPostfix failed: {ex.Message}");
        }
    }

    [HarmonyPatch(nameof(NCreature.OnPowerRemoved))]
    [HarmonyPostfix]
    private static void OnPowerRemovedPostfix(NCreature __instance, PowerModel power)
    {
        try
        {
            if (Controllers.TryGetValue(__instance, out var ctrl))
                ctrl.RefreshFormState();
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"OnPowerRemovedPostfix failed: {ex.Message}");
        }
    }

    [HarmonyPatch(nameof(NCreature.StartDeathAnim))]
    [HarmonyPostfix]
    private static void StartDeathAnimPostfix(NCreature __instance)
    {
        try
        {
            if (Controllers.TryGetValue(__instance, out var ctrl))
                ctrl.OnDeath();
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"StartDeathAnimPostfix failed: {ex.Message}");
        }
    }

    [HarmonyPatch(nameof(NCreature.StartReviveAnim))]
    [HarmonyPostfix]
    private static void StartReviveAnimPostfix(NCreature __instance)
    {
        try
        {
            if (Controllers.TryGetValue(__instance, out var ctrl))
                ctrl.OnRevive();
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"StartReviveAnimPostfix failed: {ex.Message}");
        }
    }

    [HarmonyPatch(nameof(NCreature.ImmediatelySetIdle))]
    [HarmonyPostfix]
    private static void ImmediatelySetIdlePostfix(NCreature __instance)
    {
        try
        {
            if (Controllers.TryGetValue(__instance, out var ctrl))
                ctrl.OnIdle();
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"ImmediatelySetIdlePostfix failed: {ex.Message}");
        }
    }
}

[HarmonyPatch(typeof(NCreatureVisuals))]
internal static class CreatureVisualsFormPatches
{
    [HarmonyPatch(nameof(NCreatureVisuals.AddFormVfx))]
    [HarmonyPostfix]
    private static void AddFormVfxPostfix(NCreatureVisuals __instance)
    {
        try
        {
            if (CombatCreaturePatches.VisualsToController.TryGetValue(__instance, out var ctrl))
                ctrl.OnFormVfxChanged(true);
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"AddFormVfxPostfix failed: {ex.Message}");
        }
    }

    [HarmonyPatch(nameof(NCreatureVisuals.RemoveFormVfx))]
    [HarmonyPostfix]
    private static void RemoveFormVfxPostfix(NCreatureVisuals __instance)
    {
        try
        {
            if (CombatCreaturePatches.VisualsToController.TryGetValue(__instance, out var ctrl))
                ctrl.OnFormVfxChanged(false);
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"RemoveFormVfxPostfix failed: {ex.Message}");
        }
    }
}

/// <summary>
/// Trigger Morfis's animated Skill / Power pose whenever Necrobinder plays any Skill or Power card
/// (including Defend / draw / utility skills that don't normally emit a Cast spine trigger).
/// </summary>
[HarmonyPatch(typeof(CardModel), nameof(CardModel.OnPlayWrapper))]
internal static class CardPlayAnimPatch
{
    [HarmonyPrefix]
    private static void Prefix(CardModel __instance)
    {
        try
        {
            if (__instance.Type != CardType.Attack &&
                __instance.Type != CardType.Skill &&
                __instance.Type != CardType.Power)
                return;

            var owner = __instance.Owner;
            if (owner?.Character is not Necrobinder)
                return;

            var creatureNode = owner.Creature?.GetCreatureNode();
            if (creatureNode != null && CombatCreaturePatches.Controllers.TryGetValue(creatureNode, out var ctrl))
            {
                bool isFormCard = __instance.GetType().Name.EndsWith("Form", StringComparison.OrdinalIgnoreCase);
                ctrl.OnCardPlayed(__instance.Type, isFormCard);

                // Trigger 1 of the 4 combat voice lines (作战中1~4) at most once per turn
                MorfisVoiceManager.TryPlayCombatTurnVoice(creatureNode, owner.Creature?.CombatState);
            }
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"CardPlayAnimPatch.Prefix failed: {ex.Message}");
        }
    }
}

/// <summary>
/// Guard Necrobinder's original flame VFX callback against NullReferenceException when other mods or hidden skeletons interact.
/// </summary>
[HarmonyPatch(typeof(NNecrobinderVfx))]
internal static class NecrobinderVfxSafetyPatch
{
    [HarmonyPatch("UpdateFlameVisibility")]
    [HarmonyFinalizer]
    private static Exception? SuppressFlameNre(Exception? __exception)
    {
        if (__exception is NullReferenceException)
            return null;
        return __exception;
    }
}

[HarmonyPatch(typeof(NRestSiteCharacter))]
internal static class RestSiteCharacterPatches
{
    private static readonly ConditionalWeakTable<NRestSiteCharacter, SpriteMotionController> Controllers = new();

    [HarmonyPatch(nameof(NRestSiteCharacter._Ready))]
    [HarmonyPostfix]
    private static void ReadyPostfix(NRestSiteCharacter __instance)
    {
        try
        {
            if (__instance.Player?.Character is not Necrobinder)
                return;

            var cfg = SkinConfig.Current;
            var spineNodes = NodeSearchHelper.FindSpineNodes(__instance);
            var ctrl = SpriteMotionController.Attach(
                __instance,
                SkinRole.MorfisRestSite,
                entity: null,
                spineNodes,
                cfg.RestSiteScale,
                new Vector2(cfg.RestSiteOffsetX, cfg.RestSiteOffsetY),
                flipH: false);

            if (ctrl != null)
            {
                Controllers.AddOrUpdate(__instance, ctrl);
                MainFile.Logger.Info("Attached Morfis interact skin to RestSite Necrobinder.");
            }
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"RestSiteCharacterPatches.ReadyPostfix failed: {ex}");
        }
    }

    [HarmonyPatch(nameof(NRestSiteCharacter.FlipX))]
    [HarmonyPostfix]
    private static void FlipXPostfix(NRestSiteCharacter __instance)
    {
        try
        {
            if (Controllers.TryGetValue(__instance, out var ctrl))
                ctrl.ToggleFlipH();
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"RestSiteCharacterPatches.FlipXPostfix failed: {ex.Message}");
        }
    }
}

[HarmonyPatch(typeof(NMerchantCharacter))]
internal static class MerchantCharacterPatches
{
    private static readonly ConditionalWeakTable<NMerchantCharacter, SpriteMotionController> Controllers = new();

    [HarmonyPatch(nameof(NMerchantCharacter._Ready))]
    [HarmonyPostfix]
    private static void ReadyPostfix(NMerchantCharacter __instance)
    {
        try
        {
            string scenePath = __instance.SceneFilePath ?? string.Empty;
            string nodeName = __instance.Name.ToString();
            if (!scenePath.Contains("necrobinder", StringComparison.OrdinalIgnoreCase) &&
                !nodeName.Contains("necrobinder", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var cfg = SkinConfig.Current;
            var spineNodes = NodeSearchHelper.FindSpineNodes(__instance);
            var ctrl = SpriteMotionController.Attach(
                __instance,
                SkinRole.MorfisMerchant,
                entity: null,
                spineNodes,
                cfg.MerchantScale,
                new Vector2(cfg.MerchantOffsetX, cfg.MerchantOffsetY),
                cfg.MerchantFlipH);

            if (ctrl != null)
            {
                Controllers.AddOrUpdate(__instance, ctrl);
                MainFile.Logger.Info("Attached animated Morfis shop skin (B_Skill_1) to Merchant Necrobinder.");
            }
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"MerchantCharacterPatches.ReadyPostfix failed: {ex}");
        }
    }
}

[HarmonyPatch(typeof(NCharacterSelectScreen))]
internal static class CharacterSelectScreenPatches
{
    private const string PortraitNodeName = "MorfisSelectPortrait";

    [HarmonyPatch(nameof(NCharacterSelectScreen.SelectCharacter))]
    [HarmonyPostfix]
    private static void SelectCharacterPostfix(NCharacterSelectScreen __instance, NCharacterSelectButton charSelectButton)
    {
        try
        {
            if (!SkinConfig.Current.ReplaceCharacterSelectPortrait)
                return;

            var bgContainer = __instance._bgContainer;
            if (bgContainer == null || !GodotObject.IsInstanceValid(bgContainer))
                return;

            var oldOverlay = bgContainer.GetNodeOrNull<Node>(PortraitNodeName);
            if (oldOverlay != null)
                oldOverlay.QueueFree();

            if (charSelectButton?._character is not Necrobinder)
                return;

            var coverTex = SkinAssets.Get("morfis_select_bg") ?? SkinAssets.Get("morfis_portrait");
            if (coverTex == null)
                return;

            foreach (var spine in NodeSearchHelper.FindSpineNodes(bgContainer))
                spine.Modulate = new Color(1f, 1f, 1f, 0f);

            var rect = new TextureRect
            {
                Name = PortraitNodeName,
                Texture = coverTex,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
                MouseFilter = Control.MouseFilterEnum.Ignore,
                ZIndex = 0
            };

            rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            rect.OffsetLeft = 0f;
            rect.OffsetTop = 0f;
            rect.OffsetRight = 0f;
            rect.OffsetBottom = 0f;
            rect.Modulate = new Color(1f, 1f, 1f, 0f);

            bgContainer.AddChild(rect);

            var tween = rect.CreateTween();
            tween.TweenProperty(rect, "modulate:a", 1f, 0.25f)
                 .SetTrans(Tween.TransitionType.Cubic)
                 .SetEase(Tween.EaseType.Out);

            MainFile.Logger.Info("Displayed Morfis full-screen cover on Character Select screen.");
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"CharacterSelectScreenPatches.SelectCharacterPostfix failed: {ex}");
        }
    }
}

[HarmonyPatch(typeof(NCharacterSelectButton))]
internal static class CharacterSelectButtonPatches
{
    [HarmonyPatch(nameof(NCharacterSelectButton.RefreshState))]
    [HarmonyPostfix]
    private static void RefreshStatePostfix(NCharacterSelectButton __instance)
    {
        try
        {
            if (!SkinConfig.Current.ReplaceCharacterSelectIcon)
                return;

            if (__instance._character is not Necrobinder || __instance._icon == null)
                return;

            var portraitTex = SkinAssets.Get("morfis_select_icon") ?? SkinAssets.Get("morfis_portrait");
            if (portraitTex != null && __instance._icon.Texture != portraitTex)
            {
                __instance._icon.Texture = portraitTex;
                __instance._icon.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
                __instance._icon.StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered;
            }
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"CharacterSelectButtonPatches.RefreshStatePostfix failed: {ex.Message}");
        }
    }
}

/// <summary>
/// Replace Necrobinder's avatar icons across the entire UI (Top Bar, Character Select,
/// Multiplayer HUD, Run History, Map Marker, and CharacterModel.Icon controls).
/// </summary>
[HarmonyPatch(typeof(CharacterModel))]
internal static class CharacterAvatarPatches
{
    [HarmonyPatch(nameof(CharacterModel.IconTexture), MethodType.Getter)]
    [HarmonyPostfix]
    private static void IconTexturePostfix(CharacterModel __instance, ref Texture2D __result)
    {
        try
        {
            if (!SkinConfig.Current.ReplaceCharacterSelectIcon || __instance is not Necrobinder)
                return;

            var avatar = SkinAssets.Get("morfis_avatar");
            if (avatar != null)
                __result = avatar;
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"CharacterAvatarPatches.IconTexturePostfix failed: {ex.Message}");
        }
    }

    [HarmonyPatch(nameof(CharacterModel.IconOutlineTexture), MethodType.Getter)]
    [HarmonyPostfix]
    private static void IconOutlineTexturePostfix(CharacterModel __instance, ref Texture2D __result)
    {
        try
        {
            if (!SkinConfig.Current.ReplaceCharacterSelectIcon || __instance is not Necrobinder)
                return;

            var outline = SkinAssets.Get("morfis_avatar_outline");
            if (outline != null)
                __result = outline;
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"CharacterAvatarPatches.IconOutlineTexturePostfix failed: {ex.Message}");
        }
    }

    [HarmonyPatch(nameof(CharacterModel.CharacterSelectIcon), MethodType.Getter)]
    [HarmonyPostfix]
    private static void CharacterSelectIconPostfix(CharacterModel __instance, ref CompressedTexture2D __result)
    {
        try
        {
            if (!SkinConfig.Current.ReplaceCharacterSelectIcon || __instance is not Necrobinder)
                return;

            var portrait = SkinAssets.GetCompressed("morfis_select_icon") ?? SkinAssets.GetCompressed("morfis_portrait");
            if (portrait != null)
                __result = portrait;
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"CharacterAvatarPatches.CharacterSelectIconPostfix failed: {ex.Message}");
        }
    }

    [HarmonyPatch(nameof(CharacterModel.MapMarker), MethodType.Getter)]
    [HarmonyPostfix]
    private static void MapMarkerPostfix(CharacterModel __instance, ref CompressedTexture2D __result)
    {
        try
        {
            if (!SkinConfig.Current.ReplaceCharacterSelectIcon || __instance is not Necrobinder)
                return;

            var avatar = SkinAssets.GetCompressed("morfis_avatar");
            if (avatar != null)
                __result = avatar;
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"CharacterAvatarPatches.MapMarkerPostfix failed: {ex.Message}");
        }
    }

    [HarmonyPatch(nameof(CharacterModel.Icon), MethodType.Getter)]
    [HarmonyPostfix]
    private static void IconControlPostfix(CharacterModel __instance, ref Control __result)
    {
        try
        {
            if (!SkinConfig.Current.ReplaceCharacterSelectIcon || __instance is not Necrobinder || __result == null)
                return;

            var avatar = SkinAssets.Get("morfis_avatar");
            var outline = SkinAssets.Get("morfis_avatar_outline");
            if (avatar == null)
                return;

            ReplaceTextureRectsRecursive(__result, avatar, outline);
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"CharacterAvatarPatches.IconControlPostfix failed: {ex.Message}");
        }
    }

    private static void ReplaceTextureRectsRecursive(Node node, Texture2D avatar, Texture2D? outline)
    {
        if (node is TextureRect tr)
        {
            bool isOutline = node.Name.ToString().Contains("outline", StringComparison.OrdinalIgnoreCase);
            tr.Texture = (isOutline && outline != null) ? outline : avatar;
            tr.ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize;
            tr.StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered;
        }

        foreach (var child in node.GetChildren())
            ReplaceTextureRectsRecursive(child, avatar, outline);
    }
}

/// <summary>
/// Replace Necrobinder's starter relic (BoundPhylactery) icons with "低语时光" (Whispering Times).
/// Title is replaced natively via localization/*/relics.json ("BOUND_PHYLACTERY.title").
/// </summary>
[HarmonyPatch(typeof(RelicModel))]
internal static class StarterRelicVisualPatches
{
    [HarmonyPatch(nameof(RelicModel.Icon), MethodType.Getter)]
    [HarmonyPostfix]
    private static void IconPostfix(RelicModel __instance, ref Texture2D __result)
    {
        try
        {
            if (!SkinConfig.Current.ReplaceStarterRelic || __instance is not BoundPhylactery)
                return;

            var tex = SkinAssets.Get("whispering_times_icon");
            if (tex != null)
                __result = tex;
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"StarterRelicVisualPatches.IconPostfix failed: {ex.Message}");
        }
    }

    [HarmonyPatch(nameof(RelicModel.IconOutline), MethodType.Getter)]
    [HarmonyPostfix]
    private static void IconOutlinePostfix(RelicModel __instance, ref Texture2D __result)
    {
        try
        {
            if (!SkinConfig.Current.ReplaceStarterRelic || __instance is not BoundPhylactery)
                return;

            var tex = SkinAssets.Get("whispering_times_outline");
            if (tex != null)
                __result = tex;
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"StarterRelicVisualPatches.IconOutlinePostfix failed: {ex.Message}");
        }
    }

    [HarmonyPatch(nameof(RelicModel.BigIcon), MethodType.Getter)]
    [HarmonyPostfix]
    private static void BigIconPostfix(RelicModel __instance, ref Texture2D __result)
    {
        try
        {
            if (!SkinConfig.Current.ReplaceStarterRelic || __instance is not BoundPhylactery)
                return;

            var tex = SkinAssets.Get("whispering_times_big");
            if (tex != null)
                __result = tex;
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"StarterRelicVisualPatches.BigIconPostfix failed: {ex.Message}");
        }
    }
}
