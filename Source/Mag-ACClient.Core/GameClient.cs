using System;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

using Microsoft.Extensions.Logging;

using ACE.Networking.Client;
using ACE.Networking.Client.Messages;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// A client in the game: a session with a server, and what the client knows of the world from it.
    /// It is the part the three clients share.<para />
    /// The session does what the protocol asks: logging in, entering the world, and what a client must send and when.
    /// This follows the session's messages and keeps the state of the world from them.
    /// </summary>
    public sealed class GameClient : IAsyncDisposable
    {
        private readonly TimeProvider timeProvider;
        private readonly long startTimestamp;
        private readonly Channel<InboundMessage> messages = Channel.CreateUnbounded<InboundMessage>(new UnboundedChannelOptions { SingleWriter = true });

        private Task pump = Task.CompletedTask;
        private int started;

        /// <param name="timeProvider">
        /// The clock, which tests replace.
        /// By default, the system's.
        /// </param>
        /// <param name="logger">
        /// Where the session and its connection log.
        /// By default, a logger from ACE's <c>LogManager</c>.
        /// </param>
        public GameClient(GameClientOptions options, TimeProvider timeProvider = null, ILogger logger = null)
        {
            ArgumentNullException.ThrowIfNull(options);

            this.timeProvider = timeProvider ?? TimeProvider.System;
            startTimestamp = this.timeProvider.GetTimestamp();

            Session = new ClientSession(options.Session, this.timeProvider, logger);
            Objects = new ObjectTable(options.ObjectTracking);
            Character = new CharacterState();
            Chat = new Chat(Session, Character, this.timeProvider);
        }

        /// <summary>
        /// The session with the server.
        /// Read the server's messages from <see cref="Messages"/> here, not from the session.
        /// </summary>
        public ClientSession Session { get; }

        /// <summary>
        /// The objects the server has told the client about in this world session.
        /// <see cref="GameClientOptions.ObjectTracking"/> sets how many of them are kept.
        /// </summary>
        public ObjectTable Objects { get; }

        /// <summary>
        /// The player's own character: its properties, attributes, vitals and skills, as they are now.
        /// </summary>
        public CharacterState Character { get; }

        /// <summary>
        /// What the character says, and the chat rooms it can say it in.
        /// </summary>
        public Chat Chat { get; }

        /// <summary>
        /// Every message from the server, in the order the session delivers them, each after the client's state has taken it in.
        /// It ends when the connection closes.
        /// Nothing limits how many can wait here, so keep reading.
        /// </summary>
        public ChannelReader<InboundMessage> Messages => messages.Reader;

        /// <summary>
        /// Connects, logs in, and returns the account's characters.
        /// </summary>
        public Task<CharacterList> LogInAsync(CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref started, 1) != 0)
                throw new InvalidOperationException("The client has already been started.");

            pump = PumpAsync();
            return Session.LogInAsync(cancellationToken);
        }

        /// <summary>
        /// Enters the world as one of the account's characters, and returns once the client has told the server it is in.
        /// </summary>
        public Task EnterWorldAsync(uint characterId, CancellationToken cancellationToken = default)
        {
            // What the server sends from here on is about a new world session.
            Objects.Reset(characterId);
            Character.Reset(characterId);
            Chat.Reset();
            return Session.EnterWorldAsync(characterId, cancellationToken);
        }

        /// <summary>
        /// Takes the character out of the world and returns the account's characters.
        /// The connection stays up, and the client can enter the world again, as the same character or another.
        /// </summary>
        public async Task<CharacterList> LeaveWorldAsync(CancellationToken cancellationToken = default)
        {
            var characters = await Session.LeaveWorldAsync(cancellationToken).ConfigureAwait(false);

            // What the client knew of the world was about that world session.
            Objects.Reset(0);
            Character.Reset(0);
            Chat.Reset();

            return characters;
        }

        /// <summary>
        /// Creates a character on the account, from character selection, and returns it.
        /// </summary>
        public Task<CharacterIdentity> CreateCharacterAsync(CharacterCreation creation, CancellationToken cancellationToken = default)
        {
            return Session.CreateCharacterAsync(creation, cancellationToken);
        }

        /// <summary>
        /// Marks one of the account's characters for deletion, from character selection, and returns the account's characters.
        /// </summary>
        public Task<CharacterList> DeleteCharacterAsync(uint characterId, CancellationToken cancellationToken = default)
        {
            return Session.DeleteCharacterAsync(characterId, cancellationToken);
        }

        /// <summary>
        /// Logs off and closes the connection.
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            await Session.DisposeAsync().ConfigureAwait(false);
            await pump.ConfigureAwait(false);
        }

        /// <summary>
        /// Reads the session's messages until it closes, and keeps the client's state up to date from them.
        /// </summary>
        private async Task PumpAsync()
        {
            await foreach (var message in Session.Messages.ReadAllAsync().ConfigureAwait(false))
            {
                Objects.Process(message, timeProvider.GetElapsedTime(startTimestamp).TotalSeconds);
                Character.Process(message);
                Chat.Process(message);
                messages.Writer.TryWrite(message);
            }

            messages.Writer.TryComplete();
        }
    }
}
