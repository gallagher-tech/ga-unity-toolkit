using System.Collections.Generic;
using System.IO;
using System.Linq;
using DistantLands.Cozy.Data;
using GAToolkit.Weather.Cozy;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

using GAToolkit.Examples.DesignerKit;

namespace GAToolkit.Examples.CozyDesigner
{
    /// <summary>
    /// Writes the designer's Play-mode copies back to assets. Only works inside the Unity editor;
    /// in a build the designer is preview-only.
    ///
    /// Rules:
    /// - Assets inside a package (COZY's built-in profiles, this toolkit's samples) are never
    ///   overwritten. Saving one makes a copy in the save folder, named "... (G&A)".
    /// - Assets already in the project (Assets/...) are saved in place.
    /// - A profile's changed FX are stored inside the profile's own file; unchanged FX keep
    ///   pointing at the originals.
    /// - Scene references can't be changed in Play mode, so new states and a new scene look are
    ///   hooked up to the scene the moment Play mode ends (the scene is then marked unsaved).
    /// </summary>
    public static class DesignerSaving
    {
        public const string EditorOnlyMessage = "Saving only works in the Unity editor.";

        public static bool CanSave
        {
            get
            {
#if UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        /// <summary>Every COZY weather profile in the project (editor) or currently loaded (build).</summary>
        public static List<WeatherProfile> FindAllProfiles(WorkingSet ws)
        {
#if UNITY_EDITOR
            return AssetDatabase.FindAssets("t:WeatherProfile")
                .Select(g => AssetDatabase.LoadAssetAtPath<WeatherProfile>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(p => p != null)
                .OrderBy(p => p.name)
                .ToList();
#else
            return Resources.FindObjectsOfTypeAll<WeatherProfile>().Where(p => !ws.IsWorkCopy(p)).OrderBy(p => p.name).ToList();
#endif
        }

        /// <summary>State assets saved earlier in the save folder (editor only).</summary>
        public static List<CozyWeatherState> FindSavedStates(string folder)
        {
#if UNITY_EDITOR
            if (!AssetDatabase.IsValidFolder(folder)) return new List<CozyWeatherState>();
            return AssetDatabase.FindAssets("t:CozyWeatherState", new[] { folder })
                .Select(g => AssetDatabase.LoadAssetAtPath<CozyWeatherState>(AssetDatabase.GUIDToAssetPath(g)))
                .Where(s => s != null)
                .OrderBy(s => s.name)
                .ToList();
#else
            return new List<CozyWeatherState>();
#endif
        }

        /// <summary>Saves a state (and any changed profiles it uses). Returns a message for the UI.</summary>
        public static string SaveState(WorkingSet ws, WorkingSet.StateEntry entry, string saveAsName, string folder)
        {
#if UNITY_EDITOR
            var persistent = entry.Work.cozyProfiles
                .Select(p => p?.profile != null ? PersistProfile(ws, p.profile, folder) : null)
                .ToList();

            bool asNew = !string.IsNullOrWhiteSpace(saveAsName) || entry.Source == null || !Writable(entry.Source);
            string name = !string.IsNullOrWhiteSpace(saveAsName) ? saveAsName.Trim() : GAName(entry.Work.name, entry.Source);

            CozyWeatherState target;
            string path;
            if (asNew)
            {
                target = Object.Instantiate(entry.Work);
                target.name = name;
                Remap(target, persistent);
                path = UniquePath(folder + "/States", name);
                AssetDatabase.CreateAsset(target, path);
                entry.Source = target;
                entry.Work.name = target.name;
                PendingSceneChanges.AddState(path);
            }
            else
            {
                target = entry.Source;
                EditorUtility.CopySerialized(entry.Work, target);
                Remap(target, persistent);
                EditorUtility.SetDirty(target);
                path = AssetDatabase.GetAssetPath(target);
            }

            AssetDatabase.SaveAssets();
            entry.Dirty = false;
            Debug.Log($"[Weather Designer] Saved state '{target.name}' to {path}.", target);
            return asNew ? $"Saved new state: {path}" : $"Saved {path}";
#else
            return EditorOnlyMessage;
#endif
        }

        /// <summary>Saves the scene look (styles + moments) and the atmosphere profile.</summary>
        public static string SaveLook(WorkingSet ws, string folder)
        {
#if UNITY_EDITOR
            // Atmosphere
            AtmosphereProfile atmosphere = ws.AtmosphereSource;
            if (ws.AtmosphereWork != null)
            {
                if (atmosphere != null && Writable(atmosphere))
                {
                    EditorUtility.CopySerialized(ws.AtmosphereWork, atmosphere);
                    EditorUtility.SetDirty(atmosphere);
                }
                else
                {
                    atmosphere = Object.Instantiate(ws.AtmosphereWork);
                    atmosphere.name = GAName(ws.AtmosphereWork.name, ws.AtmosphereSource);
                    AssetDatabase.CreateAsset(atmosphere, UniquePath(folder + "/Look", atmosphere.name));
                    ws.AtmosphereWork.name = atmosphere.name;
                }
                ws.AtmosphereSource = atmosphere;
            }

            // Look
            string path;
            bool isNew = ws.LookSource == null || !Writable(ws.LookSource);
            if (isNew)
            {
                var look = Object.Instantiate(ws.LookWork);
                look.name = ws.LookSource != null ? GAName(ws.LookSource.name, ws.LookSource) : "Scene Look";
                look.atmosphere = atmosphere;
                path = UniquePath(folder + "/Look", look.name);
                AssetDatabase.CreateAsset(look, path);
                ws.LookSource = look;
                PendingSceneChanges.SetLook(path);
            }
            else
            {
                EditorUtility.CopySerialized(ws.LookWork, ws.LookSource);
                ws.LookSource.atmosphere = atmosphere;
                EditorUtility.SetDirty(ws.LookSource);
                path = AssetDatabase.GetAssetPath(ws.LookSource);
            }

            AssetDatabase.SaveAssets();
            ws.LookDirty = false;
            Debug.Log($"[Weather Designer] Saved scene look to {path}" + (atmosphere != null ? $" (atmosphere: {AssetDatabase.GetAssetPath(atmosphere)})." : "."), ws.LookSource);
            return isNew ? $"Saved new look: {path}. It is assigned to the scene when Play stops." : $"Saved {path}";
#else
            return EditorOnlyMessage;
#endif
        }

#if UNITY_EDITOR

        #region Profiles

        private static WeatherProfile PersistProfile(WorkingSet ws, WeatherProfile work, string folder)
        {
            var source = ws.SourceOf(work);
            if (source != null && !ws.DirtyProfiles.Contains(work))
                return source; // unchanged: keep pointing at the original

            if (source != null && Writable(source))
            {
                var fx = PersistFX(ws, work, source);
                EditorUtility.CopySerialized(work, source);
                source.FX = fx;
                EditorUtility.SetDirty(source);
            }
            else
            {
                var asset = Object.Instantiate(work);
                asset.name = GAName(work.name, source);
                AssetDatabase.CreateAsset(asset, UniquePath(folder + "/Profiles", asset.name));
                asset.FX = PersistFX(ws, work, asset);
                EditorUtility.SetDirty(asset);
                work.name = asset.name;
                ws.SetSource(work, asset);
                source = asset;
            }

            ws.DirtyProfiles.Remove(work);
            return source;
        }

        private static FXProfile[] PersistFX(WorkingSet ws, WeatherProfile work, WeatherProfile owner)
        {
            if (work.FX == null) return null;
            var result = new FXProfile[work.FX.Length];
            string ownerPath = AssetDatabase.GetAssetPath(owner);

            for (int i = 0; i < work.FX.Length; i++)
            {
                var fx = work.FX[i];
                if (fx == null || !ws.FxSource.TryGetValue(fx, out var fxSource))
                {
                    result[i] = fx; // not a copy (e.g. Multi FX): it already is the asset
                    continue;
                }

                bool changed = ws.DirtyFx.Contains(fx);
                if (!changed && fxSource != null)
                {
                    result[i] = fxSource;
                }
                else if (fxSource != null && AssetDatabase.GetAssetPath(fxSource) == ownerPath)
                {
                    EditorUtility.CopySerialized(fx, fxSource); // already stored inside this profile
                    EditorUtility.SetDirty(fxSource);
                    result[i] = fxSource;
                }
                else
                {
                    var copy = Object.Instantiate(fx);
                    copy.name = fx.name;
                    AssetDatabase.AddObjectToAsset(copy, owner);
                    ws.FxSource[fx] = copy;
                    result[i] = copy;
                }
                ws.DirtyFx.Remove(fx);
            }
            return result;
        }

        private static void Remap(CozyWeatherState state, List<WeatherProfile> persistent)
        {
            for (int i = 0; i < state.cozyProfiles.Count && i < persistent.Count; i++)
                if (state.cozyProfiles[i] != null)
                    state.cozyProfiles[i].profile = persistent[i];
        }

        #endregion

        #region Paths

        /// <summary>Assets inside packages are read-only for the designer.</summary>
        private static bool Writable(Object asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            return !string.IsNullOrEmpty(path) && path.StartsWith("Assets/");
        }

        /// <summary>Name for a saved copy: adds " (G&A)" when copying an asset we may not overwrite.</summary>
        private static string GAName(string name, Object source)
        {
            if (source == null || Writable(source) || name.EndsWith("(G&A)")) return name;
            return name + " (G&A)";
        }

        private static string UniquePath(string folder, string name)
        {
            EnsureFolder(folder);
            foreach (char c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return AssetDatabase.GenerateUniqueAssetPath($"{folder}/{name}.asset");
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
            if (!string.IsNullOrEmpty(parent)) EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        #endregion

#endif
    }

#if UNITY_EDITOR
    /// <summary>
    /// Scene references can't be saved in Play mode (Unity reverts the scene when Play stops).
    /// New states and a new scene look are remembered here and assigned to the scene's designer
    /// and COZY adapter as soon as Play mode ends.
    /// </summary>
    [InitializeOnLoad]
    internal static class PendingSceneChanges
    {
        private const string StatesKey = "GAToolkit.WeatherDesigner.PendingStates";
        private const string LookKey = "GAToolkit.WeatherDesigner.PendingLook";

        static PendingSceneChanges()
        {
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.EnteredEditMode)
                    EditorApplication.delayCall += Apply;
            };
        }

        public static void AddState(string path)
        {
            var list = SessionState.GetString(StatesKey, "").Split('|').Where(s => s.Length > 0).ToList();
            if (!list.Contains(path)) list.Add(path);
            SessionState.SetString(StatesKey, string.Join("|", list));
        }

        public static void SetLook(string path) => SessionState.SetString(LookKey, path);

        private static void Apply()
        {
            string states = SessionState.GetString(StatesKey, "");
            string look = SessionState.GetString(LookKey, "");
            SessionState.EraseString(StatesKey);
            SessionState.EraseString(LookKey);

            if (states.Length > 0)
            {
                var designer = Object.FindAnyObjectByType<CozyWeatherDesigner>();
                if (designer != null)
                {
                    var so = new SerializedObject(designer);
                    var list = so.FindProperty("states");
                    foreach (var path in states.Split('|').Where(s => s.Length > 0))
                    {
                        var asset = AssetDatabase.LoadAssetAtPath<CozyWeatherState>(path);
                        if (asset == null) continue;
                        bool already = false;
                        for (int i = 0; i < list.arraySize; i++)
                            if (list.GetArrayElementAtIndex(i).objectReferenceValue == asset) already = true;
                        if (already) continue;
                        list.InsertArrayElementAtIndex(list.arraySize);
                        list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = asset;
                    }
                    so.ApplyModifiedProperties();
                    EditorSceneManager.MarkSceneDirty(designer.gameObject.scene);
                    Debug.Log("[Weather Designer] Added the newly saved states to the designer's States list. Save the scene to keep them.", designer);
                }
            }

            if (look.Length > 0)
            {
                var asset = AssetDatabase.LoadAssetAtPath<CozySceneLook>(look);
                var adapter = Object.FindAnyObjectByType<CozyWeatherAdapter>();
                if (asset != null && adapter != null)
                {
                    var so = new SerializedObject(adapter);
                    so.FindProperty("look").objectReferenceValue = asset;
                    so.ApplyModifiedProperties();
                    EditorSceneManager.MarkSceneDirty(adapter.gameObject.scene);
                    Debug.Log($"[Weather Designer] The scene now uses the saved look '{asset.name}'. Save the scene to keep it.", adapter);
                }
            }
        }
    }
#endif
}
