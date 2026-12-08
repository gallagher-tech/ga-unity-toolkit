using System.IO;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
#endif

namespace GAToolkit.Examples.StylizedWater3DesignerV2
{
    /// <summary>
    /// Saving for the V2 water designer (editor only; in a build, Save just reports that).
    /// The environment is one asset with its SW3 material stored inside it. Assets inside packages
    /// (the toolkit's) are never overwritten: saving then makes a new asset instead.
    /// When Play stops, the scene's driver is pointed at the last saved environment.
    /// </summary>
    public static class WaterEnvironmentSaving
    {
        public static bool CanSave => Application.isEditor;

        /// <summary>Saves the working environment. newName = null saves over the current asset if it can.</summary>
        public static string Save(WaterEnvironmentDriver driver, string folder, string newName)
        {
#if UNITY_EDITOR
            var working = driver.Working;
            if (working == null) return "Nothing to save.";
            var target = newName == null ? driver.Source : null;

            if (target != null && Writable(target))
            {
                var materialAsset = target.material;
                string keepName = target.name;
                EditorUtility.CopySerialized(working, target);
                target.name = keepName;
                target.material = materialAsset;
                StoreMaterial(target, working);
                EditorUtility.SetDirty(target);
            }
            else
            {
                EnsureFolder(folder);
                string name = string.IsNullOrWhiteSpace(newName) ? working.name : newName.Trim();
                string path = AssetDatabase.GenerateUniqueAssetPath($"{folder}/{name}.asset");
                target = Object.Instantiate(working);
                target.name = Path.GetFileNameWithoutExtension(path);
                target.material = null;
                AssetDatabase.CreateAsset(target, path);
                StoreMaterial(target, working);
                working.name = target.name;
            }

            AssetDatabase.SaveAssets();
            driver.SetSource(target);
            string saved = AssetDatabase.GetAssetPath(target);
            SessionState.SetString(PendingKey, saved);
            Debug.Log($"[Water Designer V2] Saved water environment to {saved}.", target);
            return "Saved to " + saved + ". The scene will use it after Play stops.";
#else
            return "Saving only works in the Unity editor.";
#endif
        }

        /// <summary>
        /// After New: when Play stops, the scene's driver is unlinked from its saved environment, so
        /// the next Play starts new too. A Save before then links the new asset instead.
        /// </summary>
        public static void MarkNew()
        {
#if UNITY_EDITOR
            SessionState.SetString(PendingKey, NoneMarker);
#endif
        }

#if UNITY_EDITOR
        private const string PendingKey = "GAToolkit.WaterDesignerV2.PendingEnvironment";
        private const string NoneMarker = "<none>";

        /// <summary>Puts the working SW3 material inside the environment asset.</summary>
        private static void StoreMaterial(WaterEnvironment target, WaterEnvironment working)
        {
            if (working.material == null) return;
            if (target.material != null && AssetDatabase.GetAssetPath(target.material) == AssetDatabase.GetAssetPath(target))
            {
                string keepName = target.material.name;
                // CopySerialized keeps the shader, every property and the keywords (feature switches).
                EditorUtility.CopySerialized(working.material, target.material);
                target.material.name = keepName;
                EditorUtility.SetDirty(target.material);
                return;
            }
            var copy = new Material(working.material) { name = target.name + " Water" };
            AssetDatabase.AddObjectToAsset(copy, target);
            target.material = copy;
            EditorUtility.SetDirty(target);
        }

