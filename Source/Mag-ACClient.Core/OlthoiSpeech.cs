using System;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Olthoi and human players don't understand each other: what one says reaches the other as a random action.
    /// </summary>
    // retail: ClientCommunicationSystem::Handle_Communication__HearSpeech, GetRandomOlthoiText and GetRandomHumanText
    public static class OlthoiSpeech
    {
        // The server ends an Olthoi player's name in speech with one of these, the first for one everyone understands.
        private const char UnderstoodMarker = '^';
        private const char OlthoiMarker = '&';

        private static readonly string[] OlthoiActions =
        {
            "glares menacingly.",
            "clicks its pincers together in anticipation of destruction.",
            "screeches in a horrible fashion.",
            "lets out a maddening series of clicks and hisses.",
            "surveys the area as acid drips from its mandibles.",
            "hisses some kind of threat.",
            "calls out searching for other Olthoi.",
            "cries out to indicate to its kin that prey is near.",
            "casts about looking for victims.",
            "prepares to hunt enemies of the queen."
        };

        private static readonly string[] HumanActions =
        {
            "cowers in fear.",
            "calls out for help and prepares to fight you.",
            "seems startled to see Olthoi.",
            "cries out to warn others that Olthoi are present.",
            "surveys the area with weapons at the ready.",
            "regards you warily.",
            "lets out a battle cry as a challenge.",
            "goes into a defensive posture at the sight of you.",
            "seems to be looking for an escape route.",
            "gestures a challenge to you."
        };

        /// <summary>
        /// Takes the marker off the speaker's name, and gives the line to show in place of the words if the listener can't understand them.
        /// </summary>
        /// <param name="listenerUnderstandsAll">The listener's NoOlthoiTalk property.</param>
        public static string Garble(ref string name, bool listenerIsOlthoi, bool listenerUnderstandsAll)
        {
            var understood = false;
            var speakerIsOlthoi = false;
            if (name.EndsWith(UnderstoodMarker))
            {
                name = name.TrimEnd(UnderstoodMarker);
                understood = true;
            }
            else if (name.EndsWith(OlthoiMarker))
            {
                name = name.TrimEnd(OlthoiMarker);
                speakerIsOlthoi = true;
            }

            if (understood || listenerUnderstandsAll || speakerIsOlthoi == listenerIsOlthoi)
                return null;

            var actions = speakerIsOlthoi ? OlthoiActions : HumanActions;
            return $"{name} {actions[Random.Shared.Next(actions.Length)]}";
        }
    }
}
