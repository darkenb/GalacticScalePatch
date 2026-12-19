using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Bootstrap;
using BepInEx.Logging;
using HarmonyLib;

[assembly: AssemblyVersion("1.0.20.0")]
[assembly: AssemblyFileVersion("1.0.20.0")]
[assembly: AssemblyInformationalVersion("1.0.20")]

namespace GalacticScalePatch
{
    // Fixes for GalacticScale 2.81.10, applied to the original mod at runtime with Harmony. GalacticScale's own DLL is
    // not changed. A build of GalacticScale that already carries these fixes is left alone.
    [BepInPlugin(Guid, "BUG_GalacticScalePatch", "1.0.20")]
    [BepInDependency(GalacticScale)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "bug.dsp.galacticscalepatch", GalacticScale = "dsp.galactic-scale.2", ExpectedVersion = "2.81.10";
        internal static ManualLogSource Log;
        Harmony harmony;

        void Awake()
        {
            Log = Logger;
            string version = Chainloader.PluginInfos.TryGetValue(GalacticScale, out var info) ? info.Metadata.Version.ToString() : "?";
            if (version != ExpectedVersion)
            {
                Log.LogWarning("Expected GalacticScale " + ExpectedVersion + ", found " + version + ". Skipping patches.");
                return;
            }
            harmony = new Harmony(Guid);
            try
            {
                if (GalacticScaleFixes.AlreadyFixed())
                {
                    Log.LogInfo("GalacticScale already contains these fixes, nothing patched");
                    return;
                }
                harmony.PatchAll(typeof(GalacticScaleFixes));
                Log.LogInfo("GalacticScale " + version + " patched");
            }
            catch (Exception e)
            {
                // All or nothing: avoid a partially applied patch set.
                Log.LogError("GalacticScale " + version + " could not be patched; it is left as it is. " + e);
                Undo.All(harmony);
            }
        }

        void OnDestroy()
        {
            if (harmony != null) { Undo.All(harmony); harmony = null; }
        }
    }

    internal static class Undo
    {
        // Removing patches rebuilds each method, which can fail too; one method that cannot be restored must not stop the others
        // or crash plugin loading.
        internal static void All(Harmony harmony)
        {
            foreach (var method in new List<System.Reflection.MethodBase>(harmony.GetPatchedMethods()))
            {
                try { harmony.Unpatch(method, HarmonyPatchType.All, harmony.Id); }
                catch (Exception e) { Plugin.Log.LogError("Could not remove the patch on " + method.DeclaringType?.Name + "." + method.Name + ": " + e.Message); }
            }
        }
    }

}
