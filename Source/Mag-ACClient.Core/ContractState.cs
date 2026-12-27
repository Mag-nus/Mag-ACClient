using System;
using System.Globalization;

using ACE.DatLoader.Entity;
using ACE.Networking.Common.Messages;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// One of the character's contracts, and how it stands now.
    /// </summary>
    /// <param name="Contract">What the dat file says of it: its name, who gives it and where. Null without the dat files.</param>
    /// <param name="Stage">How it stands. One that is done and can be taken again is available.</param>
    /// <param name="Count">How far it is, for one that is counted, and otherwise 0.</param>
    /// <param name="EndsIn">How long there is left to do it, or null for one without a limit.</param>
    /// <param name="RepeatsIn">How long until it can be done again, or null when that is no longer or not yet the question.</param>
    public readonly record struct ContractState(uint Id, Contract Contract, ContractStage Stage, uint Count, TimeSpan? EndsIn, TimeSpan? RepeatsIn)
    {
        /// <summary>
        /// The count as the retail client words it, such as "7/20 Tuskers", or null for a contract that isn't counted.
        /// retail: gmContractsUI::FillProgressString
        /// </summary>
        public string Progress => Stage == ContractStage.ProgressCounter ? FormatProgress(Contract?.DescriptionProgress, Count) : null;

        /// <summary>
        /// The dat file's text for a counted contract with the count in it, or null without a text.
        /// </summary>
        public static string FormatProgress(string description, uint count)
        {
            return string.IsNullOrEmpty(description) ? null : description.Replace("%d", count.ToString(CultureInfo.InvariantCulture));
        }
    }
}
