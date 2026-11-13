using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using GAToolkit.Water;
using UnityEngine;
using Object = UnityEngine.Object;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
#endif

namespace GAToolkit.Examples.StylizedWater3Designer
{
    /// <summary>A water state being designed: the asset it came from (if any) and the copy being edited.</summary>
    public class WaterEntry
    {
        public WaterState Source;
        public WaterState Work;
        public bool Dirty;
    }

    /// <summary>
    /// Saving for the water designer (editor only; in a build, Save just reports that).
    ///
    /// - States: written back to their asset when it lives under Assets/. Assets inside packages
    ///   (the toolkit's samples) are never overwritten: a "(G&A)" copy goes to the save folder.
    /// - Scene settings (weather link, buoyancy, wakes, effects): Unity throws away scene changes
    ///   made in Play mode, so components marked with Keep are copied back onto the scene when
    ///   Play stops.
    /// </summary>
    public static class DesignerSaving
    {
        private const string EditorOnlyMessage = "Saving only works in the Unity editor.";

        public static bool CanSave => Application.isEditor;

        public static List<WaterState> FindSavedStates(string folder)
        {
            var result = new List<WaterState>();
#if UNITY_EDITOR
            if (!AssetDatabase.IsValidFolder(folder)) return result;
            foreach (var guid in AssetDatabase.FindAssets("t:WaterState", new[] { folder }))
            {
                var s = AssetDatabase.LoadAssetAtPath<WaterState>(AssetDatabase.GUIDToAssetPath(guid));
                if (s != null) result.Add(s);
            }
#endif
            return result;
        }

        /// <summary>Saves a state. saveAsName = null: save in place (or as a G&A copy); otherwise a new asset.</summary>
        public static string SaveState(WaterEntry entry, string saveAsName, string folder)
        {
#if UNITY_EDITOR
            bool asNew = saveAsName != null || entry.Source == null || !Writable(entry.Source);
            string path;
            if (asNew)
            {
                var asset = Object.Instantiate(entry.Work);
                asset.name = saveAsName ?? GAName(entry.Work.name, entry.Source);
                path = UniquePath(folder, asset.name);
                AssetDatabase.CreateAsset(asset, path);
                entry.Source = asset;
                entry.Work.name = asset.name;
                PendingSceneChanges.AddState(path);
            }
            else
            {
                EditorUtility.CopySerialized(entry.Work, entry.Source);
                EditorUtility.SetDirty(entry.Source);
                path = AssetDatabase.GetAssetPath(entry.Source);
            }

            AssetDatabase.SaveAssets();
            entry.Dirty = false;
            Debug.Log($"[SW3 Designer] Saved water state '{entry.Source.name}' to {path}.", entry.Source);
            return asNew ? $"Saved new state: {path}" : $"Saved {path}";
#else
            return EditorOnlyMessage;
#endif
        }

        /// <summary>
        /// Marks a scene component so its settings are copied back onto the scene when Play stops
        /// (references to scene objects are left as they were).
        /// </summary>
        public static string Keep(Component component)
        {
#if UNITY_EDITOR
            if (component == null) return "Nothing to keep.";
            PlayModeKeeper.Keep(component);
            return $"'{component.gameObject.name}' {DesignerName(component)} settings will be kept when Play stops. Save the scene afterwards.";
#else
            return EditorOnlyMessage;
#endif
        }

        public static bool IsKept(Component component)
        {
#if UNITY_EDITOR
            return PlayModeKeeper.IsKept(component);
#else
            return false;
#endif
        }

        private static string DesignerName(Component c) => c.GetType().Name;

#if UNITY_EDITOR
        private static bool Writable(Object asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            return !string.IsNullOrEmpty(path) && path.StartsWith("Assets/");
        }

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
#endif
    }

#if UNITY_EDITOR
    /// <summary>
    /// Copies Play-mode settings of chosen scene components back onto the scene when Play stops.
    ///
    /// Components are found again by scene, hierarchy path, type and index. Values come across as
    /// serialized by Unity; references to assets (e.g. water states in the pairing table) come
    /// across too, while references to scene objects keep their edit-mode values.
    /// </summary>
    [InitializeOnLoad]
    internal static class PlayModeKeeper
    {
        private const string KeptKey = "GAToolkit.StylizedWater3Designer.Kept";

        [Serializable]
        private class Record
        {
            public string scene, path, type, json;
            public int index;
        }

        [Serializable]
        private class RecordList { public List<Record> items = new List<Record>(); }

