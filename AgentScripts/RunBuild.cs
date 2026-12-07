public static class RunBuild
{
    public static string Prototype() { RiskOfMagic.Editor.PrototypeSceneBuilder.Build(); return "ok"; }
    public static string Necropolis()
    {
        var spec = typeof(RiskOfMagic.Editor.MapTools).Assembly.GetType("RiskOfMagic.Editor.NecropolisMapGenerator")
            .GetMethod("Spec", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).Invoke(null, null);
        var create = typeof(RiskOfMagic.Editor.MapTools).GetMethod("CreateMapScene", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic);
        return (string)create.Invoke(null, new[] { spec });
    }
}
