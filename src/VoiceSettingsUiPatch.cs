using Godot;
using HarmonyLib;
using MegaCrit.Sts2.addons.mega_text;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.GodotExtensions;
using MegaCrit.Sts2.Core.Nodes.Screens.Settings;

namespace MorfisNecrobinderSkin.MorfisNecrobinderSkinCode;

/// <summary>
/// Injects native STS2-styled Morfis Mod settings into Settings:
/// - Settings -> Sound: Voice master toggle, Combat-start voice, Per-turn combat voice, Voice volume slider, and Carlton HP-scaling toggle
/// - Settings -> General (right below Modding): Carlton HP-scaling toggle (synced live with Sound tab)
/// Zero external dependencies; changes take effect immediately and persist to user:// + skin_config.json.
/// </summary>
[HarmonyPatch(typeof(NSettingsScreen), nameof(NSettingsScreen._Ready))]
internal static class VoiceSettingsUiPatch
{
    private const string RootTagPrefix = "MorfisVoiceSetting_";
    private const float MinVolumeDb = -30.0f;
    private const float MaxVolumeDb = 2.0f;

    [HarmonyPostfix]
    private static void Postfix(NSettingsScreen __instance)
    {
        try
        {
            var carltonVisualUpdaters = new List<Action<bool>>();
            void SetCarltonScaleWithHp(bool scaleWithHp)
            {
                SkinConfig.Current.KeepUniformCarltonSize = !scaleWithHp;
                SkinConfig.SaveVoiceSettings();
                foreach (var updater in carltonVisualUpdaters)
                    updater(scaleWithHp);
                MainFile.Logger.Info($"Carlton scale-with-HP toggled: {scaleWithHp}");
            }

            var soundTemplate = InjectSoundSettings(__instance, carltonVisualUpdaters, SetCarltonScaleWithHp);
            InjectGeneralSettings(__instance, soundTemplate, carltonVisualUpdaters, SetCarltonScaleWithHp);
        }
        catch (Exception ex)
        {
            MainFile.Logger.Error($"VoiceSettingsUiPatch failed to inject mod settings: {ex}");
        }
    }

    private static void InjectGeneralSettings(
        NSettingsScreen screen,
        MarginContainer? fallbackTemplateRow,
        List<Action<bool>> carltonVisualUpdaters,
        Action<bool> onCarltonScaleChanged)
    {
        // Locate Modding row dynamically (resilient against other UI mods like RitsuLib / BonModConfig)
        var moddingNode = screen.FindChild("Modding", recursive: true, owned: false);
        VBoxContainer? vbox = moddingNode?.GetParent() as VBoxContainer
            ?? screen.GetNodeOrNull<VBoxContainer>("ScrollContainer/Mask/Clipper/GeneralSettings/VBoxContainer");

        if (vbox == null)
        {
            MainFile.Logger.Error("GeneralSettings VBoxContainer not found in NSettingsScreen.");
            return;
        }

        if (vbox.GetNodeOrNull<Node>(RootTagPrefix + "CarltonScaleWithHp") != null)
            return;

        MarginContainer? templateRow = moddingNode as MarginContainer
            ?? vbox.GetNodeOrNull<MarginContainer>("TextEffects")
            ?? vbox.GetNodeOrNull<MarginContainer>("FastMode")
            ?? fallbackTemplateRow;

        if (templateRow == null)
        {
            foreach (var child in vbox.GetChildren())
            {
                if (child is MarginContainer mc && mc.GetNodeOrNull<RichTextLabel>("Label") != null)
                {
                    templateRow = mc;
                    break;
                }
            }
        }

        if (templateRow == null)
        {
            MainFile.Logger.Error("No MarginContainer template row found in GeneralSettings.");
            return;
        }

        ColorRect? templateDivider = vbox.GetNodeOrNull<ColorRect>("ModdingDivider")
            ?? vbox.GetNodeOrNull<ColorRect>("TextEffectsDivider");

        var (_, _, _, _, lblCarltonScale) = GetLocalizedLabels();

        int insertIndex = moddingNode != null && moddingNode.GetParent() == vbox
            ? moddingNode.GetIndex() + 1
            : vbox.GetChildCount();

        AddDividerAt(vbox, templateDivider, RootTagPrefix + "CarltonScaleDivider", insertIndex);
        var (row, applyVisual) = AddTickboxRow(
            vbox,
            templateRow,
            RootTagPrefix + "CarltonScaleWithHp",
            lblCarltonScale,
            () => !SkinConfig.Current.KeepUniformCarltonSize,
            onCarltonScaleChanged);

        if (applyVisual != null)
            carltonVisualUpdaters.Add(applyVisual);

        if (row != null && insertIndex + 1 < vbox.GetChildCount())
            vbox.MoveChild(row, insertIndex + 1);

        MainFile.Logger.Info($"Injected Carlton HP-scaling toggle into Settings -> General (index={insertIndex + 1}).");
    }

