using System;
using System.Threading.Tasks;

using ACE.Networking.Common.Messages.GameMessages;
using ACE.Networking.Common.Messages.Structures;
using Mag_ACClient.Core;
using Mag_ACClient.Core.Creation;
using Mag_ACClient.Core.Networking;
using Mag_ACClient.Rendering;
using Mag_ACClient.Screens;
using Mag_ACClient.Ui;
using Mag_ACClient.World;

namespace Mag_ACClient
{
    /// <summary>
    /// The client from connecting to standing in the world: it logs in, shows the account's characters, makes and deletes them, and enters the world
    /// as one and leaves it again.
    /// It draws into a <see cref="DrawList"/> and knows nothing of the window, so a test can run it.
    /// Everything here runs on the thread that draws. What it asks of the server is a task, which it looks at once a frame and never waits for.
    /// </summary>
    internal sealed class ClientApp : IAsyncDisposable
    {
        private enum Stage
        {
            Connecting,
            Failed,
            Characters,
            Creating,
            InWorld,
        }

        private readonly ClientAppOptions options;
        private readonly CharacterListScreen list = new CharacterListScreen();
        private readonly WorldScreen world = new WorldScreen();

        private CharacterCreationScreen creation;
        private GameClient client;
        private Task<GameMessageCharacterList> loggingIn;
        private Task<CharacterIdentity> creating;
        private Task<GameMessageCharacterList> deleting;
        private Task entering;
        private Task<GameMessageCharacterList> leaving;
        private GameMessageCharacterList characters;
        private string deletingName;
        private string enteringName;

        private Stage stage;
        private string failure;
        private string notice;
        private bool noticeIsError;

        public ClientApp(ClientAppOptions options, UiContext ui)
        {
            this.options = options;
            Ui = ui;
        }

        public UiContext Ui { get; }

        /// <summary>
        /// What the console says on entering the world with no dat files to read the ground from.
        /// </summary>
        internal const string NoGround = "No dat files were found, so the ground isn't drawn. Put them beside the program or in a Dats folder there, "
            + "or name their folder with --dats.";

        /// <summary>
        /// What the console says when the logout key is pressed while the character touches nothing.
        /// </summary>
        internal const string InMidAir = "The character can't log out in mid-air.";

        /// <summary>
        /// What the list says under its button when there are no dat files to make a character from.
        /// </summary>
        internal const string NoDatFiles = "Making a character takes the game's dat files, and none were found. "
            + "Put them beside the program or in a Dats folder there, or name their folder with --dats.";

        /// <summary>
        /// The account's characters as the server last listed them, for a test to read.
        /// </summary>
        internal GameMessageCharacterList Characters => characters;

        /// <summary>
        /// The character the list's cursor is on, or 0.
        /// </summary>
        internal uint SelectedCharacterId => list.SelectedId;

        /// <summary>
        /// What the renderer is to draw of the world behind this frame's <see cref="UiContext.Draw"/>, or null when the world isn't showing.
        /// </summary>
        public WorldFrame World => stage == Stage.InWorld ? world.Frame : null;

        /// <summary>
        /// Whether a character is in the world.
        /// </summary>
        internal bool IsInWorld => stage == Stage.InWorld;

        /// <summary>
        /// The world's screen and the connection, for a test to read.
        /// </summary>
        internal WorldScreen WorldScreen => world;

        internal GameClient Client => client;

        /// <summary>
        /// Set once the player has asked to leave.
        /// </summary>
        public bool WantsToQuit { get; private set; }

        /// <summary>
        /// Starts a connection to the server, in place of any there was.
        /// </summary>
        public void Connect()
        {
            var old = client;
            if (old != null)
                _ = old.DisposeAsync().AsTask();

            stage = Stage.Connecting;
            failure = null;
            notice = null;
            creation = null;
            creating = null;
            deleting = null;
            entering = null;
            leaving = null;
            world.Reset();

            try
            {
                client = new GameClient(options.CreateClientOptions(), logger: options.Logger);
                loggingIn = client.LogInAsync();
            }
            catch (Exception e)
            {
                client = null;
                loggingIn = null;
                Fail(e.Message);
            }
        }

