using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

using Lua;
using Lua.Standard;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using ACE.Networking.Client;
using ACE.Networking.Client.Messages;
using ACE.Networking.Common.GameAction;
using ACE.Networking.Common.GameEvent;
using ACE.Networking.Common.GameMessages;

namespace Mag_ACClient.Core.Scripting
{
    /// <summary>
    /// One Lua script, run for one character that is in the world.
    /// The script's code runs in order, from the top.
    /// A call that has to wait, such as sleep, pauses the script and holds no thread while it does.
    /// What the script asked to be told of, with on, reaches it while it waits and after it has reached its end.
    /// Only one piece of the script's code ever runs at a time.
    /// </summary>
    public sealed class Script : IAsyncDisposable
    {
        public const string ChatEvent = "chat";
        public const string ConfirmationEvent = "confirmation";
        public const string DeathEvent = "death";
        public const string TradeEvent = "trade";

        internal static readonly string[] EventNames = { ChatEvent, ConfirmationEvent, DeathEvent, TradeEvent };

        // Events the script hasn't got to yet. Past this many the oldest is dropped: a script that never waits can't keep up with the server.
        private const int MaxPendingEvents = 1000;

        // What a timer's turn is called among the events. It isn't an event a script can ask for by name.
        private const string TimerEvent = "timer";

        /// <summary>
        /// The least time between two things a script sends the server, until the script sets its own.
        /// </summary>
        public static readonly TimeSpan DefaultCommandDelay = TimeSpan.FromSeconds(0.1);

        private const string LibraryPrefix = "Lua-CSharp: ";

        private readonly GameClient client;
        private readonly ILogger logger;
        private readonly TimeProvider timeProvider;
        private readonly CancellationTokenSource stop = new CancellationTokenSource();

        // Held by whichever piece of the script's code is running, and let go while that code waits.
        private readonly SemaphoreSlim turn = new SemaphoreSlim(1, 1);

        private readonly Channel<PendingEvent> events;
        private readonly Lock sync = new Lock();
        private readonly Dictionary<string, LuaFunction> handlers = new Dictionary<string, LuaFunction>();
        private readonly List<Waiter> waiters = new List<Waiter>();

        private readonly long startTimestamp;

        private LuaState state;
        private Task running = Task.CompletedTask;
        private ScriptStatus status;
        private string error;
        private bool mainReturned;
        private bool hasLoggedOut;
        private int dropped;
        private int timers;

        // Changed only by the script's own code, which runs one piece at a time.
        private TimeSpan commandDelay = DefaultCommandDelay;
        private TimeSpan? lastCommand;

        /// <param name="client">The client of the character the script is for.</param>
        /// <param name="path">The script's file. It is read when the script is started.</param>
        /// <param name="logger">Where what the script prints goes, and word of how it ended.</param>
        public Script(GameClient client, string path, ILogger logger = null, TimeProvider timeProvider = null)
        {
            this.client = client;
            this.logger = logger ?? NullLogger.Instance;
            this.timeProvider = timeProvider ?? TimeProvider.System;
            startTimestamp = this.timeProvider.GetTimestamp();
            Path = path;

            events = Channel.CreateBounded<PendingEvent>(new BoundedChannelOptions(MaxPendingEvents)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
            }, OnDropped);
        }

        public string Path { get; }

        /// <summary>
        /// The file's name without its folder, which is how the script's errors name it.
        /// </summary>
        public string Name => System.IO.Path.GetFileName(Path);

        public ScriptStatus Status
        {
            get
            {
                lock (sync)
                    return status;
            }
        }

        /// <summary>
        /// Why the script failed, with the line it failed on if it got as far as running, or null.
        /// </summary>
        public string Error
        {
            get
            {
                lock (sync)
                    return error;
            }
        }

        /// <summary>
        /// Whether the script ended by asking for its character to leave the world.
        /// Whoever runs the script does the leaving.
        /// </summary>
        public bool HasLoggedOut
        {
            get
            {
                lock (sync)
                    return hasLoggedOut;
            }
        }

        /// <summary>
        /// Done when the script is over, however it ended. It never fails.
        /// </summary>
        public Task Completion => running;

        /// <summary>
        /// Given each of the server's questions that the script took and then left unanswered, by its handler returning nothing.
        /// Whoever runs the script sets it, to do what it does with a question when no script takes it.
        /// It may be called on any thread.
        /// Until it is set, such a question is answered no.
        /// </summary>
        public Action<ConfirmationRequest> QuestionLeft { get; set; }

