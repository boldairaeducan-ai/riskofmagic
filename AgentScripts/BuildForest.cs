using System.Reflection;
using UnityEditor.SceneManagement;

public static class BuildForest
{
    public static string Dirty()
    {
        var s = EditorSceneManager.GetActiveScene();
        return s.path + " dirty=" + s.isDirty;
    }

    public static string Run()
    {
        var asm = typeof(RiskOfMagic.Editor.ForestMapGenerator).Assembly;
        var spec = typeof(RiskOfMagic.Editor.ForestMapGenerator).GetMethod("Spec", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
        var tools = asm.GetType("RiskOfMagic.Editor.MapTools");
        var path = tools.GetMethod("CreateMapScene", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new[] { spec });
        return (string)path;
    }
}

public static class ForestView
{
    public static string Look(float px, float py, float pz, float pitch, float yaw, float size)
    {
        var view = UnityEditor.SceneView.lastActiveSceneView;
        if (view == null) return "no scene view";
        view.orthographic = false;
        view.sceneViewState.showFog = false;
        UnityEditor.Tools.visibleLayers = ~(1 << 5);
        view.LookAtDirect(new UnityEngine.Vector3(px, py, pz), UnityEngine.Quaternion.Euler(pitch, yaw, 0f), size);
        view.Repaint();
        return "ok";
    }
}

public static class ForestShot
{
    public static string Prep()
    {
        var view = UnityEditor.SceneView.lastActiveSceneView;
        view.sceneViewState.showFog = false;
        view.sceneViewState.showImageEffects = false;
        foreach (var go in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
            if (go.name.StartsWith("HUD") || go.name == "PostProcess")
                UnityEditor.SceneVisibilityManager.instance.Hide(go, true);
        return "ok";
    }

    public static string Top(float size)
    {
        var view = UnityEditor.SceneView.lastActiveSceneView;
        view.LookAtDirect(new UnityEngine.Vector3(0, 10, 0), UnityEngine.Quaternion.Euler(90f, 0f, 0f), size); view.orthographic = true;
        view.Repaint();
        return "ok";
    }

    public static string Persp(float px, float py, float pz, float pitch, float yaw, float size)
    {
        var view = UnityEditor.SceneView.lastActiveSceneView;
        view.LookAtDirect(new UnityEngine.Vector3(px, py, pz), UnityEngine.Quaternion.Euler(pitch, yaw, 0f), size); view.orthographic = false;
        view.Repaint();
        return "ok";
    }

    public static string Info()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var name in new[] { "Forest", "GroundCover", "Backdrop", "Grotto", "PlateauCliff", "Spire", "Camp", "MushroomGlade", "Ravine" })
        {
            var go = UnityEngine.GameObject.Find("Level/" + name);
            if (go == null) { sb.Append(name + ": missing; "); continue; }
            var r = go.GetComponentsInChildren<UnityEngine.Renderer>();
            var b = r.Length > 0 ? r[0].bounds : new UnityEngine.Bounds();
            foreach (var x in r) b.Encapsulate(x.bounds);
            sb.Append($"{name}: {go.transform.childCount} children, bounds {b.min:F0}..{b.max:F0}; ");
        }
        return sb.ToString();
    }
}

public static class ForestCam
{
    public static string Shot(float px, float py, float pz, float pitch, float yaw, float fov, string path, bool fog)
    {
        var go = new UnityEngine.GameObject("TempShotCam");
        go.hideFlags = UnityEngine.HideFlags.HideAndDontSave;
        var cam = go.AddComponent<UnityEngine.Camera>();
        cam.transform.SetPositionAndRotation(new UnityEngine.Vector3(px, py, pz), UnityEngine.Quaternion.Euler(pitch, yaw, 0f));
        cam.fieldOfView = fov;
        cam.farClipPlane = 2000f;
        cam.cullingMask = ~(1 << 5);
        bool oldFog = UnityEngine.RenderSettings.fog;
        UnityEngine.RenderSettings.fog = fog;
        var rt = new UnityEngine.RenderTexture(1280, 720, 24);
        cam.targetTexture = rt;
        cam.Render();
        UnityEngine.RenderTexture.active = rt;
        var tex = new UnityEngine.Texture2D(1280, 720, UnityEngine.TextureFormat.RGB24, false);
        tex.ReadPixels(new UnityEngine.Rect(0, 0, 1280, 720), 0, 0);
        tex.Apply();
        UnityEngine.RenderTexture.active = null;
        System.IO.File.WriteAllBytes(path, UnityEngine.ImageConversion.EncodeToPNG(tex));
        UnityEngine.RenderSettings.fog = oldFog;
        cam.targetTexture = null;
        UnityEngine.Object.DestroyImmediate(go);
        UnityEngine.Object.DestroyImmediate(rt);
        UnityEngine.Object.DestroyImmediate(tex);
        return path;
    }
}