        /// <summary>
        /// Takes the player's input and fills <see cref="UiContext.Draw"/> with the frame.
        /// </summary>
        /// <param name="width">The window's size, in the screens' units.</param>
        /// <param name="time">Seconds since the client started.</param>
        public void Frame(InputState input, float width, float height, double time)
        {
            Ui.Begin(input, width, height, time);
            Poll();

            var window = new Area(new RectF(0, 0, width, height));

            // The world fills the window, with nothing over it but what its own screen writes.
            if (stage != Stage.InWorld)
                DrawTopBar(window.Top(40));

            var area = window.Rest;

            // While the server is asked something, the screen behind shows and can't be used.
            var busy = creating != null ? "Creating the character"
                : deleting != null ? "Deleting " + deletingName
                : entering != null ? "Entering the world as " + enteringName
                : leaving != null ? "Logging out"
                : null;

            switch (stage)
            {
                case Stage.Connecting:
                    Ui.Label(area, $"Connecting to {options.Host}:{options.Port}" + new string('.', 1 + (int)(time * 2) % 3), Ui.Fonts.Large, Theme.DimText, Align.Center);
                    break;

                case Stage.Failed:
                    DrawFailure(area);
                    break;

                case Stage.Characters:
                    Ui.Enabled = busy == null;
                    DrawCharacters(area, busy != null);
                    break;

                case Stage.Creating:
                    Ui.Enabled = busy == null;
                    DrawCreation(area, busy != null);
                    break;

                case Stage.InWorld:
                    Ui.Enabled = busy == null;
                    DrawWorld(area, busy != null);
                    break;
            }

            if (busy != null)
            {
                Ui.Enabled = true;
                Ui.Draw.Rect(area, Theme.Shade);
                var box = area.Centered(360, 90);
                Ui.Panel(box);
                Ui.Label(box, busy + new string('.', 1 + (int)(time * 2) % 3), align: Align.Center);
            }

            Ui.End();
        }

        public async ValueTask DisposeAsync()
        {
            var old = client;
            client = null;

            if (old != null)
                await old.DisposeAsync().ConfigureAwait(false);
        }

        // Looks at what the server was asked, and at whether the connection is still there.
        private void Poll()
        {
            if (loggingIn != null && loggingIn.IsCompleted)
            {
                var task = loggingIn;
                loggingIn = null;

                if (task.IsCompletedSuccessfully)
                {
                    characters = task.Result;
                    stage = Stage.Characters;
                }
                else
                {
                    Fail(Describe(task));
                }
            }

            if (creating != null && creating.IsCompleted)
            {
                var task = creating;
                creating = null;

                if (task.IsCompletedSuccessfully)
                {
                    // retail: the client enters the world as the new character at once. This one stops at the list, with the character selected.
                    characters = client.Session.Characters ?? characters;
                    list.SelectedId = task.Result.Id;
                    creation = null;
                    stage = Stage.Characters;
                    Notify($"{task.Result.Name} was created.", isError: false);
                }
                else if (creation != null)
                {
                    creation.Refusal = DescribeRefusal(task);
                    creation.ShowReview(Ui);
                }
            }

            if (deleting != null && deleting.IsCompleted)
            {
                var task = deleting;
                deleting = null;

                if (task.IsCompletedSuccessfully)
                {
                    characters = task.Result;
                    Notify($"{deletingName} was deleted.", isError: false);
                }
                else
                {
                    Notify($"{deletingName} wasn't deleted: {Describe(task)}", isError: true);
                }
            }

            if (entering != null && entering.IsCompleted)
            {
                var task = entering;
                entering = null;

                if (task.IsCompletedSuccessfully)
                {
                    notice = null;
                    stage = Stage.InWorld;

                    if (options.Physics == null)
                        world.Tell(NoGround);
                }
                else
                {
                    Notify($"{enteringName} couldn't enter the world: {Describe(task)}", isError: true);
                }
            }

            if (leaving != null && leaving.IsCompleted)
            {
                var task = leaving;
                leaving = null;
                world.Reset();

                // retail: the client is back at its character list, on the same connection.
                if (task.IsCompletedSuccessfully)
                {
                    characters = task.Result;
                    stage = Stage.Characters;
                }
                else
                {
                    Fail(Describe(task));
                }
            }

            if (client == null)
                return;

            // Nothing limits how many of the server's messages wait to be read, so they are read every frame.
            // What the character hears goes into the console, and the rest has no window to show it yet.
            while (client.Messages.TryRead(out var message))
            {
                if (ChatMessage.TryRead(message, out var chat))
                    world.Hear(chat, client.Session.CharacterId);
            }

            var loggedIn = stage == Stage.Characters || stage == Stage.Creating || stage == Stage.InWorld;
            var asking = creating != null || deleting != null || entering != null || leaving != null;
            if (loggedIn && !asking && client.Session.Completion.IsCompleted)
            {
                world.Reset();
                Fail("The connection to the server was lost.");
            }
        }

        private void DrawTopBar(RectF bar)
        {
            Ui.Draw.Rect(bar, Theme.Panel);
            Ui.Draw.Rect(new RectF(bar.X, bar.Bottom - 1, bar.Width, 1), Theme.PanelEdge);

            var inside = bar.Inset(Theme.Padding, 0);
            Ui.Label(inside, "Mag-ACClient", color: Theme.Accent);

            var where = options.Account + " on " + options.Host;
            if (client?.Session.Server is GameMessageServerName server && stage != Stage.Connecting && stage != Stage.Failed)
                where = $"{options.Account} on {server.Name}   {server.Connections} connected";

            Ui.Label(inside, where, Ui.Fonts.Small, Theme.DimText, Align.Right);
        }

