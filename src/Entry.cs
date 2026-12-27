namespace HopperOptimization
{
    public sealed class Entry : IMod
    {
        public void Init(ModManifest manifest) { }
        public void OnEnable() { }
        public void OnDisable() => HopperLocations.Reset();
    }
}
