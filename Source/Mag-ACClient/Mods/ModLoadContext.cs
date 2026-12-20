using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

namespace Mag_ACClient.Mods
{
    /// <summary>
    /// Collectible load context for a single client mod. Shares host assemblies from <see cref="AssemblyLoadContext.Default"/>
    /// so <see cref="IHarmonyMod"/> and Harmony patches preserve type identity, while loading mod-local assemblies from memory to avoid Windows file locks during hot reload.
    /// </summary>
    internal sealed class ModLoadContext : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver resolver;

        public ModLoadContext(string name, string mainAssemblyPath)
            : base(name, isCollectible: true)
        {
            resolver = new AssemblyDependencyResolver(mainAssemblyPath);
        }

        public Assembly LoadAssemblyFromMemory(string assemblyPath)
        {
            var dllBytes = File.ReadAllBytes(assemblyPath);
            using var dllStream = new MemoryStream(dllBytes);
            var pdbPath = Path.ChangeExtension(assemblyPath, ".pdb");
            if (File.Exists(pdbPath))
            {
                var pdbBytes = File.ReadAllBytes(pdbPath);
                using var pdbStream = new MemoryStream(pdbBytes);
                return LoadFromStream(dllStream, pdbStream);
            }
            return LoadFromStream(dllStream);
        }

        protected override Assembly Load(AssemblyName assemblyName)
        {
            var simpleName = assemblyName.Name;
            if (!string.IsNullOrEmpty(simpleName) && IsSharedHostAssembly(simpleName))
                return null;

            var path = resolver.ResolveAssemblyToPath(assemblyName);
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                return LoadAssemblyFromMemory(path);

            return null;
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            var path = resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
                return LoadUnmanagedDllFromPath(path);

            return IntPtr.Zero;
        }

        private static bool IsSharedHostAssembly(string simpleName)
        {
            foreach (var loaded in Default.Assemblies)
                if (string.Equals(loaded.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase))
                    return true;

            return simpleName.Equals("0Harmony", StringComparison.OrdinalIgnoreCase)
                || simpleName.Equals("Mag-ACClient", StringComparison.OrdinalIgnoreCase)
                || simpleName.StartsWith("Mag-ACClient.", StringComparison.OrdinalIgnoreCase)
                || simpleName.StartsWith("ACE.", StringComparison.OrdinalIgnoreCase)
                || simpleName.StartsWith("Silk.NET.", StringComparison.OrdinalIgnoreCase);
        }
    }
}
