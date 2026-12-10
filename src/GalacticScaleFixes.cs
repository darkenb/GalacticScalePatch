using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using GalacticScale;
using GSSerializer;
using HarmonyLib;
using NebulaCompatibility;
using UnityEngine;
using Object = UnityEngine.Object;
using static PlanetModelingManager;

namespace GalacticScalePatch
{
    public static class GalacticScaleFixes
    {
        public static bool AlreadyFixed() => typeof(Modeler).GetMethod("CancelPendingScans", AccessTools.all) != null;

        // ---- Galaxy generation: one generation at a time, from a clean scan queue and a galaxy view ----

        // A settings change must not replace GSSettings while a worker scans the old galaxy.
        [HarmonyPrefix, HarmonyPatch(typeof(GS2), nameof(GS2.ProcessGalaxy))]
        static void LockGeneration(out bool __state)
        {
            __state = false;
            Monitor.Enter(planetProcessingLock, ref __state);
            Modeler.Reset();
            SystemDisplay.inSystemDisplay = false;
            SystemDisplay.viewStar = null;
            SystemDisplay.systemLabelsHidden = false;
            SystemDisplay.altWasDown = false;
        }

        [HarmonyFinalizer, HarmonyPatch(typeof(GS2), nameof(GS2.ProcessGalaxy))]
        static Exception UnlockGeneration(bool __state, Exception __exception)
        {
            if (__state) Monitor.Exit(planetProcessingLock);
            return __exception;
        }

        // ---- Planet scan worker: keep existing planet data, free scan data also on failure, stop on out of memory ----

        static readonly object scanErrorLock = new object();
        static volatile bool scanMemoryExhausted;

        static void CancelPendingScans()
        {
            lock (scnPlanetReqList)
                while (scnPlanetReqList.Count > 0) scnPlanetReqList.Dequeue().scanning = false;
        }

        [HarmonyPostfix, HarmonyPatch(typeof(Modeler), nameof(Modeler.Reset))]
        static void AfterReset() => scanMemoryExhausted = false;

        [HarmonyPrefix, HarmonyPatch(typeof(Modeler), nameof(Modeler.Scan))]
        static bool Scan()
        {
            Thread thread;
            lock (planetProcessingLock) thread = planetScanThread;

            for (;;)
            {
                PlanetData calcPlanet = null;
                lock (planetProcessingLock)
                {
                    lock (planetScanThreadFlagLock)
                    {
                        if (thread != planetScanThread)
                        {
                            GS2.Log("End due to planetCalculateThread mismatch");
                            return false;
                        }
                        if (planetScanThreadFlag != ThreadFlag.Running)
                        {
                            GS2.Log("ThreadFlag: Ending => Ended");
                            planetScanThreadFlag = ThreadFlag.Ended;
                            return false;
                        }
                    }

                    if (scanMemoryExhausted) CancelPendingScans();
                    lock (scnPlanetReqList)
                        if (scnPlanetReqList.Count > 0) calcPlanet = scnPlanetReqList.Dequeue();

                    if (calcPlanet != null && calcPlanet.loading)
                    {
                        calcPlanet.scanning = false;
                        calcPlanet = null;
                    }

                    if (calcPlanet != null)
                    {
                        Modeler.processing.Add(calcPlanet);
                        bool hadData = calcPlanet.data != null;
                        bool scanSucceeded = false;
                        try
                        {
                            scanSucceeded = Modeler.ScanPlanetGS(calcPlanet);
                        }
                        catch (Exception ex)
                        {
                            lock (scanErrorLock)
                                if (string.IsNullOrEmpty(planetScanThreadError)) planetScanThreadError = ex.ToString();
                            if (ex is OutOfMemoryException)
                            {
                                // Stop allocation retries for this galaxy; Reset opens a fresh generation.
                                scanMemoryExhausted = true;
                                CancelPendingScans();
                            }
                            GS2.Warn($"Error during calculating planet {calcPlanet.name}: {ex}");
                            if (calcPlanet != GameMain.localPlanet && !hadData && calcPlanet.data != null) Modeler.FreeScanData(calcPlanet);
                            calcPlanet.scanned = false;
                            Modeler.processing.Remove(calcPlanet);
                        }
                        finally
                        {
                            calcPlanet.scanning = false;
                            // An empty scan during a quit to the main menu must not be committed as scanned.
                            // Use ReferenceEquals on the worker thread instead of Unity's main-thread Object.op_Equality.
                            var ui = UIRoot.instance;
                            calcPlanet.scanned = scanSucceeded && (ReferenceEquals(ui, null) || !ui.backToMainMenu);
                            if (Modeler.processing.Contains(calcPlanet)) Modeler.processing.Remove(calcPlanet);
                        }
                    }
                }
                Thread.Sleep(calcPlanet == null ? 50 : 2);
            }
        }

