using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using GalacticScale;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GalacticScalePatch
{
    public static class GalacticScaleFixes
    {
        // Old local builds already share assets and lack the split copy method.
        public static bool AlreadyFixed() => typeof(GSTheme).GetMethod("CopySettingsAndAssets", AccessTools.all) == null;

        public static T Share<T>(T resource) where T : Object => resource;

        [HarmonyTranspiler, HarmonyPatch(typeof(GSTheme), "CopySettingsAndAssets")]
        static IEnumerable<CodeInstruction> ShareAudio(IEnumerable<CodeInstruction> instructions) =>
            ShareClone<AudioClip>(instructions);

        [HarmonyTranspiler, HarmonyPatch(typeof(GSAmbientSettings), nameof(GSAmbientSettings.Clone))]
        static IEnumerable<CodeInstruction> ShareReflection(IEnumerable<CodeInstruction> instructions) =>
            ShareClone<Cubemap>(instructions);

        // GS generates candidates out to OutermostOrbitRadius + 1 AU, but its save
        // importer rejects everything beyond OutermostOrbitRadius. Validate the draw
        // before GS logs it and updates the orbit, period and world-space radius.
        [HarmonyTranspiler, HarmonyPatch(typeof(PatchOnUnspecified_Debug), "Import")]
        static IEnumerable<CodeInstruction> CheckHiveDraw(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            int draw = code.FindIndex(c => c.operand is MethodInfo m && m.DeclaringType == typeof(GS2.Random)
                && m.Name == "ItemAndRemove" && m.ReturnType == typeof(float));
            if (draw < 2 || !code[draw - 1].IsLdloc())
                throw new InvalidOperationException("Hive orbit candidate list not found");
            int radius = code.FindLastIndex(draw, c => c.operand is MethodInfo m
                && m.DeclaringType == typeof(StarData) && m.Name == "get_systemRadius");
            if (radius < 1 || !code[radius - 1].IsLdloc())
                throw new InvalidOperationException("Hive orbit star not found");
            code.InsertRange(draw + 1, new[] {
                code[draw - 1].Clone(), code[radius - 1].Clone(),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(GalacticScaleFixes), nameof(ValidateOrbit)))
            });
            return code;
        }

        // GSFSVeinTypeConverter writes a vein group with no veins as {} but its reader requires "type", so the
        // whole .gs2 fails to load and the game start aborts (Astral adds such groups to start-system planets).
        // Write the type of an empty group, and read an old {} back as the empty group it was.
        [HarmonyPostfix, HarmonyPatch(typeof(GSFSVeinTypeConverter), "DoSerialize")]
        static void WriteEmptyType(GSVeinType model, Dictionary<string, GSSerializer.fsData> serialized)
        {
            if (model?.veins == null || model.veins.Count > 0) return;
            if (!GSVeinType.insaneVeinTypes.TryGetValue(model.type, out var name)) name = model.type.ToString();
            serialized["type"] = new GSSerializer.fsData(name);
            serialized["rare"] = new GSSerializer.fsData(model.rare);
        }

        [HarmonyPrefix, HarmonyPatch(typeof(GSFSVeinTypeConverter), "DoDeserialize")]
        static bool ReadEmpty(Dictionary<string, GSSerializer.fsData> data, ref GSVeinType model, ref GSSerializer.fsResult __result)
        {
            if (data == null || data.Count > 0) return true;
            model = new GSVeinType();
            __result = GSSerializer.fsResult.Success;
            return false;
        }

        public static float ValidateOrbit(float selected, List<float> remaining, StarData star) =>
            SelectOrbit(selected, remaining, star.radius * 800f / 40000f + 0.1f, star.systemRadius);

        public static float SelectOrbit(float selected, List<float> remaining, float min, float max)
        {
            // Keep GS's random sequence and consume only one candidate per hive.
            if (selected >= min && selected <= max) return selected;
            for (int i = 0; i < remaining.Count; i++)
            {
                float candidate = remaining[i];
                if (!(candidate >= min && candidate <= max)) continue;
                remaining[i] = selected;
                return candidate;
            }
            // No generated gap fits. Never invent an orbit through a planet or exhaust the list.
            return selected;
        }

        // Replace only the matching one-argument Instantiate. Keep material copies and tint caching intact.
        static IEnumerable<CodeInstruction> ShareClone<T>(IEnumerable<CodeInstruction> instructions) where T : Object
        {
            int count = 0;
            foreach (var c in instructions)
            {
                if (c.opcode == OpCodes.Call && c.operand is MethodInfo m && m.DeclaringType == typeof(Object)
                    && m.Name == "Instantiate" && m.IsGenericMethod && m.GetParameters().Length == 1 && m.ReturnType == typeof(T))
                {
                    c.operand = AccessTools.Method(typeof(GalacticScaleFixes), nameof(Share)).MakeGenericMethod(typeof(T));
                    count++;
                }
                yield return c;
            }
            if (count != 1) throw new InvalidOperationException($"Expected one {typeof(T).Name} copy, found {count}");
        }
    }
}
