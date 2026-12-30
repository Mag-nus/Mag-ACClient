namespace Mag_ACClient.UI
{
    internal readonly record struct DropdownEntry(string Label, string SecondaryLabel, int Tag, bool Selected, bool Disabled = false, bool Separator = false, uint State = 0);
}