        [HarmonyPrefix, HarmonyPatch(typeof(Modeler), nameof(Modeler.ScanPlanetGS))]
        static bool ScanPlanetGS(PlanetData calcPlanet, ref bool __result)
        {
            __result = false;
            PlanetAlgorithm planetAlgorithm = Algorithm(calcPlanet);
            if (planetAlgorithm == null || planetAlgorithm is NullAlgorithm) return false;
            bool hadData = calcPlanet.data != null;
            if (hadData)
            {
                // Never overwrite a loaded planet's live PlanetRawData (terrain/vege/veins) from the scan worker thread.
                if (calcPlanet.veinGroups == null || calcPlanet.veinGroups.Length == 0) calcPlanet.SummarizeVeinGroups();
                calcPlanet.NotifyScanEnded();
                __result = true;
                return false;
            }
            GS2.Log($"Scanning {calcPlanet.name}" + (planetAlgorithm is GS2PlanetAlgorithm ? " (GS)" : ""));
            var highStopwatch = new HighStopwatch();
            highStopwatch.Begin();
            try
            {
                calcPlanet.data = new PlanetRawData(calcPlanet.precision);
                calcPlanet.modData = calcPlanet.data.InitModData(calcPlanet.modData);
                calcPlanet.data.CalcVerts();
                calcPlanet.aux = new PlanetAuxData(calcPlanet);
                try
                {
                    planetAlgorithm.GenerateTerrain(calcPlanet.mod_x, calcPlanet.mod_y);
                }
                catch (Exception ex)
                {
                    Modeler.LogTerrainGenerationFailure(calcPlanet, planetAlgorithm, ex);
                    throw;
                }
                planetAlgorithm.CalcWaterPercent();
                double duration = highStopwatch.duration;

                highStopwatch.Begin();
                calcPlanet.data.vegeCursor = 1;
                if (calcPlanet.type != EPlanetType.Gas) planetAlgorithm.GenerateVegetables();
                double duration2 = highStopwatch.duration;

                highStopwatch.Begin();
                calcPlanet.data.veinCursor = 1;
                if (calcPlanet.type != EPlanetType.Gas) planetAlgorithm.GenerateVeins();
                calcPlanet.SummarizeVeinGroups();
                calcPlanet.GenBirthPoints();
                double duration3 = highStopwatch.duration;

                if (planetScanThreadLogs != null)
                    lock (planetScanThreadLogs)
                        planetScanThreadLogs.Add($"[Terrain]:{duration:F3}s [Vegetables]:{duration2:F3}s [Veins]:{duration3:F3}s  Planet: {calcPlanet.displayName}");
            }
            finally
            {
                // Free the scan data of non-local planets, also when generation fails.
                if (calcPlanet != GameMain.localPlanet && !hadData && calcPlanet.data != null)
                {
                    calcPlanet.data.Free();
                    calcPlanet.data = null;
                    if (calcPlanet.aux != null)
                    {
                        calcPlanet.aux.Free();
                        calcPlanet.aux = null;
                    }
                }
            }
            GS2.Log($"Finished calculating planet {calcPlanet.name}");
            calcPlanet.NotifyScanEnded();
            __result = true;
            return false;
        }

        // ---- Theme resources: Unity objects made for a generated galaxy are destroyed at the next generation ----

        // Unity native objects survive managed GC. Track only objects created by a theme.
        static readonly Dictionary<GSTheme, List<Object>> owned = new();
        static readonly ConditionalWeakTable<GSAmbientSettings, TintCache> tints = new();
        sealed class TintCache { public Cubemap map; public Color tint; }

        public static T Own<T>(T resource, GSTheme theme) where T : Object
        {
            if (!ReferenceEquals(resource, null) && theme != null)
            {
                if (!owned.TryGetValue(theme, out var list)) owned[theme] = list = new List<Object>();
                list.Add(resource);
            }
            return resource;
        }

