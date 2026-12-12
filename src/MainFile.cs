using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Modding;

namespace MorfisNecrobinderSkin.MorfisNecrobinderSkinCode;

[ModInitializer(nameof(Initialize))]
public partial class MainFile : Node
{
    public const string ModId = "MorfisNecrobinderSkin";

    public static MegaCrit.Sts2.Core.Logging.Logger Logger { get; } =
        new(ModId, MegaCrit.Sts2.Core.Logging.LogType.Generic);

    public static void Initialize()
    {
        var assembly = Assembly.GetExecutingAssembly();
        SkinConfig.Load(assembly);

        var harmony = new Harmony(ModId);
        harmony.PatchAll(assembly);

        Logger.Info($"Initialized {ModId}: Morfis & Carlton skin for The Necrobinder + Osty.");
    }
}
