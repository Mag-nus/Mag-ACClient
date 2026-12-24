using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Something a vendor has for sale.
    /// </summary>
    /// <param name="Object">What it is, as the vendor describes it. <see cref="GameClient.Objects"/> doesn't have it.</param>
    /// <param name="Cost">What one of it costs, in what the vendor is paid with.</param>
    /// <param name="Amount">How many the vendor has, or null for a supply without end.</param>
    public readonly record struct ShopItem(KnownObject Object, long Cost, int? Amount);
}