        // Theme variants share the immutable clip (and clones share the read-only cubemap) instead of copying it.
        public static T Share<T>(T resource) where T : Object => resource;

        public static Cubemap CachedTint(Cubemap map, Color tint, GSAmbientSettings settings, GSTheme theme)
        {
            var cache = tints.GetOrCreateValue(settings);
            if (cache.map == null || cache.tint != tint)
            {
                cache.map = Own(Utils.TintCubeMap(map, tint), theme);
                cache.tint = tint;
            }
            return cache.map;
        }

        [HarmonyPrefix, HarmonyPatch(typeof(GSSettings), nameof(GSSettings.Reset))]
        static void ReleaseGenerationResources()
        {
            // Never destroy shared theme materials/textures while a live galaxy is actively loaded and running.
            if (GameMain.isRunning && !DSPGame.IsMenuDemo && !GameMain.isLoading && !SystemDisplay.inGalaxySelect && GameMain.localStar != null) return;
            var persistent = new HashSet<GSTheme>(ThemeLibrary.Vanilla().Values);
            if (GS2.externalThemes != null) persistent.UnionWith(GS2.externalThemes.Values);
            var shared = new HashSet<Object>();
            foreach (var theme in persistent)
            {
                if (theme == null) continue;
                if (owned.TryGetValue(theme, out var list)) shared.UnionWith(list);
                shared.UnionWith(new Object[] { theme.terrainMat, theme.oceanMat, theme.atmosMat, theme.nephogramMat, theme.cloudMat, theme.thumbMat, theme.minimapMat,
                    theme.ambientDesc, theme.ambientDesc?.reflectionMap, theme.AmbientSettings?.ReflectionMap });
            }
            foreach (var theme in new List<GSTheme>(owned.Keys))
            {
                if (persistent.Contains(theme)) continue;
                foreach (var resource in owned[theme])
                    // Instantiating an AmbientDesc component also clones its owning GameObject.
                    if (resource != null && !shared.Contains(resource)) Object.Destroy(resource is Component component ? component.gameObject : resource);
                owned.Remove(theme);
            }
        }

        static bool IsInstantiate(CodeInstruction c, Type type) =>
            c.opcode == OpCodes.Call && c.operand is MethodInfo m && m.Name == "Instantiate" && m.DeclaringType == typeof(Object) && m.IsGenericMethod
            && m.GetParameters().Length == 1 && m.GetGenericArguments()[0] == type;

        static bool IsCall(CodeInstruction c, Type type, string name) =>
            c.opcode == OpCodes.Call && c.operand is MethodInfo m && m.DeclaringType == type && m.Name == name;

        static MethodInfo OwnOf(Type t) => AccessTools.Method(typeof(GalacticScaleFixes), nameof(Own)).MakeGenericMethod(t);

        // After each matching call (result on the stack): ldarg.0 (the theme); call Own<T>.
        static List<CodeInstruction> OwnResults(IEnumerable<CodeInstruction> instructions, Func<CodeInstruction, Type> resultType, int expected, string where)
        {
            var code = new List<CodeInstruction>(instructions);
            int n = 0;
            for (int i = 0; i < code.Count; i++)
            {
                var type = resultType(code[i]);
                if (type == null) continue;
                code.Insert(i + 1, new CodeInstruction(OpCodes.Ldarg_0));
                code.Insert(i + 2, new CodeInstruction(OpCodes.Call, OwnOf(type)));
                i += 2;
                n++;
            }
            Il.Require(n == expected, where + " (" + n + " of " + expected + ")");
            return code;
        }

        [HarmonyTranspiler, HarmonyPatch(typeof(GSTheme), nameof(GSTheme.CopyFrom))]
        static IEnumerable<CodeInstruction> CopyFrom(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            int clips = 0;
            foreach (var c in code)
                if (IsInstantiate(c, typeof(AudioClip)))
                {
                    c.operand = AccessTools.Method(typeof(GalacticScaleFixes), nameof(Share)).MakeGenericMethod(typeof(AudioClip));
                    clips++;
                }
            Il.Require(clips == 1, "GSTheme.CopyFrom ambientSfx copy");
            return OwnResults(code, c => IsInstantiate(c, typeof(Material)) ? typeof(Material) : IsInstantiate(c, typeof(AmbientDesc)) ? typeof(AmbientDesc) : null, 8, "GSTheme.CopyFrom material copies");
        }