    private static MarginContainer? InjectSoundSettings(
        NSettingsScreen screen,
        List<Action<bool>> carltonVisualUpdaters,
        Action<bool> onCarltonScaleChanged)
    {
        var vbox = screen.GetNodeOrNull<VBoxContainer>("ScrollContainer/Mask/Clipper/SoundSettings/VBoxContainer");
        if (vbox == null)
        {
            MainFile.Logger.Error("SoundSettings/VBoxContainer not found in NSettingsScreen.");
            return null;
        }

        var templateRow = vbox.GetNodeOrNull<MarginContainer>("MuteIfBackground");
        var templateDivider = vbox.GetNodeOrNull<ColorRect>("Line5");
        if (templateRow == null)
        {
            MainFile.Logger.Error("MuteIfBackground template row not found in SoundSettings.");
            return null;
        }

        if (vbox.GetNodeOrNull<Node>(RootTagPrefix + "MasterToggle") != null)
            return templateRow;

        var (lblMaster, lblStart, lblTurn, lblVolume, lblCarltonScale) = GetLocalizedLabels();

        var subRows = new List<CanvasItem>();

        void RefreshSubRowDimming()
        {
            var tint = SkinConfig.Current.EnableVoiceLines
                ? Colors.White
                : new Color(1f, 1f, 1f, 0.45f);
            foreach (var item in subRows)
            {
                if (GodotObject.IsInstanceValid(item))
                    item.Modulate = tint;
            }
        }

        // 1. Master voice toggle (墨菲斯语音开关)
        AddDivider(vbox, templateDivider, RootTagPrefix + "Divider1");
        AddTickboxRow(
            vbox,
            templateRow,
            RootTagPrefix + "MasterToggle",
            lblMaster,
            () => SkinConfig.Current.EnableVoiceLines,
            val =>
            {
                SkinConfig.Current.EnableVoiceLines = val;
                SkinConfig.SaveVoiceSettings();
                RefreshSubRowDimming();
                if (!val)
                    MorfisVoiceManager.StopCurrent();
                else
                    MorfisVoiceManager.PlayPreview(screen);
            });

        // 2. Combat-start voice toggle (开战随机语音)
        AddDivider(vbox, templateDivider, RootTagPrefix + "Divider2");
        var (startRow, _) = AddTickboxRow(
            vbox,
            templateRow,
            RootTagPrefix + "StartToggle",
            lblStart,
            () => SkinConfig.Current.PlayCombatStartVoice,
            val =>
            {
                SkinConfig.Current.PlayCombatStartVoice = val;
                SkinConfig.SaveVoiceSettings();
            });
        if (startRow != null)
            subRows.Add(startRow);

        // 3. Per-turn combat voice toggle (每回合战斗语音)
        AddDivider(vbox, templateDivider, RootTagPrefix + "Divider3");
        var (turnRow, _) = AddTickboxRow(
            vbox,
            templateRow,
            RootTagPrefix + "TurnToggle",
            lblTurn,
            () => SkinConfig.Current.PlayCombatTurnVoice,
            val =>
            {
                SkinConfig.Current.PlayCombatTurnVoice = val;
                SkinConfig.Current.PlayPowerCardVoice = val;
                SkinConfig.SaveVoiceSettings();
            });
        if (turnRow != null)
            subRows.Add(turnRow);

        // 4. Voice volume slider (墨菲斯语音音量 0% ~ 100%)
        AddDivider(vbox, templateDivider, RootTagPrefix + "Divider4");
        var volRow = AddVolumeSliderRow(vbox, templateRow, screen, RootTagPrefix + "Volume", lblVolume);
        if (volRow != null)
            subRows.Add(volRow);

        // 5. Carlton HP-scaling toggle (also shown right here alongside all Morfis settings!)
        AddDivider(vbox, templateDivider, RootTagPrefix + "Divider5");
        var (_, applyCarltonSound) = AddTickboxRow(
            vbox,
            templateRow,
            RootTagPrefix + "CarltonScaleSound",
            lblCarltonScale,
            () => !SkinConfig.Current.KeepUniformCarltonSize,
            onCarltonScaleChanged);
        if (applyCarltonSound != null)
            carltonVisualUpdaters.Add(applyCarltonSound);

        RefreshSubRowDimming();
        MainFile.Logger.Info("Injected Morfis voice & Carlton settings into Settings -> Sound.");
        return templateRow;
    }

