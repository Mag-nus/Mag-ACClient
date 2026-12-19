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

namespace Mag_ACClient
{
    /// <summary>
    /// The client from connecting up to the point of entering the world: it logs in, shows the account's characters, and makes and deletes them.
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
        }

        private readonly ClientAppOptions options;
        private readonly CharacterListScreen list = new CharacterListScreen();

        private CharacterCreationScreen creation;
        private GameClient client;
        private Task<GameMessageCharacterList> loggingIn;
        private Task<CharacterIdentity> creating;
        private Task<GameMessageCharacterList> deleting;
        private GameMessageCharacterList characters;
        private string deletingName;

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
        /// What the list says under its button when there are no dat files to make a character from.
        /// </summary>
        internal const string NoDatFiles = "Making a character takes the game's dat files, and none were found. "
            + "Put them beside the program or in a Dats folder there, or name their folder with -dats.";

        /// <summary>
        /// The account's characters as the server last listed them, for a test to read.
        /// </summary>
        internal GameMessageCharacterList Characters => characters;

        /// <summary>
        /// The character the list's cursor is on, or 0.
        /// </summary>
        internal uint SelectedCharacterId => list.SelectedId;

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
            DrawTopBar(window.Top(40));
            var area = window.Rest;

            // While the server is asked something, the screen behind shows and can't be used.
            var busy = creating != null ? "Creating the character" : deleting != null ? "Deleting " + deletingName : null;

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

                default:
                    Ui.Enabled = busy == null;
                    DrawCreation(area, busy != null);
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

            var atCharacters = stage == Stage.Characters || stage == Stage.Creating;
            if (atCharacters && creating == null && deleting == null && client.Session.Completion.IsCompleted)
                Fail("The connection to the server was lost.");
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

        private void Delete(uint characterId)
        {
            deletingName = "the character";

            foreach (var character in characters.Characters)
            {
                if (character.Id == characterId)
                    deletingName = character.Name;
            }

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