        private static bool Writable(Object asset)
        {
            string path = AssetDatabase.GetAssetPath(asset);
            return !string.IsNullOrEmpty(path) && path.StartsWith("Assets/");
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder)) return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        [InitializeOnLoadMethod]
        private static void Hook()
        {
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.EnteredEditMode) ApplyPending();
            };
        }

        /// <summary>Points the scene's driver at the environment saved during Play.</summary>
        private static void ApplyPending()
        {
            string path = SessionState.GetString(PendingKey, "");
            SessionState.EraseString(PendingKey);
            if (string.IsNullOrEmpty(path)) return;
            var asset = path == NoneMarker ? null : AssetDatabase.LoadAssetAtPath<WaterEnvironment>(path);
            if (asset == null && path != NoneMarker) return;
            foreach (var driver in Object.FindObjectsByType<WaterEnvironmentDriver>(FindObjectsSortMode.None))
            {
                var so = new SerializedObject(driver);
                var prop = so.FindProperty("environment");
                if (prop == null || prop.objectReferenceValue == asset) continue;
                prop.objectReferenceValue = asset;
                so.ApplyModifiedProperties();
                EditorSceneManager.MarkSceneDirty(driver.gameObject.scene);
                Debug.Log(asset == null
                    ? $"[Water Designer V2] {driver.gameObject.scene.name} no longer uses a saved water environment (New). Save the scene to keep it."
                    : $"[Water Designer V2] {driver.gameObject.scene.name} now uses {path}. Save the scene to keep it.", driver);
            }
        }
#endif

        /// <summary>
        /// Floating tab: marks a scene component (buoyancy, wake, rigidbody) so its Play-mode
        /// settings are copied back onto the scene when Play stops. Not part of the water environment.
        /// </summary>
        public static string Keep(Component component)
        {
#if UNITY_EDITOR
            if (component == null) return "Nothing to keep.";
            KeepAfterPlay.Keep(component);
            return $"{component.name}: settings will be kept when Play stops. Save the scene afterwards.";
#else
            return "Keeping settings only works in the Unity editor.";
#endif
        }
    }

#if UNITY_EDITOR
    /// <summary>
    /// Copies Play-mode settings of chosen scene components back onto the scene when Play stops.
    /// Components are found again by scene, hierarchy path, type and index. References to scene
    /// objects keep their edit-mode values; references to assets come across.
    /// </summary>
    [InitializeOnLoad]
    internal static class KeepAfterPlay
    {
        private const string KeptKey = "GAToolkit.WaterDesignerV2.Kept";

        [System.Serializable]
        private class Record
        {
            public string scene, path, type, json;
            public int index;
        }

        [System.Serializable]
        private class RecordList { public System.Collections.Generic.List<Record> items = new System.Collections.Generic.List<Record>(); }

        private static readonly System.Collections.Generic.HashSet<Component> kept = new System.Collections.Generic.HashSet<Component>();

        static KeepAfterPlay()
        {
            EditorApplication.playModeStateChanged += change =>
            {
                if (change == PlayModeStateChange.ExitingPlayMode) Snapshot();
                else if (change == PlayModeStateChange.EnteredEditMode) EditorApplication.delayCall += Apply;
            };
        }

        public static void Keep(Component c) => kept.Add(c);

        private static void Snapshot()
        {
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
                    index = System.Array.IndexOf(same, c),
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

            foreach (var r in JsonUtility.FromJson<RecordList>(raw).items)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(r.scene);
                var type = System.Type.GetType(r.type);
                var go = scene.IsValid() ? Find(scene, r.path) : null;
                if (go == null || type == null) { Debug.LogWarning($"[Water Designer V2] Couldn't find '{r.path}' to keep its settings."); continue; }
                var same = go.GetComponents(type);
                if (r.index < 0 || r.index >= same.Length) continue;
                var target = same[r.index];

                // Remember scene-object references; they can't survive leaving Play mode.
                var so = new SerializedObject(target);
                var sceneRefs = new System.Collections.Generic.Dictionary<string, Object>();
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
                    if (now != null && EditorUtility.IsPersistent(now)) continue;
                    sceneRefs.TryGetValue(it.propertyPath, out var before);
                    it.objectReferenceValue = before;
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorUtility.SetDirty(target);
                EditorSceneManager.MarkSceneDirty(scene);
                Debug.Log($"[Water Designer V2] Kept the Play-mode settings of '{r.path}' ({type.Name}). Save the scene to keep them.", target);
            }
        }

        private static string PathOf(Transform t) => t.parent == null ? t.name : PathOf(t.parent) + "/" + t.name;

        private static GameObject Find(UnityEngine.SceneManagement.Scene scene, string path)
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
#endif
}