    private static void AddDividerAt(VBoxContainer vbox, ColorRect? templateDivider, string name, int index)
    {
        AddDivider(vbox, templateDivider, name);
        var added = vbox.GetNodeOrNull<Node>(name);
        if (added != null && index >= 0 && index < vbox.GetChildCount())
            vbox.MoveChild(added, index);
    }

    private static void AddDivider(VBoxContainer vbox, ColorRect? templateDivider, string name)
    {
        ColorRect div;
        if (templateDivider != null)
        {
            div = (ColorRect)templateDivider.Duplicate();
            div.UniqueNameInOwner = false;
        }
        else
        {
            div = new ColorRect
            {
                CustomMinimumSize = new Vector2(0f, 2f),
                MouseFilter = Control.MouseFilterEnum.Ignore,
                Color = new Color(0.909804f, 0.862745f, 0.745098f, 0.25098f)
            };
        }

        div.Name = name;
        vbox.AddChild(div);
    }

    private static (MarginContainer? Row, Action<bool>? SetVisual) AddTickboxRow(
        VBoxContainer vbox,
        MarginContainer templateRow,
        string rowName,
        string labelText,
        Func<bool> getter,
        Action<bool> setter)
    {
        var row = CreateLabeledRow(templateRow, rowName, labelText);

        var tickScene = ResourceLoader.Load<PackedScene>("res://scenes/screens/settings_tickbox.tscn");
        if (tickScene == null)
        {
            MainFile.Logger.Error("Failed loading res://scenes/screens/settings_tickbox.tscn");
            return (null, null);
        }

        var tickHost = tickScene.Instantiate<Control>();
        tickHost.Name = "MorfisTickboxHost";
        tickHost.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        tickHost.SizeFlagsVertical = Control.SizeFlags.Fill;
        tickHost.MouseFilter = Control.MouseFilterEnum.Stop;
        tickHost.MouseDefaultCursorShape = Control.CursorShape.PointingHand;
        row.AddChild(tickHost);
        vbox.AddChild(row);

        var visuals = tickHost.GetNodeOrNull<Control>("TickboxVisuals");
        var tickedNode = visuals?.GetNodeOrNull<CanvasItem>("Ticked");
        var notTickedNode = visuals?.GetNodeOrNull<CanvasItem>("NotTicked");

        bool currentState = getter();

        void ApplyVisuals(bool state)
        {
            currentState = state;
            if (tickedNode != null && GodotObject.IsInstanceValid(tickedNode))
                tickedNode.Visible = state;
            if (notTickedNode != null && GodotObject.IsInstanceValid(notTickedNode))
                notTickedNode.Visible = !state;
        }

        ApplyVisuals(currentState);

        tickHost.MouseEntered += () =>
        {
            if (visuals != null && GodotObject.IsInstanceValid(visuals))
                visuals.Scale = new Vector2(1.12f, 1.12f);
        };
        tickHost.MouseExited += () =>
        {
            if (visuals != null && GodotObject.IsInstanceValid(visuals))
                visuals.Scale = Vector2.One;
        };

        tickHost.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton mb && mb.Pressed && mb.ButtonIndex == MouseButton.Left)
            {
                try
                {
                    bool next = !currentState;
                    ApplyVisuals(next);
                    setter(next);
                    tickHost.AcceptEvent();
                }
                catch (Exception ex)
                {
                    MainFile.Logger.Error($"Morfis tickbox click error: {ex.Message}");
                }
            }
        };

        return (row, ApplyVisuals);
    }

    private static MarginContainer? AddVolumeSliderRow(
        VBoxContainer vbox,
        MarginContainer templateRow,
        NSettingsScreen screen,
        string rowName,
        string labelText)
    {
        var row = CreateLabeledRow(templateRow, rowName, labelText);

        var sliderScene = ResourceLoader.Load<PackedScene>("res://scenes/screens/settings_slider.tscn");
        if (sliderScene == null)
        {
            MainFile.Logger.Error("Failed loading res://scenes/screens/settings_slider.tscn");
            return null;
        }

        var sliderHost = sliderScene.Instantiate<Control>();
        sliderHost.Name = "MorfisSliderHost";
        sliderHost.SizeFlagsHorizontal = Control.SizeFlags.ShrinkEnd;
        sliderHost.SizeFlagsVertical = Control.SizeFlags.Fill;
        row.AddChild(sliderHost);
        vbox.AddChild(row);

        var slider = sliderHost.GetNodeOrNull<NSlider>("Slider");
        var valueLabel = sliderHost.GetNodeOrNull<MegaLabel>("SliderValue");
        if (slider == null)
        {
            MainFile.Logger.Error("Slider (NSlider) not found inside settings_slider.tscn");
            return row;
        }

        slider.MinValue = 0;
        slider.MaxValue = 100;
        slider.Step = 5;

        int initialPct = DbToPercent(SkinConfig.Current.VoiceVolumeDb);
        slider.SetValueWithoutAnimation(initialPct);
        if (valueLabel != null)
            valueLabel.Text = $"{initialPct}%";

        bool dirtySinceRelease = false;

        slider.Connect(Godot.Range.SignalName.ValueChanged, Callable.From<double>(val =>
        {
            try
            {
                int pct = Math.Clamp((int)Math.Round(val), 0, 100);
                if (valueLabel != null)
                    valueLabel.Text = $"{pct}%";

                SkinConfig.Current.VoiceVolumeDb = PercentToDb(pct);
                MorfisVoiceManager.UpdateLiveVolume();
                SkinConfig.SaveVoiceSettings();
                dirtySinceRelease = true;
            }
            catch (Exception ex)
            {
                MainFile.Logger.Error($"Morfis volume slider callback error: {ex.Message}");
            }
        }));

        slider.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton mb && !mb.Pressed && mb.ButtonIndex == MouseButton.Left && dirtySinceRelease)
            {
                dirtySinceRelease = false;
                try
                {
                    if (SkinConfig.Current.EnableVoiceLines && SkinConfig.Current.VoiceVolumeDb > -70f)
                        MorfisVoiceManager.PlayPreview(screen);
                }
                catch { }
            }
        };

        return row;
    }

    private static MarginContainer CreateLabeledRow(MarginContainer templateRow, string rowName, string labelText)
    {
        var row = new MarginContainer
        {
            Name = rowName,
            CustomMinimumSize = templateRow.CustomMinimumSize
        };
        row.AddThemeConstantOverride("margin_left", templateRow.GetThemeConstant("margin_left"));
        row.AddThemeConstantOverride("margin_top", templateRow.GetThemeConstant("margin_top"));
        row.AddThemeConstantOverride("margin_right", templateRow.GetThemeConstant("margin_right"));
        row.AddThemeConstantOverride("margin_bottom", templateRow.GetThemeConstant("margin_bottom"));

        var srcLabel = templateRow.GetNodeOrNull<RichTextLabel>("Label");
        if (srcLabel != null)
        {
            var lbl = (RichTextLabel)srcLabel.Duplicate();
            lbl.Name = "Label";
            lbl.UniqueNameInOwner = false;
            if (lbl is MegaRichTextLabel megaLbl)
                megaLbl.SetTextAutoSize(labelText);
            else
                lbl.Text = labelText;
            row.AddChild(lbl);
        }
        else
        {
            row.AddChild(new Label { Name = "Label", Text = labelText });
        }

        return row;
    }

    private static int DbToPercent(float db)
    {
        if (db <= -60f)
            return 0;
        float t = Math.Clamp((db - MinVolumeDb) / (MaxVolumeDb - MinVolumeDb), 0f, 1f);
        return (int)(Math.Round(t * 20f) * 5f);
    }

    private static float PercentToDb(int pct)
    {
        if (pct <= 0)
            return -80f;
        float t = Math.Clamp(pct / 100f, 0f, 1f);
        return MathF.Round(MinVolumeDb + t * (MaxVolumeDb - MinVolumeDb), 1);
    }

    private static (string Master, string Start, string Turn, string Volume, string CarltonScale) GetLocalizedLabels()
    {
        var lang = LocManager.Instance?.Language ?? "zhs";
        if (lang.Equals("zht", StringComparison.OrdinalIgnoreCase))
        {
            return (
                "墨菲斯語音開關",
                "墨菲斯開戰隨機語音",
                "墨菲斯每回合戰鬥語音",
                "墨菲斯語音音量",
                "卡爾頓隨血量變大"
            );
        }
        if (lang.Equals("eng", StringComparison.OrdinalIgnoreCase))
        {
            return (
                "Morfis Voice Lines",
                "Morfis Combat-Start Voice",
                "Morfis Per-Turn Combat Voice",
                "Morfis Voice Volume",
                "Carlton Scales With HP"
            );
        }
        return (
            "墨菲斯语音开关",
            "墨菲斯开战随机语音",
            "墨菲斯每回合战斗语音",
            "墨菲斯语音音量",
            "卡尔顿随血量变大"
        );
    }
}