        [HarmonyTranspiler, HarmonyPatch(typeof(GSTheme), nameof(GSTheme.CreateMaterial))]
        static IEnumerable<CodeInstruction> CreateMaterial(IEnumerable<CodeInstruction> instructions) =>
            OwnResults(instructions, c => IsInstantiate(c, typeof(Material)) ? typeof(Material) : IsCall(c, typeof(Utils), nameof(Utils.GetTextureFromFile)) ? typeof(Texture) : null, 3, "GSTheme.CreateMaterial copies");

        [HarmonyTranspiler, HarmonyPatch(typeof(GSTheme), nameof(GSTheme.ProcessTints))]
        static IEnumerable<CodeInstruction> ProcessTints(IEnumerable<CodeInstruction> instructions) =>
            OwnResults(instructions, c => IsCall(c, typeof(GSTheme), nameof(GSTheme.TintMaterial)) ? typeof(Material) : null, 2, "GSTheme.ProcessTints tinted materials");

        // The tinted reflection cubemap is made once per settings object and colour, not on every ToTheme.
        [HarmonyTranspiler, HarmonyPatch(typeof(GSAmbientSettings), nameof(GSAmbientSettings.ToTheme))]
        static IEnumerable<CodeInstruction> ToTheme(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            int i = code.FindIndex(c => IsCall(c, typeof(Utils), nameof(Utils.TintCubeMap)));
            Il.Require(i >= 0 && Il.Count(code, c => IsCall(c, typeof(Utils), nameof(Utils.TintCubeMap))) == 1, "GSAmbientSettings.ToTheme TintCubeMap");
            var ld0 = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[i]);
            code[i] = new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(GalacticScaleFixes), nameof(CachedTint)));
            code.InsertRange(i, new[] { ld0, new CodeInstruction(OpCodes.Ldarg_1) });
            return code;
        }

        // Clones share the read-only cubemap (MemberwiseClone already copied the reference) instead of copying it.
        [HarmonyTranspiler, HarmonyPatch(typeof(GSAmbientSettings), nameof(GSAmbientSettings.Clone))]
        static IEnumerable<CodeInstruction> AmbientClone(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            int n = 0;
            foreach (var c in code)
                if (IsInstantiate(c, typeof(Cubemap)))
                {
                    c.operand = AccessTools.Method(typeof(GalacticScaleFixes), nameof(Share)).MakeGenericMethod(typeof(Cubemap));
                    n++;
                }
            Il.Require(n == 1, "GSAmbientSettings.Clone cubemap copy");
            return code;
        }

        // ---- Save loading: a missing .gs2 settings file stops the load instead of continuing with stale settings ----

        // GS2.Import itself is not patched: in the game Harmony rebuilds it with the MethodBuilder backend, which fails on it.
        // Only saves load .gs2 files (the custom JSON generator and ForceImport use .json), so the check sits in the loader.
        [HarmonyPostfix, HarmonyPatch(typeof(GS2), nameof(GS2.LoadSettingsFromJson), new[] { typeof(string) })]
        static void RequireSettings(bool __result, string path)
        {
            if (!__result && path != null && path.EndsWith(".gs2", StringComparison.OrdinalIgnoreCase))
                throw new FileNotFoundException("GalacticScale settings file is missing.", path);
        }

        // ---- Error log: the full exception (type, inner exception, stack) ----

        [HarmonyPrefix, HarmonyPatch(typeof(GS2), nameof(GS2.DumpException))]
        static void FullException(Exception e) => GS2.Error(e.ToString());

        // ---- New game screen: one preview after a slider drag ends ----

        // UniverseGenTweaks' four sliders request a full galaxy on every drag tick.
        [HarmonyPrefix, HarmonyPatch(typeof(PatchOnUIGalaxySelect), nameof(PatchOnUIGalaxySelect.SetStarmapGalaxy))]
        static bool DeferWhileDragging(ref UIGalaxySelect __0, ref bool __result)
        {
            if (NebulaCompat.IsMultiplayerActive || __0.starmap?.galaxyData == null || !VFInput.rtsConfirm.pressing) return true;
            if (PatchOnUIGalaxySelect.delayer == null) PatchOnUIGalaxySelect.delayer = __0.starCountSlider.gameObject.AddComponent<PatchOnUIGalaxySelect.Delayer>();
            PatchOnUIGalaxySelect.delayer.Wait();
            __result = false;
            return false;
        }

        // The delayer waits for the pointer to be released (not a fixed second), restarts on every change and
        // does not regenerate after the new game screen is closed.
        [HarmonyPrefix, HarmonyPatch(typeof(PatchOnUIGalaxySelect.Delayer), nameof(PatchOnUIGalaxySelect.Delayer.Wait))]
        static bool Wait(PatchOnUIGalaxySelect.Delayer __instance)
        {
            __instance.StopAllCoroutines();
            __instance.active = true;
            __instance.StartCoroutine(CommitAfterRelease(__instance));
            return false;
        }

        static IEnumerator CommitAfterRelease(PatchOnUIGalaxySelect.Delayer delayer)
        {
            yield return new WaitUntil(() => !VFInput.rtsConfirm.pressing);
            if (!delayer.active) yield break;
            delayer.active = false;
            if (UIRoot.instance.galaxySelect.active) UIRoot.instance.galaxySelect.SetStarmapGalaxy();
        }

        // ---- New game screen: a press on a setting is not a click on the star behind it ----

        // GalacticScale takes the star nearest the cursor on every press, also a press on a slider or toggle of the settings;
        // the system view then opened under the other mods' settings rows.
        // GS clicks on every frame the button is held, at the cursor. Dragging a slider past the end of its bar put the cursor
        // over the map and opened a star system mid-drag, so a press that began on a setting stays off the map until released.
        static bool dragStartedOnControl;
        static int dragCheckedFrame = -1;
        static UnityEngine.EventSystems.EventSystem cachedEvents;
        static UnityEngine.EventSystems.PointerEventData cachedPointer;

        [HarmonyPrefix, HarmonyPatch(typeof(SystemDisplay), nameof(SystemDisplay.OnStarMapClick))]
        static bool StarMapClick()
        {
            bool onControl = PressOnControl();
            int frame = Time.frameCount;
            if (Input.GetMouseButtonDown(0)) dragStartedOnControl = onControl;
            else if (!Input.GetMouseButton(0)) dragStartedOnControl = false;
            else if (dragCheckedFrame != frame && dragCheckedFrame != frame - 1) dragStartedOnControl = onControl;
            dragCheckedFrame = frame;
            return !onControl && !dragStartedOnControl;
        }

        [HarmonyPrefix, HarmonyPatch(typeof(SystemDisplay), nameof(SystemDisplay.OnStarMapRightClick))]
        static bool StarMapRightClick() => !PressOnControl();

        static readonly List<UnityEngine.EventSystems.RaycastResult> hits = new();

        static bool PressOnControl()
        {
            var events = UnityEngine.EventSystems.EventSystem.current;
            if (events == null) return false;
            if (cachedEvents != events || cachedPointer == null)
            {
                cachedEvents = events;
                cachedPointer = new UnityEngine.EventSystems.PointerEventData(events);
            }
            cachedPointer.position = Input.mousePosition;
            hits.Clear();
            events.RaycastAll(cachedPointer, hits);
            foreach (var hit in hits)
                if (hit.gameObject != null && hit.gameObject.GetComponentInParent<UnityEngine.UI.Selectable>() != null) return true;
            return false;
        }

        // ---- Blueprint foundation: the fully flattened core scales with the planet, as the game's own brush does ----

        // Blueprint paste compares unit-sphere distances with 0.0002, which is the brush core (8 m², 2.83 m) only at radius 200.
        // On a radius-80 moon the core shrank to 1.13 m, points between tiles stayed partly flattened and hills showed through.
        [HarmonyTranspiler]
        [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "TryComputeFlattenTerrainReformOnOrigin")]
        [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "TryComputeFlattenTerrainReform")]
        [HarmonyPatch(typeof(BuildTool_BlueprintPaste), "ComputeFlattenTerrainReform")]
        static IEnumerable<CodeInstruction> BlueprintCore(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var code = new List<CodeInstruction>(instructions);
            Func<CodeInstruction, bool> core = c => c.opcode == OpCodes.Ldc_R4 && c.operand is float f && f == 0.0002f;
            Il.Require(Il.Count(code, core) == 2, "BuildTool_BlueprintPaste." + __originalMethod.Name + " core 0.0002");
            for (int i = code.Count - 1; i >= 0; i--)
                if (core(code[i]))
                {
                    code[i] = new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(code[i]);
                    code.Insert(i + 1, new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(GalacticScaleFixes), nameof(BlueprintCoreSquared))));
                }
            return code;
        }

        public static float BlueprintCoreSquared(BuildTool_BlueprintPaste tool) =>
            tool?.planet != null ? CoreSquared(tool.planet.realRadius) : 0.0002f;

        /// <summary>The game's 8 m² brush core on the unit sphere of a planet of <paramref name="radius"/></summary>
        public static float CoreSquared(float radius) =>
            radius > 0f && !float.IsNaN(radius) && !float.IsInfinity(radius) ? 8f / (radius * radius) : 0.0002f;

        // ---- Planet surface visibility: keep PlanetSimulators registered across star reloads and repair hidden layers ----
        // StarData.Load() allocates a fresh UniverseSimulator.planetSimulators[] even when a planet finished modeling or was
        // still loading across a star transition, leaving its PlanetSimulator unregistered so UpdateUniversalPosition() and
        // SetLayers() never run (all 100 terrain renderers remain stuck on hidden layer 31 while buildings still render).
        // GS2's RestoreLocalPlanetSurface() reports cameraHiddenRenderers=100 but never re-registers the simulator or resets layers.

        static readonly FieldInfo simLayerSetField = AccessTools.Field(typeof(PlanetSimulator), "layerSet");

        public static bool IsLayerHidden(int layer, int cullingMask)
        {
            if (layer < 0 || layer > 31) return true;
            if (layer == 30 || layer == 31) return true;
            return cullingMask != 0 && (cullingMask & (1 << layer)) == 0;
        }

        static bool AttachPlanetSimulator(UniverseSimulator us, PlanetData planet)
        {
            if (us == null || planet == null || us.planetSimulators == null || planet.star == null || planet.star != GameMain.localStar) return false;
            int idx = planet.index;
            if (idx < 0 || idx >= us.planetSimulators.Length) return false;
            GameObject go = planet.gameObject;
            if (go == null && currentModelingPlanet == planet) go = tmpPlanetGameObject;
            if (go == null) return false;
            var sim = go.GetComponent<PlanetSimulator>();
            if (sim == null || us.planetSimulators[idx] == sim) return false;
            us.planetSimulators[idx] = sim;
            return true;
        }

        [HarmonyPostfix, HarmonyPatch(typeof(UniverseSimulator), nameof(UniverseSimulator.SetLocalStar))]
        static void ReattachPlanetSimulators(UniverseSimulator __instance, StarData star)
        {
            if (__instance == null || star == null || __instance.planetSimulators == null || star.planets == null) return;
            int len = Math.Min(star.planetCount, Math.Min(star.planets.Length, __instance.planetSimulators.Length));
            for (int i = 0; i < len; i++)
            {
                if (__instance.planetSimulators[i] != null) continue;
                PlanetData p = star.planets[i];
                if (p == null) continue;
                GameObject go = p.gameObject;
                if (go == null && currentModelingPlanet == p) go = tmpPlanetGameObject;
                if (go == null) continue;
                var sim = go.GetComponent<PlanetSimulator>();
                if (sim != null) __instance.planetSimulators[i] = sim;
            }
        }

        [HarmonyPostfix, HarmonyPatch(typeof(PlanetData), nameof(PlanetData.NotifyLoaded))]
        static void AfterPlanetLoaded(PlanetData __instance)
        {
            if (__instance == null || __instance.star != GameMain.localStar) return;
            bool reattached = AttachPlanetSimulator(GameMain.universeSimulator, __instance);
            if (__instance == GameMain.localPlanet && !__instance.factoryLoading)
                EnsureLocalPlanetSurfaceVisible(__instance, reattached);
            else if (reattached)
                Plugin.Log?.LogWarning($"Re-attached orphaned PlanetSimulator on {__instance.displayName}");
        }

        [HarmonyPostfix, HarmonyPatch(typeof(GameData), nameof(GameData.OnActivePlanetFactoryLoaded))]
        static void AfterLocalFactoryLoaded(PlanetData planet) => EnsureLocalPlanetSurfaceVisible(planet, false);

        [HarmonyPostfix, HarmonyPatch(typeof(PatchOnGameData), "RestoreLocalPlanetSurface")]
        static void AfterRestoreLocalPlanetSurface(PlanetData __0) => EnsureLocalPlanetSurfaceVisible(__0, false);

        // The load-time hooks above miss a surface that goes hidden later, or while the starmap was open at load:
        // re-check about every 2 s so it comes back without reloading the save.
        static int surfaceCheckTick;
        static bool surfaceCheckWarned;

        [HarmonyPostfix, HarmonyPatch(typeof(Player), nameof(Player.GameTick))]
        static void PeriodicSurfaceCheck(Player __instance)
        {
            if (__instance != GameMain.mainPlayer || ++surfaceCheckTick < 120) return;
            surfaceCheckTick = 0;
            try { EnsureLocalPlanetSurfaceVisible(GameMain.localPlanet, false, true); }
            catch (Exception e)
            {
                if (!surfaceCheckWarned) Plugin.Log?.LogError("Surface check: " + e);
                surfaceCheckWarned = true;
            }
        }

        static void EnsureLocalPlanetSurfaceVisible(PlanetData planet, bool alreadyReattached, bool periodic = false)
        {
            if (planet == null || planet != GameMain.localPlanet || !planet.loaded || planet.loading || planet.factoryLoading) return;
            var uiGame = UIRoot.instance?.uiGame;
            // Starmap and Dyson editor switch cameras/layers on purpose.
            if (uiGame?.starmap != null && uiGame.starmap.active) return;
            if (uiGame?.dysonEditor != null && uiGame.dysonEditor.active) return;
            GameObject go = planet.gameObject;
            GameObject body = planet.bodyObject;
            if (go == null || body == null) return;
            var sim = go.GetComponent<PlanetSimulator>();
            if (sim == null) return;

            bool reattached = AttachPlanetSimulator(GameMain.universeSimulator, planet) || alreadyReattached;
            Camera cam = Camera.main;
            int camMask = cam != null ? cam.cullingMask : 0;

            bool layerBad = go.layer != 0 || body.layer != 9;
            var renderers = planet.meshRenderers;
            if (!layerBad && renderers != null)
            {
                for (int i = 0; i < renderers.Length; i++)
                {
                    var r = renderers[i];
                    if (r != null && r.gameObject.layer != 9 && IsLayerHidden(r.gameObject.layer, camMask))
                    {
                        layerBad = true;
                        break;
                    }
                }
            }
            bool reformBad = false;
            if (sim.reformRenderer != null && planet.type != EPlanetType.Gas)  // gas giants have no reform layer to show
            {
                if (!sim.reformRenderer.enabled || !sim.reformRenderer.gameObject.activeSelf) reformBad = true;
                else if (sim.reformRenderer.gameObject.layer != 9 && IsLayerHidden(sim.reformRenderer.gameObject.layer, camMask)) layerBad = true;
            }

            if (layerBad)
            {
                simLayerSetField?.SetValue(sim, false);
                sim.SetLayers();
                if (renderers != null)
                    for (int i = 0; i < renderers.Length; i++)
                    {
                        var r = renderers[i];
                        if (r != null && r.gameObject.layer != 9 && IsLayerHidden(r.gameObject.layer, camMask))
                            r.gameObject.layer = 9;
                    }
                if (sim.reformRenderer != null && sim.reformRenderer.gameObject.layer != 9 && IsLayerHidden(sim.reformRenderer.gameObject.layer, camMask))
                    sim.reformRenderer.gameObject.layer = 9;
            }
            if (reformBad && sim.reformRenderer != null)
            {
                sim.reformRenderer.gameObject.SetActive(true);
                sim.reformRenderer.enabled = true;
            }

            Transform tr = go.transform;
            // The periodic check acts on hidden layers only: a pose off origin alone is not proven wrong mid-flight.
            bool poseBad = !periodic && (tr.localPosition.sqrMagnitude > 0.001f || tr.localScale != Vector3.one || tr.localRotation != Quaternion.identity);
            if ((reattached || layerBad || reformBad || poseBad) && GameMain.mainPlayer != null && cam != null && sim.sphereCollider != null && sim.reformRenderer != null)
                sim.UpdateUniversalPosition(GameMain.mainPlayer.uPosition, cam.transform.position);

            if (reattached || layerBad || reformBad || poseBad)
                Plugin.Log?.LogWarning($"Repaired local planet surface on {planet.displayName} (reattached={reattached}, layers={layerBad}, reform={reformBad}, pose={poseBad})");
        }
    }
}
