using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace MockupBleLink.Editor
{
    [InitializeOnLoad]
    public static class OpenMockupScene
    {
        const string Path = "Assets/XRMemory/Scenes/XRMemory_Procedure.unity";

        static OpenMockupScene()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                var scene = SceneManager.GetActiveScene();
                if (string.IsNullOrEmpty(scene.path) && !scene.isDirty) EditorSceneManager.OpenScene(Path);
            };
        }

        [MenuItem("Mockup BLE/Open Connection Scene")]
        public static void Open()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(Path);
        }
    }
}