        /// <summary>
        /// Reads the file and starts running it.
        /// </summary>
        public void Start()
        {
            lock (sync)
            {
                if (status != ScriptStatus.NotStarted)
                    throw new InvalidOperationException("A script is started once.");

                status = ScriptStatus.Running;
            }

            running = Task.Run(RunAsync);
        }

        /// <summary>
        /// Stops the script wherever it is. <see cref="Completion"/> says when it has stopped.
        /// </summary>
        public void Stop()
        {
            lock (sync)
            {
                if (status == ScriptStatus.NotStarted)
                    status = ScriptStatus.Stopped;
            }

            End(ScriptStatus.Stopped, null);
        }

        public async ValueTask DisposeAsync()
        {
            Stop();
            await running.ConfigureAwait(false);
        }

        /// <summary>
        /// Gives the script one of the server's messages, for the events it has asked to be told of.
        /// Returns whether the message is a question from the server that the script has taken, so that nobody else should answer it.
        /// A question the script takes and then leaves goes to <see cref="QuestionLeft"/>.
        /// </summary>
        public bool OnMessage(InboundMessage message)
        {
            bool hearsChat;
            bool answers;
            bool hearsQuestions;
            bool hearsDeath;
            bool hearsTrade;

            lock (sync)
            {
                if (status != ScriptStatus.Running)
                    return false;

                hearsChat = Listens(ChatEvent);
                answers = handlers.ContainsKey(ConfirmationEvent);
                hearsQuestions = answers || Listens(ConfirmationEvent);
                hearsDeath = Listens(DeathEvent);
                hearsTrade = Listens(TradeEvent);
            }

            if (hearsChat && ChatMessage.TryRead(message, out var chat))
            {
                events.Writer.TryWrite(new PendingEvent(ChatEvent, ScriptValues.FromChat(chat), null, null, default));
                return false;
            }

            // The opcode, the character, the event's number, then which event it is.
            var data = message.Data.Span;
            if (message.Opcode != (uint)GameMessageOpcode.GameEvent || data.Length < 16)
                return false;

            var type = (GameEventType)BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(12));

            if (type == GameEventType.VictimNotification)
            {
                if (hearsDeath && VictimNotification.TryParse(data, out var death))
                    events.Writer.TryWrite(new PendingEvent(DeathEvent, ScriptValues.FromDeath(death), null, null, default));

                return false;
            }

            if (TradeUpdate.IsTradeUpdate(type))
            {
                if (hearsTrade && TradeUpdate.TryParse(data, out var trade))
                    events.Writer.TryWrite(new PendingEvent(TradeEvent, ScriptValues.FromTrade(trade, client.Objects), null, null, default));

                return false;
            }

            if (!hearsQuestions || type != GameEventType.CharacterConfirmationRequest || !ConfirmationRequest.TryParse(data, out var request))
                return false;

            events.Writer.TryWrite(new PendingEvent(ConfirmationEvent, ScriptValues.FromConfirmation(request), null,
                answers ? results => Answer(request, results) : null, default));