        private static readonly HashSet<Component> kept = new HashSet<Component>();

        /// <summary>Runs just before the snapshot (e.g. to point the pairing table back at saved assets).</summary>
        public static event Action BeforeSnapshot;

        static PlayModeKeeper()
        {
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.ExitingPlayMode) Snapshot();
                else if (change == PlayModeStateChange.EnteredEditMode) EditorApplication.delayCall += Apply;
            };
        }

        public static void Keep(Component c) => kept.Add(c);
        public static bool IsKept(Component c) => c != null && kept.Contains(c);

        private static void Snapshot()
        {
            BeforeSnapshot?.Invoke();
            BeforeSnapshot = null;

            var list = new RecordList();
            foreach (var c in kept)
            {
                if (c == null) continue;
                var same = c.GetComponents(c.GetType());
                list.items.Add(new Record
                {
                    scene = c.gameObject.scene.path,
                    path = PathOf(c.transform),
                    type = c.GetType().AssemblyQualifiedName,
                    index = Array.IndexOf(same, c),
                    json = EditorJsonUtility.ToJson(c),
                });
            }
            kept.Clear();
            if (list.items.Count > 0) SessionState.SetString(KeptKey, JsonUtility.ToJson(list));
        }

        private static void Apply()
        {
            string raw = SessionState.GetString(KeptKey, "");
            SessionState.EraseString(KeptKey);
            if (raw.Length == 0) return;

            var list = JsonUtility.FromJson<RecordList>(raw);
            foreach (var r in list.items)
            {
                var scene = SceneManager.GetSceneByPath(r.scene);
                var type = Type.GetType(r.type);
                var go = scene.IsValid() ? Find(scene, r.path) : null;
                if (go == null || type == null) { Debug.LogWarning($"[SW3 Designer] Could not find '{r.path}' to keep its settings."); continue; }
                var same = go.GetComponents(type);
                if (r.index < 0 || r.index >= same.Length) continue;
                var target = same[r.index];

                // Remember scene-object references; they can't survive leaving Play mode.
                var so = new SerializedObject(target);
                var sceneRefs = new Dictionary<string, Object>();
                var it = so.GetIterator();
                while (it.Next(true))
                    if (it.propertyType == SerializedPropertyType.ObjectReference)
                        sceneRefs[it.propertyPath] = it.objectReferenceValue;

                Undo.RecordObject(target, "Keep Water Designer settings");
                EditorJsonUtility.FromJsonOverwrite(r.json, target);

                so.Update();
                it = so.GetIterator();
                while (it.Next(true))
                {
                    if (it.propertyType != SerializedPropertyType.ObjectReference) continue;
                    var now = it.objectReferenceValue;
                    if (now != null && EditorUtility.IsPersistent(now)) continue; // an asset: keep the new one
                    sceneRefs.TryGetValue(it.propertyPath, out var before);
                    it.objectReferenceValue = before;
                }
                so.ApplyModifiedPropertiesWithoutUndo();

                EditorUtility.SetDirty(target);
                EditorSceneManager.MarkSceneDirty(scene);
                Debug.Log($"[SW3 Designer] Kept the Play-mode settings of '{r.path}' ({type.Name}). Save the scene to keep them.", target);
            }
        }

        private static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;

        private static GameObject Find(Scene scene, string path)
        {
            string[] parts = path.Split('/');
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name != parts[0]) continue;
                Transform t = root.transform;
                for (int i = 1; i < parts.Length && t != null; i++) t = t.Find(parts[i]);
                if (t != null) return t.gameObject;
            }
            return null;
        }
    }

    /// <summary>Adds newly saved water states to the designer's States list when Play stops.</summary>
    [InitializeOnLoad]
    internal static class PendingSceneChanges
    {
        private const string StatesKey = "GAToolkit.StylizedWater3Designer.PendingStates";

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

        private static void Apply()
        {
            string states = SessionState.GetString(StatesKey, "");
            SessionState.EraseString(StatesKey);
            if (states.Length == 0) return;

            var designer = Object.FindAnyObjectByType<StylizedWater3Designer>();
            if (designer == null) return;

            var so = new SerializedObject(designer);
            var list = so.FindProperty("states");
            foreach (var path in states.Split('|').Where(s => s.Length > 0))
            {
                var asset = AssetDatabase.LoadAssetAtPath<WaterState>(path);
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
            Debug.Log("[SW3 Designer] Added the newly saved water states to the designer's States list. Save the scene to keep them.", designer);
        }
    }
#endif
}
