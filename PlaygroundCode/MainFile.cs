using System.Reflection;
using Godot;
using HarmonyLib;
using InterfaceInjection;
using MegaCrit.Sts2.Core.Modding;

namespace Playground;

[ModInitializer(nameof(Initialize))]
public partial class MainFile : Node
{
    public const string MOD_ID = "Playground";

    public static MegaCrit.Sts2.Core.Logging.Logger Logger { get; } = new(MOD_ID, MegaCrit.Sts2.Core.Logging.LogType.Generic);

    public static void Initialize()
    {
        var assembly = Assembly.GetExecutingAssembly();
        
        InjectionLog.Info = message => Logger.Info(message);
        InjectionLog.Warn = message => Logger.Warn(message);
        InjectionLog.Error = message => Logger.Error(message);
        
        Harmony harmony = new(MOD_ID);
        harmony.PatchAll(assembly);
    }
}
