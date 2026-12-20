using System;

namespace Mag_ACClient.Mods
{
    /// <summary>
    /// Entry-point contract implemented by client Harmony mods loaded by <see cref="ModManager"/>.
    /// </summary>
    public interface IHarmonyMod : IDisposable
    {
        void Initialize();
    }
}
