using System;
using System.Globalization;
using System.Text.RegularExpressions;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.GameMessages;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// What the server says of one craft, from the use of the tool until it is known what came of it.<para />
    /// Only its wording tells whether a craft came off. In the retail captures the line for a recipe comes right before the answer to the use, and
    /// the one for a tinker right after it. Either way the answer waits until the player has said yes to the chance.
    /// ACE answers the use when it asks, and sends only the line when the craft is done.
    /// </summary>
    internal sealed class CraftAttempt
    {
        // "You determine that you have a 38 percent chance to succeed. 5 percent is due to your augmentation."
        private static readonly Regex chanceAsked = new Regex(@"^You determine that you have an? (-?\d+) percent chance to succeed\b", RegexOptions.CultureInvariant);

        // "Bob successfully applies the Steel Salvage (100) (workmanship 7.00) to the Iron Helm.", which everybody nearby hears.
        private static readonly Regex tinkered = new Regex(@" (successfully applies|fails to apply) the .* \(workmanship ", RegexOptions.CultureInvariant);

        // "You fail to apply the Tusker Spit. Your brew is utterly ruined.", and what ACE says without an error.
        private static readonly Regex failure = new Regex(@"\b(fail(s|ed|ure)?|ruin(s|ed)?|unsuccessful(ly)?|cannot|can't|not trained)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private readonly string characterName;
        private readonly int leastChance;

        private bool isAnswered;

        // The first error the server reported before it said what came of it, and the one in its answer.
        private WeenieError reported;
        private WeenieError answered;

        // The last line that may be about a recipe, or about anything else.
        private string lastSaid;

        /// <param name="leastChance">The chance in percent from which the question is answered yes.</param>
        public CraftAttempt(string characterName, int leastChance)
        {
            this.characterName = characterName;
            this.leastChance = leastChance;
        }

        /// <summary>
        /// The chance in percent that the server gave, once it has asked.
        /// </summary>
        public int? Chance { get; private set; }

        /// <summary>
        /// How the server's question was answered, or null while there was none.
        /// </summary>
        public bool? IsAccepted { get; private set; }

        /// <summary>
        /// What the server said came of it, or null.
        /// </summary>
        public string Text { get; private set; }

        /// <summary>
        /// Whether it is known what came of it.
        /// </summary>
        public bool IsOver => isAnswered && (reported != WeenieError.None || answered != WeenieError.None || Text != null && IsAccepted != false);

        /// <summary>
        /// Takes one of the server's messages. Returns whether it is the question about this craft, which has to be answered with <see
        /// cref="IsAccepted"/>.
        /// </summary>
        public bool Process(ArrivedMessage message)
        {
            if (message.TryRead(out GameMessageServerMessage said))
            {
                Hear(said.Type, said.Text ?? "");
            }
            else if (message.TryReadEvent(out GameEventWeenieError problem))
            {
                // One that comes after the line is about something else.
                if (reported == WeenieError.None && Text == null)
                    reported = problem.Error;
            }
            else if (message.TryReadEvent(out GameEventUseDone done))
            {
                // ACE may refuse a craft that it has already answered for, when the player says yes to it.
                if (isAnswered && answered == WeenieError.None)
                    answered = done.Error;
            }
            else if (IsAccepted == null && message.TryReadEvent(out GameEventCharacterConfirmationRequest request) && request.Type == ConfirmationType.CraftInteraction)
            {
                Chance = ReadChance(request.Text);
                IsAccepted = Chance >= leastChance;
                lastSaid = null;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Takes the answer to the use.
        /// </summary>
        public void Answer(WeenieError error)
        {
            isAnswered = true;
            answered = error;

            if (IsAccepted != false)
                Text ??= lastSaid;
        }

        public CraftResult GetResult()
        {
            if (IsAccepted == false)
                return new CraftResult(UseResult.Refused(Chance != null ? $"The chance is only {Chance} percent" : "The server didn't say the chance"), Chance, null);

            if (Text != null)
                return new CraftResult(answered != WeenieError.None || failure.IsMatch(Text) ? UseResult.Refused(Text) : UseResult.Done, Chance, Text);

            // The one reported first says more: YouAreTooEncumbered, and then an answer with CraftGeneralErrorUiMsg.
            var error = reported != WeenieError.None ? reported : answered;

            return new CraftResult(error != WeenieError.None ? new UseResult(true, error, null) : UseResult.Refused("The server didn't say what came of it"), Chance, null);
        }

        /// <summary>
        /// The chance in percent that a question gives, or null when it has none.
        /// </summary>
        internal static int? ReadChance(string question)
        {
            var match = chanceAsked.Match(question ?? "");

            return match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var chance) ? chance : null;
        }

        private void Hear(ChatMessageType type, string text)
        {
            // Retail says what came of a recipe as it says most things. ACE has a type for it.
            if (type == ChatMessageType.Broadcast)
            {
                if (!isAnswered)
                    lastSaid = text;

                return;
            }

            if (type != ChatMessageType.Craft)
                return;

            // Another character's, or the chance once more, with its decimals, which ACE says when it is set to.
            if (tinkered.IsMatch(text) && !text.StartsWith(characterName + " ", StringComparison.Ordinal) || text.Contains(" percent chance of using ", StringComparison.Ordinal))
                return;

            // ACE has a line each for what is used up and for what is made.
            Text = Text == null ? text : $"{Text} {text}";
        }
    }
}
