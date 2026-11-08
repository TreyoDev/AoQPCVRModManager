// Mod Manager v2 test fixture (WP8): a BepInEx 5 preloader patcher that patches nothing and logs one line.
using System.Collections.Generic;
using BepInEx.Logging;
using Mono.Cecil;

namespace MMFixturePatcher
{
    public static class Patcher
    {
        public static IEnumerable<string> TargetDLLs { get; } = new string[0];

        public static void Initialize()
        {
            Logger.CreateLogSource("MMFixturePatcher").LogInfo("MMFixturePatcher " + BuildInfo.Version + " initialized");
        }

        public static void Patch(AssemblyDefinition assembly) { }
    }
}
