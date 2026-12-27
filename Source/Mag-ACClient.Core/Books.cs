using System;
using System.Threading;
using System.Threading.Tasks;

using ACE.Networking.Common.Messages;
using ACE.Networking.Common.Messages.GameActions;
using ACE.Networking.Common.Messages.GameEvents;
using ACE.Networking.Common.Messages.Structures;

using Mag_ACClient.Core.Networking;

namespace Mag_ACClient.Core
{
    /// <summary>
    /// Reads books.<para />
    /// Using one has the server tell what pages it has, without their text. The client then asks for the first page, and for each other one when its
    /// player turns to it. This turns them all.<para />
    /// The retail client sends the text of a page that the player may write on back to the server when it turns the page. This one only reads, and
    /// doesn't.
    /// retail: gmBookUI::OpenBook, gmBookUI::SetCurPage
    /// </summary>
    public sealed class Books
    {
        // How much later than its answer to the use the server may still open the book.
        // In the retail captures it did so before the answer in 158 of 169 openings, and right after it in the others.
        private static readonly TimeSpan afterAnswer = TimeSpan.FromSeconds(1);

        private readonly ClientSession session;
        private readonly ObjectTable objects;
        private readonly ItemUse itemUse;
        private readonly TimeProvider timeProvider;
        private readonly Lock gate = new Lock();

        // One book is read at a time, and one page is asked for at a time.
        private readonly SemaphoreSlim turn = new SemaphoreSlim(1);

        private uint bookId;
        private int page;
        private TaskCompletionSource<GameEventBookDataResponse> opened;
        private TaskCompletionSource<PageData> turned;

        internal Books(ClientSession session, ObjectTable objects, ItemUse itemUse, TimeProvider timeProvider)
        {
            this.session = session;
            this.objects = objects;
            this.itemUse = itemUse;
            this.timeProvider = timeProvider;
        }

        /// <summary>
        /// Opens a book, and reads all of it. The server walks the character over to one that is near.
        /// </summary>
        /// <param name="cancellationToken">Gives up waiting for the server.</param>
        /// <returns>The server's answer, and the book when it could be read.</returns>
        public async Task<(UseResult Answer, Book Book)> ReadAsync(uint objectId, CancellationToken cancellationToken = default)
        {
            if (!objects.TryGet(objectId, out var known))
                return (UseResult.Declined("The client doesn't know of that object."), null);

            await turn.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                var opening = new TaskCompletionSource<GameEventBookDataResponse>(TaskCreationOptions.RunContinuationsAsynchronously);

                lock (gate)
                {
                    bookId = objectId;
                    opened = opening;
                }

                var answer = await itemUse.UseAsync(objectId, cancellationToken).ConfigureAwait(false);
                if (!answer.Succeeded)
                    return (answer, null);

                GameEventBookDataResponse contents;

                try
                {
                    contents = await opening.Task.WaitAsync(afterAnswer, timeProvider, cancellationToken).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    return (UseResult.Refused($"The server didn't show anything to read in the {known.Name}"), null);
                }

                var pages = new PageData[contents.Pages.Count];

                for (var i = 0; i < pages.Length; i++)
                    pages[i] = contents.Pages[i].Text != null ? contents.Pages[i] : await TurnToAsync(objectId, i, cancellationToken).ConfigureAwait(false);

                return (UseResult.Done, new Book(objectId, known.Name, contents.Inscription, contents.ScribeName, contents.MaxPages, pages));
            }
            finally
            {
                lock (gate)
                {
                    bookId = 0;
                    opened = null;
                    turned = null;
                }

                turn.Release();
            }
        }

        /// <summary>
        /// Requests a book's metadata and page list (0x00AA).
        /// retail: Book_Data
        /// </summary>
        public void RequestContents(uint bookId)
        {
            if (bookId != 0)
                session.SendAction(new GameActionBookData(bookId));
        }

        /// <summary>
        /// Requests the text of a 0-based page of a book (0x00AE).
        /// retail: Book_PageData
        /// </summary>
        public void RequestPage(uint bookId, int pageIndex)
        {
            if (bookId != 0 && pageIndex >= 0)
                session.SendAction(new GameActionBookPageData(bookId, pageIndex));
        }

        /// <summary>
        /// Appends a new blank page to an editable book (0x00AC).
        /// retail: Book_AddPage
        /// </summary>
        public void AddPage(uint bookId)
        {
            if (bookId != 0)
                session.SendAction(new GameActionBookAddPage(bookId));
        }

        /// <summary>
        /// Deletes a 0-based page from an editable book (0x00AD).
        /// retail: Book_DeletePage
        /// </summary>
        public void DeletePage(uint bookId, int pageIndex)
        {
            if (bookId != 0 && pageIndex >= 0)
                session.SendAction(new GameActionBookDeletePage(bookId, pageIndex));
        }

        /// <summary>
        /// Saves edited text for a 0-based page of a book (0x00AB).
        /// retail: Book_ModifyPage
        /// </summary>
        public void ModifyPage(uint bookId, int pageIndex, string text)
        {
            if (bookId != 0 && pageIndex >= 0)
                session.SendAction(new GameActionBookModifyPage(bookId, pageIndex, text ?? string.Empty));
        }

        internal void Process(ArrivedMessage message)
        {
            if (message.TryReadEvent(out GameEventBookDataResponse contents))
            {
                lock (gate)
                {
                    if (contents.BookId == bookId)
                        opened?.TrySetResult(contents);
                }
            }
            else if (message.TryReadEvent(out GameEventBookPageDataResponse response))
            {
                lock (gate)
                {
                    if (response.BookId == bookId && response.Page == page)
                        turned?.TrySetResult(response.Data);
                }
            }
        }

        /// <summary>
        /// Ends the reading of a stay in the world that is over.
        /// </summary>
        internal void Reset()
        {
            lock (gate)
            {
                opened?.TrySetCanceled();
                turned?.TrySetCanceled();
            }
        }

        private Task<PageData> TurnToAsync(uint objectId, int number, CancellationToken cancellationToken)
        {
            var turning = new TaskCompletionSource<PageData>(TaskCreationOptions.RunContinuationsAsynchronously);

            lock (gate)
            {
                page = number;
                turned = turning;
            }

            session.SendAction(new GameActionBookPageData(objectId, number));
            return turning.Task.WaitAsync(cancellationToken);
        }
    }
}