            return answers;
        }

        // ---------------------------------------------------------------- for the script's functions

        internal CancellationToken StopToken => stop.Token;

        /// <summary>
        /// How long the script has been going.
        /// </summary>
        internal TimeSpan Elapsed => timeProvider.GetElapsedTime(startTimestamp);

        /// <summary>
        /// The least time between two things the script sends the server.
        /// </summary>
        internal TimeSpan CommandDelay
        {
            get => commandDelay;
            set => commandDelay = value;
        }

        /// <summary>
        /// Waits until the script may send the server its next command: no sooner than the command delay after the last one.
        /// Each caller takes the next turn, so two pieces of the script that send at once still go out a delay apart.
        /// </summary>
        internal async ValueTask PaceAsync()
        {
            var now = Elapsed;
            var turnAt = lastCommand is TimeSpan last && last + commandDelay > now ? last + commandDelay : now;
            lastCommand = turnAt;

            if (turnAt > now)
            {
                await WaitOutOfTurnAsync(async token =>
                {
                    await Task.Delay(turnAt - now, timeProvider, token).ConfigureAwait(false);
                    return true;
                }).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Calls a function of the script's again and again, each time the period after its last call ended, and returns what stops that.
        /// The calls take their turn with the script's event handlers.
        /// </summary>
        internal Action StartTimer(TimeSpan period, LuaFunction function)
        {
            var cancel = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);

            lock (sync)
                timers++;

            _ = RunTimerAsync(period, function, cancel);

            return () =>
            {
                try
                {
                    cancel.Cancel();
                }
                catch (ObjectDisposedException)
                {
                    // It had already stopped.
                }
            };
        }

        /// <summary>
        /// Waits for something on the script's behalf, letting other pieces of the script run meanwhile.
        /// </summary>
        internal async ValueTask<T> WaitOutOfTurnAsync<T>(Func<CancellationToken, Task<T>> wait)
        {
            turn.Release();

            try
            {
                return await wait(stop.Token).ConfigureAwait(false);
            }
            finally
            {
                // Whatever came of the wait, the script's code goes on, if only to unwind, and it does that in its turn.
                await turn.WaitAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Sets, or with null takes away, what the script does about an event.
        /// </summary>
        internal void SetHandler(string eventName, LuaFunction handler)
        {
            lock (sync)
            {
                if (handler == null)
                    handlers.Remove(eventName);
                else
                    handlers[eventName] = handler;
            }
        }

        /// <summary>
        /// Waits for the next event of a kind, and returns what it carries, or null when the time is up first.
        /// </summary>
        internal async ValueTask<LuaTable> WaitForEventAsync(string eventName, TimeSpan? timeout)
        {
            var waiter = new Waiter(eventName);

            lock (sync)
                waiters.Add(waiter);

            try
            {
                return await WaitOutOfTurnAsync(token => timeout is TimeSpan limit
                    ? waiter.Arrived.Task.WaitAsync(limit, timeProvider, token)
                    : waiter.Arrived.Task.WaitAsync(token)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return null;
            }
            finally
            {
                lock (sync)
                    waiters.Remove(waiter);
            }
        }

        /// <summary>
        /// Ends the script because it asked for its character to leave the world. It doesn't return.
        /// </summary>
        internal void LogOut()
        {
            lock (sync)
                hasLoggedOut = status == ScriptStatus.Running;

            End(ScriptStatus.Finished, null);
            throw new OperationCanceledException(stop.Token);
        }

        // ---------------------------------------------------------------- running

        private async Task RunAsync()
        {
            var dispatching = Task.CompletedTask;

            try
            {
                var source = await File.ReadAllTextAsync(Path, stop.Token).ConfigureAwait(false);

                state = LuaState.Create();
                state.OpenBasicLibrary();
                state.OpenStringLibrary();
                state.OpenTableLibrary();
                state.OpenMathLibrary();
                state.OpenBitwiseLibrary();
                state.OpenCoroutineLibrary();
                new ScriptLibrary(this, client, logger, timeProvider).Register(state);

                logger.LogInformation("Script {Script} started", Name);
                dispatching = DispatchAsync();

                await turn.WaitAsync(stop.Token).ConfigureAwait(false);

                try
                {
                    await state.DoStringAsync(source, "@" + Name, stop.Token).ConfigureAwait(false);
                }
                finally
                {
                    turn.Release();
                }

                lock (sync)
                    mainReturned = true;

                EndIfIdle();

                // What is left is the events it asked to be told of, until it is stopped.
                await Task.Delay(Timeout.InfiniteTimeSpan, stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                End(ScriptStatus.Failed, Describe(e));
            }

            // However the running ended, by now something has said how; if nothing has, it was stopped.
            End(ScriptStatus.Stopped, null);
            await dispatching.ConfigureAwait(false);
            state?.Dispose();

            switch (Status)
            {
                case ScriptStatus.Failed:
                    logger.LogError("Script {Script} failed: {Error}", Name, Error);
                    break;

                case ScriptStatus.Finished:
                    logger.LogInformation("Script {Script} finished", Name);
                    break;

                default:
                    logger.LogInformation("Script {Script} stopped", Name);
                    break;
            }
        }

        /// <summary>
        /// Hands each event to whoever in the script is waiting for it, and then to the script's handler, one event at a time and in order.
        /// </summary>
        private async Task DispatchAsync()
        {
            try
            {
                await foreach (var pending in events.Reader.ReadAllAsync(stop.Token).ConfigureAwait(false))
                {
                    // A timer's turn names its function; an event's is whatever the script has set for it by now.
                    var handler = pending.Function;

                    if (handler == null)
                    {
                        lock (sync)
                        {
                            foreach (var waiter in waiters)
                            {
                                if (waiter.EventName == pending.Name)
                                    waiter.Arrived.TrySetResult(pending.Arguments);
                            }

                            handlers.TryGetValue(pending.Name, out handler);
                        }
                    }

                    if (handler == null || pending.Withdrawn.IsCancellationRequested)
                    {
                        pending.Answered?.Invoke(null);
                        continue;
                    }

                    LuaValue[] results;
                    await turn.WaitAsync(stop.Token).ConfigureAwait(false);

                    try
                    {
                        // A handler has a thread of its own, since the script's main part may be in the middle of a wait.
                        var arguments = pending.Arguments == null ? Array.Empty<LuaValue>() : new LuaValue[] { pending.Arguments };

                        using (var thread = state.CreateThread())
                            results = await thread.CallAsync(handler, arguments, stop.Token).ConfigureAwait(false);
                    }
                    finally
                    {
                        turn.Release();
                    }

                    pending.Answered?.Invoke(results);
                    EndIfIdle();
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception e)
            {
                End(ScriptStatus.Failed, Describe(e));
            }
        }

        private async Task RunTimerAsync(TimeSpan period, LuaFunction function, CancellationTokenSource cancel)
        {
            try
            {
                while (true)
                {
                    await Task.Delay(period, timeProvider, cancel.Token).ConfigureAwait(false);

                    // The next wait starts when this call is over, so a slow function's calls don't pile up behind it.
                    var called = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    events.Writer.TryWrite(new PendingEvent(TimerEvent, null, function, _ => called.TrySetResult(), cancel.Token));
                    await called.Task.WaitAsync(cancel.Token).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }
            finally
            {
                lock (sync)
                    timers--;

                cancel.Dispose();
                EndIfIdle();
            }
        }

        /// <summary>
        /// Sends the script's answer to one of the server's questions: yes if its handler returned something true, and no if something false.
        /// A handler that returned nothing, or wasn't called, has left the question to whoever runs the script.
        /// </summary>
        private void Answer(ConfirmationRequest request, LuaValue[] results)
        {
            var left = results == null || results.Length == 0 || results[0].Type == LuaValueType.Nil;

            if (left && QuestionLeft is Action<ConfirmationRequest> hand)
            {
                hand(request);
                return;
            }

            var accepted = !left && results[0].ToBoolean();

            if (client.Session.State != ClientSessionState.InWorld)
                return;

            client.Session.SendGameAction(GameActionType.ConfirmationResponse, ConfirmationMessages.Response(request.Type, request.ContextId, accepted));
            logger.LogInformation("Script {Script} answered {Answer} to the server's question ({Type}): {Text}", Name, accepted ? "yes" : "no", request.Type, request.Text);
        }

        private void OnDropped(PendingEvent pending)
        {
            pending.Answered?.Invoke(null);

            if (Interlocked.Increment(ref dropped) == 1)
                logger.LogWarning("Script {Script} isn't keeping up with its events, and the oldest are being dropped", Name);
        }

        private bool Listens(string eventName)
        {
            if (handlers.ContainsKey(eventName))
                return true;

            foreach (var waiter in waiters)
            {
                if (waiter.EventName == eventName)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Ends the script if its main part has returned and it left nothing to wait for.
        /// </summary>
        private void EndIfIdle()
        {
            bool idle;

            lock (sync)
                idle = mainReturned && handlers.Count == 0 && timers == 0;

            if (idle)
                End(ScriptStatus.Finished, null);
        }

        /// <summary>
        /// Says how the script ended, unless something already has, and stops whatever of it is still going.
        /// </summary>
        private void End(ScriptStatus ended, string why)
        {
            lock (sync)
            {
                if (status != ScriptStatus.Running)
                    return;

                status = ended;
                error = why;
            }

            stop.Cancel();
        }

        private string Describe(Exception e)
        {
            switch (e)
            {
                case LuaRuntimeException:
                case LuaCompileException:
                    return e.Message.StartsWith(LibraryPrefix, StringComparison.Ordinal) ? e.Message.Substring(LibraryPrefix.Length) : e.Message;

                case IOException:
                case UnauthorizedAccessException:
                    return $"The file couldn't be read: {e.Message}";

                default:
                    return $"{e.GetType().Name}: {e.Message}";
            }
        }

        /// <param name="Function">What to call, for a timer's turn, or null for an event: the script's handler for it is called.</param>
        /// <param name="Answered">Told what the call returned, or null if nothing was called.</param>
        /// <param name="Withdrawn">Cancelled when the call is no longer wanted.</param>
        private readonly record struct PendingEvent(string Name, LuaTable Arguments, LuaFunction Function, Action<LuaValue[]> Answered, CancellationToken Withdrawn);

        private sealed class Waiter
        {
            public Waiter(string eventName)
            {
                EventName = eventName;
            }

            public string EventName { get; }

            public TaskCompletionSource<LuaTable> Arrived { get; } = new TaskCompletionSource<LuaTable>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
