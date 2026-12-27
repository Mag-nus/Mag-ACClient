using System;
using System.Threading;
using System.Threading.Tasks;

using ACE.Entity.Enum;
using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Uses one thing on another to make or change something: arrowheads on shafts, or a bag of salvage on a weapon.<para />
    /// It is a use like any other (<see cref="ItemUse"/>). When it may fail, the server first asks whether to go on, and says the chance. The
    /// question is answered here, by the chance that was asked for.
    /// The server asks only with the character's option for it on, and otherwise crafts at once.
    /// retail: gmGamePlayUI::RecvNotice_CraftInteraction_ConfirmationRequest, gmGamePlayUI::CloseGameplayConfirmationDialog
    /// </summary>
    public sealed class Crafting
    {
        // How much later than its answer to the use the server may still say something, when it isn't the craft itself that is being waited for.
        private static readonly TimeSpan afterAnswer = TimeSpan.FromSeconds(2);

        // What is used up, changed or made follows what the server says of it, within 0.07 s in the retail captures.
        private static readonly TimeSpan afterOutcome = TimeSpan.FromSeconds(0.2);

        // A player takes longer to say yes, and ACE often refuses one that comes at once: it still has the character down as busy when it asks.
        private static readonly TimeSpan beforeYes = TimeSpan.FromSeconds(0.5);

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly CharacterState character;
        private readonly ItemUse itemUse;
        private readonly TimeProvider timeProvider;
        private readonly Lock gate = new Lock();

        // The server asks about one craft at a time.
        private readonly SemaphoreSlim turn = new SemaphoreSlim(1);

        private CraftAttempt attempt;
        private TaskCompletionSource over;

        internal Crafting(ClientSession session, ObjectTable objects, CharacterState character, ItemUse itemUse, TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            this.character = character;
            this.itemUse = itemUse;
            this.timeProvider = timeProvider;
        }

        /// <summary>
        /// Uses one thing on another, says yes to the server's question when the chance is good enough and no otherwise, and waits until it is known
        /// what came of it.
        /// </summary>
        /// <param name="leastChance">The chance in percent that it has to have. With 0 any will do, and the server doesn't have to say it.</param>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        public async Task<CraftResult> CraftAsync(uint toolId, uint targetId, int leastChance = 100, CancellationToken cancellationToken = default)
        {
            if (leastChance > 0 && !character.HasOption(CharacterOptions1.UseCraftSuccessDialog))
            {
                return new CraftResult(UseResult.Declined("The server doesn't say the chance, because the character's option "
                    + $"{nameof(CharacterOptions1.UseCraftSuccessDialog)} is off"), null, null);
            }

            await turn.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                var current = new CraftAttempt(objects.TryGet(session.CharacterId, out var self) ? self.Name : "", leastChance);
                var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                lock (gate)
                {
                    attempt = current;
                    over = ended;
                }

                var answer = await itemUse.UseAsync(toolId, targetId, cancellationToken).ConfigureAwait(false);
                if (!answer.Sent)
                    return new CraftResult(answer, null, null);

                bool isUnderWay;

                lock (gate)
                {
                    current.Answer(answer.Error);
                    isUnderWay = current.IsAccepted == true;

                    if (current.IsOver)
                        ended.TrySetResult();
                }

                try
                {
                    await ended.Task.WaitAsync(isUnderWay ? Timeout.InfiniteTimeSpan : afterAnswer, timeProvider, cancellationToken).ConfigureAwait(false);
                    await Task.Delay(afterOutcome, timeProvider, cancellationToken).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    // The server has no more to say.
                }

                lock (gate)
                    return current.GetResult();
            }
            finally
            {
                lock (gate)
                {
                    attempt = null;
                    over = null;
                }

                turn.Release();
            }
        }

        /// <summary>
        /// Takes what the server says of a craft. Returns whether the message was its question, which nobody else is to answer.
        /// </summary>
        internal bool Process(ArrivedMessage message)
        {
            bool isAccepted;

            lock (gate)
            {
                if (attempt == null)
                    return false;

                var isQuestion = attempt.Process(message);
                isAccepted = attempt.IsAccepted == true;

                if (attempt.IsOver)
                    over.TrySetResult();

                if (!isQuestion)
                    return false;
            }

            if (message.TryReadEvent(out GameEventCharacterConfirmationRequest request))
                _ = AnswerAsync(request.Type, request.ContextId, isAccepted);

            return true;
        }

        /// <summary>
        /// Answers one of the server's questions. A yes to a craft takes a moment.
        /// </summary>
        internal async Task AnswerAsync(ConfirmationType type, uint contextId, bool isAccepted)
        {
            if (isAccepted && type == ConfirmationType.CraftInteraction)
                await Task.Delay(beforeYes, timeProvider).ConfigureAwait(false);

            if (session.State == ClientSessionState.InWorld)
                session.SendAction(new GameActionConfirmationResponse(type, contextId, isAccepted));
        }

        /// <summary>
        /// Forgets the craft that belongs to a world session that is over.
        /// </summary>
        internal void Reset()
        {
            lock (gate)
                over?.TrySetCanceled();
        }
    }
}
