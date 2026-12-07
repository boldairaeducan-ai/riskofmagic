public static class SceneState
{
    public static string Run()
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
        {
            var s = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
            sb.Append($"{s.path} dirty={s.isDirty}; ");
        }
        return sb.ToString() + " playing=" + UnityEditor.EditorApplication.isPlaying;
    }
}