        private void DrawFailure(RectF area)
        {
            var box = area.Centered(560, 230);
            Ui.Panel(box);

            var inside = new Area(box.Inset(Theme.Padding * 1.5f));
            Ui.Label(inside.Top(34, Theme.Gap), "Not connected", Ui.Fonts.Large);

            var row = new Area(inside.Bottom(Theme.ButtonHeight));
            if (Ui.Button("failed/quit", row.Right(110, Theme.Gap), "Quit"))
                WantsToQuit = true;
            if (Ui.Button("failed/retry", row.Right(140), "Try again", kind: ButtonKind.Primary))
                Connect();

            Ui.Paragraph(inside.Rest, failure ?? "", color: Theme.DimText);
        }

        private void DrawCharacters(RectF area, bool busy)
        {
            var problem = options.Physics == null ? NoDatFiles : null;
            var action = list.Draw(Ui, area, characters, problem, notice, noticeIsError);

            if (busy)
                return;

            switch (action)
            {
                case CharacterListAction.Enter:
                    Enter(list.SelectedId);
                    break;

                case CharacterListAction.Create:
                    creation = new CharacterCreationScreen(CharacterCreator.From(options.Physics, options.Random), characters.HasThroneOfDestiny);
                    stage = Stage.Creating;
                    notice = null;
                    break;

                case CharacterListAction.Delete:
                    Delete(list.SelectedId);
                    break;

                case CharacterListAction.Quit:
                    WantsToQuit = true;
                    break;
            }
        }

        private void DrawCreation(RectF area, bool busy)
        {
            var action = creation.Draw(Ui, area);

            if (busy)
                return;

            if (action == CreationAction.Cancel)
            {
                creation = null;
                stage = Stage.Characters;
            }
            else if (action == CreationAction.Create)
            {
                creation.Refusal = null;

                try
                {
                    creating = client.CreateCharacterAsync(creation.Creator.ToResult(SelectedSlot()));
                }
                catch (InvalidOperationException e)
                {
                    creation.Refusal = e.Message;
                }
            }
        }

        private void DrawWorld(RectF area, bool busy)
        {
            var action = world.Draw(Ui, area, client);

            if (action != WorldAction.LogOut || busy)
                return;

            // retail: gmGamePlayUI::UseTime logs a character off only while it touches something, and asks for no confirmation.
            // A character the client doesn't move, or one with no body yet, isn't known to be in the air.
            var motion = client.Motion;

            if (motion.IsAvailable && motion.Position != null && !motion.IsInContact)
                world.Tell(InMidAir);
            else
                leaving = client.LeaveWorldAsync();
        }

        private void Enter(uint characterId)
        {
            enteringName = NameOf(characterId);
            notice = null;
            world.Reset();

            try
            {
                entering = client.EnterWorldAsync(characterId);
            }
            catch (InvalidOperationException e)
            {
                Notify($"{enteringName} couldn't enter the world: {e.Message}", isError: true);
            }
        }

        private string NameOf(uint characterId)
        {
            foreach (var character in characters.Characters)
            {
                if (character.Id == characterId)
                    return character.Name;
            }

            return "the character";
        }

        private void Delete(uint characterId)
        {
            deletingName = NameOf(characterId);

            try
            {
                deleting = client.DeleteCharacterAsync(characterId);
            }
            catch (Exception e) when (e is InvalidOperationException || e is ArgumentException)
            {
                Notify($"{deletingName} wasn't deleted: {e.Message}", isError: true);
            }
        }

        // retail: the creation request names the place, in the server's list, of the character the list's cursor was on, or -1.
        private int SelectedSlot()
        {
            for (var i = 0; i < characters.Characters.Count; i++)
            {
                if (characters.Characters[i].Id == list.SelectedId)
                    return i;
            }

            return -1;
        }

        private void Fail(string why)
        {
            failure = why;
            stage = Stage.Failed;
            creation = null;
        }

        private void Notify(string text, bool isError)
        {
            notice = text;
            noticeIsError = isError;
        }

        private static string Describe(Task task)
        {
            var error = task.Exception?.GetBaseException();

            if (task.IsCanceled || error is OperationCanceledException)
                return "It was cancelled.";
            if (error is TimeoutException)
                return "The server didn't answer in time.";

            return error?.Message ?? "It failed, and nothing says why.";
        }

        // The server's answers to a character it won't make.
        // retail: the codes are CharGenVerificationResponse's.
        private static string DescribeRefusal(Task task)
        {
            if (task.Exception?.GetBaseException() is LoginRejectedException refused)
            {
                switch (refused.ErrorCode)
                {
                    case 3: return "That name is already taken. Choose another.";
                    case 4: return "The server doesn't allow that name. Choose another.";
                    case 5: return "The server couldn't read the character. Nothing was made.";
                    case 6: return "The server's database isn't answering. Try again in a while.";
                    case 7: return "This account can't make an administrator.";
                }
            }

            return "The character wasn't made: " + Describe(task);
        }
    }
}
